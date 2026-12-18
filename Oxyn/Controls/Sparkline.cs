using System.Windows;
using System.Windows.Media;

namespace Oxyn.Controls;

/// <summary>
/// Mini-graphe d'historique à deux séries (ex : réception / envoi). La série principale est tracée
/// avec le dégradé des jauges et une zone remplie ; la secondaire en simple ligne de la couleur de fin.
/// Les courbes sont lissées (<see cref="CurveElement.Smoothing"/>) et glissent entre deux mesures (<see cref="CurveElement"/>).
/// </summary>
public sealed class Sparkline : CurveElement
{
    /// <summary>Nombre de mesures affichées sans réglage de durée (rendu d'origine).</summary>
    private const int Capacity = 40;

    /// <summary>Mesures gardées pour une durée réglable (jusqu'à 600 s, une mesure toutes les 1,5 s au plus).</summary>
    private const int HistoryLimit = 1200;

    private readonly Queue<double> _primary = new();
    private readonly Queue<double> _secondary = new();
    private readonly Queue<DateTime> _times = new();

    public static readonly DependencyProperty StartColorProperty = DependencyProperty.Register(
        nameof(StartColor), typeof(Color), typeof(Sparkline),
        new FrameworkPropertyMetadata(Color.FromRgb(0x00, 0xE0, 0xFF), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EndColorProperty = DependencyProperty.Register(
        nameof(EndColor), typeof(Color), typeof(Sparkline),
        new FrameworkPropertyMetadata(Color.FromRgb(0x8B, 0x5C, 0xFF), FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Échelle verticale minimale, pour qu'un trafic quasi nul ne remplisse pas tout le graphe.</summary>
    public static readonly DependencyProperty MinimumScaleProperty = DependencyProperty.Register(
        nameof(MinimumScale), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Épaisseur des traits (ressource « GaugeThicknessScale » : élément, module ou thème).</summary>
    public static readonly DependencyProperty ThicknessScaleProperty = DependencyProperty.Register(
        nameof(ThicknessScale), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Surface sous la courbe (ressource « GraphFill »).</summary>
    public static readonly DependencyProperty FillEnabledProperty = DependencyProperty.Register(
        nameof(FillEnabled), typeof(bool), typeof(Sparkline),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Haut de l'échelle imposé par le style (ressource « GaugeMax ») ; 0 = automatique.</summary>
    public static readonly DependencyProperty MaxOverrideProperty = DependencyProperty.Register(
        nameof(MaxOverride), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Durée affichée en secondes (ressource « GraphSeconds » : élément, module ou thème) ; 0 = les 40 dernières mesures, comme à l'origine.</summary>
    public static readonly DependencyProperty SecondsOverrideProperty = DependencyProperty.Register(
        nameof(SecondsOverride), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Sparkline)d).ResetScroll()));

    public double SecondsOverride { get => (double)GetValue(SecondsOverrideProperty); set => SetValue(SecondsOverrideProperty, value); }

    public double ThicknessScale { get => (double)GetValue(ThicknessScaleProperty); set => SetValue(ThicknessScaleProperty, value); }
    public bool FillEnabled { get => (bool)GetValue(FillEnabledProperty); set => SetValue(FillEnabledProperty, value); }
    public double MaxOverride { get => (double)GetValue(MaxOverrideProperty); set => SetValue(MaxOverrideProperty, value); }

    public Sparkline()
    {
        SetResourceReference(ThicknessScaleProperty, "GaugeThicknessScale");
        SetResourceReference(FillEnabledProperty, "GraphFill");
        SetResourceReference(MaxOverrideProperty, "GaugeMax");
        SetResourceReference(SecondsOverrideProperty, "GraphSeconds");
    }

    public Color StartColor { get => (Color)GetValue(StartColorProperty); set => SetValue(StartColorProperty, value); }
    public Color EndColor { get => (Color)GetValue(EndColorProperty); set => SetValue(EndColorProperty, value); }
    public double MinimumScale { get => (double)GetValue(MinimumScaleProperty); set => SetValue(MinimumScaleProperty, value); }

    public void Push(double primary, double secondary) => Push(primary, secondary, DateTime.UtcNow);

    /// <summary>Ajoute une mesure faite à l'instant <paramref name="at"/>.</summary>
    public void Push(double primary, double secondary, DateTime at)
    {
        Enqueue(_primary, primary);
        Enqueue(_secondary, secondary);
        _times.Enqueue(at);
        while (_times.Count > HistoryLimit) _times.Dequeue();
        NoteSample();
    }

    private static void Enqueue(Queue<double> queue, double value)
    {
        queue.Enqueue(Math.Max(0, value));
        while (queue.Count > HistoryLimit)
            queue.Dequeue();
    }

    /// <summary>Index de la première mesure affichée : les 40 dernières, ou celles de la durée réglée.</summary>
    private int FirstVisible(DateTime[] times)
    {
        var count = times.Length;
        if (!(SecondsOverride > 0) || count == 0) return Math.Max(0, count - Capacity);
        var oldest = times[^1] - TimeSpan.FromSeconds(SecondsOverride);
        var first = 0;
        while (first < count - 1 && times[first] < oldest) first++;
        return first;
    }

    /// <summary>Nombre de mesures actuellement dans la fenêtre affichée.</summary>
    public int VisibleSamples
    {
        get
        {
            var times = _times.ToArray();
            return times.Length - FirstVisible(times);
        }
    }

    protected override Rect PlotRect(double width, double height) => new(0, 0, width, height);

    // Durée réglée : l'unité est la seconde (position selon l'heure de la mesure) ; sinon l'unité est la mesure (une par pas).
    protected override double PixelsPerUnit(double width, double height)
        => SecondsOverride > 0 ? width / SecondsOverride : width / (Capacity - 1);

    protected override double UnitsPerInterval(double intervalSeconds) => SecondsOverride > 0 ? intervalSeconds : 1;

    protected override double LatestSpacing()
    {
        if (_times.Count < 2) return 0;
        if (!(SecondsOverride > 0)) return 1;
        var last = _times.Last();
        var previous = _times.Reverse().Skip(1).First();
        return Math.Max(0, (last - previous).TotalSeconds);
    }


    protected override void DrawBackdrop(DrawingContext dc, double w, double h)
    {
        // Lignes de repère discrètes
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)), 1);
        gridPen.Freeze();
        dc.DrawLine(gridPen, new Point(0, h - 0.5), new Point(w, h - 0.5));
        dc.DrawLine(gridPen, new Point(0, h / 2), new Point(w, h / 2));
    }

    protected override void DrawCurves(DrawingContext dc, double w, double h)
    {
        var times = _times.ToArray();
        var first = FirstVisible(times);
        if (times.Length - first < 2) return;

        var primarySeries = _primary.ToArray();
        var secondarySeries = _secondary.ToArray();
        var max = MaxOverride > 0 ? MaxOverride
            : Math.Max(MinimumScale, Math.Max(primarySeries.Skip(first).Max(), secondarySeries.Skip(first).Max())) * 1.15;
        var thickness = double.IsFinite(ThicknessScale) ? Math.Clamp(ThicknessScale, 0.2, 3) : 1;
        var windowed = SecondsOverride > 0;
        var ppu = PixelsPerUnit(w, h);
        var lead = Lead;
        var smoothing = CurveGeometry.Parse(Smoothing);
        var n = times.Length;

        // Les mesures les plus récentes sont collées à droite (la dernière au-delà du bord, de Lead unités : elle y glisse) ; le graphe se
        // remplit de droite à gauche. Une mesure au moins est gardée au-delà de la fenêtre + l'avance : le glissement n'y laisse aucun vide.
        double Age(int j) => windowed ? (times[^1] - times[j]).TotalSeconds : n - 1 - j;
        var span = windowed ? SecondsOverride : Capacity - 1;
        var from = 0;
        while (from + 1 < n && Age(from + 1) >= span + lead) from++;
        from = Math.Min(from, Math.Max(0, first - 1));

        Point[] ToPoints(double[] series)
        {
            var points = new Point[n - from];
            for (var j = from; j < n; j++)
            {
                var y = h - 1 - series[j] / max * (h - 3);
                points[j - from] = new Point(w + (lead - Age(j)) * ppu, Math.Clamp(y, 1, h - 1));
            }
            return points;
        }

        var secondary = ToPoints(secondarySeries);
        var primary = ToPoints(primarySeries);
        // Historique encore incomplet : la courbe apparaît en fondu au lieu d'une coupe verticale.
        var fade = primary[0].X > 0.5;
        if (fade) CurveGeometry.PushFadeIn(dc, primary[0].X, FadeWidth(w));

        var secondaryPen = CurveGeometry.RoundPen(Frozen(new SolidColorBrush(DrawingHelpers.WithAlpha(EndColor, 0xB0))), 1.2 * thickness);
        dc.DrawGeometry(null, secondaryPen, CurveGeometry.Line(secondary, smoothing));

        if (FillEnabled)
            dc.DrawGeometry(CurveGeometry.FillBrush(StartColor, FillOpacity), null, CurveGeometry.Area(primary, smoothing, h));

        var stroke = new LinearGradientBrush(StartColor, EndColor, 0);
        stroke.Freeze();
        dc.DrawGeometry(null, CurveGeometry.RoundPen(stroke, 1.7 * thickness), CurveGeometry.Line(primary, smoothing));
        if (fade) dc.Pop();

        // Point sur la valeur au bord droit (dessiné à part, à chaque image du glissement).
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
