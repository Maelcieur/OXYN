using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Oxyn;

/// <summary>
/// Forme de l'île : fond, contour et lueur dessinés d'après une seule géométrie (encoche aux coins extérieurs creux, ou pilule), qui découpe
/// aussi le contenu. Largeur, hauteur, arrondi et opacité s'animent sans refaire la mise en page.
/// </summary>
internal sealed class IslandSurface : Grid
{
    private const int GlowSteps = 9;

    private static DependencyProperty Animated(string name, double initial) => DependencyProperty.Register(name, typeof(double), typeof(IslandSurface),
        new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((IslandSurface)d).UpdateShape()));

    public static readonly DependencyProperty BodyWidthProperty = Animated(nameof(BodyWidth), 200);
    public static readonly DependencyProperty BodyHeightProperty = Animated(nameof(BodyHeight), 34);
    public static readonly DependencyProperty BodyRadiusProperty = Animated(nameof(BodyRadius), 17);
    public static readonly DependencyProperty FillOpacityProperty = Animated(nameof(FillOpacity), 1);

    public double BodyWidth { get => (double)GetValue(BodyWidthProperty); set => SetValue(BodyWidthProperty, value); }
    public double BodyHeight { get => (double)GetValue(BodyHeightProperty); set => SetValue(BodyHeightProperty, value); }
    public double BodyRadius { get => (double)GetValue(BodyRadiusProperty); set => SetValue(BodyRadiusProperty, value); }
    public double FillOpacity { get => (double)GetValue(FillOpacityProperty); set => SetValue(FillOpacityProperty, value); }

    /// <summary>Contenu, découpé à la forme.</summary>
    public Grid Body { get; } = new();

    public IslandSurface()
    {
        Children.Add(Body);
        SizeChanged += (_, _) => UpdateShape();
    }

    private bool _notch = true;
    private double _outerRadius = 10, _top, _borderThickness = 1, _glowSize;
    private Color _fill = Colors.Black, _border = Colors.White, _glow = Colors.Cyan;
    private Geometry _shape = Geometry.Empty, _outline = Geometry.Empty;

    /// <summary>Apparence complète ; <paramref name="top"/> : écart entre le haut de la fenêtre et la forme (0 pour l'encoche).</summary>
    public void Configure(bool notch, double outerRadius, double top, Color fill, Color border, double borderThickness, Color glow, double glowSize)
    {
        (_notch, _outerRadius, _top, _fill, _border, _borderThickness, _glow, _glowSize) = (notch, outerRadius, notch ? 0 : top, fill, border, borderThickness, glow, glowSize);
        Body.Margin = new Thickness(0, _top, 0, 0);
        UpdateShape();
        InvalidateVisual();
    }

    /// <summary>Rectangle occupé par la forme, dans les coordonnées de la surface.</summary>
    public Rect BodyRect => new((ActualWidth - BodyWidth) / 2, _top, Math.Max(0, BodyWidth), Math.Max(0, BodyHeight));

    private void UpdateShape()
    {
        var rect = BodyRect;
        _shape = Build(rect, close: true);
        _outline = _notch ? Build(rect, close: false) : _shape;
        var clip = Build(new Rect(rect.X, 0, rect.Width, rect.Height), close: true);
        Body.Clip = clip;
    }

    /// <summary>Contour de la forme ; ouvert, celui de l'encoche ne passe pas le long du bord de l'écran.</summary>
    private Geometry Build(Rect r, bool close)
    {
        if (r.Width < 1 || r.Height < 1) return Geometry.Empty;
        if (!_notch)
        {
            var radius = Math.Min(BodyRadius, Math.Min(r.Width, r.Height) / 2);
            return Frozen(new RectangleGeometry(r, radius, radius));
        }
        var outer = Math.Min(_outerRadius, r.Height / 2);
        var inner = Math.Max(0, Math.Min(BodyRadius, Math.Min(r.Width / 2, r.Height - outer)));
        double left = r.Left, right = r.Right, top = r.Top, bottom = r.Bottom;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(left - outer, top), isFilled: true, isClosed: close);
            g.ArcTo(new Point(left, top + outer), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, true);
            g.LineTo(new Point(left, bottom - inner), true, true);
            g.ArcTo(new Point(left + inner, bottom), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, true);
            g.LineTo(new Point(right - inner, bottom), true, true);
            g.ArcTo(new Point(right, bottom - inner), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, true);
            g.LineTo(new Point(right, top + outer), true, true);
            g.ArcTo(new Point(right + outer, top), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, true);
        }
        return Frozen(geometry);
    }

    private static T Frozen<T>(T value) where T : Freezable
    {
        value.Freeze();
        return value;
    }

    private static Pen PenOf(Color color, double alpha, double thickness)
        => Frozen(new Pen(new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B)), thickness)
        {
            LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat
        });

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_shape.IsEmpty()) return;

        // Lueur : traits de plus en plus larges et transparents, hors de la forme (rien ne s'assombrit derrière un fond translucide).
        if (_glowSize >= 1 && _glow.A > 0)
        {
            var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)), _shape);
            dc.PushClip(Frozen(outside));
            for (var i = GlowSteps; i >= 1; i--)
                dc.DrawGeometry(null, PenOf(_glow, _glow.A / 255.0 * 0.22 * (1 - (i - 1) / (double)GlowSteps), 2 * _glowSize * i / GlowSteps), _outline);
            dc.Pop();
        }

        // Presque transparent au minimum : une surface vraiment vide laisserait passer la souris.
        var alpha = (byte)Math.Max(2, Math.Round(Math.Clamp(FillOpacity, 0, 1) * _fill.A));
        dc.DrawGeometry(Frozen(new SolidColorBrush(Color.FromArgb(alpha, _fill.R, _fill.G, _fill.B))), null, _shape);

        // Contour à l'intérieur de la forme (trait doublé, moitié extérieure découpée) : même épaisseur partout.
        if (_borderThickness > 0 && _border.A > 0)
        {
            dc.PushClip(_shape);
            dc.DrawGeometry(null, PenOf(_border, _border.A / 255.0, _borderThickness * 2), _outline);
            dc.Pop();
        }
    }
}
