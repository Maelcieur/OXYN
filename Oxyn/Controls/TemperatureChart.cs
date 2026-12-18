using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Oxyn.Controls;

/// <summary>
/// Courbes de températures réunies sur un même graphe (échelle 20-100 °C, repères à 40, 60 et 80 °C) : autant de
/// courbes que de séries choisies, chacune de sa couleur ; une valeur absente coupe la courbe.
/// </summary>
public sealed class TemperatureChart : CurveElement
{
    /// <summary>Mesures affichées sans réglage de durée (rendu d'origine).</summary>
    public const int Capacity = 120;

    /// <summary>Mesures gardées pour une durée réglable (600 s au plus, une mesure toutes les 1,5 s).</summary>
    public const int HistoryCapacity = 420;

    /// <summary>Intervalle supposé entre deux mesures d'un historique rechargé (passe rapide des capteurs).</summary>
    private const double SampleSeconds = 1.5;

    private double _min = 20, _max = 100, _thickness = 2;
    private bool _fill = true;

    /// <summary>Épaisseur des courbes, remplissage dessous, bas et haut de l'échelle (°C).</summary>
    public void SetLook(double thickness, bool fill, double min, double max)
    {
        _thickness = Math.Clamp(thickness, 0.5, 8);
        _fill = fill;
        _min = Math.Min(min, max - 10);
        _max = Math.Max(max, min + 10);
        InvalidateVisual();
    }

    /// <summary>Épaisseur des courbes (ressource « GaugeThicknessScale » : élément, module ou thème).</summary>
    public static readonly DependencyProperty ThicknessScaleProperty = DependencyProperty.Register(
        nameof(ThicknessScale), typeof(double), typeof(TemperatureChart),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Surface sous les courbes (ressource « GraphFill ») : s'ajoute au réglage propre au module.</summary>
    public static readonly DependencyProperty FillEnabledProperty = DependencyProperty.Register(
        nameof(FillEnabled), typeof(bool), typeof(TemperatureChart),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Durée affichée en secondes (ressource « GraphSeconds ») ; 0 = les 120 dernières mesures, comme à l'origine.</summary>
    public static readonly DependencyProperty SecondsOverrideProperty = DependencyProperty.Register(
        nameof(SecondsOverride), typeof(double), typeof(TemperatureChart),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((TemperatureChart)d).ResetScroll()));

    public double ThicknessScale { get => (double)GetValue(ThicknessScaleProperty); set => SetValue(ThicknessScaleProperty, value); }
    public bool FillEnabled { get => (bool)GetValue(FillEnabledProperty); set => SetValue(FillEnabledProperty, value); }
    public double SecondsOverride { get => (double)GetValue(SecondsOverrideProperty); set => SetValue(SecondsOverrideProperty, value); }

    public TemperatureChart()
    {
        SetResourceReference(ThicknessScaleProperty, "GaugeThicknessScale");
        SetResourceReference(FillEnabledProperty, "GraphFill");
        SetResourceReference(SecondsOverrideProperty, "GraphSeconds");
    }

    /// <summary>Une ligne par mesure : une valeur par série (même ordre que <see cref="Colors"/>).</summary>
    private readonly List<double?[]> _points = new();

    /// <summary>Heure de chaque mesure (même ordre que <see cref="_points"/>).</summary>
    private readonly List<DateTime> _times = new();

    /// <summary>Index de la première mesure affichée : les 120 dernières, ou celles de la durée réglée.</summary>
    private int FirstVisible()
    {
        var count = _points.Count;
        if (!(SecondsOverride > 0) || count == 0) return Math.Max(0, count - Capacity);
        var oldest = _times[^1] - TimeSpan.FromSeconds(SecondsOverride);
        var first = 0;
        while (first < count - 1 && _times[first] < oldest) first++;
        return first;
    }

    /// <summary>Nombre de mesures actuellement dans la fenêtre affichée.</summary>
    public int VisibleSamples => _points.Count - FirstVisible();

    private void Trim()
    {
        if (_points.Count <= HistoryCapacity) return;
        var extra = _points.Count - HistoryCapacity;
        _points.RemoveRange(0, extra);
        _times.RemoveRange(0, extra);
    }
    private IReadOnlyList<Color> _colors = Array.Empty<Color>();

    /// <summary>Couleur de chaque série ; changer le nombre de séries vide l'historique.</summary>
    public IReadOnlyList<Color> Colors
    {
        get => _colors;
        set
        {
            if (value.Count != _colors.Count) { _points.Clear(); _times.Clear(); ResetScroll(); }
            _colors = value.ToList();
            InvalidateVisual();
        }
    }

    public int Count => _points.Count;

    public void Push(double?[] values) => Push(values, DateTime.UtcNow);

    /// <summary>Ajoute une mesure faite à l'instant <paramref name="at"/>.</summary>
    public void Push(double?[] values, DateTime at)
    {
        _points.Add(values);
        _times.Add(at);
        Trim();
        NoteSample();
    }

    public void Load(IEnumerable<double?[]> history)
    {
        _points.Clear();
        _times.Clear();
        _points.AddRange(history);
        // Les heures d'un historique rechargé sont supposées régulières, la dernière mesure étant la plus récente.
        var now = DateTime.UtcNow;
        for (var i = 0; i < _points.Count; i++) _times.Add(now - TimeSpan.FromSeconds((_points.Count - 1 - i) * SampleSeconds));
        Trim();
        ResetScroll();
    }

    private const double Left = 22; // place des graduations

    protected override Rect PlotRect(double width, double height) => new(Left, 0, Math.Max(0, width - Left), height);

    // Durée réglée : l'unité est la seconde (position selon l'heure de la mesure) ; sinon l'unité est la mesure (une par pas).
    protected override double PixelsPerUnit(double width, double height)
    {
        var plot = Math.Max(0, width - Left);
        return SecondsOverride > 0 ? plot / SecondsOverride : plot / (Capacity - 1);
    }

    protected override double UnitsPerInterval(double intervalSeconds) => SecondsOverride > 0 ? intervalSeconds : 1;

    protected override double LatestSpacing()
    {
        if (_times.Count < 2) return 0;
        return SecondsOverride > 0 ? Math.Max(0, (_times[^1] - _times[^2]).TotalSeconds) : 1;
    }

    protected override void DrawBackdrop(DrawingContext dc, double w, double h)
    {
        const double left = Left;

        var grid = new Pen(new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)), 1);
        grid.Freeze();
        var labelBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));
        labelBrush.Freeze();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // Trois repères régulièrement espacés dans l'échelle choisie (40, 60, 80 °C par défaut).
        var step = (_max - _min) / 4;
        foreach (var t in new[] { _min + step, _min + 2 * step, _min + 3 * step })
        {
            var y = Y(t, h);
            dc.DrawLine(grid, new Point(left, y), new Point(w, y));
            var text = new FormattedText(t.ToString("0", CultureInfo.InvariantCulture) + "°", CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, labelBrush, dpi);
            dc.DrawText(text, new Point(0, y - text.Height / 2));
        }
    }

    protected override void DrawCurves(DrawingContext dc, double w, double h)
    {
        var plot = Math.Max(0, w - Left);
        var first = FirstVisible();
        var n = _points.Count;
        if (n - first < 2) return;
        var windowed = SecondsOverride > 0;
        var ppu = PixelsPerUnit(w, h);
        var lead = Lead;
        // Ancienneté d'une mesure (secondes ou rangs) ; la dernière est posée Lead unités à droite du bord, d'où elle glisse.
        double Age(int i) => windowed ? (_times[^1] - _times[i]).TotalSeconds : n - 1 - i;
        Func<int, double> xOf = i => w + (lead - Age(i)) * ppu;
        // Une mesure au moins est gardée au-delà de la fenêtre + l'avance : le glissement n'y laisse aucun vide à gauche.
        var span = windowed ? SecondsOverride : Capacity - 1;
        var from = 0;
        while (from + 1 < n && Age(from + 1) >= span + lead) from++;
        from = Math.Min(from, Math.Max(0, first - 1));
        var smoothing = CurveGeometry.Parse(Smoothing);
        // La première série est dessinée en dernier : elle reste au-dessus des autres.
        for (var s = _colors.Count - 1; s >= 0; s--)
        {
            var series = s;
            Series(dc, i => series < _points[i].Length ? _points[i][series] : null, _colors[s], xOf, from, h, smoothing, plot);
        }
    }

    private void Series(DrawingContext dc, Func<int, double?> value, Color color, Func<int, double> xOf, int from, double h, CurveSmoothing smoothing, double plot)
    {
        var pen = CurveGeometry.RoundPen(Frozen(new SolidColorBrush(color)), _thickness * (double.IsFinite(ThicknessScale) ? Math.Clamp(ThicknessScale, 0.2, 3) : 1));
        var fill = _fill && FillEnabled ? CurveGeometry.FillBrush(color, FillOpacity) : null;
        var run = new List<Point>();
        var firstRun = true;
        void Flush()
        {
            if (run.Count >= 2)
            {
                // Début d'un historique encore incomplet : fondu d'apparition au lieu d'une coupe verticale.
                var fade = firstRun && run[0].X > Left + 0.5;
                if (fade) CurveGeometry.PushFadeIn(dc, run[0].X, FadeWidth(plot));
                if (fill is not null) dc.DrawGeometry(fill, null, CurveGeometry.Area(run, smoothing, h));
                dc.DrawGeometry(null, pen, CurveGeometry.Line(run, smoothing));
                if (fade) dc.Pop();
            }
            if (run.Count > 0) firstRun = false;
            run.Clear();
        }
        for (var i = from; i < _points.Count; i++)
        {
            if (value(i) is { } t) run.Add(new Point(xOf(i), Y(t, h)));
            else Flush();
        }
        Flush();
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private double Y(double t, double h) => 2 + (1 - (Math.Clamp(t, _min, _max) - _min) / (_max - _min)) * (h - 4);
}
