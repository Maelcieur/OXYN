using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Oxyn.Widgets;

/// <summary>
/// Disque de la Lune dans l'un de trois styles : photo (carte couleur LROC de la NASA projetée en disque, Assets/Moon/moon.png, affichage d'origine),
/// dessin (aplats) ou réaliste (mers, cratères et rayons dessinés en code, sans image). Dans tous les cas : léger assombrissement du bord,
/// ombre de la phase (terminateur elliptique) avec un faible clair de Terre, et halo réglable. Quand la phase change beaucoup d'un coup
/// (premier affichage, reprise après une longue veille), le disque avance jusqu'à la nouvelle phase au lieu de sauter.
/// </summary>
public sealed class MoonView : PhasedElement
{
    public static readonly DependencyProperty AgeProperty = DependencyProperty.Register(nameof(Age), typeof(double), typeof(MoonView),
        new FrameworkPropertyMetadata(MoonPhase.SynodicMonth / 2, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SouthernProperty = DependencyProperty.Register(nameof(Southern), typeof(bool), typeof(MoonView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StyleIdProperty = DependencyProperty.Register(nameof(StyleId), typeof(string), typeof(MoonView),
        new FrameworkPropertyMetadata(MoonStyles.Photo, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HaloProperty = DependencyProperty.Register(nameof(Halo), typeof(bool), typeof(MoonView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HaloSizeProperty = DependencyProperty.Register(nameof(HaloSize), typeof(double), typeof(MoonView),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HaloOpacityProperty = DependencyProperty.Register(nameof(HaloOpacity), typeof(double), typeof(MoonView),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Âge de la Lune en jours (peut dépasser un mois pendant une transition : le dessin le ramène dans le cycle).</summary>
    public double Age { get => (double)GetValue(AgeProperty); set => SetValue(AgeProperty, value); }

    /// <summary>Vue depuis l'hémisphère sud : image retournée.</summary>
    public bool Southern { get => (bool)GetValue(SouthernProperty); set => SetValue(SouthernProperty, value); }

    /// <summary>Style du disque (voir <see cref="MoonStyles"/>).</summary>
    public string StyleId { get => (string)GetValue(StyleIdProperty); set => SetValue(StyleIdProperty, MoonStyles.Normalize(value)); }

    /// <summary>Halo lumineux autour du disque.</summary>
    public bool Halo { get => (bool)GetValue(HaloProperty); set => SetValue(HaloProperty, value); }

    /// <summary>Étendue du halo : 1 = affichage d'origine. Au-delà de 1, le disque garde sa taille et l'élément s'agrandit autour (voir <see cref="Diameter"/>).</summary>
    public double HaloSize { get => (double)GetValue(HaloSizeProperty); set => SetValue(HaloSizeProperty, value); }

    /// <summary>Intensité du halo : 1 = affichage d'origine.</summary>
    public double HaloOpacity { get => (double)GetValue(HaloOpacityProperty); set => SetValue(HaloOpacityProperty, value); }

    /// <summary>Vrai pendant que le disque avance vers une nouvelle phase.</summary>
    public bool IsTransitioning { get; private set; }

    private double _target = double.NaN;
    private bool _introDone;
    private double _transitionTarget = double.NaN;

    protected override double CycleSeconds => 0;

    /// <summary>Taille de l'élément pour un disque de <paramref name="disk"/> pixels : le halo étendu déborde du disque, il lui faut de la place.</summary>
    public static double Diameter(double disk, double haloSize) => disk * Math.Max(1, haloSize);

    /// <summary>Première apparition à l'écran : le disque avance de la nouvelle lune jusqu'à la phase du jour.</summary>
    protected override void OnShown()
    {
        if (_introDone) return;
        _introDone = true;
        if (CanAnimate && !double.IsNaN(_target)) StartTransition(0, Norm(_target));
    }

    /// <summary>Montre l'âge voulu : posé tout de suite, ou avec une transition si la phase est très différente de celle affichée.</summary>
    public void ShowAge(double age)
    {
        _target = age;
        if (IsTransitioning && Math.Abs(_transitionTarget - Norm(age)) < MoonModel.TransitionThreshold) return;
        var current = Norm(Age);
        if (_introDone && CanAnimate && MoonModel.NeedsTransition(current, age))
        {
            StartTransition(current, Norm(age));
            return;
        }
        StopTransition();
        Snap(AgeProperty, age);
    }

    private void StartTransition(double from, double to)
    {
        var (a, b) = MoonModel.TransitionPath(from, to);
        IsTransitioning = true;
        _transitionTarget = to;
        Transition(AgeProperty, a, b, 1.4, _ => { IsTransitioning = false; _transitionTarget = double.NaN; SetValue(AgeProperty, to); });
    }

    private void StopTransition()
    {
        if (!IsTransitioning) return;
        IsTransitioning = false;
        _transitionTarget = double.NaN;
        BeginAnimation(AgeProperty, null);
    }

    private static double Norm(double age) => (age % MoonPhase.SynodicMonth + MoonPhase.SynodicMonth) % MoonPhase.SynodicMonth;

    private static readonly Lazy<ImageSource?> Photo = new(LoadPhoto);

    private static ImageSource? LoadPhoto()
    {
        try
        {
            using var stream = typeof(MoonView).Assembly.GetManifestResourceStream("moon.png");
            if (stream is null) return null;
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Infrastructure.Log.Warn($"Image de la Lune illisible ({ex.Message})");
            return null;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = size / Math.Max(1, HaloSize) / 2 * 0.86;
        var age = Norm(Age);
        var lit = MoonPhase.Illumination(age);
        var style = MoonStyles.Normalize(StyleId);

        // Halo, plus fort quand la Lune est pleine.
        if (Halo && HaloOpacity > 0 && HaloSize > 0)
        {
            var alpha = (byte)Math.Clamp((20 + 60 * lit) * HaloOpacity, 0, 255);
            var halo = new RadialGradientBrush(Color.FromArgb(alpha, 0xFF, 0xF6, 0xE0), Color.FromArgb(0, 0xFF, 0xF6, 0xE0));
            dc.DrawEllipse(halo, null, c, r * 1.16 * HaloSize, r * 1.16 * HaloSize);
        }

        dc.PushClip(new EllipseGeometry(c, r, r));
        // Vue du sud : la Lune apparaît tête en bas.
        if (Southern) dc.PushTransform(new RotateTransform(180, c.X, c.Y));
        switch (style)
        {
            case MoonStyles.Drawing:
            case MoonStyles.Realistic:
                dc.PushTransform(new MatrixTransform(r, 0, 0, r, c.X, c.Y));
                dc.DrawDrawing(MoonTextures.For(style));
                dc.Pop();
                break;
            default:
                if (Photo.Value is { } photo) dc.DrawImage(photo, new Rect(c.X - r, c.Y - r, r * 2, r * 2));
                else dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xC9, 0xC5, 0xBB)), null, c, r, r);
                break;
        }
        if (Southern) dc.Pop();

        // Assombrissement du bord.
        var limb = new RadialGradientBrush
        {
            GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.72), new GradientStop(Color.FromArgb(style == MoonStyles.Drawing ? (byte)0x28 : (byte)0x50, 0, 0, 0), 1) }
        };
        dc.DrawEllipse(limb, null, c, r, r);

        // Ombre de la phase, avec un clair de Terre très léger ; terminateur adouci dans le style réaliste.
        var disc = new EllipseGeometry(c, r, r);
        var shadow = new CombinedGeometry(GeometryCombineMode.Exclude, disc, LitGeometry(c, r, age));
        var shade = Color.FromArgb(style == MoonStyles.Drawing ? (byte)0xDC : (byte)0xE8, 0x07, 0x09, 0x0E);
        dc.DrawGeometry(new SolidColorBrush(shade), null, shadow);
        if (style == MoonStyles.Realistic && lit is > 0.02 and < 0.98)
        {
            foreach (var (width, alpha) in new[] { (0.07, 0x26), (0.04, 0x34), (0.018, 0x44) })
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)alpha, 0x07, 0x09, 0x0E)), r * width), shadow);
        }
        dc.Pop();
    }

    /// <summary>Partie éclairée : demi-disque côté Soleil, fermé par le terminateur (demi-ellipse).</summary>
    private Geometry LitGeometry(Point c, double r, double age)
    {
        var phase = 2 * Math.PI * age / MoonPhase.SynodicMonth;
        var cos = Math.Cos(phase);              // 1 nouvelle, 0 quartier, -1 pleine
        var rx = Math.Max(0.001, r * Math.Abs(cos));
        var top = new Point(c.X, c.Y - r);
        var bottom = new Point(c.X, c.Y + r);
        var figure = new PathFigure { StartPoint = top, IsClosed = true };
        // Bord éclairé : côté droit quand la Lune croît (hémisphère nord).
        figure.Segments.Add(new ArcSegment(bottom, new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        // Terminateur : bombé vers la partie éclairée (croissant) ou vers l'ombre (gibbeuse).
        figure.Segments.Add(new ArcSegment(top, new Size(rx, r), 0, false,
            cos > 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true));
        var geometry = new PathGeometry { Figures = { figure } };
        // Décroissante, ou vue du sud : éclairée de l'autre côté.
        if (!MoonPhase.Waxing(age) ^ Southern) geometry.Transform = new ScaleTransform(-1, 1, c.X, c.Y);
        return geometry;
    }
}

/// <summary>Textures procédurales du disque (rayon 1, centre en 0,0) : dessinées une fois en code, figées, sans aucune image externe.</summary>
internal static class MoonTextures
{
    private static readonly Lazy<DrawingGroup> RealisticTexture = new(BuildRealistic);
    private static readonly Lazy<DrawingGroup> DrawingTexture = new(BuildDrawing);

    public static Drawing For(string style) => style == MoonStyles.Realistic ? RealisticTexture.Value : DrawingTexture.Value;

    // Mers de la face visible (x vers l'est, y vers le sud, rayon du disque = 1) : centre, demi-axes, angle.
    private static readonly (double X, double Y, double Rx, double Ry, double Angle)[] Maria =
    {
        (-0.55, -0.12, 0.34, 0.48, 15),   // océan des Tempêtes
        (-0.20, -0.46, 0.28, 0.24, 0),    // mer des Pluies
        (0.17, -0.47, 0.17, 0.15, 0),     // mer de la Sérénité
        (0.40, -0.12, 0.22, 0.18, 0),     // mer de la Tranquillité
        (0.66, 0.08, 0.14, 0.2, 20),      // mer de la Fécondité
        (0.78, -0.30, 0.10, 0.07, 0),     // mer des Crises
        (-0.18, 0.40, 0.2, 0.15, 0),      // mer des Nuées
        (-0.55, 0.38, 0.1, 0.1, 0),       // mer des Humeurs
        (0.0, -0.84, 0.30, 0.06, 0),      // mer du Froid
        (0.40, 0.17, 0.08, 0.1, 0),       // mer du Nectar
    };

    private static Brush Solid(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static DrawingGroup BuildRealistic()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var baseBrush = new RadialGradientBrush(Color.FromRgb(0xDD, 0xD9, 0xCE), Color.FromRgb(0xA9, 0xA4, 0x98)) { GradientOrigin = new Point(0.42, 0.4) };
            baseBrush.Freeze();
            dc.DrawEllipse(baseBrush, null, new Point(0, 0), 1, 1);

            // Hautes terres plus claires dans le sud, mers sombres au centre dégradé vers le bord.
            var highlands = new RadialGradientBrush(Color.FromArgb(0x70, 0xF4, 0xF1, 0xE8), Color.FromArgb(0, 0xF4, 0xF1, 0xE8));
            highlands.Freeze();
            dc.DrawEllipse(highlands, null, new Point(-0.1, 0.55), 0.55, 0.4);
            foreach (var (x, y, rx, ry, angle) in Maria)
            {
                var mare = new RadialGradientBrush(Color.FromArgb(0xD0, 0x5C, 0x5A, 0x58), Color.FromArgb(0x20, 0x6E, 0x6B, 0x66));
                mare.Freeze();
                dc.PushTransform(new RotateTransform(angle, x, y));
                dc.DrawEllipse(mare, null, new Point(x, y), rx, ry);
                dc.Pop();
            }

            // Cratères : position, taille et relief tirés d'une graine fixe, donc toujours le même disque.
            var random = new Random(1969);
            for (var i = 0; i < 90; i++)
            {
                var angle = random.NextDouble() * Math.PI * 2;
                var distance = Math.Sqrt(random.NextDouble()) * 0.93;
                var radius = 0.012 + Math.Pow(random.NextDouble(), 3) * 0.06;
                var centre = new Point(Math.Cos(angle) * distance, Math.Sin(angle) * distance);
                var squash = 1 - 0.55 * distance * distance; // vus de biais près du bord
                dc.PushTransform(new RotateTransform(angle * 180 / Math.PI, centre.X, centre.Y));
                var floor = new RadialGradientBrush(Color.FromArgb(0x38, 0x20, 0x1E, 0x1C), Color.FromArgb(0x10, 0x20, 0x1E, 0x1C));
                floor.Freeze();
                dc.DrawEllipse(floor, new Pen(Solid(0x50, 0xFF, 0xFF, 0xFF), radius * 0.22), centre, radius * squash, radius);
                dc.Pop();
            }

            // Tycho et ses rayons, Copernic et Képler.
            var tycho = new Point(-0.18, 0.74);
            var rays = Solid(0x34, 0xFF, 0xFF, 0xFF);
            for (var i = 0; i < 16; i++)
            {
                var a = i * Math.PI / 8 + random.NextDouble() * 0.2;
                var length = 0.35 + random.NextDouble() * 0.55;
                dc.DrawLine(new Pen(rays, 0.012), tycho, new Point(tycho.X + Math.Cos(a) * length, tycho.Y + Math.Sin(a) * length));
            }
            var spot = new RadialGradientBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF));
            spot.Freeze();
            dc.DrawEllipse(spot, null, tycho, 0.07, 0.07);
            dc.DrawEllipse(spot, null, new Point(-0.35, -0.10), 0.05, 0.05);
            dc.DrawEllipse(spot, null, new Point(-0.52, -0.05), 0.035, 0.035);
        }
        group.Freeze();
        return group;
    }

    private static DrawingGroup BuildDrawing()
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawEllipse(Solid(0xFF, 0xEC, 0xE7, 0xD6), null, new Point(0, 0), 1, 1);
            var mare = Solid(0xFF, 0xCF, 0xC9, 0xB5);
            foreach (var (x, y, rx, ry, angle) in Maria)
            {
                dc.PushTransform(new RotateTransform(angle, x, y));
                dc.DrawEllipse(mare, null, new Point(x, y), rx, ry);
                dc.Pop();
            }
            var outline = new Pen(Solid(0xB0, 0xB8, 0xB1, 0x9C), 0.02);
            outline.Freeze();
            foreach (var (x, y, radius) in new[] { (0.42, -0.58, 0.09), (-0.38, 0.52, 0.12), (0.1, 0.1, 0.07), (-0.72, -0.4, 0.06), (0.55, 0.55, 0.1), (-0.05, 0.78, 0.07), (0.72, 0.0, 0.05) })
                dc.DrawEllipse(null, outline, new Point(x, y), radius, radius);
            var rim = new Pen(Solid(0x60, 0xFF, 0xFF, 0xFF), 0.03);
            rim.Freeze();
            dc.DrawEllipse(null, rim, new Point(0, 0), 0.985, 0.985);
        }
        group.Freeze();
        return group;
    }
}

/// <summary>
/// Module Lune : le disque (style, taille et halo au choix), le nom de la phase, l'éclairement et l'âge, les prochaines phases, le lever et le
/// coucher et la distance, tous facultatifs. Le calcul (phase, prochaines phases, lever et coucher) n'est refait que toutes les 10 minutes, quand
/// le lieu change ou à la demande. Le lever et le coucher se calculent localement, à la position de la ville de la météo ou, sans ville, du PC.
/// </summary>
public sealed class MoonWidgetContent : UserControl, ITickingWidget
{
    private readonly MoonView _moon = new() { Width = 136, Height = 136 };
    private readonly TextBlock _phase, _details, _next, _riseSet, _distance;
    private MoonOptions _options;
    private AstroPlace _place = PcLocation.Current();
    private MoonSnapshot? _snapshot;
    private DateTime _computedAt;
    private bool _dirty = true;

    public MoonWidgetContent() : this(new ExtraWidgetSettings()) { }

    public MoonWidgetContent(ExtraWidgetSettings settings)
    {
        _options = MoonOptions.From(settings);
        _phase = WidgetUi.Text("phase", 19, weight: FontWeights.SemiBold);
        _details = WidgetUi.Text("details", 12, sub: true);
        _details.Margin = new Thickness(0, 4, 0, 0);
        _next = WidgetUi.Text("next", 11.5);
        _next.Margin = new Thickness(0, 10, 0, 0);
        _next.TextTrimming = TextTrimming.None;
        _riseSet = WidgetUi.Text("riseset", 11.5, sub: true);
        _riseSet.Margin = new Thickness(0, 8, 0, 0);
        _riseSet.TextWrapping = TextWrapping.Wrap;
        _distance = WidgetUi.Text("distance", 11.5, sub: true);
        _distance.Margin = new Thickness(0, 2, 0, 0);
        Movable.SetKey(_moon, "moon");
        Movable.SetKey(_phase, "phase");
        Movable.SetKey(_details, "illum");
        Movable.SetKey(_next, "next");
        Movable.SetKey(_riseSet, "riseset");
        Movable.SetKey(_distance, "distance");

        var caption = WidgetUi.Caption("LUNE", "title");
        Movable.SetKey(caption, "title");
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0),
            Children = { caption, _phase, _details, _next, _riseSet, _distance }
        };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        Grid.SetColumn(text, 1);
        grid.Children.Add(_moon);
        grid.Children.Add(text);
        Content = grid;
        Layout();
        Tick(DateTime.Now);
    }

    /// <summary>Dernier calcul (null avant le premier affichage).</summary>
    public MoonSnapshot? Snapshot => _snapshot;

    /// <summary>Disque du module (pour les tests et la mise en page).</summary>
    public MoonView Disc => _moon;

    /// <summary>Reprend les réglages : disque, halo, informations ; le calcul n'est pas refait, seul l'affichage l'est.</summary>
    public void Apply(ExtraWidgetSettings settings)
    {
        _options = MoonOptions.From(settings);
        Layout();
        if (_snapshot is not null) Show(_snapshot);
    }

    /// <summary>Lieu des calculs (ville de la météo ; null tant qu'elle n'est pas localisée : position du PC). Hémisphère sud : la Lune est vue « à l'envers ».</summary>
    public void SetPlace(AstroPlace? place)
    {
        var next = place ?? PcLocation.Current();
        if (next == _place) return;
        _place = next;
        _dirty = true;
        Tick(DateTime.Now);
    }

    private void Layout()
    {
        var o = _options;
        _moon.StyleId = o.Style;
        _moon.Halo = o.Halo;
        _moon.HaloSize = o.HaloSize;
        _moon.HaloOpacity = o.HaloOpacity;
        _moon.Animated = o.Animate;
        _moon.Width = _moon.Height = MoonView.Diameter(o.Size, o.HaloSize);
        Width = 204 + _moon.Width;
    }

    /// <summary>Recalculée toutes les 10 minutes seulement (la Lune change lentement), ou si le lieu ou l'heure du PC ont changé.</summary>
    public void Tick(DateTime now) => ShowAt(AstroTime.AsUtc(now));

    /// <summary>Affiche l'état de la Lune à l'instant UTC donné (recalcul seulement si nécessaire).</summary>
    public void ShowAt(DateTime utc)
    {
        if (!_dirty && _snapshot is not null && utc >= _computedAt && utc - _computedAt < MoonModel.RecomputeEvery) return;
        _dirty = false;
        _computedAt = utc;
        // Le lever et le coucher d'un même jour ne changent pas : calculés une fois par jour et par lieu.
        var sameDay = _snapshot is not null && _snapshot.Day.Date == _place.ToLocal(utc).Date && _snapshotPlace == _place;
        _snapshot = MoonModel.Compute(utc, _place, sameDay ? _snapshot!.Day : null);
        _snapshotPlace = _place;
        Show(_snapshot);
    }

    private AstroPlace? _snapshotPlace;

    private void Show(MoonSnapshot s)
    {
        var o = _options;
        _moon.Southern = _place.Latitude < 0;
        _moon.ShowAge(s.Age);
        Set(_phase, o.Phase ? s.PhaseName : null);
        Set(_details, MoonModel.DetailsLine(s, o));
        var next = MoonModel.NextLines(s, o);
        Set(_next, next.Count == 0 ? null : string.Join("\n", next));
        Set(_riseSet, o.RiseSet ? MoonModel.RiseSetLine(s, _place) : null);
        Set(_distance, o.Distance ? MoonModel.DistanceLine(s) : null);
    }

    private static void Set(TextBlock block, string? text)
    {
        var visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (block.Visibility != visibility) block.Visibility = visibility;
        if (text is not null && block.Text != text) block.Text = text;
    }
}
