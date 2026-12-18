using System.IO;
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
/// Continuité des courbes qui défilent : aucun saut à l'arrivée d'une mesure (bord droit), bord droit et bord gauche toujours couverts
/// pendant tout le glissement, gigue de l'intervalle, changement de période, démarrage avec un historique partiel. Les mesures se font sur
/// de vrais rendus (bitmap) de la courbe hébergée dans une fenêtre, avec une horloge simulée. Les captures PNG « continuite-*.png » sont
/// écrites si la variable OXYN_TEST_CAPTURES désigne un dossier.
/// </summary>
public class CurveContinuityTests
{
    private const int W = 240, H = 80;
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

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
        Assert.True(thread.Join(TimeSpan.FromSeconds(120)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    private static void Flush(Window window) => window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });

    /// <summary>Hôte : fenêtre hors écran, fond sombre, élément à la taille exacte de la capture.</summary>
    private sealed class Rig : IDisposable
    {
        public readonly Window Window;
        public readonly Border Frame;
        public double Now = 100;

        public Rig(FrameworkElement element)
        {
            element.Width = W;
            element.Height = H;
            Frame = new Border { Width = W, Height = H, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1E)), Child = element };
            Window = new Window
            {
                SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000,
                Content = Frame
            };
            ThemeService.ApplyTheme(Window.Resources, new ThemeSettings());
            Window.Show();
            Flush(Window);
        }

        public BitmapSource Shot()
        {
            Flush(Window);
            Frame.UpdateLayout();
            return Capture(Frame);
        }

        public void Dispose()
        {
            Window.Content = null;
            Window.Close();
            Flush(Window);
        }
    }

    /// <summary>Rendu de l'élément à l'origine de la capture (un rendu direct tiendrait compte de sa position dans la fenêtre).</summary>
    private static BitmapSource Capture(FrameworkElement element)
    {
        var brush = new VisualBrush(element) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, W, H), ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, W, H), AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawRectangle(brush, null, new Rect(0, 0, W, H));
        var bitmap = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>Hauteur du premier pixel « tracé » de chaque colonne (au-dessus du bas du cadre), ou -1 s'il n'y en a pas.</summary>
    private static double[] TopEdge(BitmapSource bitmap)
    {
        var pixels = Pixels(bitmap);
        var top = new double[W];
        for (var x = 0; x < W; x++)
        {
            top[x] = -1;
            for (var y = 2; y < H - 8; y++)
            {
                var i = (y * W + x) * 4;
                // Fond (14,16,1E) : un pixel de trait s'en écarte nettement (rouge/vert/bleu, selon la couleur de la courbe).
                if (Math.Abs(pixels[i + 2] - 0x14) + Math.Abs(pixels[i + 1] - 0x16) + Math.Abs(pixels[i] - 0x1E) > 70) { top[x] = y; break; }
            }
        }
        return top;
    }

    /// <summary>Meilleur décalage horizontal (en pixels, de -4 à 4) qui rapproche deux tracés, et l'écart moyen restant à ce décalage.</summary>
    private static (int Shift, double Error) BestShift(double[] before, double[] after, int from, int to)
    {
        var best = (Shift: 0, Error: double.MaxValue);
        for (var d = -4; d <= 4; d++)
        {
            double sum = 0;
            var count = 0;
            for (var x = from; x < to; x++)
            {
                var a = before[x];
                var b = after[x + d];
                if (a < 0 && b < 0) continue;
                sum += a < 0 || b < 0 ? 40 : Math.Abs(a - b);
                count++;
            }
            var error = count == 0 ? 0 : sum / count;
            if (error < best.Error - 1e-9 || (Math.Abs(error - best.Error) <= 1e-9 && Math.Abs(d) < Math.Abs(best.Shift))) best = (d, error);
        }
        return best;
    }

    private static double Wave(int i) => 55 + 28 * Math.Sin(i / 1.7) + (i % 7 == 0 ? 7 : 0);

    // ---------- Fabriques ----------

    private sealed class Case
    {
        public required string Name;
        public required FrameworkElement Element;
        public required Action<int, double> Push;      // rang de la mesure, instant (secondes) de la mesure
        public required Func<double> Lead;
        public required Action Tick;
        public required int ColumnFrom, ColumnTo;       // zone de colonnes comparées (hors point du bord)
        public required int RightColumn, LeftColumn;    // colonnes où le tracé doit toujours être présent
        public required Func<double> ClockOf;
    }

    private static Case NetworkCase(Rig[] holder, double seconds, bool fill = false)
    {
        var spark = new Sparkline { SecondsOverride = seconds, FillEnabled = fill, MaxOverride = 100, StartColor = Colors.Cyan, EndColor = Colors.Cyan };
        var rig = new Rig(spark);
        holder[0] = rig;
        spark.Clock = () => rig.Now;
        return new Case
        {
            Name = "reseau", Element = spark, Lead = () => spark.ScrollLead, Tick = spark.TickScroll,
            Push = (i, at) => spark.Push(Wave(i), 0, Start.AddSeconds(at)),
            ColumnFrom = 6, ColumnTo = W - 12, RightColumn = W - 1, LeftColumn = 1, ClockOf = () => rig.Now
        };
    }

    private static Case TemperatureCase(Rig[] holder, double seconds, bool fill = false)
    {
        var chart = new TemperatureChart { SecondsOverride = seconds, FillEnabled = fill };
        chart.SetLook(2, fill, 0, 100);
        chart.Colors = new[] { Colors.OrangeRed };
        var rig = new Rig(chart);
        holder[0] = rig;
        chart.Clock = () => rig.Now;
        return new Case
        {
            Name = "temperatures", Element = chart, Lead = () => chart.ScrollLead, Tick = chart.TickScroll,
            Push = (i, at) => chart.Push(new double?[] { Wave(i) }, Start.AddSeconds(at)),
            ColumnFrom = 30, ColumnTo = W - 4, RightColumn = W - 1, LeftColumn = 24, ClockOf = () => rig.Now
        };
    }

    private static IEnumerable<Func<Rig[], Case>> Factories(double seconds) => new Func<Rig[], Case>[]
    {
        h => NetworkCase(h, seconds),
        h => TemperatureCase(h, seconds)
    };

    // ---------- Tests ----------

    [Theory]
    [InlineData(30.0, false)]
    [InlineData(0.0, false)]
    [InlineData(10.0, true)]
    public void ArriveeDUneMesure_AucunSautDuTrace_QuelQueSoitLIntervalle(double seconds, bool jitter)
        => RunOnSta(() =>
        {
            foreach (var factory in Factories(seconds))
            {
                var holder = new Rig[1];
                var c = factory(holder);
                using var rig = holder[0];
                // Intervalles réguliers de 1,5 s, ou gigue entre 1 s et 2 s.
                var intervals = jitter ? new[] { 1.0, 2.0, 1.2, 1.9, 1.0, 2.0, 1.4, 1.6 } : new[] { 1.5 };
                double t = 0;
                var worst = 0;
                var worstError = 0.0;
                for (var i = 0; i < 70; i++)
                {
                    t += intervals[i % intervals.Length];
                    rig.Now = 100 + t;
                    if (i > 40)
                    {
                        // Juste avant l'arrivée (état précédent à cet instant) puis juste après : même tracé, au pixel près.
                        c.Tick();
                        var before = TopEdge(rig.Shot());
                        c.Push(i, t);
                        var after = TopEdge(rig.Shot());
                        var (shift, error) = BestShift(before, after, c.ColumnFrom, c.ColumnTo);
                        Assert.True(Math.Abs(shift) <= 1, $"{c.Name} ({seconds} s, gigue {jitter}) : décalage de {shift} px à la mesure {i}");
                        worst = Math.Max(worst, Math.Abs(shift));
                        worstError = Math.Max(worstError, error);
                        // Au même décalage nul, le tracé reste quasiment identique (la pente du lissage peut bouger de quelques pixels en hauteur).
                        Assert.True(error < 3.5, $"{c.Name} : écart moyen {error:0.0} px à la mesure {i}");
                    }
                    else
                    {
                        c.Push(i, t);
                        c.Tick();
                    }
                }
                Assert.True(worst <= 1);
            }
        });

    [Theory]
    [InlineData(30.0, false)]
    [InlineData(0.0, false)]
    [InlineData(10.0, true)]
    public void BordsDroitEtGauche_ToujoursCouverts_PendantToutLeGlissement(double seconds, bool jitter)
        => RunOnSta(() =>
        {
            foreach (var factory in Factories(seconds))
            {
                var holder = new Rig[1];
                var c = factory(holder);
                using var rig = holder[0];
                var intervals = jitter ? new[] { 1.0, 2.0, 1.2, 1.9, 1.0, 2.0, 1.4, 1.6 } : new[] { 1.5 };
                double t = 0;
                // Historique plein : assez de mesures pour remplir toute la période (jusqu'à 400 mesures à 1,5 s).
                var count = seconds > 0 ? (int)(seconds / 1.2) + 40 : 160;
                for (var i = 0; i < count; i++)
                {
                    t += intervals[i % intervals.Length];
                    rig.Now = 100 + t;
                    c.Push(i, t);
                }
                var uncovered = new List<string>();
                // Dix instants à chaque intervalle, sur douze mesures : du glissement et de l'attente d'une mesure en retard.
                for (var k = 0; k < 12; k++)
                {
                    t += intervals[(count + k) % intervals.Length];
                    rig.Now = 100 + t;
                    c.Push(count + k, t);
                    var interval = intervals[(count + k + 1) % intervals.Length];
                    for (var s = 0; s <= 10; s++)
                    {
                        rig.Now = 100 + t + interval * s / 10.0 * 0.98;
                        c.Tick();
                        var top = TopEdge(rig.Shot());
                        if (top[c.RightColumn] < 0) uncovered.Add($"droite k={k} s={s}");
                        if (top[c.RightColumn - 8] < 0) uncovered.Add($"droite-8 k={k} s={s}");
                        if (top[c.LeftColumn] < 0) uncovered.Add($"gauche k={k} s={s}");
                        if (top[c.LeftColumn + 2] < 0) uncovered.Add($"gauche+2 k={k} s={s}");
                    }
                }
                Assert.True(uncovered.Count == 0, $"{c.Name} ({seconds} s, gigue {jitter}) : bord non couvert à {string.Join(", ", uncovered.Take(8))}");
            }
        });

    [Fact]
    public void ChangementDePeriode_PuisReprise_RestePropre()
        => RunOnSta(() =>
        {
            var holder = new Rig[1];
            var c = NetworkCase(holder, 30);
            using var rig = holder[0];
            var spark = (Sparkline)c.Element;
            double t = 0;
            for (var i = 0; i < 60; i++) { t += 1.5; rig.Now = 100 + t; c.Push(i, t); }
            spark.SecondsOverride = 10;
            for (var i = 60; i < 80; i++)
            {
                t += 1.5;
                rig.Now = 100 + t;
                c.Tick();
                var before = TopEdge(rig.Shot());
                c.Push(i, t);
                var after = TopEdge(rig.Shot());
                if (i >= 64) Assert.True(Math.Abs(BestShift(before, after, c.ColumnFrom, c.ColumnTo).Shift) <= 1, $"saut après changement de période, mesure {i}");
                Assert.True(after[W - 1] >= 0 || i < 62, $"bord droit vide à la mesure {i}");
            }
        });

    [Fact]
    public void Demarrage_HistoriquePartiel_CommenceEnFondu_EtLeBordDroitEstCouvert()
        => RunOnSta(() =>
        {
            foreach (var fill in new[] { true })
            {
                var holder = new Rig[1];
                var spark = new Sparkline { SecondsOverride = 0, FillEnabled = fill, MaxOverride = 100, StartColor = Colors.Cyan, EndColor = Colors.Cyan };
                var rig = new Rig(spark);
                spark.Clock = () => rig.Now;
                using var _ = rig;
                double t = 0;
                var frames = new List<BitmapSource>();
                for (var i = 0; i < 22; i++)
                {
                    t += 1.5;
                    rig.Now = 100 + t;
                    spark.Push(60 + 25 * Math.Sin(i), 0, Start.AddSeconds(t));
                    spark.TickScroll();
                    if (i >= 3)
                    {
                        var shot = rig.Shot();
                        var top = TopEdge(shot);
                        Assert.True(top[W - 1] >= 0, $"bord droit vide à la mesure {i}");
                        if (i % 3 == 2) frames.Add(shot);
                    }
                }
                // Le début est en fondu : juste après la coupe, la surface est nettement plus transparente que plus loin.
                Save("continuite-demarrage.png", frames.ToArray());
                var last = Pixels(rig.Shot());
                int FillAlpha(int x) { var i = ((H - 12) * W + x) * 4; return Math.Abs(last[i + 2] - 0x14) + Math.Abs(last[i + 1] - 0x16) + Math.Abs(last[i] - 0x1E); }
                var left = Enumerable.Range(0, W).First(x => FillAlpha(x) > 12);
                Assert.True(left is >= 60 and <= W - 60, $"left={left} px0=({last[(H-12)*W*4]},{last[(H-12)*W*4+1]},{last[(H-12)*W*4+2]},{last[(H-12)*W*4+3]})");          // l'historique est partiel : la courbe ne commence pas au bord gauche
                Assert.True(FillAlpha(left + 2) < FillAlpha(left + 40) * 0.6 + 1, "le début de la surface doit apparaître en fondu");
            }
        });

    [Fact]
    public void Captures_SequenceDeGlissement_EtAvantApresUneMesure()
        => RunOnSta(() =>
        {
            foreach (var factory in Factories(30))
            {
                var holder = new Rig[1];
                var c = factory(holder);
                using var rig = holder[0];
                if (c.Element is Sparkline sp) { sp.FillEnabled = true; }
                if (c.Element is TemperatureChart tc) tc.SetLook(2, true, 0, 100);
                double t = 0;
                for (var i = 0; i < 40; i++) { t += 1.5; rig.Now = 100 + t; c.Push(i, t); }
                var sequence = new List<BitmapSource>();
                for (var s = 0; s < 4; s++)
                {
                    rig.Now = 100 + t + 1.5 * s / 3.0 * 0.95;
                    c.Tick();
                    sequence.Add(rig.Shot());
                }
                Save($"continuite-{c.Name}-glissement.png", sequence.ToArray());
                t += 1.5;
                rig.Now = 100 + t;
                c.Tick();
                var before = rig.Shot();
                c.Push(40, t);
                var after = rig.Shot();
                Save($"continuite-{c.Name}-avant-apres.png", before, after);
            }
        });

    [Fact]
    public void BlocCourbe_Continuite_BordsCouverts_PendantLeGlissement()
        => RunOnSta(() =>
        {
            var clock = 0.0;
            BuiltWidgetContent.ClockOverride = () => clock;
            try
            {
                var content = new BuiltWidgetContent();
                var block = new BuilderBlock { Id = "g", Type = "Graph", Source = "s", Width = W, Height = H, Smoothing = "Light", Fill = false, Max = 100, HistorySeconds = 30 };
                content.Apply(new ModuleDesign { Blocks = new List<BuilderBlock> { block } });
                var frame = new Border { Width = W, Height = H, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1E)), Child = content };
                var window = new Window
                {
                    SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000,
                    Content = frame
                };
                ThemeService.ApplyTheme(window.Resources, new ThemeSettings());
                window.Show();
                Flush(window);
                try
                {
                    BitmapSource Shot()
                    {
                        Flush(window);
                        frame.UpdateLayout();
                        return Capture(frame);
                    }
                    double[] Edge(BitmapSource b)
                    {
                        // Le bloc réserve une ligne d'en-tête : on lit toute la colonne, y compris le haut.
                        var px = Pixels(b);
                        var top = new double[W];
                        for (var x = 0; x < W; x++)
                        {
                            top[x] = -1;
                            for (var y = H / 3; y < H - 6; y++)
                            {
                                var i = (y * W + x) * 4;
                                if (Math.Abs(px[i + 2] - 0x14) + Math.Abs(px[i + 1] - 0x16) + Math.Abs(px[i] - 0x1E) > 70) { top[x] = y; break; }
                            }
                        }
                        return top;
                    }
                    var intervals = new[] { 1.0, 2.0, 1.2, 1.9, 1.5 };
                    var uncovered = new List<string>();
                    var worst = 0;
                    // L'instance de la vue (abonnée à la session) : sa méthode privée ApplyScroll joue le rôle d'une image du minuteur.
                    var field = typeof(SessionActivity).GetField("PausedChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
                    var view = (field.GetValue(null) as Delegate)!.GetInvocationList().Select(d => d.Target)
                        .First(t => t?.GetType().Name == "GraphView" && ReferenceEquals(t.GetType().GetField("_b", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(t), block))!;
                    var tick = view.GetType().GetMethod("ApplyScroll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                    for (var i = 0; i < 90; i++)
                    {
                        clock += intervals[i % intervals.Length];
                        var reading = new Dictionary<string, SensorReading> { ["s"] = new("s", "g", "n", "%", (float)Wave(i)) };
                        if (i > 50)
                        {
                            tick.Invoke(view, null);
                            var before = Edge(Shot());
                            content.Update(reading);
                            var after = Edge(Shot());
                            worst = Math.Max(worst, Math.Abs(BestShift(before, after, 8, W - 14).Shift));
                            var arrival = clock;
                            var interval = intervals[(i + 1) % intervals.Length];
                            for (var s = 0; s <= 6; s++)
                            {
                                clock = arrival + interval * s / 6.0 * 0.98;
                                tick.Invoke(view, null);
                                var edge = Edge(Shot());
                                if (edge[W - 6] < 0) uncovered.Add($"droite i={i} s={s}");
                                if (edge[10] < 0) uncovered.Add($"gauche i={i} s={s}");
                            }
                            clock = arrival;
                        }
                        else content.Update(reading);
                    }
                    Assert.True(worst <= 1, $"décalage de {worst} px à l'arrivée d'une mesure");
                    Assert.True(uncovered.Count == 0, "bord non couvert : " + string.Join(", ", uncovered.Take(8)));
                }
                finally
                {
                    window.Content = null;
                    window.Close();
                    Flush(window);
                }
            }
            finally { BuiltWidgetContent.ClockOverride = null; }
        });

    private static void Save(string name, params BitmapSource[] rows)
    {
        var folder = Environment.GetEnvironmentVariable("OXYN_TEST_CAPTURES");
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder) || rows.Length == 0) return;
        var drawing = new DrawingVisual();
        double y = 0, width = rows.Max(r => r.PixelWidth);
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, rows.Sum(r => r.PixelHeight + 6.0)));
            foreach (var row in rows)
            {
                dc.DrawImage(row, new Rect(0, y, row.PixelWidth, row.PixelHeight));
                y += row.PixelHeight + 6;
            }
        }
        var sheet = new RenderTargetBitmap((int)width, (int)y, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(sheet));
        using var stream = File.Create(Path.Combine(folder, name));
        encoder.Save(stream);
    }
}
