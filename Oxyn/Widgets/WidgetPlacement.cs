using System.Windows;
using Oxyn.Services;

namespace Oxyn.Widgets;

/// <summary>
/// Calculs purs de placement des modules sur le bureau (aucune dépendance à l'affichage, donc testables) :
/// un module est-il visible sur les écrans actuels, où le ramener, de combien l'aimanter. Toutes les valeurs sont
/// dans la même unité (pixels en pratique), les écrans pouvant avoir des coordonnées négatives (écran à gauche ou en haut).
/// </summary>
public static class WidgetPlacement
{
    /// <summary>Part (0 à 1) de la surface du rectangle qui recouvre les écrans (les écrans ne se chevauchent pas).</summary>
    public static double CoveredFraction(Rect rect, IEnumerable<Rect> screens)
    {
        if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) return 0;
        double covered = 0;
        foreach (var screen in screens)
        {
            var inter = Rect.Intersect(rect, screen);
            if (!inter.IsEmpty) covered += inter.Width * inter.Height;
        }
        return Math.Min(1, covered / (rect.Width * rect.Height));
    }

    /// <summary>Vrai si tout le rectangle (à <paramref name="minFraction"/> près) est sur au moins un écran.</summary>
    public static bool IsOnScreen(Rect rect, IReadOnlyList<Rect> screens, double minFraction = 0.95)
        => IsFinite(rect) && CoveredFraction(rect, screens) >= minFraction;

    private static bool IsFinite(Rect r)
        => !r.IsEmpty && double.IsFinite(r.X) && double.IsFinite(r.Y) && double.IsFinite(r.Width) && double.IsFinite(r.Height);

    /// <summary>
    /// Déplacement à appliquer pour ramener le rectangle entièrement dans l'écran qui le recouvre le plus (sinon le plus
    /// proche de son centre). Un rectangle plus grand que l'écran est aligné en haut à gauche.
    /// </summary>
    public static Vector ClampDelta(Rect rect, IReadOnlyList<Rect> screens)
    {
        if (screens.Count == 0 || !IsFinite(rect)) return new Vector();
        var best = screens[0];
        var bestArea = -1.0;
        foreach (var s in screens)
        {
            var inter = Rect.Intersect(rect, s);
            var area = inter.IsEmpty ? 0 : inter.Width * inter.Height;
            if (area > bestArea) { bestArea = area; best = s; }
        }
        if (bestArea <= 0)
        {
            var c = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            best = screens.OrderBy(s => Distance(c, s)).First();
        }

        double dx = 0, dy = 0;
        if (rect.Width >= best.Width || rect.Left < best.Left) dx = best.Left - rect.Left;
        else if (rect.Right > best.Right) dx = best.Right - rect.Right;
        if (rect.Height >= best.Height || rect.Top < best.Top) dy = best.Top - rect.Top;
        else if (rect.Bottom > best.Bottom) dy = best.Bottom - rect.Bottom;
        return new Vector(dx, dy);
    }

    private static double Distance(Point p, Rect r)
    {
        var dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        var dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Aimantation au relâchement : décalage qui colle le module aux bords et centres des autres modules et de la zone
    /// de l'écran (pas de grille, pour ne pas bouger un module posé librement loin de tout).
    /// </summary>
    public static Vector SnapDelta(Rect moving, IEnumerable<Rect> others, Rect area, double threshold)
    {
        var result = LayoutSnapper.Snap(moving, others, area, new SnapOptions(16, SnapToGrid: false, SnapToGuides: true, threshold));
        return new Vector(result.Rect.X - moving.X, result.Rect.Y - moving.Y);
    }
}
