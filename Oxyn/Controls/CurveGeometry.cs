using System.Windows.Media;

namespace Oxyn.Controls;

/// <summary>Lissage d'une courbe : aucun (segments droits), léger ou fort.</summary>
public enum CurveSmoothing { None, Light, Strong }

/// <summary>
/// Tracé des courbes : lissage en splines cubiques monotones (Fritsch-Carlson), qui passent par chaque point et ne dépassent jamais
/// les valeurs voisines (aucun creux sous 0, aucune bosse au-dessus du maximum), et défilement fluide entre deux mesures.
/// </summary>
public static class CurveGeometry
{
    /// <summary>Lissage nommé par la ressource « GraphSmoothing » (None, Light, Strong) ; une valeur inconnue donne le lissage léger.</summary>
    public static CurveSmoothing Parse(object? value) => value is string s
        ? s.Trim().ToLowerInvariant() switch { "none" => CurveSmoothing.None, "strong" => CurveSmoothing.Strong, _ => CurveSmoothing.Light }
        : CurveSmoothing.Light;

    /// <summary>Part de la pente de la spline conservée : 0 = segments droits, 1 = spline monotone complète.</summary>
    private static double Factor(CurveSmoothing smoothing) => smoothing switch { CurveSmoothing.Strong => 1.0, CurveSmoothing.Light => 0.5, _ => 0.0 };

    /// <summary>Un segment de Bézier cubique du point précédent jusqu'à <see cref="End"/>.</summary>
    public readonly record struct Bezier(Point C1, Point C2, Point End);

    /// <summary>
    /// Segments qui relient <paramref name="points"/> (abscisses croissantes). Les ordonnées des points de contrôle restent entre celles des
    /// deux extrémités du segment : la courbe ne dépasse jamais les valeurs réelles.
    /// </summary>
    public static Bezier[] Segments(IReadOnlyList<Point> points, CurveSmoothing smoothing)
    {
        var n = points.Count;
        if (n < 2) return Array.Empty<Bezier>();
        var k = Factor(smoothing);
        var h = new double[n - 1];
        var d = new double[n - 1];
        for (var i = 0; i < n - 1; i++)
        {
            h[i] = points[i + 1].X - points[i].X;
            d[i] = h[i] > 1e-9 ? (points[i + 1].Y - points[i].Y) / h[i] : 0;
        }

        // Pentes aux points : moyenne harmonique pondérée (Fritsch-Butland), nulle à un extremum.
        var m = new double[n];
        m[0] = d[0];
        m[n - 1] = d[n - 2];
        for (var i = 1; i < n - 1; i++)
        {
            if (d[i - 1] * d[i] <= 0) { m[i] = 0; continue; }
            var w1 = 2 * h[i] + h[i - 1];
            var w2 = h[i] + 2 * h[i - 1];
            m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i]);
        }
        // Contrainte de Fritsch-Carlson : aucune pente ne fait sortir la courbe de l'intervalle de ses deux points.
        for (var i = 0; i < n - 1; i++)
        {
            if (d[i] == 0) { m[i] = 0; m[i + 1] = 0; continue; }
            var a = m[i] / d[i];
            var b = m[i + 1] / d[i];
            if (a < 0) { m[i] = 0; a = 0; }
            if (b < 0) { m[i + 1] = 0; b = 0; }
            var s = a * a + b * b;
            if (s > 9)
            {
                var tau = 3 / Math.Sqrt(s);
                m[i] = tau * a * d[i];
                m[i + 1] = tau * b * d[i];
            }
        }

        var segments = new Bezier[n - 1];
        for (var i = 0; i < n - 1; i++)
        {
            var p0 = points[i];
            var p1 = points[i + 1];
            if (k <= 0 || h[i] <= 1e-9)
            {
                segments[i] = new Bezier(p0, p1, p1);
                continue;
            }
            var lo = Math.Min(p0.Y, p1.Y);
            var hi = Math.Max(p0.Y, p1.Y);
            var c1 = new Point(p0.X + h[i] / 3, Math.Clamp(p0.Y + k * m[i] * h[i] / 3, lo, hi));
            var c2 = new Point(p1.X - h[i] / 3, Math.Clamp(p1.Y - k * m[i + 1] * h[i] / 3, lo, hi));
            segments[i] = new Bezier(c1, c2, p1);
        }
        return segments;
    }

    /// <summary>Ajoute à la figure en cours (déjà commencée au premier point) le tracé qui relie <paramref name="points"/>.</summary>
    public static void Append(StreamGeometryContext context, IReadOnlyList<Point> points, CurveSmoothing smoothing, bool stroked = true)
    {
        if (points.Count < 2) return;
        if (smoothing == CurveSmoothing.None)
        {
            context.PolyLineTo(points.Skip(1).ToList(), stroked, true);
            return;
        }
        foreach (var segment in Segments(points, smoothing))
            context.BezierTo(segment.C1, segment.C2, segment.End, stroked, true);
    }

    /// <summary>Trait de la courbe (figure ouverte).</summary>
    public static StreamGeometry Line(IReadOnlyList<Point> points, CurveSmoothing smoothing)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], false, false);
            Append(context, points, smoothing);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Surface sous la courbe, jusqu'à la ligne <paramref name="bottom"/> (figure fermée, sans contour).</summary>
    public static StreamGeometry Area(IReadOnlyList<Point> points, CurveSmoothing smoothing, double bottom)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(points[0].X, bottom), true, true);
            context.LineTo(points[0], false, false);
            Append(context, points, smoothing, stroked: false);
            context.LineTo(new Point(points[^1].X, bottom), false, false);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Dégradé vertical sous la courbe : <paramref name="opacity"/> en haut, transparent en bas.</summary>
    public static Brush FillBrush(Color color, double opacity)
    {
        var alpha = (byte)Math.Round(255 * Math.Clamp(double.IsFinite(opacity) ? opacity : 0.35, 0, 1));
        var brush = new LinearGradientBrush(DrawingHelpers.WithAlpha(color, alpha), DrawingHelpers.WithAlpha(color, 0x00), 90);
        brush.Freeze();
        return brush;
    }

    /// <summary>Trait aux extrémités et jonctions arrondies.</summary>
    public static Pen RoundPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    // ---------- Défilement ----------

    /// <summary>
    /// Fondu d'apparition à gauche du début d'un historique encore incomplet (au lieu d'une coupe verticale nette) : à appeler avant de
    /// dessiner, puis <see cref="DrawingContext.Pop"/>. Le dégradé est dans le repère de la courbe, il glisse avec elle.
    /// </summary>
    public static void PushFadeIn(DrawingContext dc, double startX, double width)
    {
        var mask = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(255, 0, 0, 0), new Point(startX, 0), new Point(startX + Math.Max(1, width), 0))
        {
            MappingMode = BrushMappingMode.Absolute
        };
        mask.Freeze();
        dc.PushOpacityMask(mask);
    }

    /// <summary>Intervalle moyen entre mesures, lissé : une mesure isolée (reprise après une pause) pèse peu.</summary>
    public static double SmoothInterval(double previous, double sample)
    {
        sample = Math.Clamp(sample, 0.1, 10);
        return previous > 0 ? previous * 0.7 + sample * 0.3 : sample;
    }
}

/// <summary>Position verticale d'une courbe en un point donné de l'axe horizontal (point « vivant » au bord, qui suit exactement le trait).</summary>
public sealed class CurveTracker
{
    private readonly Point[] _points;
    private readonly CurveGeometry.Bezier[] _segments;

    public CurveTracker(IReadOnlyList<Point> points, CurveSmoothing smoothing)
    {
        _points = points.ToArray();
        _segments = smoothing == CurveSmoothing.None ? Array.Empty<CurveGeometry.Bezier>() : CurveGeometry.Segments(_points, smoothing);
    }

    /// <summary>Ordonnée de la courbe en <paramref name="x"/> (bornée aux extrémités), ou null s'il n'y a pas de point.</summary>
    public double? YAt(double x)
    {
        var n = _points.Length;
        if (n == 0) return null;
        if (n == 1 || x <= _points[0].X) return _points[0].Y;
        if (x >= _points[^1].X) return _points[^1].Y;
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (_points[mid].X <= x) lo = mid; else hi = mid;
        }
        var p0 = _points[lo];
        var p1 = _points[lo + 1];
        if (_segments.Length == 0 || p1.X - p0.X <= 1e-9) return p1.X - p0.X <= 1e-9 ? p1.Y : p0.Y + (p1.Y - p0.Y) * (x - p0.X) / (p1.X - p0.X);
        var s = _segments[lo];
        double a = 0, b = 1;
        for (var i = 0; i < 28; i++)
        {
            var t = (a + b) / 2;
            if (Bernstein(p0.X, s.C1.X, s.C2.X, s.End.X, t) < x) a = t; else b = t;
        }
        return Bernstein(p0.Y, s.C1.Y, s.C2.Y, s.End.Y, (a + b) / 2);
    }

    private static double Bernstein(double p0, double p1, double p2, double p3, double t)
    {
        var u = 1 - t;
        return u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
    }
}
