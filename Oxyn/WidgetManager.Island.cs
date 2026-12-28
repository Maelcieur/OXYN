using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Oxyn.Controls;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Models;
using Oxyn.Services;
using Oxyn.Widgets;

namespace Oxyn;

// Île en haut de l'écran : création, données, widgets posés dedans, raccourci de recherche et réglages appliqués en direct.
public sealed partial class WidgetManager : IIslandHost
{
    private const int IslandHotkeyId = 4;
    private const int MaxRecentAlerts = 5;

    private IslandWindow? _island;
    private IslandSystem? _islandSystem;
    private GlobalHotkey? _islandHotkey;
    private MouseBatteryInfo? _lastMouse;
    private AgendaEvent? _nextEvent;
    private DateTime _nextEventReadAt;
    private string? _lastTrack;
    private readonly List<Alert> _recentAlerts = new();
    private bool _islandApplyPending, _islandIndicatorsDirty, _islandPagesDirty, _islandPreview;

    /// <summary>L'île demande l'ouverture des Paramètres sur cette page (vide : page courante).</summary>
    public event Action<string>? SettingsRequested;

    /// <summary>Réglages qui changent le contenu des pages (les autres ne touchent que la forme et les couleurs).</summary>
    private static readonly HashSet<string> IslandPageSettings = new()
    {
        nameof(IslandSettings.Pages), nameof(IslandSettings.PlayerLayout), nameof(IslandSettings.WidgetScale), nameof(IslandSettings.WidgetFrames),
        nameof(IslandSettings.SearchApps), nameof(IslandSettings.Width), nameof(IslandSettings.BarStyle), nameof(IslandSettings.OutputNames)
    };

    private static readonly HashSet<string> IslandIndicatorSettings = new()
    {
        nameof(IslandSettings.Left), nameof(IslandSettings.ShowStatus), nameof(IslandSettings.Height), nameof(IslandSettings.IndicatorScale), nameof(IslandSettings.CoverStyle)
    };

    // ---------- Vie de l'île ----------

    private void StartIsland()
    {
        _config.DynamicIsland.PropertyChanged += OnIslandSettingChanged;
        _islandHotkey = new GlobalHotkey(_hiddenOwner, IslandHotkeyId);
        _islandHotkey.Pressed += () => _island?.ToggleSearch();
        SyncIsland();
        RegisterIslandHotkey();
    }

    private void StopIsland()
    {
        _config.DynamicIsland.PropertyChanged -= OnIslandSettingChanged;
        _islandHotkey?.Dispose();
        CloseIsland();
    }

    /// <summary>Crée ou ferme l'île selon le réglage. Une erreur est journalisée : l'application continue sans elle.</summary>
    private void SyncIsland()
    {
        if (!_config.DynamicIsland.Enabled)
        {
            CloseIsland();
            return;
        }
        if (_island is not null) return;
        try
        {
            _islandSystem = new IslandSystem(Application.Current.Dispatcher);
            _islandSystem.VolumeChangedOutside += OnIslandVolumeChanged;
            _islandSystem.OutputChanged += OnIslandOutputChanged;
            _island = new IslandWindow(this);
            _island.PageEdited += () => IslandPageEdited?.Invoke();
            _island.IndicatorsEdited += () => IslandIndicatorsEdited?.Invoke();
            _island.Show();
            _island.SetSuspended(_desktopWidgetsHidden || SessionActivity.IsPaused);
            _islandSystem.RefreshAsync(brightness: false).Forget("état des commandes de l'île");
            _media.InitializeAsync().Forget("initialisation du média");
            WarmIslandLists();
            if (_islandPreview) _island.SetPreview(true);
        }
        catch (Exception ex)
        {
            Log.Error("Création de l'île impossible", ex);
            CloseIsland();
        }
        RefreshIslandReadings();
    }

    private void CloseIsland()
    {
        var (window, system) = (_island, _islandSystem);
        (_island, _islandSystem) = (null, null);
        try { window?.Close(); }
        catch (InvalidOperationException) { /* déjà fermée */ }
        system?.Dispose();
        if (!_disposed && window is not null) RefreshIslandReadings();
    }

    /// <summary>Lectures nécessaires à l'île : capteurs, météo, souris.</summary>
    private void RefreshIslandReadings()
    {
        if (_pad is not null) _pad.BatteryWanted = IslandWants("pad");
        UpdateSensorDemand();
        RefreshAll();
    }

    private void OnIslandSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        _configStore.RequestSave();
        var name = e.PropertyName ?? "";
        if (name == nameof(IslandSettings.Enabled))
        {
            SyncIsland();
            return;
        }
        if (name == nameof(IslandSettings.SearchHotkey)) return; // enregistré par SetIslandHotkey
        _islandIndicatorsDirty |= IslandIndicatorSettings.Contains(name);
        _islandPagesDirty |= IslandPageSettings.Contains(name);
        if (_islandApplyPending) return;
        _islandApplyPending = true;
        // Un curseur envoie des rafales de changements : une seule application par image.
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var (indicators, pages) = (_islandIndicatorsDirty, _islandPagesDirty);
            _islandApplyPending = _islandIndicatorsDirty = _islandPagesDirty = false;
            if (_island is not { } island) return;
            try { island.Apply(indicators, pages); }
            catch (Exception ex) { Log.Warn("Réglage de l'île non appliqué", ex); }
            if (indicators) RefreshIslandReadings();
        });
    }

    /// <summary>Page « Île » des Paramètres : garde l'île dépliée pour montrer les réglages en direct.</summary>
    public void SetIslandPreview(bool on)
    {
        _islandPreview = on;
        _island?.SetPreview(on);
    }

    /// <summary>Page modifiée dans l'île elle-même (éléments placés, ajoutés ou retirés).</summary>
    public event Action? IslandPageEdited;

    /// <summary>Petites icônes choisies dans l'île elle-même.</summary>
    public event Action? IslandIndicatorsEdited;

    /// <summary>Ouvre l'île sur une page, prête à être modifiée à la souris.</summary>
    public void EditIslandPage(int index) => _island?.EditPage(index);

    // ---------- Raccourci ----------

    private void RegisterIslandHotkey()
    {
        if (HotkeyGesture.Parse(_config.DynamicIsland.SearchHotkey) is { } gesture && _islandHotkey?.Register(gesture) == false)
            Log.Warn($"Raccourci de recherche de l'île ({gesture}) déjà utilisé par une autre application.");
    }

    /// <summary>Change le raccourci de recherche (null = aucun). Faux si la combinaison est déjà prise : l'ancienne est remise.</summary>
    public bool SetIslandHotkey(HotkeyGesture? gesture)
    {
        if (_islandHotkey is null) return false;
        if (gesture is null) _islandHotkey.Unregister();
        else if (!_islandHotkey.Register(gesture))
        {
            RegisterIslandHotkey();
            return false;
        }
        _config.DynamicIsland.SearchHotkey = gesture?.Serialize() ?? "";
        return true;
    }

    // ---------- Ce que l'île fait lire ----------

    private IEnumerable<string> IslandSensors => _island?.WantedSensors ?? Enumerable.Empty<string>();

    private bool IslandWantsSensor(string prefix) => IslandSensors.Any(s => s.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>Un capteur hors de ceux qu'OXYN calcule toujours : il faut la lecture complète.</summary>
    private bool IslandWantsCatalog => IslandSensors.Any(s => !s.StartsWith("oxyn/", StringComparison.Ordinal));

    private bool IslandWants(string indicator) => _island?.IndicatorIds.Contains(indicator) == true;

    // ---------- Listes audio de l'île ----------

    private IReadOnlyList<AudioSessionInfo>? _lastAudioSessions;
    private IReadOnlyList<AudioDeviceInfo>? _lastAudioDevices;

    /// <summary>Applications et sorties audio lues d'avance (au démarrage, puis quand la souris arrive) : l'île s'ouvre avec les bonnes listes.</summary>
    private void WarmIslandLists()
    {
        var items = _config.DynamicIsland.Pages.SelectMany(p => p.Items).ToHashSet();
        if (items.Contains("widget:volumemixer") || items.Contains("bar:apps")) RefreshVolumeMixer(warm: true).Forget("mélangeur de volume");
        if (items.Contains("widget:audio") || items.Contains("outputs")) RefreshAudioDevices(warm: true).Forget("périphériques audio");
    }

    /// <summary>
    /// Dernières listes connues posées aussitôt : la lecture prend un dixième de seconde, et une carte vide qui se remplit
    /// en plein dépliage changerait de forme.
    /// </summary>
    private void PrefillIslandLists(IEnumerable<UIElement> contents)
    {
        foreach (var content in contents)
        {
            if (content is VolumeMixerWidgetContent mixer && _lastAudioSessions is { } sessions && (mixer.SessionsList.ItemsSource as IEnumerable<AudioSessionInfo>)?.SequenceEqual(sessions) != true) mixer.Update(sessions, force: true);
            else if (content is IslandAppVolumes bars && _lastAudioSessions is { } apps) bars.Update(apps);
            else if (content is IslandOutputs outputs && _lastAudioDevices is { } known) outputs.Update(known);
            else if (content is AudioWidgetContent audio && _lastAudioDevices is { } devices && (audio.DevicesList.ItemsSource as IEnumerable<AudioDeviceInfo>)?.SequenceEqual(devices) != true) audio.SetDevices(devices);
        }
    }

    /// <summary>Attend la fin d'un dépliage : une liste changée entre-temps n'est posée qu'ensuite.</summary>
    private Task IslandSettled() => _island?.SettledAsync() ?? Task.CompletedTask;

    // ---------- Évènements montrés dans l'île ----------

    private void OnIslandVolumeChanged()
    {
        if (!_config.DynamicIsland.ShowVolume || _islandSystem is not { Volume: { } volume } system) return;
        _island?.ShowActivity("volume", IslandUi.VolumeGlyph(volume, system.Muted), system.Muted ? "Muet" : $"{volume} %", null, system.Muted ? 0 : volume, 1.5);
    }

    private void OnIslandOutputChanged()
    {
        RefreshAudioDevices().Forget("périphériques audio");
        if (_config.DynamicIsland.ShowDevice && _islandSystem is { } system)
            _island?.ShowActivity("output", "\uE7F5", IslandUi.ShortDevice(_config, system.OutputName), "Sortie audio", null);
    }

    private void OnIslandPlayingChanged(NowPlayingInfo info)
    {
        var track = info.HasSession && info.Title.Length > 0 ? info.Title + "\n" + info.Subtitle : null;
        var changed = track is not null && _lastTrack is not null && track != _lastTrack;
        if (track is not null) _lastTrack = track;
        if (_island is null) return;
        if (_config.DynamicIsland.GlowFromCover) _island.ConfigureSurface();
        _island.RefreshIndicators();
        if (changed && info.IsPlaying && _config.DynamicIsland.ShowTrack) _island.ShowActivity("track", "\uE8D6", info.Title, info.Subtitle, null);
    }

    private void OnIslandAlert(Alert alert)
    {
        _recentAlerts.Insert(0, alert);
        if (_recentAlerts.Count > MaxRecentAlerts) _recentAlerts.RemoveAt(MaxRecentAlerts);
        if (_config.DynamicIsland.ShowAlerts) _island?.ShowActivity("alert", alert.Critical ? "\uE7BA" : "\uEA8F", alert.Title, alert.Message, null, 5);
    }

    /// <summary>Thème ou apparence d'un module changés : les widgets de l'île reprennent le nouveau style.</summary>
    private void RefreshIslandLooks()
    {
        if (_islandPreviewCard is { } preview) StyleIslandCard(preview);
        if (_island is null) return;
        _islandPagesDirty = _islandIndicatorsDirty = true;
        OnIslandSettingChanged(null, new PropertyChangedEventArgs(""));
    }

    // ---------- IIslandHost ----------

    AppConfig IIslandHost.Config => _config;
    IslandSystem IIslandHost.System => _islandSystem!;
    IReadOnlyDictionary<string, SensorReading> IIslandHost.Sensors => DesignValues();
    NowPlayingInfo? IIslandHost.Playing => _media.Current;
    WeatherSnapshot? IIslandHost.CurrentWeather => _weather?.Current;
    MouseBatteryInfo? IIslandHost.MouseBattery => _lastMouse;
    IReadOnlyList<ConsoleMode.ControllerInfo> IIslandHost.Pads => _pad?.Controllers ?? Array.Empty<ConsoleMode.ControllerInfo>();
    IReadOnlyList<ShortcutItem> IIslandHost.Shortcuts => _shortcuts;
    IReadOnlyList<Alert> IIslandHost.RecentAlerts => _recentAlerts;

    AgendaEvent? IIslandHost.NextEvent
    {
        get
        {
            // Lu chaque seconde par l'indicateur : la liste n'est parcourue que toutes les 10 secondes.
            if (DateTime.Now - _nextEventReadAt > TimeSpan.FromSeconds(10))
            {
                _nextEventReadAt = DateTime.Now;
                _nextEvent = _agenda.Upcoming(DateTime.Now, 1).FirstOrDefault();
            }
            return _nextEvent;
        }
    }

    ModuleCard? IIslandHost.BuildCard(string id)
    {
        if (BuildIslandCard(id) is not { } card) return null;
        StyleIslandCard(card);
        return card;
    }

    void IIslandHost.CardClicked(ModuleCard card, object? clickedItem)
    {
        if (card.ModuleContent is CalendarWidgetContent calendar) calendar.HandleClick(clickedItem);
        else RunClickAction(card.ModuleId, clickedItem);
    }

    void IIslandHost.Launch(ShortcutItem item) => LaunchTile(item, fromDesktop: true);

    void IIslandHost.OpenSettings(string page) => SettingsRequested?.Invoke(page);

    void IIslandHost.ToggleConsole() => ToggleConsoleModeAsync().Forget("bascule du mode console");

    IReadOnlyList<AudioSessionInfo> IIslandHost.AudioApps => _lastAudioSessions ?? Array.Empty<AudioSessionInfo>();

    void IIslandHost.SetAppVolume(int processId, int percent) => _volumeMixer.SetVolume(processId, percent);

    void IIslandHost.SetAppMuted(int processId, bool muted) => _volumeMixer.SetMuted(processId, muted);

    IReadOnlyList<AudioDeviceInfo> IIslandHost.AudioOutputs => _lastAudioDevices ?? Array.Empty<AudioDeviceInfo>();

    void IIslandHost.SetOutput(AudioDeviceInfo device) => SetAudioOutputAsync(device).Forget("changement de sortie audio");

    void IIslandHost.SetOutputIcon(AudioDeviceInfo device, string glyph) => SetAudioDeviceCustom(device.Id, device.Name, device.ShortName, glyph, device.IconColor);

    void IIslandHost.ChooseOutputIcon(AudioDeviceInfo device)
    {
        if (IconPicker.Choose(_hiddenOwner, device.DisplayName, device.Icon, device.IconColor, centerOnScreen: true) is { } pick)
            SetAudioDeviceCustom(device.Id, device.Name, device.ShortName, pick.Value, pick.Color);
    }

    void IIslandHost.HideOutput(AudioDeviceInfo device) => HideAudioDevice(device.Id);

    void IIslandHost.PlayPause() => _media.TogglePlayPauseAsync().Forget("lecture / pause");

    void IIslandHost.AboutToOpen() => WarmIslandLists();

    void IIslandHost.ContentChanged()
    {
        if (_island?.IsOpen == true) FeedIslandCards(_island.LiveContents.ToList());
        else UpdateSensorDemand();
    }
}
