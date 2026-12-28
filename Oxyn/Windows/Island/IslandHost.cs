using Oxyn.Controls;
using Oxyn.Models;
using Oxyn.Services;

namespace Oxyn;

/// <summary>Ce que l'île demande au gestionnaire de modules : données déjà lues, widgets et actions.</summary>
internal interface IIslandHost
{
    AppConfig Config { get; }
    IslandSystem System { get; }
    IReadOnlyDictionary<string, SensorReading> Sensors { get; }
    NowPlayingInfo? Playing { get; }
    WeatherSnapshot? CurrentWeather { get; }
    MouseBatteryInfo? MouseBattery { get; }
    /// <summary>Manettes connectées et leur batterie.</summary>
    IReadOnlyList<ConsoleMode.ControllerInfo> Pads { get; }
    AgendaEvent? NextEvent { get; }
    IReadOnlyList<ShortcutItem> Shortcuts { get; }
    IReadOnlyList<Alert> RecentAlerts { get; }

    /// <summary>Module complet (contenu et carte) prêt à être posé dans l'île ; null s'il n'a pas pu être créé.</summary>
    ModuleCard? BuildCard(string id);
    /// <summary>Clic dans le vide d'un module : même action que sur le bureau.</summary>
    void CardClicked(ModuleCard card, object? clickedItem);
    void Launch(ShortcutItem item);
    void OpenSettings(string page);
    void ToggleConsole();
    void PlayPause();
    /// <summary>Applications qui utilisent le son, d'après la dernière lecture.</summary>
    IReadOnlyList<AudioSessionInfo> AudioApps { get; }
    void SetAppVolume(int processId, int percent);
    void SetAppMuted(int processId, bool muted);
    /// <summary>Sorties audio non masquées, d'après la dernière lecture.</summary>
    IReadOnlyList<AudioDeviceInfo> AudioOutputs { get; }
    void SetOutput(AudioDeviceInfo device);
    /// <summary>Icône d'une sortie : symbole choisi, ou fenêtre de choix complète (symbole, image, couleur).</summary>
    void SetOutputIcon(AudioDeviceInfo device, string glyph);
    void ChooseOutputIcon(AudioDeviceInfo device);
    void HideOutput(AudioDeviceInfo device);
    /// <summary>L'île vient de s'ouvrir, de se replier ou de changer de page : les lectures suivent les modules montrés.</summary>
    void ContentChanged();
    /// <summary>La souris arrive sur l'île repliée : les listes lentes à lire sont prêtes quand elle s'ouvre.</summary>
    void AboutToOpen();
}

/// <summary>Minuteur de l'île : continue quand l'île est repliée ou reconstruite.</summary>
internal sealed class IslandTimer
{
    private DateTime? _end;
    private TimeSpan _left;

    public bool Active => _end is not null || _left > TimeSpan.Zero;
    public bool Running => _end is not null;
    public TimeSpan Left => _end is { } end ? (end > DateTime.Now ? end - DateTime.Now : TimeSpan.Zero) : _left;

    public void Start(TimeSpan duration) => (_end, _left) = (DateTime.Now + duration, TimeSpan.Zero);

    public void TogglePause()
    {
        if (_end is not null) (_left, _end) = (Left, null);
        else if (_left > TimeSpan.Zero) Start(_left);
    }

    public void Add(TimeSpan more)
    {
        if (_end is { } end) _end = end + more; else _left += more;
    }

    public void Stop() => (_end, _left) = (null, TimeSpan.Zero);

    /// <summary>Vrai une seule fois, quand le temps est écoulé.</summary>
    public bool TakeFinished()
    {
        if (_end is not { } end || end > DateTime.Now) return false;
        Stop();
        return true;
    }

    /// <summary>« 4:05 » ou « 1:04:05 ».</summary>
    public string Text
    {
        get
        {
            var t = TimeSpan.FromSeconds(Math.Ceiling(Left.TotalSeconds));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }
    }
}
