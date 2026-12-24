using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Media;
using Oxyn.Infrastructure;

namespace Oxyn.Services;

/// <summary>Application installée : nom affiché et identifiant du dossier « Applications » de Windows.</summary>
public sealed record InstalledApp(string Name, string Id, string Normalized);

/// <summary>
/// Applications installées (classiques et du Store), telles que les liste le menu Démarrer : lues dans <c>shell:AppsFolder</c>, en mémoire
/// seulement. Rien n'est envoyé à l'extérieur.
/// </summary>
public static class AppCatalog
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, ImageSource?> Icons = new();
    private static IReadOnlyList<InstalledApp> _apps = Array.Empty<InstalledApp>();
    private static DateTime _loadedAt;
    private static Task? _loading;

    /// <summary>Lit la liste si elle est absente ou trop ancienne (l'ancienne reste utilisable pendant la lecture).</summary>
    public static Task EnsureLoadedAsync()
    {
        if (_loading is { IsCompleted: false } running) return running;
        if (_apps.Count > 0 && DateTime.UtcNow - _loadedAt < Lifetime) return Task.CompletedTask;
        return _loading = LoadAsync();
    }

    private static async Task LoadAsync()
    {
        try
        {
            _apps = await ReadAsync();
            _loadedAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            Log.Warn("Île : liste des applications installées illisible", ex);
        }
    }

    /// <summary>L'objet « Shell.Application » exige un fil STA : fil dédié, le temps de la lecture.</summary>
    private static Task<IReadOnlyList<InstalledApp>> ReadAsync()
    {
        var done = new TaskCompletionSource<IReadOnlyList<InstalledApp>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(Read()); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Applications installées" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static IReadOnlyList<InstalledApp> Read()
    {
        var type = Type.GetTypeFromProgID("Shell.Application") ?? throw new InvalidOperationException("Shell.Application indisponible");
        dynamic shell = Activator.CreateInstance(type)!;
        var result = new List<InstalledApp>();
        dynamic? folder = shell.NameSpace("shell:AppsFolder");
        if (folder is null) return result;
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name, id = item.Path;
            // Les liens vers des sites ou des aides ne sont pas des applications.
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            result.Add(new InstalledApp(name, id, Normalize(name)));
        }
        return result.DistinctBy(a => a.Id).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Applications dont le nom, ou un mot du nom, commence par le texte ; à partir de 3 lettres, aussi celles qui le contiennent.</summary>
    public static IReadOnlyList<InstalledApp> Find(string text, int count)
    {
        var wanted = Normalize(text);
        if (wanted.Length == 0) return Array.Empty<InstalledApp>();
        return _apps.Select(a => (App: a, Rank: Rank(a.Normalized, wanted))).Where(x => x.Rank >= 0)
            .OrderBy(x => x.Rank).ThenBy(x => x.App.Name.Length).Take(count).Select(x => x.App).ToList();
    }

    internal static int Rank(string name, string wanted)
    {
        if (name.StartsWith(wanted, StringComparison.Ordinal)) return 0;
        if (name.Contains(" " + wanted, StringComparison.Ordinal)) return 1;
        return wanted.Length >= 3 && name.Contains(wanted, StringComparison.Ordinal) ? 2 : -1;
    }

    /// <summary>Minuscules sans accents : « Éditeur » se trouve en tapant « edit ».</summary>
    internal static string Normalize(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    /// <summary>Icône déjà lue (null si elle ne l'est pas encore ou n'existe pas).</summary>
    public static ImageSource? CachedIcon(string id) => Icons.GetValueOrDefault(id);

    public static Task<ImageSource?> LoadIconAsync(string id)
        => Icons.TryGetValue(id, out var known) ? Task.FromResult(known) : Task.Run(() => Icons.GetOrAdd(id, i => IconExtractor.GetShellIcon("shell:AppsFolder\\" + i)));

    public static void Launch(InstalledApp app)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"shell:AppsFolder\\{app.Id}\"", UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Lancement de « {app.Name} » impossible", ex);
        }
    }
}
