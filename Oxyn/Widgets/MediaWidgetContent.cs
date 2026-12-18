using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Oxyn.Controls;
using Oxyn.Services;
using MediaTimeline = Oxyn.Services.MediaTimeline;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Lecture en cours, en quatre dispositions : « Compact » (petit disque, titre, boutons), « Banner » (grande pochette
/// carrée et grand titre), « Vinyl » (vinyle qui tourne avec la pochette en étiquette) et « Sleeve » (pochette avec le
/// disque qui en sort). Barre de temps au choix, boutons avec ou sans fond, aléatoire et répétition.
/// Les mêmes éléments (textes, boutons) sont replacés d'une disposition à l'autre : leurs réglages restent.
/// </summary>
public sealed class MediaWidgetContent : UserControl, ITickingWidget
{
    // Éléments réutilisés d'une disposition à l'autre (jeux d'icônes, disque et pochettes : voir MediaParts.cs).
    private readonly TextBlock _title, _artist, _album;
    private readonly Button _prev, _play, _next, _stop, _shuffle, _repeat;
    private readonly Path _prevIcon = MediaIcons.NewIcon(), _playIcon = MediaIcons.NewIcon(), _nextIcon = MediaIcons.NewIcon(), _stopIcon = MediaIcons.NewIcon(),
        _shuffleIcon = MediaIcons.NewIcon(), _repeatIcon = MediaIcons.NewIcon();
    private readonly Ellipse _repeatOneDot = new() { Width = 4, Height = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
    private readonly MediaProgressBar _progress = new();
    private readonly List<ImageBrush> _covers = new();

    private MediaIconSet _icons = MediaIcons.Get("Classic");
    private string _layout = "", _progressStyle = "Line", _corners = MediaCoverCorners.Auto;
    private bool _buttonBackground = true, _isPlaying, _spinEnabled = true;
    private MediaTimeline _timeline = MediaTimeline.Empty;
    private ImageSource? _thumbnail;
    private readonly CoverHaloView _halo = new() { Margin = new Thickness(-26), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    private string _source = "", _albumTitle = "";

    // Disque qui tourne pendant la lecture (sans transformation : pochette fixe).
    private readonly SpinDisc _disc = new();

    public event Action? PlayPauseRequested;
    public event Action? NextRequested;
    public event Action? PreviousRequested;
    public event Action? StopSpotifyRequested;
    public event Action? ShuffleRequested;
    public event Action? RepeatRequested;
    public event Action<TimeSpan>? SeekRequested;

    public MediaWidgetContent()
    {
        _title = WidgetUi.Text("track", 13, weight: FontWeights.SemiBold);
        _title.Text = "Aucune lecture en cours";
        _artist = WidgetUi.Text("artist", 11.5, sub: true);
        _artist.Margin = new Thickness(0, 2, 0, 0);
        _album = WidgetUi.Text("album", 11, sub: true);
        _album.Margin = new Thickness(0, 3, 0, 0);

        _prev = IconButton(_prevIcon, "previous", () => PreviousRequested?.Invoke());
        _next = IconButton(_nextIcon, "next", () => NextRequested?.Invoke());
        _stop = IconButton(_stopIcon, "stopSpotify", () => StopSpotifyRequested?.Invoke());
        _stop.ToolTip = "Fermer Spotify";
        ButtonPart.SetWanted(_stop, false);
        _shuffle = IconButton(_shuffleIcon, "shuffle", () => ShuffleRequested?.Invoke());
        _shuffle.ToolTip = "Aléatoire";
        _repeat = IconButton(new Grid { Children = { _repeatIcon, _repeatOneDot } }, "repeat", () => RepeatRequested?.Invoke());
        _repeat.ToolTip = "Répétition";
        _repeatOneDot.SetResourceReference(Shape.FillProperty, "GaugeGradientBrush");
        ButtonPart.SetWanted(_shuffle, false);
        ButtonPart.SetWanted(_repeat, false);

        _play = new Button { Cursor = System.Windows.Input.Cursors.Hand, Content = _playIcon, Template = MediaIcons.PlayTemplate() };
        _play.Click += (_, _) => PlayPauseRequested?.Invoke();
        ButtonPart.SetKey(_play, "play");

        _progress.SeekRequested += ratio =>
        {
            if (_timeline.CanSeek && _timeline.Duration > TimeSpan.Zero) SeekRequested?.Invoke(_timeline.Duration * ratio);
        };

        AddHandler(ButtonPart.IconBrushChangedEvent, new RoutedEventHandler((_, _) => ApplyIcons()));
        Loaded += (_, _) =>
        {
            SessionActivity.PausedChanged += OnSessionPaused;
            UpdateSpin();
        };
        Unloaded += (_, _) =>
        {
            SessionActivity.PausedChanged -= OnSessionPaused;
            StopSpin();
        };
        SetResourceReference(AnimationScaleProperty, "AnimationScale");

        ApplySettings("Classic", "Compact", "Line", true);
    }

    /// <summary>Échelle d'animation du thème effectif (ressource AnimationScale) : 0 = animations désactivées.</summary>
    public static readonly DependencyProperty AnimationScaleProperty = DependencyProperty.Register(
        nameof(AnimationScale), typeof(double), typeof(MediaWidgetContent),
        new PropertyMetadata(1.0, (d, _) => ((MediaWidgetContent)d).UpdateSpin()));

    public double AnimationScale { get => (double)GetValue(AnimationScaleProperty); set => SetValue(AnimationScaleProperty, value); }

    // ---------- Réglages ----------

    /// <summary>Jeu d'icônes, disposition, barre de temps et fond des boutons (apparence du module, bureau ou Switch).</summary>
    public void ApplySettings(string? iconSet, string? layout, string? progress, bool buttonBackground, bool spin = true, string? coverCorners = null)
    {
        _icons = MediaIcons.Get(iconSet);
        _buttonBackground = buttonBackground;
        var newLayout = layout is "Banner" or "Vinyl" or "Sleeve" ? layout : "Compact";
        var newProgress = progress is "None" or "Thick" or "Segments" ? progress : "Line";
        var newCorners = MediaCoverCorners.Normalize(coverCorners);
        _spinEnabled = spin;
        if (newLayout != _layout || newProgress != _progressStyle || newCorners != _corners)
        {
            _layout = newLayout;
            _progressStyle = newProgress;
            _corners = newCorners;
            _progress.SetStyle(newProgress);
            BuildLayout();
        }
        UpdateSpin();
        ApplyButtonBackgrounds();
        ApplyIcons();
        ApplyExtraButtons();
    }

    /// <summary>Réglages « media.* » d'une apparence (bureau ou Switch).</summary>
    public void ApplyLook(MediaLook look) => ApplySettings(look.IconSet, look.Layout, look.Progress, look.ButtonBackground, look.Spin, look.CoverCorners);

    // ---------- Données ----------

    public void Update(NowPlayingInfo info)
    {
        _title.Text = info.HasSession ? info.Title : "Aucune lecture en cours";
        _artist.Text = info.HasSession ? info.Subtitle : "Appuyer sur lecture pour ouvrir Spotify";
        _albumTitle = info.Album;
        _source = info.Source;
        UpdateAlbumLine();

        _thumbnail = info.Thumbnail;
        foreach (var brush in _covers) brush.ImageSource = _thumbnail;
        _halo.HaloColor = CoverColor.Dominant(info.Thumbnail); // halo de la couleur dominante (mis en cache par pochette)
        var playingChanged = _isPlaying != info.IsPlaying;
        _isPlaying = info.IsPlaying;
        if (playingChanged)
        {
            ApplyIcons();
            UpdateSpin();
        }
        // Wanted plutôt que Visibility : le bouton peut aussi être masqué par l'utilisateur (onglet Boutons).
        ButtonPart.SetWanted(_stop, info.IsSpotify);
    }

    public void SetTimeline(MediaTimeline timeline)
    {
        _timeline = timeline;
        ApplyExtraButtons();
        Tick(DateTime.Now);
    }

    /// <summary>Chaque seconde : la position avance entre deux mesures de la source.</summary>
    public void Tick(DateTime now)
    {
        if (_progressStyle == "None") return;
        _progress.SetProgress(_timeline.PositionAt(now), _timeline.Duration);
    }

    private void UpdateAlbumLine()
    {
        var parts = new[] { _albumTitle, _source }.Where(p => !string.IsNullOrWhiteSpace(p));
        _album.Text = string.Join(" · ", parts);
        _album.Visibility = _album.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Dispositions ----------

    private void BuildLayout()
    {
        _disc.Attach(null, 6);
        _covers.Clear();
        foreach (var element in new FrameworkElement[] { _title, _artist, _album, _prev, _play, _next, _stop, _shuffle, _repeat, _progress })
            Detach(element);

        var showProgress = _progressStyle != "None";
        _progress.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
        Movable.SetKey(_progress, "progress");

        switch (_layout)
        {
            case "Banner": BuildBanner(); break;
            case "Vinyl": BuildVinyl(); break;
            case "Sleeve": BuildSleeve(); break;
            default: BuildCompact(); break;
        }
        foreach (var brush in _covers) brush.ImageSource = _thumbnail;
        // Halo derrière toute la disposition (visible seulement si le style du module l'active).
        var inner = Content;
        Content = null;
        // Le halo appartient encore à la grille de la disposition précédente : on l'en détache avant de le reposer,
        // sinon WPF refuse (« déjà l'enfant logique d'un autre élément ») et le module disparaît au 2e passage.
        if (_halo.Parent is Panel previous) previous.Children.Remove(_halo);
        Content = new Grid { Children = { _halo, (UIElement)inner } };
        UpdateAlbumLine();
        Tick(DateTime.Now);
        UpdateSpin();
        // Les éléments déplaçables ont changé de place : la carte les recherche à nouveau.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => RaiseEvent(new RoutedEventArgs(Movable.ElementsChangedEvent)));
    }

    private void BuildCompact()
    {
        Width = 230;
        SetTextSizes(13, 11.5, 11);
        _album.Visibility = Visibility.Collapsed;
        var disc = RoundDisc(56);
        Movable.SetKey(disc, "disc");
        disc.Margin = new Thickness(0, 0, 12, 0);
        var track = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = 150, Children = { _title, _artist } };
        Movable.SetKey(track, "track");
        _progress.Margin = new Thickness(0, 12, 0, 0);
        var controls = Controls(14, 20, 34);
        controls.Margin = new Thickness(0, 12, 0, 0);
        Content = new StackPanel
        {
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { disc, track } }, _progress, controls }
        };
    }

    private void BuildBanner()
    {
        Width = 540;
        SetTextSizes(28, 15, 12);
        var cover = SquareCover(140, 12);
        Movable.SetKey(cover, "disc");
        var track = new StackPanel { Children = { _title, _artist, _album } };
        Movable.SetKey(track, "track");
        _title.FontWeight = FontWeights.Bold;
        _progress.Margin = new Thickness(0, 14, 0, 0);
        var controls = Controls(18, 28, 42);
        controls.Margin = new Thickness(0, 10, 0, 0);
        var right = new StackPanel { Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { track, _progress, controls } };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(right, 1);
        grid.Children.Add(cover);
        grid.Children.Add(right);
        Content = grid;
    }

    private void BuildVinyl()
    {
        Width = 520;
        SetTextSizes(30, 17, 12);
        var vinyl = Vinyl(176);
        Movable.SetKey(vinyl, "disc");
        var track = new StackPanel { Children = { _title, _artist, _album } };
        Movable.SetKey(track, "track");
        _title.FontWeight = FontWeights.Bold;
        _artist.FontWeight = FontWeights.SemiBold;
        _progress.Margin = new Thickness(0, 14, 0, 0);
        var controls = Controls(18, 28, 42);
        controls.Margin = new Thickness(0, 10, 0, 0);
        var right = new StackPanel { Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { track, _progress, controls } };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(right, 1);
        grid.Children.Add(vinyl);
        grid.Children.Add(right);
        Content = grid;
        _disc.Seconds = 8;
    }

    private void BuildSleeve()
    {
        Width = 280;
        SetTextSizes(19, 13, 11);
        // Le disque sort de la pochette vers la droite.
        var art = Sleeve(150, 140, 92, 4);
        art.Width = 240;
        Movable.SetKey(art, "disc");
        var track = new StackPanel { Margin = new Thickness(0, 12, 0, 0), Children = { _title, _artist } };
        Movable.SetKey(track, "track");
        _title.FontWeight = FontWeights.Bold;
        _progress.Margin = new Thickness(0, 10, 0, 0);
        var controls = Controls(14, 24, 38);
        controls.Margin = new Thickness(0, 8, 0, 0);
        Content = new StackPanel { Children = { art, track, _progress, controls } };
        _disc.Seconds = 8;
    }

    private void SetTextSizes(double title, double artist, double album)
    {
        _title.FontSize = title;
        _title.FontWeight = FontWeights.SemiBold;
        _artist.FontSize = artist;
        _artist.FontWeight = FontWeights.Normal;
        _album.FontSize = album;
    }

    /// <summary>Rangée de boutons : [aléatoire] précédent, lecture, suivant [répétition] [fermer Spotify].</summary>
    private StackPanel Controls(double gap, double size, double playSize)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        Movable.SetKey(row, "controls");
        foreach (var b in new[] { _shuffle, _prev, _play, _next, _repeat, _stop })
        {
            var isPlay = b == _play;
            b.Width = b.Height = isPlay ? playSize : size;
            b.Margin = new Thickness(row.Children.Count == 0 ? 0 : gap, 0, 0, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(b);
        }
        var iconSize = Math.Round(size * 0.55);
        foreach (var icon in new[] { _prevIcon, _nextIcon, _shuffleIcon, _repeatIcon }) icon.Width = icon.Height = iconSize;
        _stopIcon.Width = _stopIcon.Height = Math.Round(size * 0.5);
        _playIcon.Width = _playIcon.Height = Math.Round(playSize * 0.38);
        return row;
    }

    // ---------- Pochettes ----------

    private ImageBrush CoverBrush()
    {
        var brush = new ImageBrush { Stretch = Stretch.UniformToFill };
        _covers.Add(brush);
        return brush;
    }

    private FrameworkElement RoundDisc(double size)
    {
        var element = MediaCovers.RoundDisc(size, CoverBrush, out var spin);
        _disc.Attach(spin, 6);
        return element;
    }

    /// <summary>Pochette carrée : arrondi de la disposition (<paramref name="radius"/>), sauf si le réglage « Arrondi de la pochette » en impose un autre.</summary>
    private Border SquareCover(double size, double radius)
        => MediaCovers.SquareCover(size, MediaCoverCorners.RadiusOf(_corners, size, radius), CoverBrush);

    private FrameworkElement Vinyl(double size)
    {
        var element = MediaCovers.Vinyl(size, CoverBrush, out var spin);
        _disc.Attach(spin, 8);
        return element;
    }

    private FrameworkElement Sleeve(double coverSize, double vinylSize, double vinylOffset, double radius)
    {
        var element = MediaCovers.Sleeve(coverSize, vinylSize, vinylOffset, MediaCoverCorners.RadiusOf(_corners, coverSize, radius), CoverBrush, out var spin);
        _disc.Attach(spin, 8);
        return element;
    }

    // ---------- Rotation ----------

    private void UpdateSpin()
        => _disc.Update(_spinEnabled && _isPlaying && AnimationScale > 0 && IsLoaded && !SessionActivity.IsPaused);

    /// <summary>Session verrouillée ou PC en veille : le disque s'arrête (et reprend à son angle).</summary>
    private void OnSessionPaused(bool paused) => UpdateSpin();

    private void StopSpin() => _disc.Stop();

    // ---------- Boutons ----------

    private static Button IconButton(UIElement content, string key, Action click)
    {
        var button = new Button { Content = content, Padding = new Thickness(0) };
        button.SetResourceReference(StyleProperty, "IconButtonStyle");
        button.Click += (_, _) => click();
        ButtonPart.SetKey(button, key);
        return button;
    }

    private void ApplyButtonBackgrounds()
    {
        foreach (var b in new[] { _prev, _next, _stop, _shuffle, _repeat })
        {
            if (_buttonBackground)
            {
                b.ClearValue(BackgroundProperty);
                b.ClearValue(BorderThicknessProperty);
            }
            else
            {
                b.Background = Brushes.Transparent;
                b.BorderThickness = new Thickness(0);
            }
        }
    }

    /// <summary>Aléatoire et répétition : affichés hors disposition Compact, si l'application les permet ; allumés quand actifs.</summary>
    private void ApplyExtraButtons()
    {
        var big = _layout != "Compact";
        ButtonPart.SetWanted(_shuffle, big && _timeline.CanShuffle);
        ButtonPart.SetWanted(_repeat, big && _timeline.CanRepeat);
        MediaIcons.StyleIcon(_shuffleIcon, _icons, MediaIcons.ShuffleIcon, _timeline.Shuffle ? MediaIcons.AccentKey(_shuffle) : "SubTextBrush", filled: false);
        MediaIcons.StyleIcon(_repeatIcon, _icons, MediaIcons.RepeatIcon, _timeline.Repeat > 0 ? MediaIcons.AccentKey(_repeat) : "SubTextBrush", filled: false);
        _repeatOneDot.Visibility = _timeline.Repeat == 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyIcons()
    {
        MediaIcons.ApplyTransport(_icons, _buttonBackground, _isPlaying, _prev, _prevIcon, _play, _playIcon, _next, _nextIcon);
        MediaIcons.StyleIcon(_stopIcon, _icons, _icons.Stop, _icons.Neon ? MediaIcons.AccentKey(_stop) : "TextBrush", _icons.PlayFilled);
    }

    private static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel: panel.Children.Remove(element); break;
            case ContentControl control: control.Content = null; break;
            case Decorator decorator: decorator.Child = null; break;
        }
    }
}
