using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using static Oxyn.Interop.NativeMethods;

namespace Oxyn.ConsoleMode;

/// <summary>
/// Interface TV plein écran du Mode console (jaquettes, détail, manette + clavier + souris).
/// Elle ne fait PAS la bascule des écrans : l'appelant fournit les bornes de l'écran (ShowOn) et
/// réagit à ExitRequested. Pendant un jeu, elle reste derrière lui comme fond (jamais de bureau visible).
/// </summary>
/// <summary>Réglages d'affichage de l'interface TV (thème, intro).</summary>
public sealed record ConsoleUiOptions(string ThemeId = "nuit", bool IntroEnabled = true, string? AudioDeviceId = null, bool Preview = false,
    bool Sounds = true, bool Vibration = true, bool PauseGame = true, string? CheatSlipsToken = null, bool ShowFps = false, bool Covers3D = true, Oxyn.Services.Styling.StyleValues? Colors = null);

public partial class ConsoleWindow : Window
{
    private ConsoleTheme _theme = ConsoleThemes.Default;
    private bool _ambientSuspended;   // vrai tant que la fenêtre est masquée : l'ambiance n'est pas construite
    private Color Accent => _theme.Accent;
    private Brush TextBrush => _theme.Brush(_theme.Text);
    private Brush SubBrush => _theme.Brush(_theme.SubText);
    private Color Soft(byte alpha) => _theme.WithAlpha(_theme.Text, alpha);
    private const double SelW = 260, SelH = 390, NormW = 190, NormH = 285, ShelfH = 440, Step = 215, ShelfLeft = 100;
    private static readonly TimeSpan GameWindowTimeout = TimeSpan.FromSeconds(90);

    /// <summary>Zone qui a le focus de la manette : onglets (haut), jaquettes, boutons Jouer / Infos (bas).</summary>
    private enum Zone { Tabs, Shelf, Actions }

    private readonly ConsoleLibrary _library;
    private readonly GamepadService _pad;
    private readonly bool _ownsPad;   // vrai : service créé ici (aperçu) ; faux : service unique d'OXYN, prêté par WidgetManager
    private bool _padAttached;
    private readonly DispatcherTimer _clock;
    private readonly List<Border> _tiles = new();
    private readonly List<GameBox?> _boxes = new();
    private bool _covers3D;
    private readonly List<string> _tabs = new();
    private List<ConsoleGame> _all = new();
    private List<ConsoleGame> _view = new();
    private int _sel, _tab, _action;
    private Zone _zone = Zone.Shelf;
    private Rect _bounds;
    private bool _playing, _heroFlip, _layoutDone, _introDone, _infoOpen;
    private string? _heroPath;
    private CancellationTokenSource? _cts;
    private DispatcherTimer? _gameWatch;
    private readonly ConsoleUiOptions _options;
    private CancellationTokenSource? _introCts;
    private bool _themeOpen, _closed;
    private ConsoleBackdrop? _backdrop;
    private int _themeIndex;
    private string _themeBefore = "nuit";

    /// <summary>Demandé par la tuile « Retour au PC » : à l'appelant de rebasculer les écrans et de fermer la fenêtre.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>Gâchettes LT (-1) / RT (+1) : l'appelant règle le volume (TV par le réseau, sinon Windows) puis appelle ShowVolume.</summary>
    public event Action<int>? VolumeRequested;

    /// <summary>Thème gardé depuis le menu Thèmes de la console (identifiant) : à enregistrer par l'appelant.</summary>
    public event Action<string>? ThemeChosen;

    /// <summary>Jaquettes 3D activées ou non depuis le panneau des thèmes (Y) : à enregistrer par l'appelant.</summary>
    public event Action<bool>? Covers3DChanged;

    public ConsoleWindow() : this(new ConsoleLibrary()) { }

    /// <param name="pad">Service de manettes d'OXYN (un seul pour toute l'appli) ; null = la fenêtre crée le sien (aperçu).</param>
    public ConsoleWindow(ConsoleLibrary library, ConsoleUiOptions? options = null, GamepadService? pad = null)
    {
        InitializeComponent();
        _library = library;
        _options = options ?? new ConsoleUiOptions();
        if (_options.Sounds) _sounds = new UiSounds(_options.AudioDeviceId, ConsoleThemes.Find(_options.ThemeId).Glitch);
        ApplyTheme(ConsoleThemes.Find(_options.ThemeId), rebuild: false);
        _ownsPad = pad == null;
        _pad = pad ?? new GamepadService(Dispatcher);
        _pad.ButtonPressed += OnPad;
        _pad.GuideLongPressed += OnGuideLong;
        _pad.ControllersChanged += RefreshControllers;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => ClockText.Text = DateTime.Now.ToString("HH:mm");
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        // La roue de chargement ne tourne que quand elle est visible (pas d'animation infinie en permanence).
        LoadingLayer.IsVisibleChanged += (_, e) => SetSpinner((bool)e.NewValue);
        // Fenêtre masquée (jeu en cours) : les animations de l'ambiance sont retirées, puis reconstruites au retour (C20).
        IsVisibleChanged += (_, e) => SetAmbientSuspended(!(bool)e.NewValue);
        PreviewKeyDown += OnKey;
        MouseWheel += (_, e) => { if (!_playing && !_infoOpen && !_themeOpen) Move(e.Delta < 0 ? 1 : -1); };
        // Curseur caché : pendant l'intro et le chargement, et dans le menu après 3 s sans bouger la souris.
        Cursor = System.Windows.Input.Cursors.None;
        var cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        cursorTimer.Tick += (_, _) => { cursorTimer.Stop(); Cursor = System.Windows.Input.Cursors.None; };
        var lastMouse = new Point(double.NaN, double.NaN);
        MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (p == lastMouse) return;          // évènement sans vrai mouvement (fenêtre qui s'affiche)
            lastMouse = p;
            if (!_introDone || LoadingLayer.Visibility == Visibility.Visible) return;
            Cursor = null;
            cursorTimer.Stop();
            cursorTimer.Start();
        };
        _showFps = _options.ShowFps;
        _covers3D = _options.Covers3D;
        _fpsTimer.Tick += (_, _) =>
        {
            UpdateFpsOverlay();
            // Curseur de la souris masqué pendant le jeu quand elle ne bouge plus (pas pendant le menu rapide).
            CursorHider.Update(!_closed && _playing && _gameShown && _guide == null && !_resuming && _runningGame != null);
        };
        _fpsTimer.Start();
        Closed += (_, _) => { _closed = true; _fpsTimer.Stop(); CursorHider.Show(); _fpsOverlay?.Close(); _fpsOverlay = null; _batteryToast?.Close(); _batteryToast = null; _guide?.Close(); _guide = null; GameSuspender.ResumeAll(); CloseCheats(); _clock.Stop(); _gameWatch?.Stop(); DetachPad(); _cts?.Cancel(); _exitTimer?.Stop(); _introCts?.Cancel(); _backdrop?.Close(); _sounds?.Dispose(); _bgGlitchTimer?.Stop(); if (!_options.Preview) DesktopShell.ShowAll(); };
    }

    // ---------- Intro ----------

    private async Task PlayIntro()
    {
        _introCts = new CancellationTokenSource();
        try
        {
            // Petite attente : la TV met souvent une seconde à afficher l'image après la bascule.
            IntroLayer.Background = Brushes.Black;
            IntroLayer.Visibility = Visibility.Visible;
            await Task.Delay(900, _introCts.Token);
        }
        catch (OperationCanceledException) { /* attendu : annulation voulue */ }
        // Fond transparent : à la fin, l'intro se dissout directement dans le menu déjà prêt derrière.
        IntroLayer.Background = Brushes.Transparent;
        Log.Info("Mode console : début de l'intro.");
        await ConsoleIntro.PlayAsync(IntroLayer, _introCts.Token, _options.AudioDeviceId);
        Log.Info("Mode console : fin de l'intro, menu affiché.");
        _introCts = null;
        _introDone = true;
        LoadingLayer.Visibility = Visibility.Collapsed;
        RenderHints();
    }

    private void SkipIntro() => _introCts?.Cancel();

    // ---------- Affichage ----------

    /// <summary>Affiche la fenêtre plein écran sur l'écran délimité par <paramref name="boundsPx"/> (pixels physiques).</summary>
    public void ShowOn(Rect boundsPx)
    {
        if (_closed) return;
        _bounds = boundsPx;
        if (!_options.Preview && _backdrop == null)
        {
            // Mode console réel : fond de console à la place du bureau, sans icônes ni barre des tâches.
            _backdrop = new ConsoleBackdrop(_theme);
            _backdrop.SetGame("OXYN", null, "Mode console");
            _backdrop.Show(boundsPx);
            DesktopShell.HideAll();
        }
        if (!_introDone) ShowLoading("OXYN", "Mode console", null, null);
        Reload();
        Present();
    }

    /// <summary>
    /// Pose la fenêtre devant, plein écran sur la TV, et démarre l'horloge, les manettes et l'intro. Appelée à l'ouverture
    /// (après <see cref="Reload"/>) et au retour au menu après un jeu (sans relire la bibliothèque ni refaire les jaquettes).
    /// </summary>
    private void Present()
    {
        if (_closed) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ShowInTaskbar = false;
        Topmost = true;
        if (!IsVisible) Show();
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        Place(hwnd);
        // 2e passe : la TV n'a pas le même DPI que les écrans du PC, WPF peut redimensionner après le 1er placement.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Place(hwnd));
        Activate();
        SetForegroundWindow(hwnd);
        Focus();
        _clock.Start();
        if (!_padAttached) { _padAttached = true; _pad.AttachUi(); }
        _pad.Start();
        RefreshControllers();
        if (!_introDone && _introCts == null)
        {
            if (_options.IntroEnabled)
            {
                LoadingLayer.Visibility = Visibility.Collapsed;
                PlayIntro().Forget("intro du mode console");
            }
            else
            {
                _introDone = true;
                HideLoading(900);
            }
        }
    }

    /// <summary>
    /// Plein écran MOINS 1 pixel en bas : une fenêtre qui couvre exactement l'écran est traitée par Windows comme un
    /// jeu plein écran (FreeSync / VRR activé), et beaucoup de TV se resynchronisent alors (écran noir + « PC »).
    /// </summary>
    private void Place(IntPtr hwnd) =>
        SetWindowPos(hwnd, HwndTopmost, (int)_bounds.X, (int)_bounds.Y, (int)_bounds.Width, Math.Max(1, (int)_bounds.Height - 1), SwpShowWindow | SwpNoActivate);

    /// <summary>Affiche le calque de chargement (sortie du mode, etc.).</summary>
    public void ShowBusy(string message) => ShowLoading("OXYN", message, null, null);

    /// <summary>Relit la bibliothèque et reconstruit l'interface (conserve le jeu sélectionné).</summary>
    public void Reload()
    {
        var keep = _sel < _view.Count ? _view[_sel].Id : null;
        _library.Load();
        _all = _library.Sorted();
        ApplyPlayTimes();
        BuildTabs();
        BuildView(keep);
    }

    /// <summary>
    /// Vrais temps de Steam / des émulateurs : tout de suite depuis les dernières lectures (cache daté), puis relus en
    /// tâche de fond s'ils sont périmés ; l'affichage est mis à jour à l'arrivée. Aucune lecture de fichier sur le fil de l'interface.
    /// </summary>
    private void ApplyPlayTimes()
    {
        PlayTimeSources.ApplyCached(_all);
        if (PlayTimeSources.IsFresh(DateTime.UtcNow)) return;
        var games = _all;
        _ = PlayTimeSources.RefreshAsync().ContinueWith(_ =>
        {
            if (_closed) return;
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_closed || !ReferenceEquals(games, _all)) return;
                    PlayTimeSources.ApplyCached(games);
                    if (!_playing) UpdateSelection(false);
                });
            }
            catch (Exception ex) { Log.WarnOnce("console-playtime", "Temps de jeu : mise à jour de l'affichage", ex); }
        }, TaskScheduler.Default);
    }

    /// <summary>Retire la fenêtre du service de manettes (le service d'OXYN continue sa veille ; celui d'un aperçu est arrêté).</summary>
    private void DetachPad()
    {
        _pad.ButtonPressed -= OnPad;
        _pad.GuideLongPressed -= OnGuideLong;
        _pad.ControllersChanged -= RefreshControllers;
        if (_padAttached) { _padAttached = false; _pad.DetachUi(); }
        if (_ownsPad) _pad.Dispose();
    }

    // ---------- Calque de chargement ----------

    private void ShowLoading(string title, string message, string? coverPath, string? heroPath)
    {
        LoadingTitle.Text = title;
        LoadingText.Text = message;
        var cover = LoadBitmap(coverPath, 500);
        LoadingCover.Source = cover;
        LoadingCoverHost.Visibility = cover != null ? Visibility.Visible : Visibility.Collapsed;
        LoadingHero.Source = LoadBitmap(heroPath, 1920);
        LoadingSpinnerHost.Visibility = Visibility.Visible;
        LoadingLayer.BeginAnimation(OpacityProperty, null);
        LoadingLayer.Opacity = 1;
        LoadingLayer.Visibility = Visibility.Visible;
    }

    private void SetSpinner(bool on)
    {
        SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, on
            ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    private void HideLoading(int delayMs = 0)
    {
        var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(450)) { BeginTime = TimeSpan.FromMilliseconds(delayMs) };
        a.Completed += (_, _) => { if (LoadingLayer.Opacity < 0.01) LoadingLayer.Visibility = Visibility.Collapsed; };
        LoadingLayer.BeginAnimation(OpacityProperty, a);
    }

    /// <summary>Affiche la jauge de volume 2 s (niveau sur <paramref name="max"/>).</summary>
    public void ShowVolume(int level, int max, bool muted)
    {
        if (_closed || level < 0) return;
        max = Math.Max(1, max);
        var ratio = Math.Clamp(level / (double)max, 0, 1);
        VolumeFill.Width = 380 * (muted ? 0 : ratio);
        VolumeText.Text = muted ? "Muet" : max == 100 ? $"{level}" : $"{level}";
        VolumeGlyph.Text = muted || level == 0 ? "\uE74F" : ratio < 0.34 ? "\uE993" : ratio < 0.67 ? "\uE994" : "\uE767";
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2000))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2400))));
        VolumeOsd.BeginAnimation(OpacityProperty, a);
    }

    // ---------- Bruitages et vibrations ----------

    private UiSounds? _sounds;
    private long _lastFeedback;

    /// <summary>Bruitage + vibration de la manette pour une action du menu (réglages Bruitages / Vibrations).</summary>
    private void Feedback(UiSound kind)
    {
        var now = Environment.TickCount64;
        // Un déplacement déclenché par une autre action (retour, validation...) ne rejoue pas de « tic » par-dessus.
        if (kind == UiSound.Move && now - _lastFeedback < 80) return;
        if (kind != UiSound.Move) _lastFeedback = now;
        _sounds?.Play(kind);
        if (!_options.Vibration) return;
        var (low, high, ms) = kind switch
        {
            UiSound.Move => (0.0, 0.22, 30),
            UiSound.Tab => (0.0, 0.32, 45),
            UiSound.Select => (0.30, 0.45, 70),
            UiSound.Back => (0.18, 0.25, 45),
            UiSound.Open => (0.22, 0.35, 60),
            UiSound.Launch => (0.65, 0.85, 220),
            _ => (0.50, 0.0, 160),   // erreur
        };
        _pad.Rumble(low, high, ms);
    }

    private void ShowToast(string message)
    {
        Feedback(UiSound.Error);
        ToastText.Text = message;
        var a = new DoubleAnimationUsingKeyFrames();
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(3200))));
        a.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(3700))));
        Toast.BeginAnimation(OpacityProperty, a);
    }

    // ---------- Win32 ----------

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoActivate = 0x0010, SwpShowWindow = 0x0040;

}
