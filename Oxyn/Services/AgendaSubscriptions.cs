using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Oxyn.Infrastructure;

namespace Oxyn.Services;

/// <summary>
/// Abonnement à un agenda en ligne par son adresse ICS (Google Agenda « Adresse secrète au format iCal », Outlook « Publier un calendrier », iCloud public...).
/// L'adresse est un SECRET (quiconque la possède lit l'agenda) : chiffrée DPAPI pour le compte Windows courant comme les autres comptes, jamais écrite dans le
/// journal ni dans un profil exporté.
/// </summary>
public sealed class AgendaSubscription
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    public string Name { get; set; } = "";

    /// <summary>Adresse ICS chiffrée (DPAPI, portée utilisateur) puis encodée en base64.</summary>
    public string? UrlProtected { get; set; }

    /// <summary>Adresse ICS en clair (https:// ; webcal:// converti). Vide si absente ou illisible (copiée d'un autre compte ou PC).</summary>
    [JsonIgnore]
    public string Url
    {
        get => Secrets.Unprotect(UrlProtected, "agenda-url-" + Id, "Adresse d'un agenda en ligne illisible (copiée depuis un autre compte ou PC ?) : à ressaisir.") ?? "";
        set => UrlProtected = Secrets.Protect(value?.Trim());
    }

    public string Color { get; set; } = AgendaColors.Default;

    /// <summary>Faux : l'agenda n'est plus actualisé et ses événements disparaissent du calendrier.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Vrai : les rappels (VALARM) de cet agenda déclenchent les alertes d'OXYN. Désactivé par défaut.</summary>
    public bool Reminders { get; set; }

    /// <summary>Dernière actualisation réussie (UTC).</summary>
    public DateTime? LastSuccessUtc { get; set; }

    public string Source => AgendaSources.ForSubscription(Id);
}

/// <summary>Adresses d'agenda : normalisation (webcal://) et masquage pour tout ce qui s'écrit ou s'affiche.</summary>
public static class AgendaUrl
{
    private static readonly Regex AnyUrl = new(@"(?:https?|webcals?)://[^\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>« webcal:// » devient « https:// » ; seules les adresses https:// sont acceptées (l'adresse est un secret, elle ne circule pas en clair).</summary>
    public static bool TryNormalize(string? input, out string url, out string error)
    {
        url = "";
        error = "";
        var text = (input ?? "").Trim();
        if (text.Length == 0)
        {
            error = "Colle l'adresse ICS de l'agenda.";
            return false;
        }
        if (text.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text[10..];
        else if (text.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) text = "https://" + text[9..];
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host))
        {
            error = "L'adresse doit commencer par https:// ou webcal://.";
            return false;
        }
        url = uri.AbsoluteUri;
        return true;
    }

    /// <summary>L'adresse sans son chemin ni ses paramètres (le secret y est) : « https://calendar.google.com/… ».</summary>
    public static string Mask(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            var text = url.Trim();
            if (text.StartsWith("webcal", StringComparison.OrdinalIgnoreCase)) text = "https" + text[6..];
            if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)) return $"{uri.Scheme}://{uri.Host}/…";
        }
        return "(adresse masquée)";
    }

    /// <summary>Un texte dont toute adresse est masquée (message d'erreur, avant de l'écrire dans le journal).</summary>
    public static string Redact(string? text) => string.IsNullOrEmpty(text) ? "" : AnyUrl.Replace(text, m => Mask(m.Value));
}

/// <summary>État d'un abonnement : dernière réussite (heure locale), dernière erreur, actualisation en cours, nombre d'événements.</summary>
public sealed record SubscriptionStatus(DateTime? LastSuccessUtc, string? Error, bool Busy, int Count)
{
    public static readonly SubscriptionStatus None = new(null, null, false, 0);

    /// <summary>Phrase discrète pour la page Comptes.</summary>
    public string Text(DateTime? savedSuccessUtc = null)
    {
        var last = LastSuccessUtc ?? savedSuccessUtc;
        var when = last is { } utc ? $"dernière actualisation à {utc.ToLocalTime():HH:mm} le {utc.ToLocalTime():dd/MM}" : "jamais actualisé";
        if (Busy) return "Actualisation en cours…";
        if (Error is { } error) return last is null ? error : $"{error} Copie gardée ({when}).";
        return last is null ? "Pas encore actualisé." : $"{Count} événement{(Count > 1 ? "s" : "")}, {when}.";
    }
}

/// <summary>
/// Actualise les abonnements : téléchargement (remplaçable pour les tests), analyse, puis remplacement des événements de la source. En cas d'erreur
/// (réseau, réponse invalide), la dernière copie est gardée. Un seul rafraîchissement à la fois par abonnement.
/// </summary>
public sealed class AgendaSubscriptionService
{
    public const int WindowPastDays = 30, WindowFutureDays = 365;
    public const long MaxDownloadBytes = 8L * 1024 * 1024;

    private static readonly HttpClient Http = CreateClient();

    private readonly AgendaService _agenda;
    private readonly Func<IReadOnlyList<AgendaSubscription>> _list;
    private readonly Func<string, CancellationToken, Task<string>> _fetch;
    private readonly Func<DateTime> _now;
    private readonly Action? _save;
    private readonly Dictionary<string, SubscriptionStatus> _status = new();
    private readonly HashSet<string> _busy = new();
    private readonly object _lock = new();

    public AgendaSubscriptionService(AgendaService agenda, Func<IReadOnlyList<AgendaSubscription>> list,
        Func<string, CancellationToken, Task<string>>? fetch = null, Func<DateTime>? now = null, Action? save = null)
    {
        _agenda = agenda;
        _list = list;
        _fetch = fetch ?? DownloadAsync;
        _now = now ?? (() => DateTime.Now);
        _save = save;
    }

    /// <summary>Levé quand l'état d'un abonnement change (fil quelconque).</summary>
    public event Action? StatusChanged;

    public SubscriptionStatus StatusOf(string id)
    {
        lock (_lock) return _status.TryGetValue(id, out var s) ? s : SubscriptionStatus.None;
    }

    private void SetStatus(string id, Func<SubscriptionStatus, SubscriptionStatus> change)
    {
        lock (_lock) _status[id] = change(_status.TryGetValue(id, out var s) ? s : SubscriptionStatus.None);
        StatusChanged?.Invoke();
    }

    /// <summary>Oublie un abonnement supprimé : son état et ses événements disparaissent.</summary>
    public void Forget(AgendaSubscription sub)
    {
        lock (_lock) _status.Remove(sub.Id);
        _agenda.RemoveSource(sub.Source);
        StatusChanged?.Invoke();
    }

    /// <summary>Actualise tous les abonnements actifs, l'un après l'autre. Les désactivés sont retirés du calendrier.</summary>
    public async Task RefreshAllAsync(CancellationToken ct = default)
    {
        foreach (var sub in _list().ToList())
        {
            ct.ThrowIfCancellationRequested();
            await RefreshAsync(sub, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Actualise un abonnement. Vrai si la copie a été remplacée ; faux sur erreur (la copie précédente est gardée).</summary>
    public async Task<bool> RefreshAsync(AgendaSubscription sub, CancellationToken ct = default)
    {
        if (!sub.Enabled)
        {
            Forget(sub);
            return false;
        }
        lock (_lock)
        {
            if (!_busy.Add(sub.Id)) return false;
        }
        SetStatus(sub.Id, s => s with { Busy = true });
        try
        {
            if (!AgendaUrl.TryNormalize(sub.Url, out var url, out var urlError))
            {
                Fail(sub, urlError);
                return false;
            }

            string text;
            try
            {
                text = await _fetch(url, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetStatus(sub.Id, s => s with { Busy = false });
                throw;
            }
            catch (Exception ex)
            {
                Fail(sub, Describe(ex), url, ex);
                return false;
            }

            var now = _now();
            var parsed = await Task.Run(() => IcsParser.Parse(text, now.AddDays(-WindowPastDays), now.AddDays(WindowFutureDays)), ct).ConfigureAwait(false);
            if (!parsed.IsCalendar)
            {
                Fail(sub, "Cette adresse ne renvoie pas un agenda ICS.", url);
                return false;
            }

            var events = parsed.Events.Select(e => ToEvent(sub, e)).ToList();
            var count = _agenda.ReplaceSource(sub.Source, events, now);
            var utc = DateTime.UtcNow;
            sub.LastSuccessUtc = utc;
            SetStatus(sub.Id, _ => new SubscriptionStatus(utc, null, false, count));
            _save?.Invoke();
            return true;
        }
        finally
        {
            lock (_lock) _busy.Remove(sub.Id);
            SetStatus(sub.Id, s => s with { Busy = false });
        }
    }

    private AgendaEvent ToEvent(AgendaSubscription sub, IcsEvent e) => new()
    {
        Title = e.Title,
        Start = e.Start,
        End = e.End,
        AllDay = e.AllDay,
        Color = sub.Color,
        ReminderMinutes = sub.Reminders ? e.ReminderMinutes : null,
        Source = sub.Source,
        Uid = e.Key,
        SourceName = sub.Name
    };

    private void Fail(AgendaSubscription sub, string message, string? url = null, Exception? ex = null)
    {
        // Jamais l'adresse (secret) ni l'exception brute (son texte peut la contenir) : l'adresse est masquée, seul le type d'erreur est écrit.
        Log.WarnOnce($"agenda-sub-{sub.Id}-{message}", $"Agenda en ligne « {sub.Name} » ({AgendaUrl.Mask(url)}) non actualisé : {AgendaUrl.Redact(message)}"
            + (ex is null ? "" : $" [{ex.GetType().Name}]"));
        SetStatus(sub.Id, s => s with { Error = message, Busy = false });
    }

    internal static string Describe(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } code } => $"Le serveur a répondu {(int)code}.",
        HttpRequestException => "Connexion impossible.",
        TaskCanceledException or TimeoutException => "Le serveur n'a pas répondu à temps.",
        InvalidDataException => "Réponse trop volumineuse.",
        _ => "Téléchargement impossible."
    };

    // ---------- Téléchargement ----------

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("OXYN-Agenda");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/calendar, text/plain, */*");
        return client;
    }

    private static async Task<string> DownloadAsync(string url, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxDownloadBytes) throw new InvalidDataException("trop volumineux");
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxDownloadBytes) throw new InvalidDataException("trop volumineux");
        }
        return new UTF8Encoding(false).GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}

/// <summary>Import d'un fichier .ics : copie unique dans l'agenda (mise à jour par identifiant à la réimportation).</summary>
public static class AgendaFileImport
{
    public const long MaxFileBytes = 8L * 1024 * 1024;

    /// <summary>Résultat lisible de l'import (message prêt à afficher).</summary>
    public sealed record Outcome(bool Ok, int Added, int Updated, string Message);

    public static Outcome Import(AgendaService agenda, string path, DateTime now)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return new Outcome(false, 0, 0, "Fichier introuvable.");
            if (info.Length > MaxFileBytes) return new Outcome(false, 0, 0, "Fichier trop volumineux (8 Mo au plus).");
            return ImportText(agenda, File.ReadAllText(path, Encoding.UTF8), info.Name, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Outcome(false, 0, 0, "Fichier illisible.");
        }
    }

    public static Outcome ImportText(AgendaService agenda, string text, string fileName, DateTime now)
    {
        var parsed = IcsParser.Parse(text, now.AddYears(-1), now.AddYears(2));
        if (!parsed.IsCalendar) return new Outcome(false, 0, 0, "Ce fichier n'est pas un agenda ICS.");
        var source = AgendaSources.ForFile(fileName);
        var events = parsed.Events.Select(e => new AgendaEvent
        {
            Title = e.Title, Start = e.Start, End = e.End, AllDay = e.AllDay, Uid = e.Key, Source = source, SourceName = fileName
        }).ToList();
        var (added, updated) = agenda.ImportFile(source, events);
        var message = events.Count == 0 ? "Aucun événement à importer dans la période (un an avant, deux ans après)."
            : $"{added} événement{(added > 1 ? "s" : "")} ajouté{(added > 1 ? "s" : "")}, {updated} mis à jour.";
        return new Outcome(true, added, updated, message);
    }
}
