using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Oxyn.Infrastructure;
using Oxyn.Interop;
using Oxyn.Services;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn;

/// <summary>
/// L'île : repliée (indicateurs), agrandie un instant par une activité (volume, morceau, alerte), ou dépliée (pages). La fenêtre, transparente
/// et sans activation, garde une largeur fixe et reste ancrée en haut : seule la forme dessinée s'anime, donc rien ne saute.
/// </summary>
internal sealed partial class IslandWindow : Window
{
    private enum Mode { Tucked, Collapsed, Activity, Open }

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    private static readonly nint HwndTopmost = -1, HwndNotTopmost = -2, HwndBottom = 1;

    private readonly IIslandHost _host;
    private readonly IslandSettings _settings;
    private readonly IslandSurface _surface = new();
    private readonly Canvas _stage = new();
    private readonly Grid _collapsedHost = new(), _activityHost = new();
    private readonly StackPanel _left = Row(), _center = Row(), _right = Row();
    private readonly List<IslandIndicator> _indicators = new();
    private readonly IslandTimer _countdown = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _openTimer = new(), _activityTimer = new(), _shrinkTimer = new();

    private Mode _mode = Mode.Collapsed;
    private double _collapsedWidth = 160, _windowWidth, _dpi = 1;
    private DateTime? _outsideSince;
    private bool _pinned, _preview, _typing, _suspended, _fullscreen, _closed;
    private nint _hwnd, _lastForeground;

    public IslandWindow(IIslandHost host)
    {
        _host = host;
        _settings = host.Config.DynamicIsland;
        Title = "OXYN — Île";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = 400;
        Height = 80;
        SetResourceReference(FontFamilyProperty, "TextFont");
        UseLayoutRounding = true;

        _collapsedHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _collapsedHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _collapsedHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _left.HorizontalAlignment = HorizontalAlignment.Left;
        _right.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(_center, 1);
        Grid.SetColumn(_right, 2);
        foreach (var row in new[] { _left, _center, _right }) _collapsedHost.Children.Add(row);

        BuildOpenHost();
        foreach (var part in Hosts) _stage.Children.Add(part);
        _activityHost.Visibility = _openHost.Visibility = Visibility.Collapsed;
        _surface.Body.Children.Add(_stage);
        Content = _surface;

        _surface.MouseEnter += (_, _) =>
        {
            if (_mode != Mode.Open) _host.AboutToOpen();
            OnPointerEnter();
        };
        _surface.MouseLeave += (_, _) => _openTimer.Stop();
        _surface.MouseLeftButtonUp += (_, e) =>
        {
            if (_mode == Mode.Open) return;
            e.Handled = true;
            Open(focusSearch: true);
        };
        _surface.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle && _mode != Mode.Open) _host.PlayPause();
        };
        _surface.MouseWheel += OnWheel;
        _openTimer.Tick += (_, _) =>
        {
            _openTimer.Stop();
            if (_mode != Mode.Open && PointerInside()) Open(focusSearch: false);
        };
        _activityTimer.Tick += (_, _) => EndActivity();
        _shrinkTimer.Tick += (_, _) => { _shrinkTimer.Stop(); FitWindow(); FollowContent(); };
        _tick.Tick += (_, _) => Guard(OnTick, "mise à jour");
        _watch.Tick += (_, _) => Guard(WatchPointer, "suivi de la souris");
        Deactivated += (_, _) => { if (!Widgets.SearchBarWidgetContent.EngineMenuOpen) EndTyping(); };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetNoActivate(true);
            Apply(indicators: true, pages: true);
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(FitWindow, DispatcherPriority.Loaded);
        Closed += (_, _) =>
        {
            _closed = true;
            foreach (var timer in new[] { _tick, _watch, _openTimer, _activityTimer, _shrinkTimer }) timer.Stop();
            DropPages();
        };
        // Gardé ici : à la fermeture, le gestionnaire a déjà oublié ces commandes.
        var system = _host.System;
        system.Changed += OnSystemChanged;
        Closed += (_, _) => system.Changed -= OnSystemChanged;
        _tick.Start();
    }

    private FrameworkElement[] Hosts => new FrameworkElement[] { _collapsedHost, _activityHost, _openHost };

    private static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Une erreur de l'île est journalisée (une fois par endroit) et ne l'arrête pas.</summary>
    private static void Guard(Action action, string what)
    {
        try { action(); }
        catch (Exception ex) { Log.WarnOnce("island:" + what, $"Île : {what} en échec", ex); }
    }

    // ---------- Réglages ----------

    /// <summary>Applique les réglages ; indicateurs et pages ne sont reconstruits que s'ils sont concernés.</summary>
    public void Apply(bool indicators, bool pages)
    {
        if (_closed || _hwnd == 0) return;
        _windowWidth = 0;
        ApplyColors();
        var scale = new ScaleTransform(_settings.Scale, _settings.Scale);
        foreach (var part in Hosts) part.LayoutTransform = scale;
        _collapsedHost.Height = _settings.Height;
        _openHost.Width = _settings.Width;
        if (indicators) BuildIndicators();
        if (pages) DropPages();
        MeasureCollapsed(force: true);
        PlaceInZOrder();
        if (pages) RebuildOpenPage();
        SetMode(_mode, animate: false);
        UpdateVisibility();
        UpdateWatch();
    }

    private void ApplyColors()
    {
        FillColors(_surface.Resources, _settings);
        ConfigureSurface();
    }

    /// <summary>Couleurs de texte et de bouton de l'île (aussi pour l'aperçu de ses widgets).</summary>
    public static void FillColors(ResourceDictionary resources, IslandSettings settings)
    {
        var text = ThemeService.Parse(settings.TextColor, Colors.White);
        resources["TextBrush"] = Solid(text, 1);
        resources["SubTextBrush"] = Solid(text, 0.62);
        resources["ButtonBrush"] = Solid(text, 0.11);
    }

    /// <summary>Fond, contour et lueur (la lueur suit la pochette quand c'est demandé).</summary>
    public void ConfigureSurface()
    {
        var glow = ThemeService.Parse(_settings.GlowColor, Colors.Cyan);
        if (_settings.GlowFromCover && _host.Playing is { IsPlaying: true, Thumbnail: { } cover } && CoverColor.Dominant(cover) is { } dominant) glow = dominant;
        _surface.Configure(Notch, _settings.OuterRadius, TopGap, WithAlpha(ThemeService.Parse(_settings.Background, Colors.Black), 1),
            WithAlpha(ThemeService.Parse(_settings.BorderColor, Colors.White), _settings.BorderOpacity), _settings.BorderThickness,
            WithAlpha(glow, _settings.GlowOpacity), _settings.GlowSize);
        _stage.Margin = new Thickness(0);
    }

    private static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);

    private static Brush Solid(Color c, double alpha)
    {
        var brush = new SolidColorBrush(WithAlpha(c, alpha));
        brush.Freeze();
        return brush;
    }

    private bool Notch => _settings.Shape == IslandSettings.Notch;

    /// <summary>Place gardée au-dessus de la forme flottante pour sa lueur et le rebond.</summary>
    private double TopGap => Notch ? 0 : Math.Ceiling(_settings.GlowSize) + 4;

    // ---------- Indicateurs ----------

    private void BuildIndicators()
    {
        _indicators.Clear();
        foreach (var (row, ids) in new[] { (_left, _settings.Left), (_center, _settings.Center), (_right, _settings.Right) })
        {
            row.Children.Clear();
            foreach (var id in ids)
            {
                var indicator = new IslandIndicator(id, _host, _countdown, _settings.Height) { Margin = new Thickness(6, 0, 6, 0) };
                _indicators.Add(indicator);
                row.Children.Add(indicator);
            }
        }
        _status.Children.Clear();
        foreach (var id in StatusIds)
            _status.Children.Add(new IslandIndicator(id, _host, _countdown, 34) { Margin = new Thickness(6, 1, 6, 1) });
        ShowStatusRow();
    }

    /// <summary>Rangée d'icônes de l'île dépliée : cachée, marge comprise, quand elle n'a rien à montrer.</summary>
    private void ShowStatusRow()
        => _status.Visibility = _status.Children.Cast<UIElement>().Any(c => c.Visibility == Visibility.Visible) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Capteurs affichés par les indicateurs (le gestionnaire adapte ses lectures).</summary>
    public IEnumerable<string> WantedSensors => IndicatorIds.Select(IslandCatalog.SensorOf).OfType<string>();

    public IEnumerable<string> IndicatorIds => _settings.Left.Concat(_settings.Center).Concat(_settings.Right).Concat(StatusIds);

    private IEnumerable<string> StatusIds => _settings.ShowStatus ? _settings.Status : Enumerable.Empty<string>();

    /// <summary>Nouvelles mesures : valeurs relues, largeur ajustée si l'île est repliée.</summary>
    public void RefreshIndicators()
    {
        if (_closed || !IsVisible) return;
        foreach (var indicator in _indicators) indicator.Refresh();
        foreach (IslandIndicator indicator in _status.Children) indicator.Refresh();
        ShowStatusRow();
        if (MeasureCollapsed(force: false) && _mode == Mode.Collapsed) SetMode(Mode.Collapsed, animate: true);
    }

    /// <summary>
    /// Largeur repliée : les deux côtés prennent la place du plus large, le centre reste donc exactement au milieu. Les petits rétrécissements
    /// sont ignorés (sinon l'île tremble quand une valeur perd un chiffre).
    /// </summary>
    private bool MeasureCollapsed(bool force)
    {
        double Wide(StackPanel row)
        {
            row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return row.DesiredSize.Width;
        }
        var side = Math.Max(Wide(_left), Wide(_right));
        var center = Wide(_center);
        var width = Math.Ceiling(Math.Max(center + 2 * side + (side > 0 && center > 0 ? 24 : 0) + 20, _settings.Height * 2.4));
        if (!force && width <= _collapsedWidth && _collapsedWidth - width < 8) return false;
        _collapsedWidth = width;
        _collapsedHost.Width = width;
        // Marge intérieure : les bouts arrondis ne doivent pas couper le premier et le dernier indicateur.
        _left.Margin = new Thickness(10, 0, 0, 0);
        _right.Margin = new Thickness(0, 0, 10, 0);
        return true;
    }

    // ---------- États et animation ----------

    public bool IsOpen => _mode == Mode.Open;

    private (double Width, double Height, double Radius, double Opacity) Target(Mode mode)
    {
        var s = _settings.Scale;
        switch (mode)
        {
            case Mode.Tucked: return (110 * s, 4, 2, Math.Max(0.35, _settings.Opacity));
            case Mode.Activity:
                _activityHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return (_activityHost.DesiredSize.Width, _activityHost.DesiredSize.Height, _settings.Radius * s, _settings.Opacity);
            case Mode.Open:
                // Mise en page faite tout de suite : sinon la hauteur lue serait encore celle de la page précédente.
                _openHost.UpdateLayout();
                _openHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return (_settings.Width * s, _openHost.DesiredSize.Height, _settings.OpenRadius * s, _settings.OpenOpacity);
            default: return (_collapsedWidth * s, _settings.Height * s, _settings.Radius * s, _settings.Opacity);
        }
    }

    private void SetMode(Mode mode, bool animate)
    {
        var opening = mode is Mode.Open or Mode.Activity;
        _opening = false; // un autre changement remplace un dépliage encore en préparation
        _mode = mode;
        var shown = mode switch { Mode.Open => _openHost, Mode.Activity => _activityHost, Mode.Collapsed => (FrameworkElement)_collapsedHost, _ => null };
        if (shown is not null) shown.Visibility = Visibility.Visible;
        var target = Target(mode);
        var ms = animate && _host.Config.Theme.AnimationsEnabled ? _settings.MorphMs : 0;
        // Grande page : un peu plus de temps, sinon la hauteur file bien plus vite que la largeur.
        ms *= Math.Clamp(Math.Abs(target.Height - _surface.BodyHeight) / 380, 1, 1.35);
        GrowWindow(target.Width, target.Height);

        IEasingFunction Ease(double distance) => opening ? BounceEasing(_settings.Bounce, distance) : new CubicEase { EasingMode = EasingMode.EaseOut };
        // À l'ouverture la largeur arrive la première : la page se déroule vers le bas au lieu de sortir en colonne étroite.
        var from = _surface.BodyHeight;
        Animate(_surface, IslandSurface.BodyWidthProperty, target.Width, opening ? ms * 0.7 : ms, Ease(target.Width - _surface.BodyWidth));
        Animate(_surface, IslandSurface.BodyHeightProperty, target.Height, ms, Ease(target.Height - from));
        _settledAt = ms < 1 ? DateTime.MinValue : DateTime.UtcNow.AddMilliseconds(ms);
        Animate(_surface, IslandSurface.BodyRadiusProperty, target.Radius, ms, new CubicEase());
        Animate(_surface, IslandSurface.FillOpacityProperty, target.Opacity, ms, null);

        foreach (var part in Hosts)
        {
            var current = part == shown;
            part.IsHitTestVisible = current;
            // L'ancien contenu s'efface d'abord : jamais les deux textes l'un sur l'autre.
            Animate(part, OpacityProperty, current ? 1 : 0, current ? ms * 0.5 : ms * 0.25, null, current ? null : () =>
            {
                if (!ReferenceEquals(part, ShownHost)) part.Visibility = Visibility.Collapsed;
            }, delay: current && part.Opacity < 0.99 ? ms * 0.2 : 0);
        }
        SpinIndicators(IsVisible);
        _shrinkTimer.Stop();
        _shrinkTimer.Interval = TimeSpan.FromMilliseconds(ms + 80);
        _shrinkTimer.Start();
    }

    /// <summary>Disques et visualiseurs : seulement ceux de la rangée visible.</summary>
    private void SpinIndicators(bool shown)
    {
        foreach (var indicator in _indicators) indicator.SetSpinning(shown && _mode == Mode.Collapsed);
        foreach (IslandIndicator indicator in _status.Children) indicator.SetSpinning(shown && _mode == Mode.Open);
    }

    private FrameworkElement? ShownHost => _mode switch { Mode.Open => _openHost, Mode.Activity => _activityHost, Mode.Collapsed => _collapsedHost, _ => null };

    private static void Animate(UIElement element, DependencyProperty property, double to, double ms, IEasingFunction? ease, Action? done = null, double delay = 0)
    {
        if (ms < 1)
        {
            element.BeginAnimation(property, null);
            element.SetValue(property, to);
            done?.Invoke();
            return;
        }
        AnimationTimeline animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
        if (delay > 0)
        {
            // Valeur actuelle tenue pendant l'attente (un simple BeginTime la ferait revenir à sa valeur d'origine).
            var steps = new DoubleAnimationUsingKeyFrames();
            steps.KeyFrames.Add(new LinearDoubleKeyFrame((double)element.GetValue(property), TimeSpan.FromMilliseconds(delay)));
            steps.KeyFrames.Add(new EasingDoubleKeyFrame(to, TimeSpan.FromMilliseconds(delay + ms), ease));
            animation = steps;
        }
        if (done is not null) animation.Completed += (_, _) => done();
        element.BeginAnimation(property, animation);
    }

    /// <summary>Rebond borné à quelques pixels : il est proportionnel à la distance, une grande page dépasserait sinon nettement son contenu.</summary>
    private static IEasingFunction BounceEasing(double bounce, double distance)
    {
        const double MaxOvershoot = 5;
        for (var amplitude = bounce * 0.6; amplitude > 0.02; amplitude *= 0.8)
        {
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amplitude };
            var over = 0.0;
            for (var t = 0.5; t < 1; t += 0.05) over = Math.Max(over, ease.Ease(t) - 1);
            if (over * Math.Abs(distance) <= MaxOvershoot) return ease;
        }
        return new CubicEase { EasingMode = EasingMode.EaseOut };
    }

    /// <summary>Se termine quand aucun dépliage n'est en cours (tout de suite si l'île ne bouge pas).</summary>
    public async Task SettledAsync()
    {
        while (!_closed && _mode == Mode.Open && (_opening || DateTime.UtcNow < _settledAt)) await Task.Delay(30);
    }

    private DateTime _settledAt;
    private bool _opening;

    /// <summary>
    /// Le contenu ouvert a changé de hauteur : la forme suit en douceur, sans rebond. Pendant un dépliage on attend sa fin,
    /// relancer l'animation en route donnerait un à-coup.
    /// </summary>
    private void FollowContent()
    {
        if (_mode != Mode.Open || _opening || _closed || DateTime.UtcNow < _settledAt) return;
        var target = Target(Mode.Open).Height;
        if (Math.Abs(target - _surface.BodyHeight) <= 0.5) return;
        var ms = _host.Config.Theme.AnimationsEnabled ? Math.Min(180, _settings.MorphMs) : 0;
        GrowWindow(_surface.BodyWidth, target);
        Animate(_surface, IslandSurface.BodyHeightProperty, target, ms, new CubicEase { EasingMode = EasingMode.EaseOut });
        _shrinkTimer.Stop();
        _shrinkTimer.Interval = TimeSpan.FromMilliseconds(ms + 80);
        _shrinkTimer.Start();
    }

    /// <summary>Déplie l'île sur la page courante ; <paramref name="focusSearch"/> : prêt à taper si la page contient la recherche.</summary>
    public void Open(bool focusSearch)
    {
        _openTimer.Stop();
        _activityTimer.Stop();
        if (_mode == Mode.Open || _closed) return;
        Guard(() =>
        {
            if (!_settings.RememberPage) _page = 0;
            _outsideSince = null;
            ShowPage(_page, animate: false);
            // Page remplie et mise en page avant de bouger : l'animation part sans image sautée et vers la bonne hauteur.
            _opening = true;
            _mode = Mode.Open;
            _openHost.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!_opening) return;
                _opening = false;
                if (_mode == Mode.Open && !_closed) Guard(() => SetMode(Mode.Open, animate: true), "dépliage");
            });
            _host.ContentChanged();
            _openHost.UpdateLayout();
            if (focusSearch) BeginTyping();
        }, "ouverture");
        UpdateWatch();
    }

    public void Collapse()
    {
        if (_mode != Mode.Open) return;
        IslandUi.ClosePanel();
        EndEdit();
        EndTyping();
        PausePage(true);
        ForgetSearchPages();
        SetMode(Mode.Collapsed, animate: true);
        RefreshIndicators();
        _outsideSince = DateTime.UtcNow;
        _host.ContentChanged();
        UpdateWatch();
    }

    /// <summary>Raccourci clavier : ouvre la page de recherche, prête à taper (ou referme l'île si elle l'est déjà).</summary>
    public void ToggleSearch()
    {
        if (_suspended) return;
        if (_mode == Mode.Open && _typing) { Collapse(); return; }
        var index = _settings.Pages.FindIndex(p => p.Items.Contains("search"));
        if (index < 0) { Log.Warn("Île : aucune page ne contient la recherche."); return; }
        _fullscreen = false;
        UpdateVisibility();
        if (_mode == Mode.Open) ShowPage(index, animate: true);
        else { _page = index; var remember = _settings.RememberPage; OpenAt(index, remember); }
        BeginTyping();
    }

    private void OpenAt(int index, bool remember)
    {
        Open(focusSearch: false);
        if (!remember) ShowPage(index, animate: false);
    }

    /// <summary>Paramètres ouverts sur la page Île : elle reste dépliée pour montrer les réglages en direct.</summary>
    public void SetPreview(bool on)
    {
        if (_preview == on) return;
        _preview = on;
        if (on) Open(focusSearch: false); else Collapse();
    }

    public bool Preview => _preview;

    // ---------- Souris ----------

    private void OnPointerEnter()
    {
        _outsideSince = null;
        if (_mode == Mode.Tucked) SetMode(Mode.Collapsed, animate: true);
        if (_mode == Mode.Open || _settings.OpenMode != IslandSettings.OpenOnHover) return;
        _openTimer.Interval = TimeSpan.FromSeconds(Math.Max(0.01, _settings.OpenDelay));
        _openTimer.Start();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_mode == Mode.Open || !_settings.WheelVolume || _host.System.Volume is not { } volume) return;
        e.Handled = true;
        _openTimer.Stop(); // régler le volume ne doit pas ouvrir l'île
        _host.System.SetVolume(volume + (e.Delta > 0 ? 2 : -2), announce: true);
    }

    private void UpdateWatch()
    {
        var wanted = !_closed && IsVisible && (_mode == Mode.Open || _settings.AutoHide);
        if (wanted == _watch.IsEnabled) return;
        if (wanted) _watch.Start(); else _watch.Stop();
    }

    /// <summary>Repli (ou effacement) une fois la souris sortie depuis assez longtemps. Rien ne bouge pendant un glissé, un menu ou une saisie.</summary>
    private void WatchPointer()
    {
        if (PointerInside() || IslandUi.PanelHovered || Mouse.Captured is not null || _typing || _mode == Mode.Open && (_pinned || _preview || _editing))
        {
            _outsideSince = null;
            return;
        }
        _outsideSince ??= DateTime.UtcNow;
        var outside = (DateTime.UtcNow - _outsideSince.Value).TotalSeconds;
        if (_mode == Mode.Open && outside >= _settings.CloseDelay) Collapse();
        else if (_mode == Mode.Collapsed && _settings.AutoHide && outside >= _settings.AutoHideDelay) SetMode(Mode.Tucked, animate: true);
        else if (_mode == Mode.Tucked && !_settings.AutoHide) SetMode(Mode.Collapsed, animate: true);
    }

    private bool PointerInside()
    {
        if (!IsVisible || PresentationSource.FromVisual(_surface) is null || !GetCursorPos(out var p)) return false;
        var rect = _surface.BodyRect;
        rect.Inflate(5, 5);
        return rect.Contains(_surface.PointFromScreen(new Point(p.X, p.Y)));
    }

    // ---------- Saisie ----------

    /// <summary>La fenêtre ne prend jamais le clavier, sauf pour taper une recherche.</summary>
    private void BeginTyping()
    {
        if (_searchView is not { } view || _mode != Mode.Open || _editing) return;
        AppCatalog.EnsureLoadedAsync().Forget("applications installées");
        _typing = true;
        SetNoActivate(false);
        ConsoleMode.GameWindowTracker.ForceForeground(_hwnd);
        Activate();
        Dispatcher.BeginInvoke(view.FocusBox, DispatcherPriority.Input);
    }

    private void EndTyping()
    {
        if (!_typing) return;
        _typing = false;
        _outsideSince = null;
        SetNoActivate(true);
        PlaceInZOrder();
    }

    private void SetNoActivate(bool on)
    {
        var style = NativeMethods.GetWindowLongPtr(_hwnd, GwlExStyle) | (nint)WsExToolWindow;
        NativeMethods.SetWindowLongPtr(_hwnd, GwlExStyle, on ? style | (nint)WsExNoActivate : style & ~(nint)WsExNoActivate);
    }

    // ---------- Place à l'écran ----------

    /// <summary>Écran débranché, résolution ou mise à l'échelle changée.</summary>
    public void Reposition()
    {
        if (_closed || _hwnd == 0) return;
        _windowWidth = 0;
        SetMode(_mode, animate: false);
        PlaceInZOrder();
    }

    private double _windowHeight;

    /// <summary>Agrandit la fenêtre avant une animation (jamais plus petite que ce qu'elle montre déjà).</summary>
    private void GrowWindow(double width, double height)
    {
        var side = Math.Max(_settings.GlowSize, Notch ? _settings.OuterRadius : 0) + 44; // rebond compris
        var wide = Math.Max(Math.Max(_settings.Width, _collapsedWidth) * _settings.Scale, width) + 2 * side;
        if (wide > _windowWidth) _windowWidth = Math.Ceiling(wide / 2) * 2;
        _windowHeight = Math.Max(_windowHeight, NeededHeight(Math.Max(height, _surface.BodyHeight)));
        SetBounds();
    }

    private double NeededHeight(double body) => Math.Ceiling(TopGap + body + _settings.GlowSize + 8 + body * 0.12 * _settings.Bounce);

    /// <summary>Animation finie : la fenêtre reprend la hauteur juste nécessaire.</summary>
    private void FitWindow()
    {
        if (_closed || _hwnd == 0) return;
        _windowHeight = NeededHeight(_surface.BodyHeight);
        SetBounds();
    }

    private void SetBounds()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var screen = screens.FirstOrDefault(s => s.DeviceName == _settings.Screen) ?? System.Windows.Forms.Screen.PrimaryScreen ?? screens.FirstOrDefault();
        if (screen is null) return;
        var area = screen.Bounds;
        var monitor = MonitorFromPoint(new NativeMethods.POINT { X = area.X + area.Width / 2, Y = area.Y + area.Height / 2 }, 2);
        _dpi = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        _screenHeight = area.Height / _dpi;

        int width = (int)Math.Ceiling(_windowWidth * _dpi), height = (int)Math.Ceiling(Math.Min(_windowHeight, _screenHeight) * _dpi);
        var x = area.X + (area.Width - width) / 2 + (int)Math.Round(_settings.OffsetX * _dpi);
        // L'île ne peut pas sortir de son écran, quel que soit le décalage choisi.
        var body = (int)(_surface.BodyWidth * _dpi);
        x = Math.Clamp(x, area.X - (width - body) / 2, Math.Max(area.X - (width - body) / 2, area.Right - (width + body) / 2));
        var y = area.Y + (Notch ? 0 : (int)Math.Round((_settings.OffsetY - TopGap) * _dpi));
        NativeMethods.SetWindowPos(_hwnd, 0, x, y, width, height, SwpNoActivate | 0x4 /* SWP_NOZORDER */);

        // Contenus centrés dans la fenêtre (en unités WPF, arrondi au pixel compris).
        foreach (var (part, wide) in new[] { (_collapsedHost, _collapsedWidth * _settings.Scale), (_openHost, _settings.Width * _settings.Scale), ((FrameworkElement)_activityHost, _activityHost.DesiredSize.Width) })
            Canvas.SetLeft(part, (width / _dpi - wide) / 2);
    }

    private double _screenHeight = 1080;

    /// <summary>Devant toutes les fenêtres, ou tout au fond comme les widgets.</summary>
    private void PlaceInZOrder()
    {
        if (_hwnd == 0) return;
        if (!_settings.Topmost) NativeMethods.SetWindowPos(_hwnd, HwndNotTopmost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
        NativeMethods.SetWindowPos(_hwnd, _settings.Topmost ? HwndTopmost : HwndBottom, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
    }

    // ---------- Chaque seconde ----------

    private void OnTick()
    {
        if (_countdown.TakeFinished())
        {
            System.Media.SystemSounds.Exclamation.Play();
            ShowActivity("timer", "\uE916", "Minuteur terminé", null, null, seconds: 8);
        }
        var foreground = NativeMethods.GetForegroundWindow();
        var fullscreen = _settings.HideInFullscreen && !_typing && CoversScreen(foreground);
        if (fullscreen != _fullscreen)
        {
            _fullscreen = fullscreen;
            UpdateVisibility();
        }
        if (foreground != _lastForeground)
        {
            _lastForeground = foreground;
            if (foreground != _hwnd) PlaceInZOrder();
        }
        RefreshIndicators();
        if (_mode == Mode.Open) RefreshPage();
    }

    /// <summary>
    /// Vrai plein écran (jeu, vidéo) sur l'écran de l'île. Une fenêtre seulement agrandie n'en est pas un, même sans barre de titre (Spotify) ;
    /// le bureau et les fenêtres d'OXYN non plus.
    /// </summary>
    private bool CoversScreen(nint window) => window != _hwnd && CoversMonitor(window, NativeMethods.MonitorFromWindow(_hwnd, 2));

    /// <summary>Même règle pour un écran quelconque (coins arrondis).</summary>
    internal static bool CoversMonitor(nint window, nint target)
    {
        if (window == 0 || IsZoomed(window)) return false;
        NativeMethods.GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId) return false;
        var name = new StringBuilder(64);
        NativeMethods.GetClassName(window, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow") return false;
        var monitor = NativeMethods.MonitorFromWindow(window, 2);
        if (monitor != target) return false;
        var info = new NativeMethods.MONITORINFO { Size = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info) || !NativeMethods.GetWindowRect(window, out var r)) return false;
        return r.Left <= info.Monitor.Left && r.Top <= info.Monitor.Top && r.Right >= info.Monitor.Right && r.Bottom >= info.Monitor.Bottom;
    }

    /// <summary>Mode console, session verrouillée : l'île s'efface et ne lit plus rien.</summary>
    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        if (suspended) _tick.Stop(); else _tick.Start();
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var show = !_suspended && !_fullscreen;
        if (show == IsVisible || _closed) return;
        if (show)
        {
            Show();
            PlaceInZOrder();
            RefreshIndicators();
        }
        else
        {
            if (!_preview) Collapse();
            Hide();
        }
        SpinIndicators(show);
        UpdateWatch();
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativeMethods.POINT point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
}
