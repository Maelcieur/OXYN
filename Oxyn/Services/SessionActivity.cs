using System.Windows.Threading;
using Microsoft.Win32;

namespace Oxyn.Services;

/// <summary>
/// Session verrouillée, déconnectée ou PC en veille : plus personne ne regarde les modules. Les minuteurs, le ping, la
/// capture audio du visualiseur et les animations sans fin s'arrêtent alors (événement <see cref="PausedChanged"/>)
/// et reprennent au déverrouillage ou au réveil.
/// </summary>
public static class SessionActivity
{
    private static bool _locked, _suspended;
    private static Dispatcher? _dispatcher;
    private static bool _started;

    // Isolation d'un fil (tests uniquement) : l'état de pause y est propre au fil, sans toucher à l'état réel du processus.
    [ThreadStatic] private static bool _isolated;
    [ThreadStatic] private static bool _isoLocked, _isoSuspended;

    /// <summary>Vrai tant que la session est verrouillée ou le PC en veille.</summary>
    public static bool IsPaused => _isolated ? _isoLocked || _isoSuspended : _locked || _suspended;

    /// <summary>Levé sur le fil de l'interface quand <see cref="IsPaused"/> change (vrai = pause, faux = reprise).</summary>
    public static event Action<bool>? PausedChanged;

    /// <summary>Abonne aux événements système ; à appeler une fois, depuis le fil de l'interface.</summary>
    public static void Start()
    {
        if (_started) return;
        _started = true;
        _dispatcher = Dispatcher.CurrentDispatcher;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public static void Stop()
    {
        if (!_started) return;
        _started = false;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    private static void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                Post(locked: true, suspended: null);
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
            case SessionSwitchReason.SessionLogon:
                Post(locked: false, suspended: null);
                break;
        }
    }

    private static void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Post(null, suspended: true);
        else if (e.Mode == PowerModes.Resume) Post(null, suspended: false);
    }

    // Les événements système arrivent sur un autre thread : le changement est rejoué sur celui de l'interface.
    private static void Post(bool? locked, bool? suspended)
    {
        if (_dispatcher is { } d && !d.CheckAccess()) d.BeginInvoke(() => Apply(locked, suspended));
        else Apply(locked, suspended);
    }

    /// <summary>Applique un changement d'état (null = inchangé) et prévient les abonnés si la pause change.</summary>
    internal static void Apply(bool? locked, bool? suspended)
    {
        var before = IsPaused;
        if (_isolated)
        {
            if (locked is { } il) _isoLocked = il;
            if (suspended is { } isu) _isoSuspended = isu;
        }
        else
        {
            if (locked is { } l) _locked = l;
            if (suspended is { } s) _suspended = s;
        }
        if (IsPaused != before) PausedChanged?.Invoke(IsPaused);
    }

    /// <summary>
    /// Tests : isole l'état de pause du fil appelant (propre au fil, initialement « en marche ») jusqu'à la fin du bloc <c>using</c>.
    /// Les tests qui verrouillent la session n'influencent ainsi plus les courbes ou animations des tests exécutés en parallèle.
    /// </summary>
    internal static IDisposable IsolateForThread()
    {
        _isolated = true;
        _isoLocked = _isoSuspended = false;
        return new IsolationScope();
    }

    private sealed class IsolationScope : IDisposable
    {
        public void Dispose() { _isolated = false; _isoLocked = _isoSuspended = false; }
    }
}
