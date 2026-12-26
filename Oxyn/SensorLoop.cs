using System.Windows.Threading;

namespace Oxyn;

/// <summary>
/// Minuteurs de lecture des capteurs de WidgetManager (matériel + réseau + disques, FPS, mixeur, batterie de la souris).
/// Rien ne démarre à la construction : <see cref="Start"/> lance les lectures, <see cref="SetPaused"/> les suspend
/// (session verrouillée, veille). Le gestionnaire fournit les lectures elles-mêmes (rappels).
/// </summary>
internal sealed class SensorLoop : IDisposable
{
    /// <summary>Lecture rapide : un module affiche des mesures.</summary>
    public static readonly TimeSpan FastInterval = TimeSpan.FromSeconds(1.5);
    /// <summary>Lecture ralentie : aucun module n'en a besoin (le cumul de consommation s'en contente).</summary>
    public static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(5);

    private readonly DispatcherTimer _hardware = new() { Interval = FastInterval };
    // Les FPS bougent vite : rafraîchis plus souvent, et seulement si le module est affiché (le rappel le vérifie).
    private readonly DispatcherTimer _fps = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _mixer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _mouse = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Action _onHardware, _onFps, _onMixer, _onMouse;
    private bool _started, _disposed;

    public SensorLoop(Action onHardware, Action onFps, Action onMixer, Action onMouse)
    {
        _onHardware = onHardware;
        _onFps = onFps;
        _onMixer = onMixer;
        _onMouse = onMouse;
    }

    /// <summary>Branche les rappels et lance les minuteurs (une seule fois).</summary>
    public void Start()
    {
        if (_started || _disposed) return;
        _started = true;
        _hardware.Tick += (_, _) => _onHardware();
        _fps.Tick += (_, _) => _onFps();
        _mixer.Tick += (_, _) => _onMixer();
        _mouse.Tick += (_, _) => _onMouse();
        foreach (var timer in Timers()) timer.Start();
    }

    private IEnumerable<DispatcherTimer> Timers()
    {
        yield return _hardware;
        yield return _fps;
        yield return _mixer;
        yield return _mouse;
    }

    /// <summary>Suspend (true) ou relance (false) tous les minuteurs de lecture.</summary>
    public void SetPaused(bool paused)
    {
        if (!_started || _disposed) return;
        foreach (var timer in Timers())
        {
            if (paused) timer.Stop(); else timer.Start();
        }
    }

    /// <summary>Rythme de la lecture de la souris : plus rapide quand elle dort, pour montrer la vraie valeur dès son retour.</summary>
    public void SetMouseAsleep(bool asleep)
    {
        var wanted = TimeSpan.FromSeconds(asleep ? 10 : 30);
        if (_mouse.Interval != wanted) _mouse.Interval = wanted;
    }

    /// <summary>Rythme de la lecture matérielle : rapide ou ralenti.</summary>
    public void SetHardwareFast(bool fast)
    {
        var wanted = fast ? FastInterval : SlowInterval;
        if (_hardware.Interval != wanted) _hardware.Interval = wanted;
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var timer in Timers()) timer.Stop();
    }
}
