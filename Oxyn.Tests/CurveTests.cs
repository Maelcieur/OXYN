using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Services;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// Courbes (réseau, températures, blocs « Courbe ») : lissage monotone qui ne dépasse jamais les valeurs réelles, glissement fluide entre
/// deux mesures (arrêt quand les animations sont coupées, l'élément masqué ou la session verrouillée), surface dégradée, rendu sans fenêtre
/// et absence de fuite d'abonnement. Les captures PNG sont écrites si la variable OXYN_TEST_CAPTURES désigne un dossier.
/// </summary>
public class CurveTests
{
    private static void RunOnSta(Action action) { lock (StaGate.Lock) RunOnStaUnlocked(action); }

    private static void RunOnStaUnlocked(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    private static Point Eval(Point p0, CurveGeometry.Bezier s, double t)
    {
        var u = 1 - t;
        double X(double a, double b, double c, double d) => u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
        return new Point(X(p0.X, s.C1.X, s.C2.X, s.End.X), X(p0.Y, s.C1.Y, s.C2.Y, s.End.Y));
    }

    // ---------- Lissage ----------

    [Theory]
    [InlineData(CurveSmoothing.Light)]
    [InlineData(CurveSmoothing.Strong)]
    public void Lissage_PasseParLesPoints_EtNeDepasseJamaisLesValeurs(CurveSmoothing smoothing)
    {
        // Pics, plateaux et valeur nulle (y = 99 : le bas du cadre) : aucun creux ni aucune bosse ne doit apparaître.
        var points = new[]
        {
            new Point(0, 99), new Point(10, 99), new Point(20, 5), new Point(30, 5), new Point(40, 90), new Point(50, 88),
            new Point(60, 10), new Point(75, 10), new Point(80, 99), new Point(95, 60)
        };
        var segments = CurveGeometry.Segments(points, smoothing);
        Assert.Equal(points.Length - 1, segments.Length);
        var low = points.Min(p => p.Y);
        var high = points.Max(p => p.Y);
        for (var i = 0; i < segments.Length; i++)
        {
            Assert.Equal(points[i + 1], segments[i].End);
            Assert.Equal(points[i], Eval(points[i], segments[i], 0));
            var lo = Math.Min(points[i].Y, points[i + 1].Y) - 1e-9;
            var hi = Math.Max(points[i].Y, points[i + 1].Y) + 1e-9;
            var previousX = double.NegativeInfinity;
            for (var k = 0; k <= 50; k++)
            {
                var p = Eval(points[i], segments[i], k / 50.0);
                Assert.InRange(p.Y, lo, hi);
                Assert.InRange(p.Y, low - 1e-9, high + 1e-9);
                Assert.True(p.X >= previousX - 1e-9, "la courbe ne revient jamais en arrière");
                previousX = p.X;
            }
        }
    }

    [Fact]
    public void Lissage_Aucun_RestePolygonal_LegerEtFortArrondissent()
    {
        var points = new[] { new Point(0, 50), new Point(10, 40), new Point(20, 25), new Point(30, 20) };
        foreach (var s in CurveGeometry.Segments(points, CurveSmoothing.None))
            Assert.Equal(s.End, s.C2);
        var light = CurveGeometry.Segments(points, CurveSmoothing.Light)[1];
        var strong = CurveGeometry.Segments(points, CurveSmoothing.Strong)[1];
        Assert.NotEqual(points[1].Y, light.C1.Y);
        // La pente conservée est plus forte avec le lissage fort.
        Assert.True(Math.Abs(strong.C1.Y - points[1].Y) > Math.Abs(light.C1.Y - points[1].Y) - 1e-9);
        Assert.Equal(CurveSmoothing.Light, CurveGeometry.Parse(null));
        Assert.Equal(CurveSmoothing.Light, CurveGeometry.Parse("n'importe quoi"));
        Assert.Equal(CurveSmoothing.None, CurveGeometry.Parse("None"));
        Assert.Equal(CurveSmoothing.Strong, CurveGeometry.Parse("strong"));
    }

    // ---------- Défilement ----------

    [Fact]
    public void Decalage_ModeleDeDefilement_ContinuQuelQueSoitLIntervalle()
    {
        var scroll = new CurveScroll();
        Func<double, double> perInterval = i => i;
        // Un intervalle isolé très long ne fausse pas la moyenne.
        Assert.Equal(1.0, CurveGeometry.SmoothInterval(0, 1.0), 9);
        Assert.InRange(CurveGeometry.SmoothInterval(1.0, 600), 1.0, 4.0);

        scroll.Note(0, 0, perInterval, true);
        Assert.Equal(0, scroll.Lead);
        Assert.Equal(0, scroll.Interval);
        scroll.Note(1.5, 1.5, perInterval, true);
        Assert.Equal(1.5, scroll.Interval, 9);
        var frame = scroll.Current;
        Assert.Equal(1.5, frame.Lead, 9);                 // la dernière mesure est un intervalle à droite du bord
        Assert.Equal(0, frame.Advance(1.5, true), 9);
        Assert.True(frame.Advance(2.25, true) > 0);
        Assert.Equal(frame.Lead, frame.Advance(99, true), 9);   // mesure en retard : la courbe attend au bord, sans reculer
        Assert.True(frame.IsSettled(99, true));
        Assert.Equal(frame.Lead, frame.Advance(1.5, false), 9); // rendu statique : la dernière mesure est au bord

        // Continuité : la position écran de l'ancienne dernière mesure est la même juste avant et juste après l'arrivée de la suivante,
        // même si elle arrive tôt, tard, ou si l'écart de mesures ne suit pas l'intervalle moyen.
        var previousArrival = 1.5;
        foreach (var arrival in new[] { 2.0, 2.6, 4.1, 4.9, 6.0 })
        {
            var spacing = arrival - previousArrival; // en secondes : l'écart entre mesures suit l'horloge
            previousArrival = arrival;
            var before = scroll.Current;
            var oldNewestScreen = before.Lead - before.Advance(arrival, true);
            scroll.Note(arrival, spacing, perInterval, true);
            var after = scroll.Current;
            var previousNewestScreen = after.Lead - after.Advance(arrival, true) - spacing;
            Assert.Equal(oldNewestScreen, previousNewestScreen, 9);
            Assert.InRange(after.Lead, 0, CurveScroll.MaxLead * scroll.Interval + 1e-9);
        }
    }

    private static int SessionSubscribers(Func<object?, bool> owner)
    {
        var field = typeof(SessionActivity).GetField("PausedChanged", BindingFlags.NonPublic | BindingFlags.Static)!;
        return (field.GetValue(null) as Delegate)?.GetInvocationList().Count(d => owner(d.Target)) ?? 0;
    }

    private static Window Host(FrameworkElement content)
    {
        var window = new Window { Width = 320, Height = 160, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000, Content = content };
        window.Show();
        Flush(window);
        return window;
    }

    private static void Flush(Window window) => window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });

    [Fact]
    public void Glissement_SuitLeTemps_EtS_ArreteQuandIlLeFaut()
        => RunOnSta(() =>
        {
            using var isolatedSession = SessionActivity.IsolateForThread(); // la pause simulée reste propre à ce fil
            const int baseline = 0;
            var now = 100.0;
            var spark = new Sparkline { Width = 200, Height = 60, Clock = () => now };
            var window = Host(spark);
            try
            {
                Assert.True(spark.IsLoaded);
                Assert.Equal(baseline + 1, SessionSubscribers(t => ReferenceEquals(t, spark)));
                Assert.False(spark.IsScrolling, "rien à faire sans mesure");

                var step = 200 / 39.0; // largeur d'une mesure
                spark.Push(1, 1);
                now = 101;
                spark.Push(2, 1);
                Flush(window); // dessin : la géométrie et le décalage sont figés ensemble
                Assert.Equal(1.0, spark.SampleInterval, 6);
                Assert.Equal(1.0, spark.ScrollLead, 6); // la dernière mesure est une mesure à droite du bord
                Assert.True(spark.IsScrolling);
                Assert.Equal(0, spark.ScrollShift, 6); // mesure à peine arrivée : rien n'a bougé
                now = 101.5;
                spark.TickScroll();
                Assert.InRange(spark.ScrollShift, -step * 0.6, -step * 0.2); // glisse vers la gauche
                var halfway = spark.ScrollShift;
                now = 101.75;
                spark.TickScroll();
                Assert.True(spark.ScrollShift < halfway);
                now = 110;
                spark.TickScroll();
                Assert.Equal(-step, spark.ScrollShift, 6);
                Assert.False(spark.IsScrolling, "dernière mesure arrivée au bord : le minuteur s'arrête");

                // Animations coupées (ressource AnimationScale du thème ou du module) : rendu statique, la dernière mesure est au bord.
                window.Resources["AnimationScale"] = 0.0;
                Flush(window);
                Assert.Equal(0.0, spark.AnimationScale);
                now = 111;
                spark.Push(3, 1);
                Flush(window);
                Assert.False(spark.IsScrolling);
                Assert.Equal(-spark.ScrollLead * step, spark.ScrollShift, 6);
                window.Resources["AnimationScale"] = 1.0;
                Flush(window);

                // Session verrouillée.
                now = 112;
                spark.Push(4, 1);
                Flush(window);
                Assert.True(spark.IsScrolling);
                SessionActivity.Apply(locked: true, suspended: null);
                try
                {
                    Assert.False(spark.IsScrolling);
                    Assert.Equal(-spark.ScrollLead * step, spark.ScrollShift, 6);
                    now = 113;
                    spark.Push(5, 1);
                    Assert.False(spark.IsScrolling);
                }
                finally { SessionActivity.Apply(locked: false, suspended: null); }

                // Élément masqué.
                now = 114;
                spark.Push(6, 1);
                Flush(window);
                Assert.True(spark.IsScrolling);
                spark.Visibility = Visibility.Collapsed;
                Assert.False(spark.IsScrolling);
                Assert.Equal(-spark.ScrollLead * step, spark.ScrollShift, 6);
                spark.Visibility = Visibility.Visible;
            }
            finally
            {
                window.Content = null;
                window.Close();
                Flush(window);
            }
            // Hors de l'arbre visuel : plus d'abonnement ni de minuteur.
            Assert.False(spark.IsSubscribed);
            Assert.False(spark.IsScrolling);
            Assert.Equal(baseline, SessionSubscribers(t => ReferenceEquals(t, spark)));
        });

    [Fact]
    public void Glissement_Temperatures_MemeComportement_EtPasDeFuite()
        => RunOnSta(() =>
        {
            const int baseline = 0;
            var now = 10.0;
            var chart = new TemperatureChart { Width = 300, Height = 100, Clock = () => now };
            chart.Colors = new[] { Colors.OrangeRed, Colors.DeepSkyBlue };
            for (var round = 0; round < 3; round++)
            {
                var window = Host(chart);
                Assert.Equal(baseline + 1, SessionSubscribers(t => ReferenceEquals(t, chart))); // jamais deux abonnements, même après plusieurs affichages
                chart.Push(new double?[] { 40, 50 });
                now += 1.5;
                chart.Push(new double?[] { 45, 52 });
                Flush(window);
                Assert.True(chart.IsScrolling);
                now += 0.75;
                chart.TickScroll();
                Assert.InRange(chart.ScrollShift, -4, -0.2); // glisse vers la gauche, le bord droit reste couvert
                window.Content = null;
                window.Close();
                Flush(window);
                Assert.Equal(baseline, SessionSubscribers(t => ReferenceEquals(t, chart)));
                Assert.False(chart.IsScrolling);
            }
        });

    [Fact]
    public void Bloc_Courbe_DesabonneAuDdechargement()
        => RunOnSta(() =>
        {
            const int baseline = 0;
            var content = new BuiltWidgetContent();
            var block = new BuilderBlock { Id = "g", Type = "Graph", Source = "s", Width = 200, Height = 80 };
            content.Apply(new ModuleDesign { Blocks = new List<BuilderBlock> { block } });
            var window = Host(content);
            try
            {
                Assert.Equal(baseline + 1, SessionSubscribers(t => t?.GetType().Name == "GraphView" && ReferenceEquals(t.GetType().GetField("_b", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(t), block)));
                for (var i = 0; i < 5; i++)
                    content.Update(new Dictionary<string, SensorReading> { ["s"] = new("s", "g", "n", "%", 10 + i * 7) });
            }
            finally
            {
                window.Content = null;
                window.Close();
                Flush(window);
            }
            Assert.Equal(baseline, SessionSubscribers(t => t?.GetType().Name == "GraphView" && ReferenceEquals(t.GetType().GetField("_b", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(t), block)));
        });

    // ---------- Rendu ----------

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    private static BitmapSource Render(FrameworkElement element, double width, double height)
    {
        var backdrop = new Border { Width = width, Height = height, Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x25)), Child = element };
        var root = new Grid { Width = width, Height = height, Children = { backdrop } };
        ThemeService.ApplyTheme(root.Resources, new ThemeSettings());
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        return bitmap;
    }

    private static void Save(string name, params BitmapSource[] rows)
    {
        var folder = Environment.GetEnvironmentVariable("OXYN_TEST_CAPTURES");
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        var drawing = new DrawingVisual();
        double y = 0, width = rows.Max(r => r.PixelWidth);
        using (var dc = drawing.RenderOpen())
            foreach (var row in rows)
            {
                dc.DrawImage(row, new Rect(0, y, row.PixelWidth, row.PixelHeight));
                y += row.PixelHeight + 6;
            }
        var sheet = new RenderTargetBitmap((int)width, (int)y, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(sheet));
        using var stream = File.Create(Path.Combine(folder, name));
        encoder.Save(stream);
    }

    private static Sparkline Network(string smoothing, bool fill)
    {
        var spark = new Sparkline { Smoothing = smoothing, FillEnabled = fill, MinimumScale = 100 };
        var start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 60; i++)
        {
            var burst = i % 17 is >= 10 and <= 12 ? 900 : 0;
            spark.Push(120 + 80 * Math.Sin(i / 3.0) + burst, 30 + 20 * Math.Cos(i / 4.0), start.AddSeconds(i));
        }
        return spark;
    }

    private static TemperatureChart Temperatures(string smoothing, bool fill)
    {
        var chart = new TemperatureChart { Smoothing = smoothing, FillEnabled = fill };
        chart.Colors = new[] { Color.FromRgb(0xFF, 0x6B, 0x4A), Color.FromRgb(0x4A, 0xC8, 0xFF), Color.FromRgb(0x7B, 0xE0, 0x8A) };
        var start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 120; i++)
            chart.Push(new double?[]
            {
                62 + 14 * Math.Sin(i / 9.0) + (i % 23 == 0 ? 12 : 0),
                48 + 6 * Math.Sin(i / 14.0 + 1),
                i is > 50 and < 60 ? null : 38 + 3 * Math.Cos(i / 7.0)
            }, start.AddSeconds(i * 1.5));
        return chart;
    }

    private static BitmapSource Block(string smoothing, bool fill)
    {
        var content = new BuiltWidgetContent();
        var block = new BuilderBlock { Id = "g", Type = "Graph", Source = "s", Label = "Charge", Width = 360, Height = 110, Smoothing = smoothing, Fill = fill };
        content.Apply(new ModuleDesign { Blocks = new List<BuilderBlock> { block } });
        var root = new Grid { Width = 380, Height = 130 };
        ThemeService.ApplyTheme(root.Resources, new ThemeSettings());
        root.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x25)), Child = content });
        root.Measure(new Size(380, 130));
        root.Arrange(new Rect(0, 0, 380, 130));
        root.UpdateLayout();
        // Une mesure toutes les 1,5 s (horloge simulée) : l'abscisse d'une mesure suit son heure.
        var clock = 0.0;
        BuiltWidgetContent.ClockOverride = () => clock;
        try
        {
            for (var i = 0; i < 60; i++)
            {
                clock = i * 1.5;
                content.Update(new Dictionary<string, SensorReading> { ["s"] = new("s", "g", "n", "%", (float)(45 + 35 * Math.Sin(i / 4.0) + (i % 19 == 0 ? 15 : 0))) });
            }
        }
        finally { BuiltWidgetContent.ClockOverride = null; }
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(380, 130, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        return bitmap;
    }

    [Fact]
    public void Rendu_Sparkline_AvecEtSansSurface_Lissages()
        => RunOnSta(() =>
        {
            var rows = new List<BitmapSource>();
            var images = new Dictionary<string, byte[]>();
            foreach (var smoothing in new[] { "None", "Light", "Strong" })
                foreach (var fill in new[] { true, false })
                {
                    var image = Render(Network(smoothing, fill), 360, 90);
                    images[$"{smoothing}/{fill}"] = Pixels(image);
                    if (fill) rows.Add(image);
                }
            Assert.NotEqual(Convert.ToBase64String(images["None/True"]), Convert.ToBase64String(images["Strong/True"]));
            Assert.NotEqual(Convert.ToBase64String(images["Light/True"]), Convert.ToBase64String(images["Strong/True"]));
            Assert.NotEqual(Convert.ToBase64String(images["Light/True"]), Convert.ToBase64String(images["Light/False"]));
            Save("courbes-reseau.png", rows.ToArray());
            Save("courbes-reseau-sans-surface.png", Render(Network("Light", false), 360, 90));
        });

    [Fact]
    public void Rendu_Temperatures_AvecEtSansSurface_Lissages()
        => RunOnSta(() =>
        {
            var rows = new List<BitmapSource>();
            var none = Pixels(Render(Temperatures("None", true), 380, 130));
            foreach (var smoothing in new[] { "None", "Light", "Strong" })
                rows.Add(Render(Temperatures(smoothing, true), 380, 130));
            Assert.NotEqual(Convert.ToBase64String(none), Convert.ToBase64String(Pixels(rows[2])));
            var plain = Render(Temperatures("Light", false), 380, 130);
            Assert.NotEqual(Convert.ToBase64String(Pixels(rows[1])), Convert.ToBase64String(Pixels(plain)));
            Save("courbes-temperatures.png", rows.ToArray());
            Save("courbes-temperatures-sans-surface.png", plain);
        });

    [Fact]
    public void Rendu_BlocCourbe_AvecEtSansSurface_Lissages()
        => RunOnSta(() =>
        {
            var rows = new[] { Block("None", true), Block("Light", true), Block("Strong", true) };
            Assert.NotEqual(Convert.ToBase64String(Pixels(rows[0])), Convert.ToBase64String(Pixels(rows[2])));
            var plain = Block("Light", false);
            Assert.NotEqual(Convert.ToBase64String(Pixels(rows[1])), Convert.ToBase64String(Pixels(plain)));
            Save("courbes-bloc.png", rows);
            Save("courbes-bloc-sans-surface.png", plain);
        });

    [Fact]
    public void Rendu_CascadeDuStyle_LissageEtOpaciteDeSurface()
        => RunOnSta(() =>
        {
            var spark = new Sparkline();
            var host = new StackPanel { Children = { spark } };
            var root = new Grid { Children = { host } };
            var own = new Oxyn.Services.Styling.StyleValues();
            own.Set("graph.smoothing", "Strong");
            own.Set("graph.fillOpacity", 0.8);
            ThemeService.ApplyElementStyle(host.Resources, null, own);
            root.Measure(new Size(300, 100));
            root.Arrange(new Rect(0, 0, 300, 100));
            Assert.Equal("Strong", spark.Smoothing);
            Assert.Equal(0.8, spark.FillOpacity);
            ThemeService.ApplyElementStyle(host.Resources, null, null);
            Assert.Equal("Light", spark.Smoothing); // défaut du catalogue : léger
            Assert.Equal(0.35, spark.FillOpacity);
        });

    [Fact]
    public void Cout_TroisCourbes_Estime()
        => RunOnSta(() =>
        {
            var spark = Network("Light", true);
            var chart = Temperatures("Light", true);
            var sparkHost = new Border { Width = 300, Height = 90, Child = spark };
            var chartHost = new Border { Width = 300, Height = 110, Child = chart };
            var block = Block("Light", true);
            void Layout(FrameworkElement e, double w, double h) { e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout(); }
            Layout(sparkHost, 300, 90);
            Layout(chartHost, 300, 110);
            const int rounds = 200;
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < rounds; i++)
            {
                spark.Push(100 + i % 50, 20);
                chart.Push(new double?[] { 50 + i % 20, 45, 40 });
                Layout(sparkHost, 300, 90);
                Layout(chartHost, 300, 110);
            }
            var perSample = watch.Elapsed.TotalMilliseconds / rounds;
            var folder = Environment.GetEnvironmentVariable("OXYN_TEST_CAPTURES");
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                File.WriteAllText(Path.Combine(folder, "courbes-cout.txt"),
                    $"Redessin des deux courbes de module (réseau + températures 3 séries) : {perSample:0.000} ms par mesure ({rounds} mesures){Environment.NewLine}");
            Assert.True(perSample < 20, $"{perSample} ms par mesure");
            Assert.NotNull(block);
        });
}
