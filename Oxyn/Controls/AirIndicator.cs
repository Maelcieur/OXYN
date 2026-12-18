using System.Windows;
using System.Windows.Media;
using Oxyn.Services;

namespace Oxyn.Controls;

/// <summary>
/// Indicateur de la qualité de l'air : anneau (cercle de la couleur du niveau, comme avant) ou barre de six sections, une par niveau, avec un
/// repère à la valeur. Animé : à l'apparition et quand le niveau change, l'anneau se remplit (ou le repère glisse) ; ensuite un reflet tourne
/// sur l'anneau ou court sur la barre. Les animations suivent l'option du module, le réglage du thème et la session (voir <see cref="PhasedElement"/>) ;
/// à l'arrêt, le dessin est celui d'origine, immobile.
/// </summary>
public sealed class AirIndicator : PhasedElement
{
    public static readonly DependencyProperty RevealProperty = DependencyProperty.Register(nameof(Reveal), typeof(double), typeof(AirIndicator),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Avancement du remplissage (0 à 1) : 1 = indicateur complet.</summary>
    public double Reveal { get => (double)GetValue(RevealProperty); set => SetValue(RevealProperty, value); }

    private bool _bar;
    private Color[] _colors = AirLevels.EuColors.Select(c => ThemeService.Parse(c, Colors.Gray)).ToArray();
    private int _level = 1;
    private double _position;
    private bool _introDone;
    private bool _revealing;

    protected override double CycleSeconds => 5;

    protected override int FrameRate => 24;

    /// <summary>
    /// Règle l'indicateur : forme, couleurs des six niveaux, niveau courant (1 à 6) et position du repère (0 à 1, barre).
    /// Un niveau différent relance le remplissage quand l'animation est permise.
    /// </summary>
    public void Show(bool bar, IReadOnlyList<Color> levelColors, int level, double position)
    {
        var changed = _level != level || Math.Abs(_position - position) > 0.02;
        _bar = bar;
        for (var i = 0; i < _colors.Length && i < levelColors.Count; i++) _colors[i] = levelColors[i];
        _level = Math.Clamp(level, 1, AirLevels.Count);
        _position = Math.Clamp(position, 0, 1);
        if (_introDone && changed && CanAnimate) Fill();
        else if (!_revealing) InvalidateVisual();
    }

    protected override void OnShown()
    {
        if (_introDone) return;
        _introDone = true;
        if (CanAnimate) Fill();
    }

    protected override void OnMotionStopped() => InvalidateVisual();

    private void Fill()
    {
        _revealing = true;
        Transition(RevealProperty, 0, 1, 0.9, _ => _revealing = false);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        if (_bar) RenderBar(dc, w, h);
        else RenderRing(dc, Math.Min(w, h), new Point(w / 2, h / 2));
    }

    private void RenderRing(DrawingContext dc, double size, Point c)
    {
        const double thickness = 6;
        var radius = (size - thickness) / 2;
        var color = _colors[_level - 1];
        var track = new Pen(new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B)), thickness);
        var pen = new Pen(new SolidColorBrush(color), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var reveal = Math.Clamp(Reveal, 0, 1);
        if (reveal >= 0.999)
        {
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(color), thickness), c, radius, radius);
        }
        else
        {
            dc.DrawEllipse(null, track, c, radius, radius);
            if (reveal > 0.001) dc.DrawGeometry(null, pen, ArcGeometry(c, radius, -90, reveal * 359.9));
        }
        if (Motion && reveal >= 0.999)
        {
            // Reflet qui fait le tour de l'anneau.
            var shine = new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), thickness * 0.55) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, shine, ArcGeometry(c, radius, -90 + Phase * 360, 38));
        }
    }

    private void RenderBar(DrawingContext dc, double w, double h)
    {
        const double gap = 3;
        var bar = Math.Min(h, 12);
        var top = (h - bar) / 2;
        var width = (w - gap * (AirLevels.Count - 1)) / AirLevels.Count;
        if (width <= 0) return;
        var reveal = Math.Clamp(Reveal, 0, 1);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        for (var i = 0; i < AirLevels.Count; i++)
        {
            var color = _colors[i];
            var on = i < _level;
            var brush = new SolidColorBrush(on ? color : Color.FromArgb(0x40, color.R, color.G, color.B));
            dc.DrawRoundedRectangle(brush, null, new Rect(i * (width + gap), top, width, bar), bar / 2, bar / 2);
        }
        if (Motion && reveal >= 0.999)
        {
            // Reflet qui court sur la barre.
            var x = (Phase * 1.4 - 0.2) * w;
            dc.PushClip(new RectangleGeometry(new Rect(0, top, w, bar), bar / 2, bar / 2));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), null, new Rect(x - 14, top, 28, bar));
            dc.Pop();
        }
        // Repère à la valeur : il glisse depuis le début quand l'indicateur se remplit.
        var mark = Math.Clamp(_position * reveal, 0, 1) * w;
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(outline, new Point(Math.Clamp(mark, 1.5, w - 1.5), top - 3), new Point(Math.Clamp(mark, 1.5, w - 1.5), top + bar + 3));
        dc.Pop();
    }

    internal static Geometry ArcGeometry(Point c, double radius, double startDegrees, double sweepDegrees)
    {
        Point At(double deg) => new(c.X + radius * Math.Cos(deg * Math.PI / 180), c.Y + radius * Math.Sin(deg * Math.PI / 180));
        var figure = new PathFigure { StartPoint = At(startDegrees), IsClosed = false };
        figure.Segments.Add(new ArcSegment(At(startDegrees + sweepDegrees), new Size(radius, radius), 0, sweepDegrees > 180, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry { Figures = { figure } };
        geometry.Freeze();
        return geometry;
    }
}

/// <summary>Petite courbe de l'évolution de l'indice : ligne et surface de la couleur du niveau, repère vertical à l'heure en cours.</summary>
public sealed class AirCurve : FrameworkElement
{
    private IReadOnlyList<AirPoint> _points = Array.Empty<AirPoint>();
    private double _now = 0.5;
    private Color _color = Colors.White;

    /// <summary>Nombre de points tracés.</summary>
    public int Count => _points.Count;

    public void Show(IReadOnlyList<AirPoint> points, double nowPosition, Color color)
    {
        _points = points;
        _now = Math.Clamp(nowPosition, 0, 1);
        _color = color;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 2 || h <= 2 || _points.Count < 2) return;
        var max = Math.Max(20, _points.Max(p => p.Value) * 1.15);
        const double pad = 3;
        Point At(int i) => new(i * (w - 2 * pad) / (_points.Count - 1) + pad, h - pad - _points[i].Value / max * (h - 2 * pad));

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(At(0), false, false);
            for (var i = 1; i < _points.Count; i++) ctx.LineTo(At(i), true, true);
        }
        line.Freeze();
        var fill = new StreamGeometry();
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(At(0).X, h - pad), true, true);
            for (var i = 0; i < _points.Count; i++) ctx.LineTo(At(i), false, false);
            ctx.LineTo(new Point(At(_points.Count - 1).X, h - pad), false, false);
        }
        fill.Freeze();

        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x30, _color.R, _color.G, _color.B)), null, fill);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(_color), 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);

        var x = pad + _now * (w - 2 * pad);
        var dash = new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), 1) { DashStyle = new DashStyle(new[] { 2.0, 2.0 }, 0) };
        dc.DrawLine(dash, new Point(x, pad), new Point(x, h - pad));
        var index = (int)Math.Round(_now * (_points.Count - 1));
        dc.DrawEllipse(new SolidColorBrush(Colors.White), null, At(Math.Clamp(index, 0, _points.Count - 1)), 3, 3);
    }
}
