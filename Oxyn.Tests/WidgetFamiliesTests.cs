using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// L'inspecteur propose à un widget les paramètres de ses éléments RÉELS : jauge ronde → réglages de jauge, courbe → période et lissage,
/// bouton → couleur des boutons, etc. Les familles sont déduites des contrôles (WidgetFamilies) ; la table paramètre → familles est
/// StyleFamilies. Aucun paramètre dépendant d'une famille n'est affiché si cette famille est absente du widget.
/// </summary>
public class WidgetFamiliesTests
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(120)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    private static readonly string[] CodeBuilt = { "calendar", "weather", "airquality", "moon", "sun", "temperatures", "sensorbars", "clock", "media" };

    /// <summary>Familles d'un widget : XAML lu pour les widgets XAML, arbre construit pour les autres (à appeler sur un fil STA).</summary>
    private static WidgetFamilies FamiliesOf(string id, ModuleAppearance? look = null, ExtraWidgetSettings? extra = null)
        => WidgetFamilyTestSupport.XamlFiles.ContainsKey(id)
            ? WidgetFamilyTestSupport.FromXaml(id, look)
            : WidgetFamilies.ForModule(id, look, extra) ?? throw new InvalidOperationException($"Familles de « {id} » non relevées");

    private static InspectorSources Sources(string id, WidgetFamilies families, ModuleAppearance? module = null, ExtraWidgetSettings? extra = null)
        => new()
        {
            Theme = StyleAdapters.CreateDefault(), Module = module ?? new ModuleAppearance(), ModuleId = id, Families = families,
            Extra = extra ?? new ExtraWidgetSettings(), SensorBars = new SensorBarsSettings(), Search = new SearchBarSettings(),
            Config = new AppConfig()
        };

    private static HashSet<string> Card(InspectorSources sources)
        => InspectorModel.ForModule(sources).Properties.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Element(InspectorSources sources, string key)
        => InspectorModel.ForElement(sources, key).Properties.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);

    // ---------- Règle générale : rien sans famille présente ----------

    public static IEnumerable<object[]> AllWidgets()
    {
        foreach (var id in WidgetFamilyTestSupport.XamlFiles.Keys.Concat(CodeBuilt)) yield return new object[] { id };
    }

    [Theory]
    [MemberData(nameof(AllWidgets))]
    public void AucunParametre_SansFamillePresente_AuNiveauCarteEtParElement(string id)
        => RunOnSta(() =>
        {
            var families = FamiliesOf(id);
            var sources = Sources(id, families);
            foreach (var property in InspectorModel.ForModule(sources).Properties.Where(p => StyleFamilies.DependsOnFamily(p.Key)))
                Assert.True(StyleFamilies.Needed(property.Key, families.Present),
                    $"{id} : « {property.Property.Label} » ({property.Key}) proposé à la carte sans famille qui l'utilise (présentes : {families.Present})");
            var layers = families.Keys.Concat(TextPart.ByModule.GetValueOrDefault(id, Array.Empty<TextPartInfo>()).Select(t => "text:" + t.Key))
                .Concat(ButtonPart.ByModule.GetValueOrDefault(id, Array.Empty<ButtonPartInfo>()).Select(b => "button:" + b.Key)).ToList();
            Assert.NotEmpty(layers);
            foreach (var key in layers)
            {
                var own = key.StartsWith("text:") ? ElementFamily.Text : key.StartsWith("button:") ? ElementFamily.Button : families.OfElement(key);
                // Le halo se règle sur la pochette (une famille de plus : le halo est posé derrière elle, hors de son élément).
                foreach (var property in InspectorModel.ForElement(sources, key).Properties.Where(p => StyleFamilies.DependsOnFamily(p.Key) && !InspectorModel.CoverKeys.Contains(p.Key)))
                    Assert.True(StyleFamilies.Needed(property.Key, own), $"{id}/{key} : « {property.Property.Label} » ({property.Key}) sans famille ({own})");
            }
        });

    [Theory]
    [MemberData(nameof(AllWidgets))]
    public void Chaque_Famille_Presente_FaitApparaitre_SesParametres_AuNiveauCarte(string id)
        => RunOnSta(() =>
        {
            var families = FamiliesOf(id);
            var card = Card(Sources(id, families));
            // Dans l'autre sens : tout paramètre partagé dont une famille est présente est proposé à la carte (rien d'utile n'est caché).
            foreach (var property in StyleCatalog.All.Where(p => p.Module is null && StyleFamilies.DependsOnFamily(p.Key)
                         && p.Key is not ("element.color" or "text.size" or "text.custom" or "text.uppercase" or "text.relativeScale" or "button.textColor" or "button.hoverColor" or "button.glyph")
                         && !(id == "media" && p.Key is "effect.halo" or "effect.haloIntensity")))
                Assert.Equal(StyleFamilies.Needed(property.Key, families.Present), card.Contains(property.Key));
        });

    // ---------- Cas explicites ----------

    [Fact]
    public void Calendrier_NaPasDeBouton_NiDeJauge_NiDeCourbe()
        => RunOnSta(() =>
        {
            var families = FamiliesOf("calendar");
            Assert.Equal(ElementFamily.None, families.Present & (ElementFamily.Button | ElementFamily.Gauge | ElementFamily.Bar | ElementFamily.Curve | ElementFamily.Animated));
            var card = Card(Sources("calendar", families));
            Assert.DoesNotContain("color.button", card);
            Assert.DoesNotContain("gauge.style", card);
            Assert.DoesNotContain("gauge.max", card);
            Assert.DoesNotContain("graph.seconds", card);
            Assert.DoesNotContain("anim.enabled", card);
            Assert.Contains("calendar.firstDay", card);
            Assert.Contains("color.text", card);
            // Le jour courant est peint avec le dégradé d'accent (déclaré par le calendrier) : l'accent reste réglable, sur la grille seulement.
            Assert.Contains("color.accentStart", Element(Sources("calendar", families), "grid"));
            Assert.DoesNotContain("color.accentStart", Element(Sources("calendar", families), "weekdays"));
            Assert.DoesNotContain("gauge.style", Element(Sources("calendar", families), "grid"));
            // Libellé propre au calendrier : l'accent y est la couleur du jour actuel.
            var accent = StyleCatalog.Find("color.accentStart")!;
            Assert.Equal("Couleur du jour actuel", InspectorProperty.LabelIn("calendar", accent));
            Assert.Equal(accent.Label, InspectorProperty.LabelIn("cpu", accent));
        });

    [Fact]
    public void Processeur_ProposeLesParametresDeJauge_PasLaCourbeNiLesBoutons()
        => RunOnSta(() =>
        {
            var families = FamiliesOf("cpu");
            Assert.True(families.Has(ElementFamily.Gauge));
            var card = Card(Sources("cpu", families));
            foreach (var key in new[] { "gauge.shape", "gauge.style", "gauge.ticks.show", "gauge.ticks.style", "gauge.thickness", "gauge.max", "gauge.segmented", "effect.glow", "anim.fill" })
                Assert.Contains(key, card);
            foreach (var key in new[] { "color.button", "graph.seconds", "graph.smoothing" }) Assert.DoesNotContain(key, card);
            // La température du processeur est une vraie jauge : elle a les réglages de jauge (avant : seulement ceux d'un texte).
            Assert.Contains("gauge.style", Element(Sources("cpu", families), "temp"));
            Assert.DoesNotContain("gauge.style", Element(Sources("cpu", families), "name"));
        });

    [Theory]
    [InlineData("tiles", false)]
    [InlineData("digital", false)]
    [InlineData("round", true)]
    public void Horloge_LesParametresSuiventLeStyle(string style, bool round)
        => RunOnSta(() =>
        {
            var extra = new ExtraWidgetSettings { ClockStyle = style };
            var families = FamiliesOf("clock", null, extra);
            var card = Card(Sources("clock", families, null, extra));
            Assert.Equal(round, card.Contains("anim.enabled"));
            Assert.Equal(round, card.Contains("color.accentStart")); // trotteuse et moyeu : dégradé d'accent
            Assert.DoesNotContain("gauge.style", card);
            Assert.DoesNotContain("color.button", card);
            Assert.Contains("clock.style", card);
        });

    [Fact]
    public void Horloge_ChangerDeStyle_ChangeLesFamilles()
        => RunOnSta(() =>
        {
            var extra = new ExtraWidgetSettings { ClockStyle = "digital" };
            var sources = new InspectorSources
            {
                Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = "clock", Extra = extra
            };
            Assert.DoesNotContain("anim.enabled", Card(sources)); // familles relevées dans le widget construit, sans aide
            extra.ClockStyle = "round";
            Assert.Contains("anim.enabled", Card(sources)); // la signature change : le widget est relu
        });

    [Theory]
    [InlineData("temperatures")]
    [InlineData("network")]
    [InlineData("calendar")]
    public void Courbe_PeriodeEtLissage_AuNiveauCarteSeulementSiUneCourbeEstPresente(string id)
        => RunOnSta(() =>
        {
            var sources = Sources(id, FamiliesOf(id));
            var model = InspectorModel.ForModule(sources);
            var keys = new[] { "graph.seconds", "graph.smoothing", "graph.fill", "graph.fillOpacity" };
            if (id == "calendar")
            {
                foreach (var key in keys) Assert.Null(model.Find(key));
                Assert.DoesNotContain(model.Sections, s => s.Section == StyleSection.Courbe);
                return;
            }
            foreach (var key in keys) Assert.NotNull(model.Find(key));
            var section = Assert.Single(model.Sections, s => s.Section == StyleSection.Courbe);
            Assert.Equal("Courbe", section.Title);
            Assert.Equal("Période affichée", model.Find("graph.seconds")!.Label);
            // Le réglage de la carte est écrit dans le style du module, comme celui d'un élément.
            Assert.True(model.Find("graph.seconds")!.Set(90.0));
            Assert.Equal(90.0, sources.Module!.Style.GetNumber("graph.seconds"));
            Assert.Contains("graph.seconds", Element(sources, id == "network" ? "graph" : "graph"));
        });

    [Fact]
    public void BlocsConstruits_UneJaugeAjoutee_FaitApparaitreLesParametresDeJauge()
        => RunOnSta(() =>
        {
            var module = new ModuleAppearance();
            var sources = Sources("calendar", FamiliesOf("calendar"), module);
            Assert.DoesNotContain("gauge.style", Card(sources));
            module.Design = new ModuleDesign { Blocks = new List<BuilderBlock> { new() { Id = "r1", Type = "Ring" } } };
            var card = Card(sources);
            foreach (var key in new[] { "gauge.style", "gauge.shape", "gauge.thickness", "anim.enabled", "color.accentStart" }) Assert.Contains(key, card);
            Assert.DoesNotContain("graph.seconds", card);
            Assert.Contains("gauge.shape", Element(sources, "block:r1"));
            module.Design.Blocks.Add(new BuilderBlock { Id = "g1", Type = "Graph" });
            Assert.Contains("graph.seconds", Card(sources));
            Assert.Contains("graph.seconds", Element(sources, "block:g1"));
            Assert.DoesNotContain("graph.seconds", Element(sources, "block:r1"));
        });

    [Fact]
    public void Theme_ProposeTout_Y_ComprisLesReglagesDeCourbeEtDeJauge()
    {
        var model = InspectorModel.ForGlobal(new InspectorSources { Theme = StyleAdapters.CreateDefault() });
        foreach (var key in new[] { "color.button", "gauge.style", "graph.seconds", "graph.smoothing", "gauge.max", "anim.enabled" }) Assert.NotNull(model.Find(key));
    }

    [Fact]
    public void WidgetNonReleve_ProposeTout_CommeAvant()
    {
        // Hors du fil d'interface (ou widget inconnu) : aucune famille, aucun filtre à la carte.
        var sources = new InspectorSources { Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = "calendar" };
        Assert.Null(sources.ResolveFamilies());
        Assert.Contains("color.button", Card(sources));
    }

    // ---------- Période affichée (graph.seconds) ----------

    [Fact]
    public void PeriodeAffichee_Bornes_DeCinqSecondesADeuxMinutes()
    {
        var property = StyleCatalog.Get("graph.seconds");
        Assert.Equal(5, property.Min);
        Assert.Equal(120, property.Max);
        Assert.Equal(60.0, property.Default);
        Assert.Equal("s", property.Unit);
        Assert.Equal("Période affichée", property.Label);
        Assert.Equal(StyleSection.Courbe, property.Section);
        property.TryNormalize(3.0, out var low);
        property.TryNormalize(600.0, out var high);
        property.TryNormalize(37.0, out var any);
        Assert.Equal(5.0, low);
        Assert.Equal(120.0, high);
        Assert.Equal(37.0, any); // toute valeur entière de la plage, pas seulement les multiples de 5
        Assert.Equal(5, new BuilderBlock { HistorySeconds = 1 }.HistorySeconds);
        Assert.Equal(120, new BuilderBlock { HistorySeconds = 300 }.HistorySeconds);
        Assert.Equal(90, new BuilderBlock { HistorySeconds = 90 }.HistorySeconds);
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("90s", 90)]
    [InlineData("45 s", 45)]
    [InlineData("1m30", 90)]
    [InlineData("1 min 30", 90)]
    [InlineData("1min30s", 90)]
    [InlineData("1:30", 90)]
    [InlineData("0:45", 45)]
    [InlineData("2m", 120)]
    [InlineData("2 min", 120)]
    [InlineData("37", 37)]
    [InlineData("37,4", 37)]
    public void PeriodeAffichee_Saisie_EstComprise(string text, double expected)
    {
        Assert.True(InspectorProperty.TryParseSpan(text, out var seconds));
        Assert.Equal(expected, seconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1m30x")]
    [InlineData("-5")]
    public void PeriodeAffichee_SaisieInvalide_EstRefusee(string text)
        => Assert.False(InspectorProperty.TryParseSpan(text, out _));

    [Theory]
    [InlineData(5, "5 s")]
    [InlineData(30, "30 s")]
    [InlineData(60, "60 s")]
    [InlineData(90, "1 min 30")]
    [InlineData(120, "2 min")]
    public void PeriodeAffichee_Affichage(double seconds, string expected)
    {
        var model = InspectorModel.ForModule(Sources("network", WidgetFamilies.From(new Dictionary<string, ElementFamily> { ["graph"] = ElementFamily.Curve })));
        var property = model.Find("graph.seconds")!;
        Assert.Equal(expected, property.Format(seconds));
    }

    [Fact]
    public void PeriodeAffichee_ModuleEtElement_ValeursEcritesAuBonEndroit()
    {
        var module = new ModuleAppearance();
        var sources = Sources("network", WidgetFamilies.From(new Dictionary<string, ElementFamily> { ["graph"] = ElementFamily.Curve }), module);
        InspectorModel.ForElement(sources, "graph").Find("graph.seconds")!.Set(45.0);
        Assert.Equal(45.0, module.ElementValue("graph", "graph.seconds"));
        InspectorModel.ForModule(sources).Find("graph.seconds")!.Set(30.0);
        Assert.Equal(30.0, module.Style.GetNumber("graph.seconds"));
        Assert.Equal(45.0, new StyleResolver(sources.Theme).Get<double>("graph.seconds", module, "graph"));
    }

    private static double SpeedOf(CurveElement element, double width, double seconds, double interval)
    {
        var step = (double)element.GetType().GetMethod("ScrollStep", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(element, new object[] { width, 50.0, interval })!;
        return step / interval;
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(3.0)]
    public void Courbes_VitesseDeDefilement_EstLargeurSurPeriode_QuelQueSoitLIntervalle(double interval)
        => RunOnSta(() =>
        {
            foreach (var seconds in new[] { 5.0, 30.0, 120.0 })
            {
                var spark = new Sparkline { SecondsOverride = seconds, Width = 240, Height = 50 };
                var chart = new TemperatureChart { SecondsOverride = seconds, Width = 300, Height = 50 };
                spark.Measure(new Size(240, 50)); spark.Arrange(new Rect(0, 0, 240, 50));
                chart.Measure(new Size(300, 50)); chart.Arrange(new Rect(0, 0, 300, 50));
                Assert.Equal(240 / seconds, SpeedOf(spark, 240, seconds, interval), 6);
                // Températures : la zone de tracé est un peu plus étroite que l'élément (graduations), mais la règle est la même.
                var plot = (Rect)chart.GetType().GetMethod("PlotRect", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(chart, new object[] { 300.0, 50.0 })!;
                Assert.Equal(plot.Width / seconds, SpeedOf(chart, 300, seconds, interval), 6);
            }
        });

    [Fact]
    public void Courbes_Rendu_A5Secondes_Et_A120Secondes_ResteLisse_EtEcritLesCaptures()
        => RunOnSta(() =>
        {
            BitmapSource Draw(double seconds, out int drawn)
            {
                var start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
                var spark = new Sparkline { Width = 300, Height = 70, SecondsOverride = seconds };
                var chart = new TemperatureChart { Width = 300, Height = 90, SecondsOverride = seconds, Colors = new[] { Colors.OrangeRed, Colors.DeepSkyBlue } };
                var clock = 0.0;
                BuiltWidgetContent.ClockOverride = () => clock;
                var block = new BuiltWidgetContent();
                block.Apply(new ModuleDesign { Blocks = new List<BuilderBlock> { new() { Id = "g", Type = "Graph", Source = "s", Label = "Bloc", Width = 300, Height = 90, HistorySeconds = (int)seconds } } });
                var panel = new StackPanel { Width = 320, Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x25)), Children = { spark, chart, block } };
                var root = new Grid { Children = { panel } };
                ThemeService.ApplyTheme(root.Resources, new ThemeSettings());
                root.Measure(new Size(320, 400)); root.Arrange(new Rect(0, 0, 320, 400)); root.UpdateLayout();
                try
                {
                    // Une mesure toutes les 1,5 s pendant 3 minutes : la fenêtre n'en garde que ce que la période permet.
                    for (var i = 0; i < 120; i++)
                    {
                        clock = i * 1.5;
                        var value = 50 + 30 * Math.Sin(i / 3.0) + (i % 13 == 0 ? 12 : 0);
                        spark.Push(value, value / 2, start.AddSeconds(clock));
                        chart.Push(new double?[] { 45 + value / 4, 38 + value / 5 }, start.AddSeconds(clock));
                        block.Update(new Dictionary<string, SensorReading> { ["s"] = new("s", "g", "n", "%", (float)value) });
                    }
                }
                finally { BuiltWidgetContent.ClockOverride = null; }
                root.UpdateLayout();
                var visible = spark.VisibleSamples;
                Assert.InRange(visible, 2, (int)(seconds / 1.5) + 2);
                var bitmap = new RenderTargetBitmap(320, (int)Math.Ceiling(panel.ActualHeight) + 4, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
                bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                drawn = 0;
                for (var i = 0; i < pixels.Length; i += 4)
                    if (Math.Abs(pixels[i] - 0x25) + Math.Abs(pixels[i + 1] - 0x1C) + Math.Abs(pixels[i + 2] - 0x1A) > 90) drawn++;
                return bitmap;
            }
            var five = Draw(5, out var drawnFive);
            var max = Draw(120, out var drawnMax);
            Assert.True(drawnFive > 300, $"5 s : {drawnFive} pixels de courbe");
            Assert.True(drawnMax > 300, $"120 s : {drawnMax} pixels de courbe");
            var dir = Environment.GetEnvironmentVariable("OXYN_RENDER_DIR");
            dir = !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : Path.GetTempPath();
            foreach (var (bitmap, name) in new[] { (five, "courbes-5s.png"), (max, "courbes-120s.png") })
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(dir, name));
                encoder.Save(stream);
            }
        });

    [Fact]
    public void Editeur_Captures_CarteDuCalendrierEtDuProcesseur()
        => RunOnSta(() =>
        {
            var dir = Environment.GetEnvironmentVariable("OXYN_RENDER_DIR");
            dir = !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : Path.GetTempPath();
            foreach (var (id, file) in new[] { ("calendar", "editeur-calendrier.png"), ("cpu", "editeur-processeur.png"), ("temperatures", "editeur-temperatures.png") })
            {
                var model = InspectorModel.ForModule(Sources(id, FamiliesOf(id)));
                model.Title = "Carte";
                var inspector = new Inspector { Model = model, Width = 340, Height = 2000 };
                inspector.ExpandAll();
                var host = new Border { Width = 340, Height = 2000, Background = new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x26)), Child = inspector };
                host.Measure(new Size(340, 2000)); host.Arrange(new Rect(0, 0, 340, 2000)); host.UpdateLayout();
                var bitmap = new RenderTargetBitmap(340, 2000, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(host);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(dir, file));
                encoder.Save(stream);
            }
        });

    // ---------- Module Températures : éléments déplaçables ----------

    [Fact]
    public void Temperatures_LesElementsSontDesCalquesDeplacablesEtLaPositionEstSauvegardee()
        => RunOnSta(() =>
        {
            var content = new TemperatureWidgetContent();
            content.Measure(new Size(400, 400)); content.Arrange(new Rect(0, 0, 400, 400)); content.UpdateLayout();
            var movables = Movable.FindAll(content);
            var keys = movables.Select(Movable.GetKey).ToList();
            foreach (var key in new[] { "title", "legend", "graph" }) Assert.Contains(key, keys);
            Assert.Equal(StyleTarget.Courbe, ElementKinds.Of("temperatures", "graph"));
            Assert.Equal(StyleTarget.Texte, ElementKinds.Of("temperatures", "legend"));
            Assert.All(new[] { "title", "legend", "graph" }, key => Assert.NotEqual(key, Movable.LabelFor(key)));
            // La légende (une valeur par courbe) est un texte réglable : « value ».
            Assert.Contains(TextPart.ByModule["temperatures"], t => t.Key == "value");
            Assert.Contains(Descendants<TextBlock>(content), t => TextPart.GetKey(t) == "value");

            // Déplacement : appliqué à l'élément, écrit dans la configuration et relu.
            var module = new ModuleAppearance();
            var sources = Sources("temperatures", FamiliesOf("temperatures"), module);
            var model = InspectorModel.ForElement(sources, "graph");
            Assert.True(model.Find("position.x")!.Set(24.0));
            Assert.True(model.Find("position.y")!.Set(-6.0));
            Assert.True(model.Find("element.scale")!.Set(1.2));
            var json = JsonSerializer.Serialize(module);
            var restored = JsonSerializer.Deserialize<ModuleAppearance>(json)!;
            Assert.Equal(24, restored.Elements["graph"].X);
            Assert.Equal(-6, restored.Elements["graph"].Y);
            Assert.Equal(1.2, restored.ElementValue("graph", "element.scale"));
            var graph = movables.First(m => Movable.GetKey(m) == "graph");
            Movable.Apply(graph, restored.Elements["graph"], StyleAdapters.ElementLookOf(restored, "graph", null));
            var group = Assert.IsType<TransformGroup>(graph.RenderTransform);
            Assert.Contains(group.Children.OfType<TranslateTransform>(), t => t.X == 24 && t.Y == -6);
        });

    [Fact]
    public void BarresDeCapteurs_LesBarresSontUnElementDeplacable()
        => RunOnSta(() =>
        {
            var content = new SensorBarsWidgetContent();
            void Layout() { content.Measure(new Size(600, 600)); content.Arrange(new Rect(0, 0, 600, 600)); content.UpdateLayout(); }
            Layout();
            Assert.Contains("bars", Movable.FindAll(content).Select(Movable.GetKey));
            content.Apply(new SensorBarsSettings { Items = SensorBarsSettings.DefaultItems(), Orientation = "Vertical" });
            Layout();
            Assert.Contains("bars", Movable.FindAll(content).Select(Movable.GetKey)); // toujours après une reconstruction
        });

    [Fact]
    public void ChaqueModuleACodeEnCode_AuMoinsUnElementDeplacable()
        => RunOnSta(() =>
        {
            foreach (var id in CodeBuilt)
            {
                var families = FamiliesOf(id);
                Assert.True(families.Keys.Count > 0, $"{id} n'a aucun élément déplaçable");
            }
            foreach (var id in WidgetFamilyTestSupport.XamlFiles.Keys) Assert.True(FamiliesOf(id).Keys.Count > 0, id);
        });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }
}
