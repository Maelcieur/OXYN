using System.Windows.Threading;
using Oxyn.Infrastructure;
using Oxyn.Services;

namespace Oxyn;

/// <summary>
/// Agenda du module Calendrier : stockage (agenda.json) et rappels. Les rappels passent par le système d'alertes (page Notifications, entrée « Agenda »)
/// et sont vérifiés même quand le module n'est pas affiché.
/// </summary>
public sealed partial class WidgetManager
{
    private readonly AgendaService _agenda = new(AppPaths.AgendaFile);
    private readonly DispatcherTimer _agendaTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _subscriptionTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(8) };
    private AgendaSubscriptionService? _subscriptions;

    /// <summary>Intervalle d'actualisation automatique des agendas en ligne.</summary>
    public static readonly TimeSpan SubscriptionRefreshInterval = TimeSpan.FromMinutes(30);

    /// <summary>Agendas en ligne (abonnements ICS) : actualisation et état. Liste dans <c>Config.AgendaSubscriptions</c>.</summary>
    public AgendaSubscriptionService Subscriptions => _subscriptions ??= new AgendaSubscriptionService(_agenda, () => _config.AgendaSubscriptions, save: SaveConfigSoon);

    /// <summary>Événements de l'agenda (partagés par le module du bureau et celui de la Switch).</summary>
    public AgendaService Agenda => _agenda;

    private void StartAgenda()
    {
        // Premier passage peu après le démarrage (les rappels manqués pendant que OXYN était fermé), puis toutes les 20 secondes.
        _agendaTimer.Tick += (_, _) =>
        {
            _agendaTimer.Interval = TimeSpan.FromSeconds(20);
            CheckAgendaReminders(DateTime.Now);
        };
        _agendaTimer.Start();

        // Agendas en ligne : une actualisation peu après le démarrage, puis toutes les 30 minutes.
        _subscriptionTimer.Tick += (_, _) =>
        {
            _subscriptionTimer.Interval = SubscriptionRefreshInterval;
            RefreshSubscriptions();
        };
        _subscriptionTimer.Start();
    }

    /// <summary>
    /// Rendez-vous ajouté ou modifié depuis le calendrier de la Switch : saisie sur son clavier, « 14:30 Dentiste » ou « Anniversaire »
    /// (sans heure : toute la journée). Un nouveau rendez-vous à heure fixe est rappelé 15 minutes avant.
    /// </summary>
    private void AskAgendaEntryOnSwitch(DateTime day, AgendaEvent? existing)
    {
        if (!_deck.IsConnected) return;
        var initial = existing is null ? null : (existing.AllDay ? "" : existing.Start.ToString("HH:mm ", AgendaFormat.Fr)) + existing.Title;
        _deck.ShowTextEntry(new Oxyn.Deck.TextEntryRequest(Oxyn.Deck.TextEntryKind.Plain, $"{(existing is null ? "Nouveau rendez-vous" : "Modifier")} · {AgendaFormat.DayLabel(day, DateTime.Today)}", 120,
            (text, _) => Task.FromResult(SaveAgendaEntry(day, existing, text)),
            initial is null ? null : () => Task.FromResult<string?>(initial)), _twitch);
    }

    /// <summary>Enregistre la saisie de la Switch ; renvoie l'erreur à afficher, ou null.</summary>
    private string? SaveAgendaEntry(DateTime day, AgendaEvent? existing, string text)
    {
        var (time, title) = SplitAgendaText(text);
        var reminder = existing is null ? (time is null ? (int?)null : 15) : existing.ReminderMinutes;
        // L'heure de fin n'est pas saisie ici : celle d'un rendez-vous modifié est gardée tant qu'elle suit encore le début.
        var end = existing is { AllDay: false, End: { } e } && e.Date == day.Date && time is { } t && e.TimeOfDay > t ? e.ToString("HH:mm", AgendaFormat.Fr) : null;
        if (!AgendaFormat.TryBuild(day, title, time is null, time?.ToString(@"hh\:mm"), end, existing?.Color, reminder, existing, out var built, out var error)) return error;
        if (existing is { AllDay: false, End: { } lastDay } && !built.AllDay && lastDay.Date > day.Date) built.End = lastDay; // sur plusieurs jours
        if (existing is null) _agenda.Add(built);
        else if (!_agenda.Update(built)) return "Ce rendez-vous n'existe plus.";
        return null;
    }

    /// <summary>« 14h30 Dentiste » : heure et titre. Un nombre seul (« 9 rue des Lilas ») n'est pas une heure : il faut « : » ou « h ».</summary>
    internal static (TimeSpan? Time, string Title) SplitAgendaText(string text)
    {
        var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts[0].IndexOfAny(new[] { ':', 'h', 'H' }) > 0 && AgendaFormat.TryParseTime(parts[0], out var time)
            ? (time, parts[1])
            : (null, text.Trim());
    }

    private void StopAgenda()
    {
        _agendaTimer.Stop();
        _subscriptionTimer.Stop();
    }

    /// <summary>Actualise tous les agendas en ligne actifs (démarrage, minuteur, bouton « Actualiser »). Sans effet s'il n'y en a pas ou si la session est en pause.</summary>
    public void RefreshSubscriptions(bool force = false)
    {
        if (_disposed || (!force && SessionActivity.IsPaused) || _config.AgendaSubscriptions.Count == 0) return;
        SafeAsync.Run(() => Subscriptions.RefreshAllAsync(), "Agendas en ligne : actualisation", notifyUser: false);
    }

    /// <summary>Actualise un seul agenda en ligne (changement de réglage, bouton « Actualiser »).</summary>
    public void SafeRefreshSubscription(AgendaSubscription sub)
    {
        if (_disposed) return;
        SafeAsync.Run(() => Subscriptions.RefreshAsync(sub), "Agendas en ligne : actualisation", notifyUser: false);
    }

    /// <summary>
    /// Donne les rappels dont l'heure est venue : une alerte, ou une seule alerte groupée s'il y en a plusieurs (rappels manqués au démarrage ou au
    /// réveil). Chaque rappel est marqué comme fait avant l'affichage ; un rappel de plus d'une heure est classé sans rien montrer.
    /// </summary>
    internal void CheckAgendaReminders(DateTime now)
    {
        if (_disposed || SessionActivity.IsPaused || !_config.Alerts.AgendaEnabled) return;
        try
        {
            var due = _agenda.CheckReminders(now);
            if (due.Count > 0) ShowAlert(AgendaFormat.ReminderAlert(due, now));
        }
        catch (Exception ex)
        {
            Log.Warn("Rappels de l'agenda impossibles à vérifier", ex);
        }
    }
}
