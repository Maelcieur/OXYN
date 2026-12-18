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
