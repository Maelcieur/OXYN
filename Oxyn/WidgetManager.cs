using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Oxyn.Deck;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Models;
using Oxyn.Services;
using Oxyn.Services.ConsoleMode;
using Oxyn.Services.Styling;
using Oxyn.Widgets;
using Oxyn.Controls;

namespace Oxyn;

public sealed record WidgetDescriptor(string Id, string Label);

/// <summary>
/// Chef d'orchestre des modules : crée et ferme leurs fenêtres, les alimente (capteurs, audio, médias…)
/// et expose leurs réglages à la fenêtre Paramètres.
/// </summary>
public sealed partial class WidgetManager : IDisposable, IProfileHost
{
    public static readonly WidgetDescriptor[] AllWidgets =
    {
        new("cpu", "Processeur"),
        new("gpu", "Carte graphique"),
        new("ram", "Mémoire"),
        new("network", "Réseau"),
        new("disk", "Disques"),
        new("media", "Lecture en cours"),
        new("volumemixer", "Volume par application"),
        new("mouse", "Souris"),
        new("audio", "Sortie audio"),
        new("power", "Consommation électrique"),
        new("claude", "Claude (quota)"),
        new("visualizer", "Visualiseur audio"),
        new("clock", "Horloge"),
        new("calendar", "Calendrier"),
        new("weather", "Météo"),
        new("temperatures", "Températures"),
        new("airquality", "Qualité de l'air"),
        new("sensorbars", "Barres de capteurs"),
        new("moon", "Lune"),
        new("sun", "Soleil"),
        new("searchbar", "Barre de recherche"),
        new("shortcuts", "Barre de raccourcis"),
    };

    /// <summary>Construction du contenu et position par défaut (première apparition) de chaque module.</summary>
    private readonly Dictionary<string, (Func<UIElement> Build, Func<Point> DefaultPosition)> _registry;

    private readonly ConfigStore _configStore = new();
    private readonly AppConfig _config;

    private readonly HardwareMonitorService _hardware = new();
    private readonly NetworkMonitorService _network = new();
    private readonly DiskMonitorService _disk = new();
    private readonly MediaSessionService _media = new();
    private readonly VolumeMixerService _volumeMixer = new();
    private readonly AudioService _audio = new();
    private readonly LogitechBatteryService _mouseBattery = new();
    private readonly PowerUsageService _power;
    private readonly ClaudeUsageService _claude = new();
    // Services OBS, Twitch et Voicemod : créés ici, branchés par IntegrationsHub.Start() (sans effet de bord à la construction).
    private readonly IntegrationsHub _integrations = new();
    private ObsService _obs => _integrations.Obs;
    private TwitchService _twitch => _integrations.Twitch;
    private VoicemodService _voicemod => _integrations.Voicemod;
    private readonly FpsService _fps = new();
    // Minuteurs des lectures (matériel, FPS, mixeur, souris) : voir SensorLoop, lancés par Start().
    private SensorLoop _sensorLoop = null!;
    private readonly ShortcutStore _shortcutStore = new();
    private readonly ObservableCollection<ShortcutItem> _shortcuts = new();

    // Garde anti-chevauchement : une seule lecture de fond en cours par source.
    private bool _hardwareBusy, _networkBusy, _diskBusy, _mixerBusy, _mixerForcePending;
    private bool _disposed;
    private bool _mousePollInProgress;
    private int _mouseFailureCount;
    private bool _mouseRead; // la souris a répondu au moins une fois depuis le démarrage
    private const int MouseAsleepAfter = 2; // un seul échec est courant (souris immobile) : « En veille » à partir du deuxième

    private readonly Dictionary<string, WidgetWindow> _windows = new();
    private readonly DeckController _deck;

    /// <summary>
    /// Fenêtre invisible : reçoit le raccourci global et les messages système, et sert de propriétaire
    /// aux boîtes de dialogue (une boîte possédée par un widget, rattaché au bureau, ne s'affiche jamais).
    /// </summary>
    private readonly Window _hiddenOwner;
    private readonly uint _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
    private DispatcherTimer? _recreateTimer;

    public WidgetManager(ConsoleModeService? consoleService = null)
    {
        _sensorLoop = new SensorLoop(RefreshSensors, RefreshFps, () => RefreshVolumeMixer().Forget("mélangeur de volume"), () => RefreshMouseBattery().Forget("batterie de la souris"));
        _consoleService = consoleService ?? new ConsoleModeService();
        _config = _configStore.Load();
        _power = new PowerUsageService(_config.Power);

        ThemeService.ApplyTheme(Application.Current.Resources, StyleAdapters.ToTheme(_config.Style));
        ThemeService.ApplyExtras(Application.Current.Resources, _config.Style); // maximum, segments et surface des courbes du thème
        ApplyDockLook();

        foreach (var item in _shortcutStore.Load())
            _shortcuts.Add(item);


        _registry = new()
        {
            ["cpu"] = (() => new CpuWidgetContent(), () => new Point(40, 40)),
            ["gpu"] = (() => new GpuWidgetContent(), () => new Point(40, 220)),
            ["ram"] = (() => new RamWidgetContent(), () => new Point(40, 400)),
            ["mouse"] = (() => new MouseWidgetContent(), () => new Point(40, 580)),
            ["network"] = (() => new NetworkWidgetContent(), () => new Point(300, 220)),
            ["disk"] = (BuildDiskContent, () => new Point(300, 400)),
            ["media"] = (BuildMediaContent, () => new Point(620, 220)),
            ["volumemixer"] = (BuildVolumeMixerContent, () => new Point(620, 400)),
            ["audio"] = (BuildAudioContent, () => new Point(300, 40)),
            ["power"] = (() => new PowerWidgetContent(), () => new Point(300, 580)),
            ["claude"] = (() => new ClaudeWidgetContent(), () => new Point(620, 40)),
            ["visualizer"] = (BuildVisualizerContent, () => new Point(620, 580)),
            ["clock"] = (() => new ClockWidgetContent(_config.WidgetExtras), () => new Point(900, 40)),
            ["calendar"] = (() => new CalendarWidgetContent(_config.WidgetExtras, _agenda), () => new Point(1120, 200)),
            ["weather"] = (() => new WeatherWidgetContent(_config.WidgetExtras),() => new Point(900, 460)),
            ["temperatures"] = (() => new TemperatureWidgetContent(), () => new Point(1220, 460)),
            ["airquality"] = (() => new AirQualityWidgetContent(_config.WidgetExtras), () => new Point(900, 700)),
            ["sensorbars"] = (() => new SensorBarsWidgetContent(), () => new Point(1500, 40)),
            ["moon"] = (() => new MoonWidgetContent(_config.WidgetExtras), () => new Point(1500, 300)),
            ["sun"] = (() => new SunWidgetContent(_config.WidgetExtras), () => new Point(1500, 520)),
            ["searchbar"] = (() => new SearchBarWidgetContent(),
                () => new Point(SystemParameters.WorkArea.Width / 2 - 225, 60)),
            ["shortcuts"] = (BuildShortcutsContent,
                () => new Point(SystemParameters.WorkArea.Width / 2 - 150, SystemParameters.WorkArea.Height - 110)),
        };

        // Abonnement unique : le module Lecture en cours peut être masqué puis réaffiché sans le dupliquer.
        _media.NowPlayingChanged += OnNowPlayingChanged;
        _media.TimelineChanged += timeline =>
        {
            foreach (var m in Live<MediaWidgetContent>()) m.SetTimeline(timeline);
        };
        _claude.Updated += PushClaudeUsage;
        _claude.Updated += s =>
        {
            if (s.State == ClaudeUsageState.Ok && !s.NetworkError) ShowAlerts(Alerts.CheckClaude(s.SessionPercent, s.WeekPercent));
        };
        _config.Alerts.PropertyChanged += (_, _) => OnAlertSettingsChanged();
        _integrations.Start(OnObsStateChanged, OnTwitchStateChanged, OnVoicemodStateChanged);

        _hiddenOwner = new Window
        {
            Width = 0,
            Height = 0,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            Visibility = Visibility.Hidden
        };
        _hiddenOwner.SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(_hiddenOwner).Handle)?.AddHook(OwnerWndProc);
            InitConsoleHotkey();
        };
        // force la création du handle natif sans jamais afficher la fenêtre
        new WindowInteropHelper(_hiddenOwner).EnsureHandle();

        StartSessionWatch();
        StartExtraWidgets();
        CreateWidgets();

        // Écran de la Switch : ses modules sont des instances propres, construites et alimentées comme celles du bureau.
        _deck = new DeckController(_config, BuildDeckModule, GetAppearance,
            ApplyModuleSettings, LaunchShortcut);
        _deck.ContentsChanged += () =>
        {
            UpdateSensorDemand();
            RefreshAll();
        };
        if (_lastArtwork is not null) _deck.SetMediaArtwork(_lastArtwork);
        UpdateSensorDemand();
        // Modules du démarrage (bureau et première page de la Switch) : leurs réglages propres (barres de capteurs,
        // courbes, horloge à cases, météo...) ne leur étaient envoyés qu'au premier changement de page ou de réglage.
        RefreshExtraWidgets();


        _sensorLoop.Start();
        RefreshSensors();

        RefreshAudioDevices().Forget("périphériques audio");

        RefreshVolumeMixer().Forget("mélangeur de volume");

        ApplyObsSettings();
        ApplyTwitchSettings();
        ApplyVoicemodSettings();
        StartPlugins();
        StartTileTimers();
        RefreshMouseBattery().Forget("batterie de la souris");
        StartConsoleMode();
        StartIsland();
        StartScreenCorners();
    }

    // ---------- Fenêtres des modules ----------

    private void CreateWidgets()
    {
        foreach (var widget in AllWidgets)
            if (IsVisible(widget.Id))
                ShowWidget(widget.Id);
        UpdateSensorDemand();
    }

    /// <summary>Contenus vivants d'un type de module : celui du bureau, celui de la Switch et celui de l'île ouverte.</summary>
    private IEnumerable<T> Live<T>() where T : UIElement
        => _windows.Values.Select(w => w.ModuleContent)
            .Concat(_deck?.ModuleContents ?? Enumerable.Empty<UIElement>())
            .Concat(_island?.LiveContents ?? Enumerable.Empty<UIElement>())
            .Concat(_islandPreviewCard is { } preview ? new[] { preview.ModuleContent } : Enumerable.Empty<UIElement>())
            .OfType<T>();

    /// <summary>Les lectures coûteuses ne tournent que si un module (bureau ou Switch) les affiche.</summary>
    private void UpdateSensorDemand()
    {
        _hardware.AllSensorsEnabled = Live<SensorBarsWidgetContent>().Any() || Live<TemperatureWidgetContent>().Any()
            || AnyDesign() || IslandWantsCatalog || _sensorCatalogWanted;
        _hardware.MemoryEnabled = Live<RamWidgetContent>().Any() || IslandWantsSensor("oxyn/ram") || _hardware.AllSensorsEnabled;
        if (!Live<GpuWidgetContent>().Any()) _fps.Stop();
        UpdateSensorInterval();
        // Une alerte activée garde la lecture en route même si le module n'est pas affiché.
        _claude.Enabled = Live<ClaudeWidgetContent>().Any() || _config.Alerts.AnyClaude;
    }

    /// <summary>Envoie le dernier quota Claude connu à tous les modules affichés (bureau et Switch).</summary>
    private void PushClaudeUsage(ClaudeUsageSnapshot snapshot)
    {
        foreach (var content in Live<ClaudeWidgetContent>()) content.Update(snapshot);
    }

    /// <summary>Enregistre une modification de la configuration puis la sauvegarde (évite de répéter le couple mutation + Save).</summary>
    private void UpdateConfig(Action<AppConfig> change)
    {
        change(_config);
        _configStore.SaveNow();
    }

    private void RefreshAll()
    {
        RefreshExtraWidgets();
        RefreshSensors();
        RefreshAudioDevices().Forget("périphériques audio");
        RefreshVolumeMixer().Forget("mélangeur de volume");
        RefreshMouseBattery().Forget("batterie de la souris");
    }

    /// <summary>Module construit pour l'écran de la Switch (la barre de raccourcis y est remplacée par des tuiles).</summary>
    private UIElement? BuildDeckModule(string id)
    {
        if (id == "shortcuts" || !_registry.TryGetValue(id, out var entry)) return null;
        try
        {
            var content = entry.Build();
            if (content is CalendarWidgetContent calendar) calendar.EntryRequested += AskAgendaEntryOnSwitch;
            return content;
        }
        catch (Exception ex)
        {
            Log.Error($"Création du module « {id} » pour la Switch impossible", ex);
            return null;
        }
    }

    private bool IsVisible(string id) => _config.Layout.FirstOrDefault(w => w.Id == id)?.Visible ?? !HiddenByDefault.Contains(id);

    private void ShowWidget(string id)
    {
        if (_windows.ContainsKey(id) || !_registry.TryGetValue(id, out var entry)) return;

        UIElement content;
        try
        {
            content = entry.Build();
        }
        catch (Exception ex)
        {
            // Un module défaillant ne doit pas empêcher les autres de s'afficher.
            Log.Error($"Création du module « {id} » impossible", ex);
            return;
        }

        var position = entry.DefaultPosition();
        WidgetWindow? window = null;
        try
        {
            window = new WidgetWindow(id, content, _configStore, _config, position.X, position.Y, useDefaultChrome: id != "shortcuts");
            window.ApplyAppearance(GetAppearance(id));
            window.ContextMenu = BuildWidgetMenu(id);
            window.Clicked += () => OnWidgetClicked(id, _windows.TryGetValue(id, out var clicked) ? clicked.ClickedItem : null);
            window.OthersProvider = OtherWindowRects;
            if (id == "searchbar") window.WidthRequested = width => _config.SearchBar.BarWidth = Math.Round(width);
            else if (id != "shortcuts") window.AppearanceProvider = () => GetAppearance(id);
            window.Resized += SaveConfigSoon;
            if (id == "media") window.SetMediaArtwork(_lastArtwork);
            var created = window;
            window.Closed += (_, _) => OnWidgetClosed(id, created);
            _windows[id] = window;
            window.Show();
            // Position enregistrée sur un écran débranché (ou avant un changement de résolution) : module inatteignable.
            EnsureOnScreen(window);
            // créé pendant le Mode console : reste caché jusqu'à la sortie
            if (_desktopWidgetsHidden) window.Hide();
        }
        catch (Exception ex)
        {
            // Un module défaillant (apparence abîmée...) ne doit pas empêcher les autres de s'afficher.
            Log.Error($"Affichage du module « {id} » impossible", ex);
            _windows.Remove(id);
            try { window?.Close(); } catch { /* déjà fermée */ }
        }
    }

    /// <summary>Écrans actuels en pixels (coordonnées négatives possibles : écran à gauche ou au-dessus du principal).</summary>
    private static IReadOnlyList<Rect> ScreenRects()
        => System.Windows.Forms.Screen.AllScreens.Select(s => new Rect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToList();

    /// <summary>Rectangles (pixels) des cartes des autres modules affichés, pour l'aimantation.</summary>
    private IReadOnlyList<Rect> OtherWindowRects(WidgetWindow self)
        => _windows.Values.Where(w => w != self && w.IsVisible).Select(w => w.CardRectPx()).OfType<Rect>().ToList();

    /// <summary>
    /// Ramène le module dans l'écran qui le porte s'il dépasse (écran débranché, résolution changée, profil importé) :
    /// tout le rectangle compte, pas seulement son coin. Seule la fenêtre bouge : la position enregistrée n'est pas
    /// écrasée, le module reprend sa place si l'écran revient.
    /// </summary>
    /// <summary>Part visible minimale en dessous de laquelle un module est jugé hors écran et ramené.</summary>
    internal const double ReachableFraction = 0.3;

    private static bool EnsureOnScreen(WidgetWindow window)
    {
        try
        {
            if (window.CardRectPx() is not { } rect) return false;
            var screens = ScreenRects();
            // Seul un module vraiment inatteignable est déplacé : moins d'un tiers visible. Un module posé à cheval sur un
            // bord, ou dont la fenêtre déborde (zone transparente d'animation de la barre de raccourcis), reste à sa place.
            if (WidgetPlacement.IsOnScreen(rect, screens, ReachableFraction)) return false;
            var delta = WidgetPlacement.ClampDelta(rect, screens);
            if (delta.X == 0 && delta.Y == 0) return false;
            window.MoveByPx(delta.X, delta.Y);
            Log.Info($"Module « {window.Title} » ramené dans l'écran (déplacé de {delta.X:0}, {delta.Y:0} px)");
            return true;
        }
        catch (Exception ex)
        {
            Log.WarnOnce("widget:onscreen", "Vérification de la position d'un module impossible", ex);
            return false;
        }
    }

    // Écran branché, débranché, résolution ou mise à l'échelle changée : les modules sont replacés (après un court délai,
    // Windows envoie plusieurs notifications d'affilée).
    private DispatcherTimer? _displayTimer;

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _displayTimer?.Stop();
            _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _displayTimer.Tick += (_, _) =>
            {
                _displayTimer!.Stop();
                foreach (var window in _windows.Values.ToList()) EnsureOnScreen(window);
                _island?.Reposition();
                _screenCorners?.Apply();
            };
            _displayTimer.Start();
        });
    }

    /// <summary>
    /// Fenêtre fermée sans qu'on l'ait demandé : le bureau qui l'hébergeait a disparu (Explorer
    /// redémarré). On l'oublie ; elle sera recréée dès que le nouveau bureau sera prêt.
    /// </summary>
    private void OnWidgetClosed(string id, WidgetWindow window)
    {
        if (App.IsExiting || !_windows.TryGetValue(id, out var current) || current != window) return;
        _windows.Remove(id);
        ReleaseContent(id);
        Log.Warn($"Module « {id} » fermé par le système (redémarrage d'Explorer ?)");
    }

    public bool IsWidgetShown(string id) => _windows.ContainsKey(id);

    public void ToggleWidget(string id, bool visible)
    {
        var existing = _config.Layout.FirstOrDefault(w => w.Id == id);
        if (existing is null)
        {
            // Première apparition : position par défaut du module (et non le coin 0,0 de l'écran principal).
            var position = _registry.TryGetValue(id, out var entry) ? entry.DefaultPosition() : new Point();
            existing = new WidgetPosition { Id = id, X = position.X, Y = position.Y };
            _config.Layout.Add(existing);
        }
        UpdateConfig(_ => existing.Visible = visible);

        if (visible)
        {
            ShowWidget(id);
            RefreshAll();
        }
        else
        {
            CloseWidget(id);
        }
        UpdateSensorDemand();
    }

    private void CloseWidget(string id)
    {
        if (!_windows.Remove(id, out var window)) return;
        try { window.Close(); }
        catch (InvalidOperationException) { /* déjà fermée par le système */ }
        ReleaseContent(id);
    }

    /// <summary>Oublie le contenu d'un module masqué : ses informations ne sont plus lues jusqu'à son retour.</summary>
    private void ReleaseContent(string id)
    {
        if (id == "shortcuts")
        {
            _shortcutsContent?.Detach();
            _shortcutsContent = null;
        }
        UpdateSensorDemand();
    }

    // ---------- Redémarrage d'Explorer ----------

    private IntPtr OwnerWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Diffusé à toutes les fenêtres quand la barre des tâches (donc le bureau) est recréée.
        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
            ScheduleWidgetsRecreation();
        return IntPtr.Zero;
    }

    /// <summary>
    /// Les widgets sont rattachés au bureau d'Explorer : quand Explorer redémarre, ils disparaissent
    /// avec lui. On les recrée une fois le nouveau bureau en place (délai : Explorer finit de démarrer).
    /// </summary>
    private void ScheduleWidgetsRecreation()
    {
        _recreateTimer?.Stop();
        _recreateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _recreateTimer.Tick += (_, _) =>
        {
            _recreateTimer.Stop();
            if (_desktopWidgetsHidden) return;   // mode console : la sortie recrée les modules de toute façon
            Log.Info("Explorer redémarré : recréation des modules");
            foreach (var id in _windows.Keys.ToList())
                CloseWidget(id);
            CreateWidgets();
            RefreshAll();
            _island?.Reposition();
            _screenCorners?.Apply();
        };
        _recreateTimer.Start();
    }

    // ---------- Contenu des modules ----------

    private UIElement BuildDiskContent()
    {
        var disk = new DiskWidgetContent();
        disk.SetGaugeStyle(GetAppearance("disk").DiskStyle);
        return disk;
    }

    private UIElement BuildVisualizerContent()
    {
        var visualizer = new VisualizerWidgetContent();
        ApplyVisualizerSettings(visualizer);
        return visualizer;
    }

    private void ApplyVisualizerSettings(VisualizerWidgetContent visualizer)
    {
        var a = GetAppearance("visualizer");
        visualizer.ApplySettings(a.VisualizerStyle, a.VisualizerBars, a.VisualizerSensitivity);
    }

    private System.Windows.Media.ImageSource? _lastArtwork;

    private UIElement BuildMediaContent()
    {
        var media = new MediaWidgetContent();
        var look = GetAppearance("media");
        media.ApplyLook(MediaLook.From(look));
        media.ShuffleRequested += () => _media.ToggleShuffleAsync().Forget("lecture aléatoire");
        media.RepeatRequested += () => _media.CycleRepeatAsync().Forget("mode répétition");
        media.SeekRequested += position => _media.SeekAsync(position).Forget("position de lecture");
        media.SetTimeline(_media.Timeline);
        media.PlayPauseRequested += () => _media.TogglePlayPauseAsync().Forget("lecture / pause");
        media.NextRequested += () => _media.NextAsync().Forget("piste suivante");
        media.PreviousRequested += () => _media.PreviousAsync().Forget("piste précédente");
        media.StopSpotifyRequested += () => _media.StopSpotifyAsync().Forget("arrêt de Spotify");
        if (_media.Current is { } current) media.Update(current);
        _media.InitializeAsync().Forget("initialisation du média");
        return media;
    }

    private void OnNowPlayingChanged(NowPlayingInfo info)
    {
        foreach (var media in Live<MediaWidgetContent>()) media.Update(info);
        // La pochette peut aussi servir de fond au module (réglage « Fond de lecture »).
        _lastArtwork = info.Thumbnail;
        if (_windows.TryGetValue("media", out var mediaWindow))
            mediaWindow.SetMediaArtwork(info.Thumbnail);
        // Peut arriver pendant le constructeur, avant la création de _deck : la pochette est alors donnée plus bas.
        _deck?.SetMediaArtwork(info.Thumbnail);
        foreach (var card in (_island?.BuiltCards ?? Enumerable.Empty<ModuleCard>()).Append(_islandPreviewCard).OfType<ModuleCard>().Where(c => c.ModuleId == "media"))
            card.SetMediaArtwork(info.Thumbnail);
        OnIslandPlayingChanged(info);
    }

    private UIElement BuildVolumeMixerContent()
    {
        var mixer = new VolumeMixerWidgetContent { VolumeShape = GetAppearance("volumemixer").VolumeStyle };
        mixer.VolumeChangeRequested += (pid, percent) => _volumeMixer.SetVolume(pid, percent);
        mixer.MuteToggleRequested += info =>
        {
            _volumeMixer.SetMuted(info.ProcessId, !info.Muted);
            RefreshVolumeMixer(force: true).Forget("mélangeur de volume");
        };
        mixer.ChangeIconRequested += ChooseAppIcon;
        mixer.HideRequested += info =>
        {
            UpdateConfig(c =>
            {
                if (!c.HiddenVolumeMixerApps.Contains(info.ProcessName))
                    c.HiddenVolumeMixerApps.Add(info.ProcessName);
            });
            RefreshVolumeMixer(force: true).Forget("mélangeur de volume");
            HiddenItemsChanged?.Invoke();
        };
        return mixer;
    }

    private UIElement BuildAudioContent()
    {
        var audio = new AudioWidgetContent();
        audio.SetDefaultRequested += device => SetAudioOutputAsync(device).Forget("changement de sortie audio");
        audio.HideRequested += device => HideAudioDevice(device.Id);
        return audio;
    }

    /// <summary>Passe sur une sortie audio (module « Sortie audio » et boutons de l'île).</summary>
    private async Task SetAudioOutputAsync(AudioDeviceInfo device)
    {
        try
        {
            await Task.Run(() => _audio.SetDefaultDevice(device.Id)); // appel COM : hors du fil de l'interface
            RefreshAudioDevices(warm: true).Forget("périphériques audio");
        }
        catch (Exception ex)
        {
            Log.Warn($"Changement de sortie audio vers « {device.Name} » impossible", ex);
            ShowWarning($"Impossible de changer la sortie audio :\n{ex.Message}");
        }
    }

    private ShortcutsDockContent? _shortcutsContent;
    private UIElement BuildShortcutsContent()
    {
        _shortcutsContent = new ShortcutsDockContent();
        _shortcutsContent.SetShortcuts(_shortcuts);
        _shortcutsContent.LaunchRequested += item => LaunchTile(item, fromDesktop: true);
        _shortcutsContent.RemoveRequested += item =>
        {
            _shortcuts.Remove(item);
            CustomIconStore.TryDelete(item.CustomIconPath);
            _shortcutStore.Save(_shortcuts);
        };
        _shortcutsContent.AddRequested += () =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choisir un exécutable ou un raccourci",
                Filter = "Exécutables et raccourcis (*.exe;*.lnk)|*.exe;*.lnk|Tous les fichiers (*.*)|*.*"
            };
            if (dialog.ShowDialog(_hiddenOwner) != true) return;
            AddShortcut(dialog.FileName);
        };
        _shortcutsContent.FileDropped += AddShortcut;
        _shortcutsContent.ReorderRequested += () => _shortcutStore.Save(_shortcuts);
        _shortcutsContent.AddCustomRequested += () =>
        {
            var dialog = new AddCustomShortcutWindow();
            if (dialog.ShowDialog() != true || dialog.Result is null) return;

            var item = dialog.Result;
            // Copie l'icône choisie dans le dossier géré par OXYN : si le fichier d'origine est
            // ensuite déplacé ou supprimé par l'utilisateur, l'icône du raccourci reste intacte.
            if (!string.IsNullOrWhiteSpace(item.CustomIconPath))
            {
                try { item.CustomIconPath = CustomIconStore.SaveCopy(item.CustomIconPath); }
                catch (Exception ex)
                {
                    Log.Warn("Copie de l'icône personnalisée impossible", ex);
                    item.CustomIconPath = null;
                }
            }

            _shortcuts.Add(item);
            _shortcutStore.Save(_shortcuts);
        };
        _shortcutsContent.ChangeIconRequested += item =>
        {
            // Même fenêtre de choix que partout : symbole, logo de marque, émoji ou image (propriétaire invisible : centrée sur l'écran).
            var chooser = new IconChooserWindow(_hiddenOwner, item.Name, item)
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            if (chooser.ShowDialog() != true || chooser.Result is not { } choice) return;

            var previousIconPath = item.CustomIconPath;
            item.IconColor = choice.IconColor;
            item.TileColor = choice.TileColor;
            item.ImageTint = choice.ImageTint;
            if (choice.Kind != IconChoiceKind.Keep)
            {
                string? newImage = null;
                if (choice.Kind == IconChoiceKind.Image)
                {
                    try
                    {
                        newImage = CustomIconStore.SaveCopy(choice.Value!);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Copie de l'icône impossible", ex);
                        ShowWarning($"Impossible d'utiliser cette icône :\n{ex.Message}");
                        return;
                    }
                }
                item.CustomIconPath = newImage;
                item.IconGlyph = choice.Kind == IconChoiceKind.Glyph ? choice.Value : null;
                // Nettoie l'ancienne copie gérée par OXYN (si elle existe) — jamais un fichier en
                // dehors de notre propre dossier de copies.
                CustomIconStore.TryDelete(previousIconPath);
            }

            _shortcutStore.Save(_shortcuts);
            _shortcutsContent?.RefreshIcon(item);
        };
        ApplyDockStyle();
        return _shortcutsContent;
    }

    private void LaunchShortcut(ShortcutItem item) => LaunchTile(item, fromDesktop: false);

    /// <summary>Action d'une tuile hors raccourci clavier et application : commande, bascule muet, action OBS, Twitch ou Voicemod. Faux si ce n'en est pas une.</summary>
    private bool TryRunSpecialTile(ShortcutItem item, bool fromDesktop)
    {
        switch (item.Kind)
        {
            case TileKind.Command:
                if (CommandRunner.Run(item) is { } error)
                    ShowWarning($"Impossible d'exécuter « {item.Name} » :\n{error}");
                return true;
            case TileKind.SwitchAction:
                if (fromDesktop)
                {
                    ShowWarning("Cette action ne peut être lancée que depuis une tuile de la page Switch.");
                    return true;
                }
                if (!Deck.IsConnected)
                {
                    ShowWarning("La Switch n'est pas connectée.");
                    return true;
                }
                if (Deck.PayloadVersion < DeckProtocol.Version)
                {
                    ShowWarning("Mets à jour le payload SwitchDeck sur la carte SD pour utiliser cette action.");
                    return true;
                }
                if (item.SwitchAction is not { } switchAction || !Deck.RequestSwitchAction(switchAction))
                    ShowWarning("L'action Switch n'a pas pu être envoyée. Réessaie.");
                return true;
            case TileKind.TilePageNavigation:
                if (fromDesktop)
                    ShowWarning("La navigation des sous-pages est disponible uniquement dans le widget des tuiles de la Switch.");
                else if (item.PageNavigation is not { } navigation)
                    ShowWarning($"Aucune direction n'est définie pour « {item.Name} ».");
                else if (!Deck.NavigateAppsSubpage(navigation == Models.TilePageNavigation.Next ? 1 : -1))
                    ShowWarning("Ajoute une autre sous-page au widget des tuiles pour pouvoir naviguer.");
                return true;
            case TileKind.MicMute:
            case TileKind.OutputMute:
                ToggleMute(item);
                return true;
            case TileKind.Obs:
                RunObsTile(item).Forget("tuile OBS");
                return true;
            case TileKind.Twitch:
                RunTwitchTile(item, fromDesktop).Forget("tuile Twitch");
                return true;
            case TileKind.Voicemod:
                RunVoicemodTile(item).Forget("tuile Voicemod");
                return true;
            case TileKind.Plugin:
                RunPluginTile(item);
                return true;
            case TileKind.ConsoleMode:
                ToggleConsoleModeAsync().Forget("bascule du mode console");
                return true;
            default:
                return false;
        }
    }

    private void LaunchTile(ShortcutItem item, bool fromDesktop)
    {
        // Second appui exigé : le premier arme la tuile (rouge sur la Switch), le second dans les 3 s exécute.
        if (item.RequiresConfirmation && !TileRuntime.Confirm.Press(item))
        {
            OnTileArmed(item, fromDesktop);
            return;
        }
        if (TryRunSpecialTile(item, fromDesktop)) return;

        // Raccourci clavier : la combinaison part vers la fenêtre au premier plan, rien n'est lancé.
        if (item.IsHotkey)
        {
            SendHotkeyShortcut(item);
            return;
        }
        if (string.IsNullOrWhiteSpace(item.Path))
        {
            Log.Warn($"Tuile « {item.Name} » sans programme ni raccourci clavier : ignorée.");
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = item.Path,
                Arguments = item.Arguments,
                UseShellExecute = true
            })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Lancement de « {item.Name} » ({item.Path}) impossible", ex);
            ShowWarning($"Impossible de lancer « {item.Name} » :\n{ex.Message}");
        }
    }

    private void SendHotkeyShortcut(ShortcutItem item)
    {
        // Une touche seule est permise ici (multimédia, F5…), contrairement aux raccourcis globaux.
        if (HotkeyGesture.Parse(item.Hotkey, requireModifier: false) is not { } gesture)
        {
            Log.Warn($"Raccourci clavier illisible pour « {item.Name} » : {item.Hotkey}");
            return;
        }
        try
        {
            InputSimulator.SendHotkey(gesture);
        }
        catch (Exception ex)
        {
            Log.Warn($"Envoi du raccourci {gesture} (« {item.Name} ») impossible", ex);
        }
    }

    private void ApplyDockStyle()
    {
        if (_shortcutsContent is null) return;

        _shortcutsContent.IconSize = _config.DockIconSize;
        _shortcutsContent.IconSpacing = _config.DockIconSpacing;
        _shortcutsContent.IsVertical = _config.DockOrientation == "Vertical";
        _shortcutsContent.SetAnimationDirection(Enum.TryParse<DockAnimationDirection>(_config.DockAnimationDirection, out var dir)
            ? dir
            : DockAnimationDirection.Up);
    }

    private void AddShortcut(string path)
    {
        if (_shortcuts.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)))
            return;

        _shortcuts.Add(new ShortcutItem
        {
            Name = System.IO.Path.GetFileNameWithoutExtension(path),
            Path = path
        });
        _shortcutStore.Save(_shortcuts);
    }

    /// <summary>
    /// Suspend les raccourcis globaux pendant la saisie d'une nouvelle combinaison dans les Paramètres :
    /// sinon, une combinaison déjà active serait interceptée au lieu d'être saisie.
    /// </summary>
    public void SuspendHotkeys(bool suspended)
    {
        if (suspended)
        {
            _consoleHotkey?.Unregister();
            _islandHotkey?.Unregister();
            return;
        }
        if (HotkeyGesture.Parse(_config.Console.EmergencyHotkey) is { } consoleGesture) _consoleHotkey?.Register(consoleGesture);
        RegisterIslandHotkey();
    }

    /// <summary>Message d'avertissement toujours visible, même déclenché depuis un widget du bureau.</summary>
    private void ShowWarning(string message)
        => MessageBox.Show(_hiddenOwner, message, "OXYN", MessageBoxButton.OK, MessageBoxImage.Warning);

    // ---------- Rafraîchissement ----------

    /// <summary>
    /// Une passe de lecture des capteurs lourds. Chaque source a son propre garde anti-chevauchement :
    /// si sa lecture précédente n'est pas finie, la passe est simplement sautée pour elle.
    /// </summary>
    private void RefreshSensors()
    {
        if (SessionActivity.IsPaused) return; // session verrouillée ou veille : ni lecture ni ping
        RefreshHardware().Forget("rafraîchissement du matériel");
        RefreshNetwork().Forget("rafraîchissement du réseau");
        RefreshDisks().Forget("rafraîchissement des disques");
        RefreshNetInfo().Forget("infos réseau");
    }

    // Les lectures (LibreHardwareMonitor, cartes réseau, disques) peuvent prendre plusieurs centaines de
    // millisecondes : elles se font sur un thread de fond, et seule la mise à jour des widgets (avec des
    // valeurs déjà lues) revient sur le thread de l'interface, grâce au contexte de l'await.
    private async Task RefreshHardware()
    {
        if (_hardwareBusy || _disposed) return;
        _hardwareBusy = true;
        try
        {
            await RefreshHardwareCoreAsync();
        }
        finally
        {
            _hardwareBusy = false;
        }
    }

    private async Task RefreshHardwareCoreAsync()
    {
        HardwareSnapshot? snapshot = null;
        try
        {
            snapshot = await Task.Run(() => _hardware.Read());
            if (_disposed) return;
            foreach (var cpu in Live<CpuWidgetContent>())
                cpu.Update(snapshot.CpuName, snapshot.CpuLoad, snapshot.CpuTemperature, snapshot.CpuClockMhz);
            foreach (var gpu in Live<GpuWidgetContent>())
                gpu.Update(snapshot.GpuName, snapshot.GpuLoad, snapshot.GpuTemperature,
                    snapshot.GpuCoreClockMhz, snapshot.GpuMemoryClockMhz, snapshot.GpuMemoryUsedMb / 1024f);
            foreach (var ram in Live<RamWidgetContent>())
                ram.Update(snapshot.RamLoad, snapshot.RamUsedGb, snapshot.RamTotalGb);
            PushSensorBars(snapshot);
            ShowAlerts(Alerts.CheckTemperatures(snapshot.CpuTemperature, snapshot.GpuTemperature));
            _hardwareFailures = 0;
            _hardwareLastOk = DateTime.Now;
        }
        catch (Exception ex)
        {
            Log.WarnOnce("refresh:hardware", "Rafraîchissement processeur / carte graphique / mémoire en échec", ex);
            _hardwareFailures++;
        }
        UpdateSensorFreshness();

        // Le service ne lit qu'aux 2 min ; ici on remet à jour les « Réinit. dans… » et les modules nouvellement affichés.
        try
        {
            if (_claude.Latest.State != ClaudeUsageState.Pending) PushClaudeUsage(_claude.Latest);
        }
        catch (Exception ex)
        {
            Log.WarnOnce("refresh:claude", "Affichage de l'utilisation de Claude en échec", ex);
        }

        // Compté même module masqué, pour que les cumuls du jour et du mois restent justes.
        if (snapshot is not null)
        {
            try
            {
                var power = _power.AddSample(_power.Estimate(snapshot));
                foreach (var content in Live<PowerWidgetContent>()) content.Update(power, _config.Power.GaugeMaxWatts);
            }
            catch (Exception ex)
            {
                Log.WarnOnce("refresh:power", "Calcul de la consommation en échec", ex);
            }
        }
    }

    private async Task RefreshNetwork()
    {
        if (_networkBusy || _disposed || (!Live<NetworkWidgetContent>().Any() && !AnyDesign() && !IslandWantsSensor("oxyn/net"))) return;
        _networkBusy = true;
        try
        {
            var net = await Task.Run(() => _network.Read());
            if (_disposed) return;
            // Liste relue après l'attente : un module a pu être masqué ou affiché entre-temps.
            foreach (var network in Live<NetworkWidgetContent>().ToList())
                network.Update(net.DownloadBytesPerSecond, net.UploadBytesPerSecond);
            PushDesignExtras(BuilderSources.Network(net.DownloadBytesPerSecond, net.UploadBytesPerSecond));
           
        }
        catch (Exception ex)
        {
            Log.WarnOnce("refresh:network", "Lecture du débit réseau en échec", ex);
        }
        finally
        {
            _networkBusy = false;
        }
    }

    private async Task RefreshDisks()
    {
        if (_diskBusy || _disposed || (!Live<DiskWidgetContent>().Any() && !AnyDesign() && !IslandWantsSensor("oxyn/disk"))) return;
        _diskBusy = true;
        try
        {
            var drives = await Task.Run(() => _disk.Read());
            if (_disposed) return;
            foreach (var disk in Live<DiskWidgetContent>().ToList())
                disk.Update(drives);
            PushDesignExtras(BuilderSources.Disks(drives));
        }
        catch (Exception ex)
        {
            // lecteur momentanément indisponible (ex : disque amovible retiré)
            Log.WarnOnce("refresh:disk", "Lecture des disques en échec", ex);
        }
        finally
        {
            _diskBusy = false;
        }
    }

    private void RefreshFps()
    {
        if (SessionActivity.IsPaused) return;
        var gpus = Live<GpuWidgetContent>().ToList();
        if (gpus.Count == 0) return;
        try
        {
            _fps.EnsureRunning();
            var fps = _fps.ReadForegroundFps();
            foreach (var gpu in gpus) gpu.SetFps(fps, _fps.State);
            if (fps is { } f) PushDesignExtras(new[] { BuilderSources.Fps((float)f) });
        }
        catch (Exception ex)
        {
            Log.WarnOnce("refresh:fps", "Lecture des FPS en échec", ex);
        }
    }

    private async Task RefreshMouseBattery()
    {
        if (_mousePollInProgress || SessionActivity.IsPaused || (!Live<MouseWidgetContent>().Any() && !IslandWants("mouse") && !_config.Alerts.MouseEnabled))
            return;

        _mousePollInProgress = true;
        try
        {
            // Dernière valeur connue tout de suite (widget qui vient d'être créé, démarrage) : la lecture peut durer plusieurs secondes.
            if (_lastMouse is null && _config.LastMousePercent is > 0 and <= 100) _lastMouse = new MouseBatteryInfo(_config.LastMousePercent, false);
            foreach (var mouse in Live<MouseWidgetContent>()) ShowMouse(mouse);
            var info = await Task.Run(() => _mouseBattery.TryReadBattery());
            if (_disposed) return;
            if (info is not null && Alerts.CheckMouse(info.Percent, info.Charging) is { } alert) ShowAlert(alert);
            RememberMouse(info);
            if (!Live<MouseWidgetContent>().Any() && !IslandWants("mouse")) return; // module masqué pendant la lecture (ou lu pour l'alerte seule)

            foreach (var mouse in Live<MouseWidgetContent>()) ShowMouse(mouse);
        }
        catch (Exception ex)
        {
            Log.WarnOnce("refresh:mouse", "Lecture de la batterie de la souris en échec", ex);
        }
        finally
        {
            _mousePollInProgress = false;
        }
    }

    /// <summary>
    /// Retient la dernière vraie mesure. Une souris sans fil ne répond plus quand elle dort : son pourcentage est gardé (widget, île, Switch, et au
    /// prochain démarrage d'OXYN) jusqu'à ce qu'elle réponde de nouveau.
    /// </summary>
    private void RememberMouse(MouseBatteryInfo? info)
    {
        if (info is null)
        {
            _mouseFailureCount++;
            if (_mouseFailureCount >= MouseAsleepAfter && _lastMouse is { Charging: true } last) _lastMouse = last with { Charging = false };
        }
        else
        {
            _mouseFailureCount = 0;
            _mouseRead = true;
            _lastMouse = info;
            if (_config.LastMousePercent != info.Percent)
            {
                _config.LastMousePercent = info.Percent;
                _configStore.RequestSave();
            }
        }
        _sensorLoop.SetMouseAsleep(_mouseFailureCount >= MouseAsleepAfter && _mouseBattery.ReceiverFound);
    }

    private void ShowMouse(MouseWidgetContent mouse)
    {
        if (_lastMouse is not { } last)
        {
            if (_mouseFailureCount >= MouseAsleepAfter) mouse.SetOffline();
        }
        else if (_mouseFailureCount >= MouseAsleepAfter || !_mouseRead) mouse.SetAsleep(last.Percent);
        else mouse.Update(last.Percent, last.Charging);
    }

    private bool _audioBusy, _audioPending;

    /// <summary>Liste des sorties audio relue sur un thread de fond (l'énumération COM peut durer) ; l'affichage reste sur le fil de l'interface.</summary>
    public async Task RefreshAudioDevices(bool warm = false)
    {
        if (_disposed || SessionActivity.IsPaused) return;
        if (_audioBusy)
        {
            _audioPending = true; // un changement (sortie par défaut, masquage) arrivé pendant la lecture n'est pas perdu
            return;
        }
        if (!warm && !Live<AudioWidgetContent>().Any() && !Live<IslandOutputs>().Any()) return;
        _audioBusy = true;
        try
        {
            var all = await Task.Run(() => _audio.GetPlaybackDevices().ToList());
            if (_disposed) return;
            // Filtre et noms personnalisés sur le fil de l'interface : la configuration n'est pas lue depuis le fond.
            var devices = WithCustomNames(all.Where(d => !_config.HiddenAudioDeviceIds.Contains(d.Id))).ToList();
            _lastAudioDevices = devices;
            await IslandSettled();
            if (_disposed) return;
            foreach (var outputs in Live<IslandOutputs>().ToList()) outputs.Update(devices);
            foreach (var content in Live<AudioWidgetContent>().ToList())
            {
                // Même raison que pour le mixeur : ne pas recréer la liste si rien n'a changé.
                if (content.DevicesList.ItemsSource is IEnumerable<AudioDeviceInfo> shown && shown.SequenceEqual(devices))
                    continue;
                content.SetDevices(devices);
            }
        }
        catch (Exception ex)
        {
            Log.WarnOnce("refresh:audio", "Liste des sorties audio indisponible", ex);
        }
        finally
        {
            _audioBusy = false;
            if (_audioPending && !_disposed)
            {
                _audioPending = false;
                RefreshAudioDevices().Forget("périphériques audio");
            }
        }
    }

    /// <summary>Une sortie audio ou une application du mixeur vient d'être masquée ou réaffichée.</summary>
    public event Action? HiddenItemsChanged;

    /// <summary>Sorties audio masquées : identifiant et nom affiché (« Sortie déconnectée » si elle n'existe plus).</summary>
    public IReadOnlyList<(string Id, string Name)> HiddenAudioDevices()
    {
        Dictionary<string, AudioDeviceInfo> known;
        try { known = WithCustomNames(_audio.GetPlaybackDevices()).ToDictionary(d => d.Id); }
        catch (Exception ex)
        {
            Log.WarnOnce("hidden:audio", "Liste des sorties audio indisponible", ex);
            known = new();
        }
        return _config.HiddenAudioDeviceIds
            .Select(id => (id, known.TryGetValue(id, out var d) ? (string.IsNullOrWhiteSpace(d.ShortName) ? d.Name : d.ShortName) : "Sortie déconnectée"))
            .ToList();
    }

    /// <summary>Applications du mixeur masquées (nom du processus).</summary>
    public IReadOnlyList<string> HiddenVolumeMixerApps() => _config.HiddenVolumeMixerApps.ToList();

    /// <summary>Masque une sortie audio du module et des boutons de l'île.</summary>
    public void HideAudioDevice(string id)
    {
        UpdateConfig(c =>
        {
            if (!c.HiddenAudioDeviceIds.Contains(id)) c.HiddenAudioDeviceIds.Add(id);
        });
        RefreshAudioDevices().Forget("périphériques audio");
        HiddenItemsChanged?.Invoke();
    }

    /// <summary>Réaffiche une seule sortie audio masquée.</summary>
    public void ShowAudioDevice(string id)
    {
        UpdateConfig(c => c.HiddenAudioDeviceIds.Remove(id));
        RefreshAudioDevices().Forget("périphériques audio");
        HiddenItemsChanged?.Invoke();
    }

    /// <summary>Réaffiche une seule application masquée du mixeur.</summary>
    public void ShowVolumeMixerApp(string processName)
    {
        UpdateConfig(c => c.HiddenVolumeMixerApps.Remove(processName));
        RefreshVolumeMixer(force: true).Forget("mélangeur de volume");
        HiddenItemsChanged?.Invoke();
    }

    public void ResetHiddenAudioDevices()
    {
        UpdateConfig(c => c.HiddenAudioDeviceIds.Clear());
        RefreshAudioDevices().Forget("périphériques audio");
        HiddenItemsChanged?.Invoke();
    }

    public void ResetPowerUsage() => _power.Reset();

    public PowerLifetime? GetPowerLifetime() => _power.ComputeLifetime();

    public void ResetHiddenVolumeMixerApps()
    {
        UpdateConfig(c => c.HiddenVolumeMixerApps.Clear());
        RefreshVolumeMixer().Forget("mélangeur de volume");
        HiddenItemsChanged?.Invoke();
    }

    private async Task RefreshVolumeMixer(bool force = false, bool warm = false)
    {
        if (_disposed || SessionActivity.IsPaused) return;
        if (_mixerBusy)
        {
            // Une action de l'utilisateur (muet, masquer) ne doit pas être perdue : on la rejoue à la fin.
            if (force) _mixerForcePending = true;
            return;
        }
        if (!warm && !Live<VolumeMixerWidgetContent>().Any() && !Live<IslandAppVolumes>().Any()) return;

        _mixerBusy = true;
        try
        {
            // L'énumération COM des sessions audio et la lecture des processus sont lentes : thread de fond
            // (le pool est en MTA, ce que NAudio/WASAPI accepte). Le service est mono-lecteur grâce à _mixerBusy.
            var all = await Task.Run(() => _volumeMixer.GetSessions());
            if (_disposed) return;

            // Filtre sur le thread de l'interface : _config n'est pas prévue pour être lue depuis le fond.
            NoteSeenApps(all);
            var sessions = WithCustomIcons(all.Where(s => !_config.HiddenVolumeMixerApps.Contains(s.ProcessName))).ToList();
            _lastAudioSessions = sessions;
            await IslandSettled();
            if (_disposed) return;
            foreach (var bars in Live<IslandAppVolumes>().ToList()) bars.Update(sessions);
            foreach (var mixer in Live<VolumeMixerWidgetContent>().ToList())
            {
                // Réaffecter l'ItemsSource recrée tous les contrôles (survol et clics perdus) : on ne le fait
                // que si la liste a vraiment changé. Les enregistrements se comparent par valeur.
                if (!force && mixer.SessionsList.ItemsSource is IEnumerable<AudioSessionInfo> shown
                    && shown.SequenceEqual(sessions))
                    continue;
                mixer.Update(sessions, force);
            }
        }
        catch (Exception ex)
        {
            Log.WarnOnce("refresh:volumemixer", "Lecture des volumes par application en échec", ex);
        }
        finally
        {
            _mixerBusy = false;
            if (_mixerForcePending && !_disposed)
            {
                _mixerForcePending = false;
                RefreshVolumeMixer(force: true).Forget("mélangeur de volume");
            }
        }
    }

    // ---------- Accès pour la fenêtre Paramètres ----------

    public AppConfig Config => _config;

    /// <summary>Service OBS (état de connexion, listes et test pour les Paramètres).</summary>
    public ObsService Obs => _obs;

    /// <summary>Service Twitch (connexion, recherche de catégories et état pour les Paramètres).</summary>
    public TwitchService Twitch => _twitch;

    /// <summary>Service Voicemod (état de connexion et listes de voix et de sons pour les Paramètres).</summary>
    public VoicemodService Voicemod => _voicemod;

    public ThemeSettings Theme => _config.Theme;

    /// <summary>Style global complet (niveau de base de la cascade thème, module, élément).</summary>
    public Oxyn.Services.Styling.StyleValues Style => _config.Style;

    /// <summary>Apparence du module ; créée (avec les valeurs par défaut) si elle n'existe pas encore.</summary>
    public ModuleAppearance GetAppearance(string id)
    {
        if (!_config.Modules.TryGetValue(id, out var appearance))
        {
            appearance = new ModuleAppearance();
            _config.Modules[id] = appearance;
            if (id == SurfaceStyles.Search) _config.SearchBar.Look = appearance; // fond et contour de la barre : le style de son module
        }
        return appearance;
    }

    public void ApplyGlobalTheme()
    {
        ThemeService.ApplyTheme(Application.Current.Resources, StyleAdapters.ToTheme(_config.Style));
        ThemeService.ApplyExtras(Application.Current.Resources, _config.Style);
        ApplyDockLook(); // la barre de raccourcis suit la carte du thème
        RefreshExtraWidgets(); // la barre de recherche aussi
        // Un module qui ne personnalise qu'une partie du style garde le reste du thème global :
        // ses ressources (fusion des deux) doivent être recalculées.
        foreach (var (id, window) in _windows)
            window.ApplyAppearance(GetAppearance(id));
        _deck.ApplyAllAppearances();
        RefreshIslandLooks();
    }

    // ---------- Profils et thèmes prêts à l'emploi ----------

    private ProfileService? _profiles;

    /// <summary>Profils enregistrés (liste, sauvegarde, application, export / import), liés à cette instance.</summary>
    public ProfileService Profiles => _profiles ??= new ProfileService(this);

    /// <summary>Instantané de la personnalisation courante (copie indépendante de la configuration).</summary>
    public Profile CaptureProfile() => Profile.Capture(_config);

    /// <summary>
    /// Applique un profil : les valeurs sont recopiées DANS les instances existantes (thème, apparences,
    /// sélecteur d'émojis) pour que la fenêtre Paramètres et les widgets, abonnés à ces instances, suivent.
    /// includeLayout : modules affichés et positions. La configuration est sauvegardée.
    /// </summary>
    public void ApplyProfile(Profile profile, bool includeLayout, ProfileParts parts = ProfileParts.All)
    {
        var backgroundsBefore = BackgroundPaths();
        profile.ApplyTo(_config, includeLayout, parts);
        ApplyDockLook();
        ApplyDockStyle();
        ApplyGlobalTheme(); // réapplique aussi l'apparence de chaque module (bureau et Switch)
        _deck.SyncLayout(); // pages, éléments et fond de la Switch
        _deck.ApplyBackground();
        _deck.ApplyAppsOpacity();
        foreach (var (id, window) in _windows)
            ApplyModuleSettings(window.ModuleContent, GetAppearance(id));
        RefreshExtraWidgets(); // barre de recherche, barres de capteurs, courbes
        if (includeLayout && parts.HasFlag(ProfileParts.Widgets)) ApplyLayoutToWindows();
        RemoveUnusedProfileImages(profile);

        // Sauvegarde d'abord (réglages posés par les applications ci-dessus), suppression ensuite : si l'écriture échoue,
        // l'ancienne configuration référence encore ces images, elles ne doivent pas disparaître.
        var saved = _configStore.SaveNow();

        // Les anciennes images de fond remplacées ne sont plus référencées : on retire nos copies orphelines.
        if (!saved)
        {
            Log.Warn("Profil appliqué mais configuration non enregistrée : anciennes images de fond conservées");
            return;
        }
        var backgroundsAfter = BackgroundPaths();
        foreach (var path in backgroundsBefore.Where(p => !backgroundsAfter.Contains(p)))
            BackgroundImageStore.TryDelete(path);
    }

    /// <summary>
    /// Remplace le thème global par un thème prêt à l'emploi. resetModuleStyles : désactive les styles propres
    /// des modules (bureau et Switch) pour que tout suive le nouveau thème.
    /// </summary>
    public void ApplyThemePreset(ThemePreset preset, bool resetModuleStyles)
    {
        SettingsCopier.CopyInto(preset.CreateTheme(), Theme);

        if (resetModuleStyles)
        {
            foreach (var appearance in _config.Modules.Values.Concat(_config.Deck.Modules.Values).Concat(_config.DynamicIsland.Appearances))
            {
                appearance.ClearOwnTheme();
            }
        }

        ApplyGlobalTheme();
        SaveConfig();
    }

    /// <summary>Copies d'images créées par le chargement du profil mais non utilisées (partie du profil non appliquée) : supprimées.</summary>
    private void RemoveUnusedProfileImages(Profile profile)
    {
        var used = BackgroundPaths();
        foreach (var slot in profile.AllImageSlots())
            if (slot.Value is { Length: > 0 } path && !used.Contains(path))
                BackgroundImageStore.TryDelete(path);
    }

    /// <summary>Images de fond gérées par OXYN actuellement utilisées (modules du bureau et de la Switch).</summary>
    private HashSet<string> BackgroundPaths()
        => _config.Modules.Values.Concat(_config.Deck.Modules.Values).Concat(_config.DynamicIsland.Appearances)
            .Select(a => a.BackgroundImage)
            .Concat(_config.Deck.Pages.Select(p => p.BackgroundImage)) // fond propre à chaque page de la Switch
            .Append(_config.Deck.DefaultBackgroundImage)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Affiche ou masque les modules et les replace selon Config.Layout (les modules sans entrée reprennent leur position d'origine).</summary>
    private void ApplyLayoutToWindows()
    {
        foreach (var widget in AllWidgets)
        {
            if (!IsVisible(widget.Id))
            {
                CloseWidget(widget.Id);
                continue;
            }
            if (!_windows.TryGetValue(widget.Id, out var window))
            {
                ShowWidget(widget.Id); // lit sa position dans Config.Layout
                continue;
            }
            var saved = _config.Layout.FirstOrDefault(w => w.Id == widget.Id);
            var position = saved is null ? _registry[widget.Id].DefaultPosition() : new Point(saved.X, saved.Y);
            window.PlaceCard(position.X, position.Y);
            EnsureOnScreen(window); // un profil importé peut viser un écran absent : même garde qu'à l'affichage
        }
        UpdateSensorDemand();
        RefreshAll();
    }

    /// <summary>Éléments déplaçables du module affiché (vide s'il est masqué).</summary>
    public IReadOnlyList<string> GetElementKeys(string id)
    {
        return _windows.TryGetValue(id, out var window) ? window.MovableKeys : Array.Empty<string>();
    }

    public ModuleCard? GetModuleCard(string id)
        => _windows.TryGetValue(id, out var window) ? window.PreviewCard : null;

    public void ApplyModuleAppearance(string id)
    {
        if (_windows.TryGetValue(id, out var window))
            window.ApplyAppearance(GetAppearance(id));

        if (_windows.TryGetValue(id, out var desktop))
            ApplyModuleSettings(desktop.ModuleContent, GetAppearance(id));
        _deck.ApplyAppearance(id); // un module de la Switch qui suit le bureau reprend son nouveau style
        RefreshIslandLooks();
        OnDesignsChanged();
    }

    /// <summary>Applique l'apparence propre à la Switch d'un module (page Personnaliser, cible Switch).</summary>
    public void ApplyDeckAppearance(string id)
    {
        _deck.ApplyAppearance(id);
        OnDesignsChanged();
    }

    private bool _sensorCatalogWanted;

    /// <summary>Paramètres ouverts : tous les capteurs sont lus, pour proposer toutes les données à « Ajouter un élément ».</summary>
    public void SetSensorCatalogWanted(bool wanted)
    {
        _sensorCatalogWanted = wanted;
        UpdateSensorDemand();
    }

    /// <summary>Éléments ajoutés ou retirés : lecture complète des capteurs si besoin, valeurs envoyées tout de suite.</summary>
    private void OnDesignsChanged()
    {
        UpdateSensorDemand();
        PushDesigns();
    }

    /// <summary>Réglages propres à certains modules, pris dans l'apparence donnée (bureau ou Switch).</summary>
    private void ApplyModuleSettings(UIElement content, ModuleAppearance a)
    {
        switch (content)
        {
            case MediaWidgetContent media: media.ApplyLook(MediaLook.From(a)); break;
            case VolumeMixerWidgetContent mixer: mixer.VolumeShape = a.VolumeStyle; break;
            case VisualizerWidgetContent visualizer: visualizer.ApplySettings(a.VisualizerStyle, a.VisualizerBars, a.VisualizerSensitivity); break;
            case DiskWidgetContent disk: disk.SetGaugeStyle(a.DiskStyle); break;
        }
    }

    /// <summary>Écran de la Switch : disposition, fond, luminosité, état de la liaison.</summary>
    public DeckController Deck => _deck;

    /// <summary>Taille actuelle de la carte du module, ou null s'il n'est pas affiché.</summary>
    public Size? GetModuleCardSize(string id)
        => _windows.TryGetValue(id, out var window) ? window.CurrentCardSize : null;

    public void SaveConfig() => _configStore.SaveNow();

    /// <summary>Applique la carte de la barre de raccourcis : couleur, contour, arrondi (ceux du thème tant qu'ils ne sont pas modifiés) et opacités.</summary>
    public void ApplyDockLook()
        => ThemeService.ApplyDock(Application.Current.Resources, _config.Style, _config.DockLook, _config.DockPanelOpacity, _config.DockBorderOpacity);

    /// <summary>Réglages du dock (orientation, icônes, animation, opacités) relus de la configuration après une modification dans l'éditeur.</summary>
    public void OnDockSettingsChanged()
    {
        ApplyDockStyle();
        ApplyDockLook();
        _configStore.RequestSave();
    }

    public void SetWidgetsLocked(bool locked) => UpdateConfig(c => c.WidgetsLocked = locked);

    public void Dispose()
    {
        _disposed = true; // les lectures de fond encore en cours n'écrivent plus dans l'interface
        StopConsoleMode(); // quitte le Mode console (écrans, icônes, audio) avant de fermer
        _configStore.FlushPending(); // sauvegarde différée en attente (nom tapé juste avant de quitter)
        CloseToasts();
        StopIsland();
        StopScreenCorners();
        StopSessionWatch();
        SessionActivity.Stop();
        _sensorLoop.Dispose();
        StopExtraWidgets();
        StopTileTimers();
        try
        {
            _media.Dispose(); // événements système de la lecture en cours
            _deck.Dispose(); // BYE : la Switch revient à son écran d'attente
            _fps.Dispose();
            _recreateTimer?.Stop();
            _consoleHotkey?.Dispose();
            _hardware.Dispose();
            _claude.Dispose();
            TileRuntime.Reset();
            _integrations.Dispose();
            DisposePlugins();
        }
        catch (Exception ex)
        {
            Log.Warn("Arrêt des services en échec", ex);
        }
        finally
        {
            // Quoi qu'il arrive plus haut : le cumul de consommation est sauvegardé et les fenêtres sont fermées.
            try { _power.Save(); }
            catch (Exception ex) { Log.Warn("Sauvegarde de la consommation en échec", ex); }
            foreach (var id in _windows.Keys.ToList())
                CloseWidget(id);
            _hiddenOwner.Close();
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);
}
