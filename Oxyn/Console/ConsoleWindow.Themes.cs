using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Oxyn.ConsoleMode;

// Interface TV : thèmes (aperçu, bande de vignettes) et effets glitch.
public partial class ConsoleWindow
{
    // ---------- Thème ----------

    /// <summary>Suspend (fenêtre masquée pendant un jeu) ou reprend l'ambiance animée : plus d'animation infinie en arrière-plan.</summary>
    private void SetAmbientSuspended(bool suspended)
    {
        if (suspended == _ambientSuspended) return;
        _ambientSuspended = suspended;
        if (suspended) AmbientCanvas.Children.Clear();
        else ConsoleAmbientLayer.Build(AmbientCanvas, _theme);
    }

    /// <summary>Applique un thème à toute l'interface (couleurs, coins, police, décor animé).</summary>
    private void ApplyTheme(ConsoleTheme t, bool rebuild = true)
    {
        t = ConsoleThemes.Resolve(t.Id, _options.Colors); // couleurs propres de l'utilisateur par-dessus le thème choisi
        _theme = t;
        var bg = t.Bg;
        Background = t.Brush(bg);
        FontFamily = new FontFamily(t.Font);
        BaseBg.Fill = new RadialGradientBrush(t.Bg2, t.Bg) { Center = new Point(0.75, 0.3), GradientOrigin = new Point(0.75, 0.3), RadiusX = 0.9, RadiusY = 0.9 };
        var h = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        h.GradientStops.Add(new GradientStop(t.WithAlpha(bg, 0xF0), 0));
        h.GradientStops.Add(new GradientStop(t.WithAlpha(bg, 0xB0), 0.45));
        h.GradientStops.Add(new GradientStop(t.WithAlpha(bg, 0x30), 1));
        ShadeH.Fill = h;
        var v = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        v.GradientStops.Add(new GradientStop(t.WithAlpha(bg, 0x90), 0));
        v.GradientStops.Add(new GradientStop(t.WithAlpha(bg, 0x00), 0.25));
        v.GradientStops.Add(new GradientStop(t.WithAlpha(bg, 0x00), 0.5));
        v.GradientStops.Add(new GradientStop(t.WithAlpha(bg, 0xE6), 1));
        ShadeV.Fill = v;
        if (_ambientSuspended) AmbientCanvas.Children.Clear();   // masquée : reconstruite au retour
        else ConsoleAmbientLayer.Build(AmbientCanvas, t);
        UpdateBackgroundGlitch();
        if (_sounds != null) _sounds.Cyber = t.Glitch;   // bruitages cyberpunk avec le thème Néon glitch

        ClockText.Foreground = TextBrush;
        TitleText.Foreground = TextBrush;
        DescriptionText.Foreground = t.Brush(t.WithAlpha(t.Text, 0xD8));
        InfoText.Foreground = SubBrush;
        EmptyText.Foreground = TextBrush;
        PlatformBadge.Background = t.Brush(t.WithAlpha(t.Accent, 0x33));
        PlatformBadge.BorderBrush = t.Brush(t.Accent);
        PlatformText.Foreground = TextBrush;
        PlayButton.CornerRadius = InfoButton.CornerRadius = QuitButton.CornerRadius = new CornerRadius(Math.Max(6, t.Corner));
        QuitGlyph.Foreground = QuitText.Foreground = TextBrush;
        PlayText.Foreground = PlayGlyph.Foreground = t.Brush(t.OnAccent);
        InfoGlyph.Foreground = InfoLabel.Foreground = TextBrush;
        InfoCard.Background = t.Brush(t.Panel);
        InfoCard.BorderBrush = t.Brush(t.WithAlpha(t.Text, 0x30));
        InfoCard.CornerRadius = new CornerRadius(t.Corner + 4);
        InfoPanel.Background = t.Brush(t.WithAlpha(bg, 0xE6));
        InfoTitle.Foreground = TextBrush;
        InfoMeta.Foreground = SubBrush;
        InfoDescription.Foreground = TextBrush;
        Toast.Background = t.Brush(t.WithAlpha(t.Panel, 0xF0));
        VolumeOsd.Background = t.Brush(t.WithAlpha(t.Panel, 0xF0));
        VolumeGlyph.Foreground = VolumeText.Foreground = TextBrush;
        VolumeTrack.Background = t.Brush(t.WithAlpha(t.Text, 0x30));
        VolumeFill.Background = t.Brush(t.Accent);
        Toast.BorderBrush = t.Brush(t.Accent);
        ToastText.Foreground = TextBrush;
        LoadingLayer.Background = t.Brush(bg);
        LoadingVignette.Fill = new RadialGradientBrush(t.WithAlpha(bg, 0x60), bg) { RadiusX = 0.75, RadiusY = 0.75 };
        LoadingTitle.Foreground = TextBrush;
        LoadingText.Foreground = SubBrush;
        LoadingSpinner.Stroke = t.Brush(t.Accent);
        // Noir profond et opaque derrière le panneau, avec un court fondu sur le bord haut.
        ThemeShade.Fill = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0x00, 0, 0, 0), 0), new(Color.FromArgb(0xFF, 0, 0, 0), 0.1), new(Color.FromArgb(0xFF, 0, 0, 0), 1),
        }, 90);
        ThemeHeader.Foreground = TextBrush;
        ThemeHint.Foreground = SubBrush;
        RenderCoversToggle();

        if (!rebuild) return;
        var keep = _sel < _view.Count ? _view[_sel].Id : null;
        BuildView(keep);
        RefreshControllers();
        if (_themeOpen) RenderThemeStrip();
    }

    private void OpenThemes()
    {
        if (_playing || _infoOpen) return;
        _themeOpen = true;
        Feedback(UiSound.Open);
        _themeBefore = _theme.Id;
        _themeIndex = ConsoleThemes.IndexOf(_theme.Id);
        ThemePanel.Visibility = Visibility.Visible;
        ThemePanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        RenderThemeStrip();
        RenderHints();
    }

    private void CloseThemes(bool keep)
    {
        _themeOpen = false;
        Feedback(keep ? UiSound.Select : UiSound.Back);
        ThemePanel.Visibility = Visibility.Collapsed;
        if (keep) ThemeChosen?.Invoke(_theme.Id);
        else if (_theme.Id != _themeBefore) ApplyTheme(ConsoleThemes.Find(_themeBefore));
        RenderHints();
    }

    private void CoversToggle_Click(object sender, MouseButtonEventArgs e)
    {
        if (_themeOpen) ToggleCovers3D();
    }

    /// <summary>Interrupteur « Jaquettes 3D » du panneau des thèmes, aux couleurs du thème affiché.</summary>
    private void RenderCoversToggle()
    {
        CoversToggle.Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x0A, 0x0C, 0x12));
        CoversToggle.BorderBrush = new SolidColorBrush(Soft(0x90));
        CoversToggle.BorderThickness = new Thickness(1.5);
        CoversToggleLabel.Foreground = TextBrush;
        CoversToggleLabel.Text = _covers3D ? "Jaquettes 3D : activées" : "Jaquettes 3D : désactivées";
        CoversToggleKey.BorderBrush = TextBrush;
        CoversToggleKeyText.Foreground = TextBrush;
        CoversToggleTrack.Background = _covers3D ? new SolidColorBrush(Accent) : new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF));
        CoversToggleThumb.HorizontalAlignment = _covers3D ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Left;
    }

    /// <summary>Bascule jaquettes 3D (étagère) / jaquettes plates, pour tous les thèmes ; enregistré tout de suite.</summary>
    private void ToggleCovers3D()
    {
        _covers3D = !_covers3D;
        Feedback(UiSound.Select);
        var keep = _sel < _view.Count ? _view[_sel].Id : null;
        BuildView(keep);
        if (keep == null) { _sel = _view.Count; Layout(false); UpdateSelection(false); }
        RenderHints();
        RenderCoversToggle();
        Covers3DChanged?.Invoke(_covers3D);
    }

    private void PreviewTheme(int delta)
    {
        var n = ConsoleThemes.All.Count;
        _themeIndex = ((_themeIndex + delta) % n + n) % n;
        Feedback(UiSound.Move);
        ApplyTheme(ConsoleThemes.All[_themeIndex]);
    }

    /// <summary>Vignettes des thèmes : fond, couleur d'accent et décor du thème, nom et époque.</summary>
    private void RenderThemeStrip()
    {
        ThemeStrip.Children.Clear();
        for (var i = 0; i < ConsoleThemes.All.Count; i++)
        {
            var t = ConsoleThemes.All[i];
            var on = i == _themeIndex;
            var idx = i;
            var card = ThemeCard(t, 150, 96);
            var host = new StackPanel { Width = 168, Margin = new Thickness(0, 0, 14, 0), Cursor = System.Windows.Input.Cursors.Hand };
            var frame = new Border
            {
                Child = card, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(4), Padding = new Thickness(2),
                BorderBrush = on ? _theme.Brush(_theme.Accent) : Brushes.Transparent,
                Effect = on ? new DropShadowEffect { Color = _theme.Accent, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.8 } : null,
            };
            host.Children.Add(frame);
            host.Children.Add(new TextBlock { Text = t.Name, Foreground = on ? TextBrush : SubBrush, FontSize = 21, FontWeight = on ? FontWeights.Bold : FontWeights.Normal, Margin = new Thickness(4, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            host.Children.Add(new TextBlock { Text = t.Era, Foreground = SubBrush, FontSize = 15, Margin = new Thickness(4, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Opacity = on ? 1 : 0.7 });
            host.MouseLeftButtonUp += (_, _) => { if (idx == _themeIndex) CloseThemes(true); else PreviewTheme(idx - _themeIndex); };
            ThemeStrip.Children.Add(host);
        }
        // 20 thèmes ne tiennent pas sur l'écran : la bande glisse pour garder le thème choisi vers le milieu.
        const double cardStep = 182;
        var maxShift = Math.Max(0, ConsoleThemes.All.Count * cardStep - 1720);
        var shift = Math.Clamp(_themeIndex * cardStep - 760, 0, maxShift);
        ThemeStripShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-shift, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>Petite vignette d'un thème (réutilisable : Paramètres).</summary>
    public static FrameworkElement ThemeCard(ConsoleTheme t, double w, double h)
    {
        var g = new Grid { Width = w, Height = h, ClipToBounds = true };
        g.Children.Add(new Rectangle { Fill = new RadialGradientBrush(t.Bg2, t.Bg) { Center = new Point(0.75, 0.3), GradientOrigin = new Point(0.75, 0.3), RadiusX = 0.9, RadiusY = 0.9 }, RadiusX = 8, RadiusY = 8 });
        var amb = new Canvas { Width = 1920, Height = 1080, ClipToBounds = true };
        ConsoleAmbientLayer.Build(amb, t);
        g.Children.Add(new Viewbox { Stretch = Stretch.UniformToFill, Child = amb });
        var tiles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = System.Windows.VerticalAlignment.Top, Margin = new Thickness(w * 0.08, h * 0.16, 0, 0) };
        for (var i = 0; i < 4; i++)
            tiles.Children.Add(new Border
            {
                Width = i == 0 ? w * 0.2 : w * 0.15, Height = i == 0 ? h * 0.46 : h * 0.36, Margin = new Thickness(0, 0, w * 0.035, 0),
                CornerRadius = new CornerRadius(Math.Min(6, t.Corner / 3)), VerticalAlignment = System.Windows.VerticalAlignment.Center,
                Background = new SolidColorBrush(i == 0 ? t.Accent : t.Panel),
                BorderBrush = new SolidColorBrush(t.WithAlpha(t.Text, 0x40)), BorderThickness = new Thickness(i == 0 ? 0 : 1),
            });
        g.Children.Add(tiles);
        g.Children.Add(new Border
        {
            Width = w * 0.3, Height = h * 0.13, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(t.Accent),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left, VerticalAlignment = System.Windows.VerticalAlignment.Bottom, Margin = new Thickness(w * 0.08, 0, 0, h * 0.12),
        });
        g.Children.Add(new Border
        {
            Width = w * 0.45, Height = h * 0.06, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(t.WithAlpha(t.Text, 0xB0)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left, VerticalAlignment = System.Windows.VerticalAlignment.Bottom, Margin = new Thickness(w * 0.08, 0, 0, h * 0.32),
        });
        return new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = g };
    }

    private readonly Random _glitchRnd = new();
    private DispatcherTimer? _bgGlitchTimer;

    /// <summary>Thème « Néon glitch » : le fond saute de temps en temps (toutes les 2 à 6 s, au hasard).</summary>
    private void UpdateBackgroundGlitch()
    {
        if (!_theme.Glitch)
        {
            _bgGlitchTimer?.Stop();
            BgGlitchLayer.Children.Clear();
            return;
        }
        if (_bgGlitchTimer == null)
        {
            _bgGlitchTimer = new DispatcherTimer();
            _bgGlitchTimer.Tick += (_, _) =>
            {
                _bgGlitchTimer!.Interval = TimeSpan.FromMilliseconds(2000 + _glitchRnd.Next(4000));
                if (!_closed && IsVisible && !_playing && _theme.Glitch) BackgroundGlitch();
            };
        }
        _bgGlitchTimer.Interval = TimeSpan.FromMilliseconds(1500 + _glitchRnd.Next(2000));
        _bgGlitchTimer.Start();
    }

    /// <summary>
    /// Saut de signal : quelques tranches horizontales de l'image de fond, décalées à gauche ou à droite pendant
    /// 60 à 180 ms, avec un voile magenta / cyan, puis le fond tremble légèrement.
    /// </summary>
    private void BackgroundGlitch()
    {
        var w = BgGlitchLayer.ActualWidth;
        var h = BgGlitchLayer.ActualHeight;
        if (w < 10 || h < 10) return;
        var hero = HeroA.Opacity >= HeroB.Opacity ? HeroA : HeroB;
        var cyan = Color.FromRgb(0x05, 0xD9, 0xE8);
        BgGlitchLayer.Children.Clear();
        var slices = 3 + _glitchRnd.Next(5);
        for (var i = 0; i < slices; i++)
        {
            var top = _glitchRnd.NextDouble() * h;
            var height = h * (0.01 + _glitchRnd.NextDouble() * 0.09);
            var shift = (_glitchRnd.NextDouble() - 0.5) * w * 0.12;
            var band = new Grid { Clip = new RectangleGeometry(new Rect(0, top, w, height)) };
            if (hero.Source != null && hero.Opacity > 0.05)
                band.Children.Add(new System.Windows.Controls.Image { Source = hero.Source, Stretch = Stretch.UniformToFill, Opacity = hero.Opacity });
            else
                band.Children.Add(new System.Windows.Shapes.Rectangle { Fill = BaseBg.Fill });
            var tint = i % 2 == 0 ? _theme.Accent : cyan;
            band.Children.Add(new System.Windows.Shapes.Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x38, tint.R, tint.G, tint.B)) });
            band.RenderTransform = new TranslateTransform(shift, 0);
            var life = 60 + _glitchRnd.Next(120);
            var f = new DoubleAnimationUsingKeyFrames();
            f.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            f.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(life / 2))));
            f.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(life * 3 / 4))));
            f.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(life))));
            band.BeginAnimation(OpacityProperty, f);
            BgGlitchLayer.Children.Add(band);
        }
        // Petit tremblement de l'image entière.
        var jitter = new DoubleAnimationUsingKeyFrames();
        foreach (var (ms, x) in new[] { (0, -8.0), (40, 6.0), (80, -3.0), (120, 0.0) })
            jitter.KeyFrames.Add(new DiscreteDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        if (hero.RenderTransform is not TranslateTransform ht) hero.RenderTransform = ht = new TranslateTransform();
        ht.BeginAnimation(TranslateTransform.XProperty, jitter);
    }

    /// <summary>
    /// Thème « Néon glitch » : au changement de jeu, le détail et le fond tremblent, des barres colorées décalées
    /// traversent l'écran et le titre se dédouble en cyan / magenta pendant ~250 ms.
    /// </summary>
    private void GlitchBurst()
    {
        var cyan = Color.FromRgb(0x05, 0xD9, 0xE8);
        // Tremblement horizontal saccadé (images clés discrètes).
        DoubleAnimationUsingKeyFrames Jitter(double amp)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            var offsets = new[] { -amp, amp * 0.7, -amp * 0.4, amp * 0.25, 0 };
            for (var i = 0; i < offsets.Length; i++)
                a.KeyFrames.Add(new DiscreteDoubleKeyFrame(offsets[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 45))));
            return a;
        }
        DetailShift.BeginAnimation(TranslateTransform.XProperty, Jitter(14));
        foreach (var hero in new[] { HeroA, HeroB })
        {
            if (hero.RenderTransform is not TranslateTransform ht) hero.RenderTransform = ht = new TranslateTransform();
            ht.BeginAnimation(TranslateTransform.XProperty, Jitter(24));
        }
        // Titre dédoublé (aberration chromatique).
        TitleText.Effect = new DropShadowEffect { Color = cyan, ShadowDepth = 5, Direction = 0, BlurRadius = 0, Opacity = 0.9 };
        LogoImage.Effect = new DropShadowEffect { Color = _theme.Accent, ShadowDepth = 6, Direction = 180, BlurRadius = 0, Opacity = 0.9 };
        var clear = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        clear.Tick += (_, _) => { clear.Stop(); TitleText.Effect = null; LogoImage.Effect = null; };
        clear.Start();
        // Barres décalées.
        GlitchLayer.Children.Clear();
        for (var i = 0; i < 9; i++)
        {
            var bar = new System.Windows.Shapes.Rectangle
            {
                Width = 120 + _glitchRnd.NextDouble() * 900, Height = 3 + _glitchRnd.NextDouble() * 26,
                Fill = new SolidColorBrush(Color.FromArgb((byte)(0x60 + _glitchRnd.Next(0x80)), i % 3 == 0 ? cyan.R : _theme.Accent.R,
                    i % 3 == 0 ? cyan.G : _theme.Accent.G, i % 3 == 0 ? cyan.B : _theme.Accent.B)),
            };
            Canvas.SetLeft(bar, _glitchRnd.NextDouble() * 1700);
            Canvas.SetTop(bar, _glitchRnd.NextDouble() * 1060);
            var start = _glitchRnd.Next(0, 120);
            var f = new DoubleAnimationUsingKeyFrames();
            f.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            f.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(start))));
            f.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(start + 50 + _glitchRnd.Next(90)))));
            bar.BeginAnimation(OpacityProperty, f);
            GlitchLayer.Children.Add(bar);
        }
    }
}
