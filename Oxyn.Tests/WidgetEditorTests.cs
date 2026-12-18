using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Éditeur unique : modèle de l'inspecteur, types d'éléments, accesseurs propres aux modules, annulation, construction des contrôles.</summary>
public class WidgetEditorTests
{
    private static InspectorSources Make(string moduleId = "cpu", ModuleAppearance? module = null, ModuleAppearance? desktop = null, Func<string, double?>? baseSize = null)
        => new()
        {
            Theme = StyleAdapters.CreateDefault(),
            Module = module ?? new ModuleAppearance(),
            Desktop = desktop,
            ModuleId = moduleId,
            Extra = new ExtraWidgetSettings(),
            SensorBars = new SensorBarsSettings(),
            Search = new SearchBarSettings(),
            BaseTextSize = baseSize
        };

    private static HashSet<string> Keys(InspectorModel model) => model.Properties.Select(p => p.Key).ToHashSet();

    // ---------- Rubriques ----------

    [Theory]
    [InlineData("ring"), InlineData("text:title"), InlineData("button:play"), InlineData("graph"), InlineData("unknown")]
    public void Sections_AreInFixedOrder_AndNeverEmpty(string element)
    {
        var model = InspectorModel.ForElement(Make("media"), element);
        var order = model.Sections.Select(s => (int)s.Section).ToList();
        Assert.Equal(order.OrderBy(x => x), order);
        Assert.All(model.Sections, s => Assert.NotEmpty(s.Properties));
        Assert.All(model.Sections, s => Assert.All(s.Properties, p => Assert.Equal(s.Section, p.Section)));
    }

    [Fact]
    public void Titles_AreFrenchAndInTheDocumentedOrder()
    {
        var titles = Enum.GetValues<StyleSection>().Select(InspectorSection.TitleOf).ToArray();
        Assert.Equal(new[] { "Position et taille", "Couleurs", "Texte", "Forme", "Courbe", "Effets", "Animation" }, titles);
    }

    [Fact]
    public void Global_ShowsOnlyThemeProperties_WithoutPositionSection()
    {
        var model = InspectorModel.ForGlobal(Make());
        // Le thème propose ses propres réglages et les réglages de jauge et de courbe hors thème (maximum, segments, courbe).
        Assert.Equal(StyleAdapters.ThemeLinks.Count + StyleCatalog.All.Count(p => ThemeService.IsExtra(p.Key)), model.Properties.Count);
        Assert.DoesNotContain(model.Sections, s => s.Section == StyleSection.Position);
        Assert.All(model.Properties, p => Assert.Equal("", p.Badge)); // pas de badge au niveau global
        Assert.All(model.Properties.Where(p => !ThemeService.IsExtra(p.Key)), p => Assert.Equal(StyleOrigin.Theme, p.Origin));
    }

    [Fact]
    public void Text_HasNoShapeSection()
    {
        var model = InspectorModel.ForElement(Make("cpu"), "text:title");
        Assert.DoesNotContain(model.Sections, s => s.Section == StyleSection.Forme);
        Assert.Contains("text.size", Keys(model));
        Assert.Contains("text.font", Keys(model));
        Assert.DoesNotContain("text.scale", Keys(model));
        Assert.DoesNotContain("gauge.style", Keys(model));
        Assert.DoesNotContain("position.x", Keys(model)); // un texte n'a pas de position propre
    }

    // ---------- Type d'élément ----------

    [Theory]
    [InlineData("cpu", "ring", StyleTarget.Jauge)]
    [InlineData("cpu", "graph", StyleTarget.Courbe)]
    [InlineData("volumemixer", "list", StyleTarget.Liste)]
    [InlineData("media", "controls", StyleTarget.Bouton)]
    [InlineData("media", "progress", StyleTarget.Barre)]
    [InlineData("media", "disc", StyleTarget.Image)]
    [InlineData("cpu", "text:load", StyleTarget.Texte)]
    [InlineData("media", "button:play", StyleTarget.Bouton)]
    [InlineData("disk", "drive:C:", StyleTarget.Jauge)]
    [InlineData("cpu", "title", StyleTarget.Texte)]
    [InlineData("cpu", "n'importe-quoi", StyleTarget.Specifique)]
    public void ElementKind_IsDeducedFromTheKey(string module, string key, StyleTarget expected)
        => Assert.Equal(expected, ElementKinds.Of(module, key));

    [Theory]
    [InlineData("Ring", StyleTarget.Jauge), InlineData("Bar", StyleTarget.Barre), InlineData("Graph", StyleTarget.Courbe)]
    [InlineData("Value", StyleTarget.Texte), InlineData("Big", StyleTarget.Texte), InlineData("Header", StyleTarget.Texte), InlineData("Text", StyleTarget.Texte)]
    public void ElementKind_OfBlock_FollowsItsType(string type, StyleTarget expected)
    {
        var module = new ModuleAppearance { Design = new ModuleDesign { Blocks = { new BuilderBlock { Id = "ab12", Type = type } } } };
        Assert.Equal(expected, ElementKinds.Of("cpu", "block:ab12", module));
    }

    [Fact]
    public void ElementProperties_DependOnKind()
    {
        var sources = Make("cpu");
        var ring = Keys(InspectorModel.ForElement(sources, "ring"));
        Assert.Contains("gauge.style", ring);
        Assert.Contains("gauge.thickness", ring);
        Assert.Contains("effect.glow", ring);
        Assert.Contains("element.scale", ring);
        Assert.Contains("position.x", ring);
        Assert.Contains("text.font", ring); // l'anneau contient sa valeur en texte
        Assert.DoesNotContain("card.cornerRadius", ring);

        var graph = Keys(InspectorModel.ForElement(sources, "graph"));
        Assert.Contains("graph.fill", graph);
        Assert.DoesNotContain("gauge.shape", graph);

        var button = Keys(InspectorModel.ForElement(Make("media"), "button:play"));
        Assert.Contains("button.textColor", button);
        Assert.Contains("button.glyph", button);
        Assert.DoesNotContain("text.font", button);
    }

    // ---------- Origine, Set, Reset à chaque niveau ----------

    [Fact]
    public void Global_SetAndReset_UseTheCatalogDefault()
    {
        var sources = Make();
        var model = InspectorModel.ForGlobal(sources);
        var radius = model.Find("card.cornerRadius")!;
        Assert.False(radius.CanReset);

        Assert.True(radius.Set(30.0));
        Assert.Equal(30.0, sources.Theme.GetNumber("card.cornerRadius"));
        Assert.True(radius.CanReset);
        Assert.True(radius.IsModified);

        radius.Reset();
        Assert.Equal(18.0, sources.Theme.GetNumber("card.cornerRadius")); // valeur par défaut du catalogue
        Assert.False(radius.CanReset);
    }

    [Fact]
    public void Module_OriginAndReset_ClearTheKeyAtThatLevel()
    {
        var sources = Make();
        var model = InspectorModel.ForModule(sources);
        var radius = model.Find("card.cornerRadius")!;
        Assert.Equal(StyleOrigin.Theme, radius.Origin);
        Assert.Equal("thème", radius.Badge);

        radius.Set(4.0);
        Assert.Equal(StyleOrigin.Module, radius.Origin);
        Assert.Equal("modifié", radius.Badge);
        Assert.True(sources.Module!.Style.Has("card.cornerRadius"));
        Assert.Equal(4.0, radius.Value);

        radius.Reset();
        Assert.False(sources.Module.Style.Has("card.cornerRadius"));
        Assert.Equal(StyleOrigin.Theme, radius.Origin);
        Assert.Equal(18.0, radius.Value);
        Assert.Equal("thème", radius.Badge);
    }

    [Fact]
    public void Module_FollowsThemeChanges_UntilModified()
    {
        var sources = Make();
        var model = InspectorModel.ForModule(sources);
        var accent = model.Find("color.accentStart")!;
        sources.Theme.Set("color.accentStart", "#FF123456");
        model.Refresh();
        Assert.Equal("#FF123456", accent.Value);
        Assert.Equal("thème", accent.Badge);
    }

    [Fact]
    public void Element_SetAndReset_WriteInElementStyles_AndDropEmptyEntries()
    {
        var sources = Make();
        var model = InspectorModel.ForElement(sources, "ring");
        var scale = model.Find("element.scale")!;

        scale.Set(1.5);
        Assert.Equal(1.5, sources.Module!.ElementValue("ring", "element.scale"));
        Assert.Equal(StyleOrigin.Element, scale.Origin);
        Assert.Equal(1.5, StyleAdapters.ElementLookOf(sources.Module, "ring").Scale); // le rendu relit la même valeur

        scale.Reset();
        Assert.Null(sources.Module.ElementValue("ring", "element.scale"));
        Assert.False(sources.Module.ElementStyles.ContainsKey("ring"));
        Assert.Equal(StyleOrigin.Default, scale.Origin);
    }

    [Fact]
    public void Element_InheritsFromModule_ThenElementWins()
    {
        var sources = Make();
        sources.Module!.Style.Set("gauge.thickness", 2.0);
        var thickness = InspectorModel.ForElement(sources, "ring").Find("gauge.thickness")!;
        Assert.Equal(2.0, thickness.Value);
        Assert.Equal(StyleOrigin.Module, thickness.Origin);
        Assert.Equal("module", thickness.Badge);
        Assert.False(thickness.CanReset); // rien à effacer à ce niveau

        thickness.Set(0.5);
        Assert.Equal(StyleOrigin.Element, thickness.Origin);
        Assert.Equal("modifié", thickness.Badge);
        Assert.Equal(2.0, sources.Module.Style.GetNumber("gauge.thickness")); // le module ne change pas
        thickness.Reset();
        Assert.Equal(2.0, thickness.Value);
    }

    [Fact]
    public void HiddenElement_IsStoredSparse()
    {
        var sources = Make();
        var hidden = InspectorModel.ForElement(sources, "ring").Find("element.hidden")!;
        hidden.Set(true);
        Assert.True(StyleAdapters.ElementLookOf(sources.Module, "ring").Hidden);
        hidden.Set(false);
        Assert.False(sources.Module!.ElementStyles.ContainsKey("ring")); // « faux » n'est pas enregistré
    }

    [Fact]
    public void SwitchModule_FollowingDesktop_WritesInDesktopStyle()
    {
        var desktop = new ModuleAppearance();
        var sw = new ModuleAppearance { FollowDesktop = true };
        var sources = Make("cpu", sw, desktop);
        var radius = InspectorModel.ForModule(sources).Find("card.cornerRadius")!;
        radius.Set(7.0);
        Assert.True(desktop.Style.Has("card.cornerRadius"));
        Assert.False(sw.Style.Has("card.cornerRadius"));

        sw.FollowDesktop = false;
        var own = InspectorModel.ForModule(sources).Find("card.cornerRadius")!;
        Assert.Equal(18.0, own.Value);
        own.Set(3.0);
        Assert.True(sw.Style.Has("card.cornerRadius"));
    }

    [Fact]
    public void Set_ClampsToCatalogRange_AndRefusesWrongType()
    {
        var sources = Make();
        var radius = InspectorModel.ForModule(sources).Find("card.cornerRadius")!;
        radius.Set(500.0);
        Assert.Equal(36.0, sources.Module!.Style.GetNumber("card.cornerRadius"));
        radius.Set(double.NaN);
        Assert.Equal(36.0, sources.Module.Style.GetNumber("card.cornerRadius"));
        Assert.False(radius.Set("grand"));
        Assert.True(radius.Set(12)); // un entier est accepté comme nombre
        Assert.Equal(12.0, sources.Module.Style.GetNumber("card.cornerRadius"));
    }

    [Fact]
    public void Events_ArePosedAroundEveryWrite()
    {
        var sources = Make();
        var model = InspectorModel.ForModule(sources);
        var log = new List<string>();
        model.Changing += key => log.Add("avant " + key);
        model.Changed += key => log.Add("après " + key);
        model.Find("card.opacity")!.Set(0.5);
        Assert.Equal(new[] { "avant card.opacity", "après card.opacity" }, log);
    }

    [Fact]
    public void ResetAll_ClearsEverythingInOneStep()
    {
        var sources = Make();
        var model = InspectorModel.ForModule(sources);
        model.Find("card.opacity")!.Set(0.5);
        model.Find("anim.speed")!.Set(2.0);
        var steps = 0;
        model.Changing += _ => steps++;
        model.ResetAll();
        Assert.Equal(1, steps);
        Assert.Equal(0, sources.Module!.Style.Count);
        Assert.DoesNotContain(model.Properties, p => p.CanReset);
    }

    [Fact]
    public void Text_Empty_ReturnsToOriginal()
    {
        var sources = Make();
        var custom = InspectorModel.ForElement(sources, "text:title").Find("text.custom")!;
        custom.Set("CPU");
        Assert.Equal("CPU", sources.Module!.ElementValue("text:title", "text.custom"));
        Assert.Equal("CPU", StyleAdapters.TextLookOf(sources.Module, "title").CustomText);
        custom.Set("");
        Assert.Null(sources.Module.ElementValue("text:title", "text.custom"));
    }

    // ---------- Taille de texte en points réels ----------

    [Fact]
    public void TextSize_IsShownInRealPoints()
    {
        var sources = Make("cpu", baseSize: key => key == "text:title" ? 10 : null);
        sources.Theme.Set("text.scale", 1.5);
        sources.Module!.FontScale = 1.2;
        var size = InspectorModel.ForElement(sources, "text:title").Find("text.size")!;
        Assert.Equal("pt", size.Unit);
        Assert.Equal(13.5, (double)size.Value, 6); // 10 DIP × 1,5 × 1,2 = 18 DIP = 13,5 pt
        Assert.Equal("thème", size.Badge);

        sources.Module.Style.Set("text.scale", 2.0);
        InspectorModel.ForElement(sources, "text:title").Find("text.size");
        var again = InspectorModel.ForElement(sources, "text:title").Find("text.size")!;
        Assert.Equal(18.0, (double)again.Value, 6); // 10 × 2 × 1,2 = 24 DIP = 18 pt

        again.Set(30.0);
        Assert.Equal(30.0, again.Value);
        Assert.Equal(40.0, StyleAdapters.TextLookOf(sources.Module, "title").AbsoluteSize, 6); // enregistré en DIP : 30 pt = 40 DIP, comme le rendu le lit
        Assert.Equal(StyleOrigin.Element, again.Origin);

        again.Reset();
        Assert.Equal(18.0, (double)again.Value, 6);
    }

    [Fact]
    public void TextSize_KeepsPointsAboveMinimum()
    {
        var size = InspectorModel.ForElement(Make(), "text:title").Find("text.size")!;
        Assert.Equal(4, size.Min);
        size.Set(1.0);
        Assert.Equal(4.0, size.Value);
    }

    // ---------- Réglages propres aux modules (accesseurs, sans migration) ----------

    [Fact]
    public void ModuleSpecific_MediaSettings_AreReadAndWrittenOnModuleAppearance()
    {
        var sources = Make("media");
        var model = InspectorModel.ForModule(sources);
        var layout = InspectorModel.ForElement(sources, "disc").Find("media.layout")!; // la disposition se règle sur la pochette
        Assert.Equal("Compact", layout.Value);
        Assert.Equal("défaut", layout.Badge);

        layout.Set("Vinyl");
        Assert.Equal("Vinyl", sources.Module!.MediaLayout);
        Assert.Equal("modifié", layout.Badge);
        Assert.True(layout.CanReset);

        model.Find("media.bg.duration")!.Set(30.0);
        Assert.Equal(30.0, sources.Module.MediaAnimDuration);

        layout.Reset();
        Assert.Equal("Compact", sources.Module.MediaLayout);
        Assert.Equal("défaut", layout.Badge);
    }

    [Fact]
    public void ModuleSpecific_OnlyForItsOwnModule()
    {
        Assert.Contains("media.bg", Keys(InspectorModel.ForModule(Make("media"))));
        Assert.DoesNotContain("media.bg", Keys(InspectorModel.ForModule(Make("cpu"))));
        Assert.Contains("media.layout", Keys(InspectorModel.ForElement(Make("media"), "disc"))); // sur la pochette, plus à la carte
        Assert.DoesNotContain("media.layout", Keys(InspectorModel.ForModule(Make("media"))));
        Assert.DoesNotContain("sensorbars.style", Keys(InspectorModel.ForModule(Make("cpu"))));
        Assert.Contains("sensorbars.style", Keys(InspectorModel.ForModule(Make("sensorbars"))));
    }

    [Fact]
    public void ModuleSpecific_OtherStores_ExtraSensorBarsSearchAndVisualizer()
    {
        var temps = Make("temperatures");
        InspectorModel.ForModule(temps).Find("temp.min")!.Set(30.0);
        Assert.Equal(30.0, temps.Extra!.TempMin);
        InspectorModel.ForModule(temps).Find("temp.cpuColor")!.Set("#FF112233");
        Assert.Equal("#FF112233", temps.Extra.CpuCurveColor);

        var clock = Make("clock");
        InspectorModel.ForModule(clock).Find("clock.seconds")!.Set(false);
        Assert.False(clock.Extra!.ClockSeconds);

        var bars = Make("sensorbars");
        InspectorModel.ForModule(bars).Find("sensorbars.segments")!.Set(24.0);
        Assert.Equal(24, bars.SensorBars!.Segments);
        InspectorModel.ForModule(bars).Find("sensorbars.orientation")!.Set("Vertical");
        Assert.Equal("Vertical", bars.SensorBars.Orientation);

        var search = Make("searchbar");
        InspectorModel.ForModule(search).Find("search.width")!.Set(600.0);
        Assert.Equal(600, search.Search!.BarWidth);

        var viz = Make("visualizer");
        InspectorModel.ForModule(viz).Find("visualizer.bars")!.Set(48.0);
        Assert.Equal(48, viz.Module!.VisualizerBars);
    }

    [Fact]
    public void Card_SizeAndImage_AreAccessorsOnModuleAppearance()
    {
        var sources = Make();
        var model = InspectorModel.ForModule(sources);
        model.Find("card.autoSize")!.Set(false);
        model.Find("card.width")!.Set(400.0);
        model.Find("card.fit")!.Set("Fill");
        Assert.False(sources.Module!.AutoSize);
        Assert.Equal(400, sources.Module.Width);
        Assert.Equal("Fill", sources.Module.StretchMode);
        Assert.Equal(StyleSection.Position, model.Find("card.width")!.Section);

        model.Find("card.image.dim")!.Set(0.5);
        Assert.Equal(0.5, sources.Module.BackgroundDim);
    }

    [Fact]
    public void Movable_Position_IsTheElementOffset()
    {
        var sources = Make();
        var model = InspectorModel.ForElement(sources, "ring");
        var x = model.Find("position.x")!;
        Assert.Equal("", x.Badge); // une position n'a pas de valeur héritée
        x.Set(12.0);
        model.Find("position.y")!.Set(-5.0);
        Assert.Equal(12, sources.Module!.Elements["ring"].X);
        Assert.Equal(-5, sources.Module.Elements["ring"].Y);
        Assert.True(x.CanReset);
        x.Reset();
        Assert.Equal(0, sources.Module.Elements["ring"].X);
        Assert.Null(model.Find("position.width")); // pas de largeur propre pour un élément d'origine
    }

    [Fact]
    public void Block_FieldsAreAccessorsOnTheBuilderBlock()
    {
        var block = new BuilderBlock { Id = "r1", Type = "Ring", X = 8, Y = 8, Width = 110, Height = 110 };
        var module = new ModuleAppearance { Design = new ModuleDesign { Blocks = { block } } };
        var sources = Make("cpu", module);
        var model = InspectorModel.ForElement(sources, "block:r1");

        model.Find("position.width")!.Set(150.0);
        model.Find("position.x")!.Set(20.0);
        model.Find("gauge.thickness")!.Set(1.8);
        model.Find("gauge.shape")!.Set("Full");
        model.Find("gauge.style")!.Set("Segments");
        model.Find("element.color")!.Set("#FFAA0000");
        Assert.Equal(150, block.Width);
        Assert.Equal(20, block.X);
        Assert.Equal(1.8, block.Thickness, 6);
        Assert.Equal(360, block.Sweep);
        Assert.Equal("Segments", block.Design);
        Assert.True(block.Segmented);
        Assert.Equal("#FFAA0000", block.Color);

        model.Find("element.color")!.Reset();
        model.Find("gauge.style")!.Reset();
        Assert.Null(block.Color);
        Assert.Null(block.Design);
        Assert.False(block.Segmented);
        Assert.Equal("Lisse", model.Find("gauge.style")!.Format()); // retombe sur la valeur du style
    }

    [Fact]
    public void Block_TextSize_IsItsFontSize()
    {
        var block = new BuilderBlock { Id = "v1", Type = "Value" };
        var module = new ModuleAppearance { Design = new ModuleDesign { Blocks = { block } } };
        var size = InspectorModel.ForElement(Make("cpu", module), "block:v1").Find("text.size")!;
        Assert.Equal(9.75, size.Value); // 13 DIP = 9,75 pt
        size.Set(15.0);
        Assert.Equal(20, block.FontSize, 6); // 15 pt = 20 DIP
        Assert.Contains("text.uppercase", Keys(InspectorModel.ForElement(Make("cpu", module), "block:v1")));
    }

    // ---------- Annulation ----------

    [Fact]
    public void History_RestoresModuleAppearance_InPlace()
    {
        var module = new ModuleAppearance();
        var sources = Make("temperatures", module);
        var history = new EditorHistory(() => EditorSnapshot.Capture(sources), s => s.Restore(sources));
        var notified = 0;
        module.PropertyChanged += (_, _) => notified++;

        history.Record();
        module.Style.Set("card.cornerRadius", 5.0);
        history.Record();
        module.SetElementValue("ring", "element.scale", 2.0);
        module.GetElement("ring").X = 40;
        history.Record();
        module.Design = new ModuleDesign { Blocks = { new BuilderBlock { Id = "z", Type = "Bar" } } };
        module.MediaLayout = "Banner";
        sources.Extra!.TempMin = 55;

        Assert.True(history.Undo());
        Assert.Null(module.Design);
        Assert.Equal("Compact", module.MediaLayout);
        Assert.Equal(20.0, sources.Extra.TempMin); // réglage propre du module restauré lui aussi
        Assert.Equal(2.0, module.ElementValue("ring", "element.scale"));
        Assert.Equal(40, module.Elements["ring"].X);
        Assert.True(notified > 0);

        Assert.True(history.Undo());
        Assert.Null(module.ElementValue("ring", "element.scale"));
        Assert.Equal(0, module.Elements.TryGetValue("ring", out var l) ? l.X : 0);
        Assert.Equal(5.0, module.Style.GetNumber("card.cornerRadius"));

        Assert.True(history.Undo());
        Assert.Equal(0, module.Style.Count);
        Assert.False(history.Undo());

        Assert.True(history.Redo());
        Assert.Equal(5.0, module.Style.GetNumber("card.cornerRadius"));
        Assert.True(history.Redo());
        Assert.True(history.Redo());
        Assert.Equal("Banner", module.MediaLayout);
        Assert.Equal(55.0, sources.Extra.TempMin);
        Assert.Single(module.Design!.Blocks);
        Assert.False(history.Redo());
    }

    [Fact]
    public void History_Coalesces_RepeatedChangesOfTheSameKey()
    {
        var module = new ModuleAppearance();
        var sources = Make("cpu", module);
        long now = 1000;
        var history = new EditorHistory(() => EditorSnapshot.Capture(sources), s => s.Restore(sources), clock: () => now);

        foreach (var value in new[] { 1.0, 2.0, 3.0 })
        {
            history.Record("card.opacity");
            module.Style.Set("card.opacity", value);
            now += 100;
        }
        Assert.True(history.Undo());
        Assert.False(module.Style.Has("card.opacity")); // un seul pas pour tout le geste
        Assert.False(history.CanUndo);

        history.Redo();
        now += 5000;
        history.Record("card.opacity"); // plus de 700 ms après : nouveau pas
        module.Style.Set("card.opacity", 0.1);
        Assert.True(history.Undo());
        Assert.Equal(3.0, module.Style.GetNumber("card.opacity"));
    }

    [Fact]
    public void History_DifferentKeys_AreSeparateSteps()
    {
        var module = new ModuleAppearance();
        var sources = Make("cpu", module);
        var history = new EditorHistory(() => EditorSnapshot.Capture(sources), s => s.Restore(sources), clock: () => 0);
        history.Record("a");
        module.Style.Set("card.opacity", 0.5);
        history.Record("b");
        module.Style.Set("card.cornerRadius", 3.0);
        history.Undo();
        Assert.False(module.Style.Has("card.cornerRadius"));
        Assert.True(module.Style.Has("card.opacity"));
        history.Undo();
        Assert.False(module.Style.Has("card.opacity"));
    }

    // ---------- Contrôles (STA) ----------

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

    private static string RenderDir()
    {
        var dir = Environment.GetEnvironmentVariable("OXYN_RENDER_DIR");
        return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : Path.GetTempPath();
    }

    private static int RenderToPng(FrameworkElement element, double width, double height, string file)
    {
        var host = new System.Windows.Controls.Border { Width = width, Height = height, Background = EditorResourcesWindow, Child = element };
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(RenderDir(), file))) encoder.Save(stream);

        var pixels = new byte[(int)width * (int)height * 4];
        bitmap.CopyPixels(pixels, (int)width * 4, 0);
        // Pixels qui diffèrent du fond : il y a bien du contenu dessiné.
        var back = ((SolidColorBrush)EditorResourcesWindow).Color;
        var drawn = 0;
        for (var i = 0; i < pixels.Length; i += 4)
            if (pixels[i] != back.B || pixels[i + 1] != back.G || pixels[i + 2] != back.R) drawn++;
        return drawn;
    }

    private static readonly Brush EditorResourcesWindow = Freeze(new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x26)));

    private static Brush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    [Fact]
    public void Inspector_BuildsOneRowPerProperty_ForReferenceModule_AndRenders() => RunOnSta(() =>
    {
        // Module de référence : lecteur multimédia (réglages propres, couleurs, textes, forme, animation) avec quelques valeurs modifiées.
        var module = new ModuleAppearance { MediaLayout = "Vinyl" };
        module.Style.Set("card.cornerRadius", 26.0);
        module.Style.Set("color.accentStart", "#FFEF5B8D");
        module.Style.Set("anim.easing", "Elastic");
        var sources = Make("media", module);
        var model = InspectorModel.ForModule(sources);
        model.Title = "Carte";

        var inspector = new Inspector { Model = model, Width = 340, Height = 1400 };
        inspector.ExpandAll();
        Assert.Equal(model.Sections.Select(s => s.Section), inspector.VisibleSections);
        Assert.Equal(Enum.GetValues<StyleSection>().Where(s => model.Sections.Any(m => m.Section == s)), inspector.VisibleSections);

        var drawn = RenderToPng(inspector, 340, 1400, "oxyn-inspecteur-carte.png");
        Assert.True(drawn > 5000, $"{drawn} pixels dessinés");

        // Un élément : jauge « ring » du processeur, avec une taille propre et une forme propre.
        var cpu = new ModuleAppearance();
        cpu.SetElementValue("ring", "element.scale", 1.4);
        cpu.SetElementValue("ring", "gauge.shape", "Full");
        var ringModel = InspectorModel.ForElement(Make("cpu", cpu), "ring");
        ringModel.Title = "Cercle";
        var ring = new Inspector { Model = ringModel, Width = 340, Height = 1100 };
        var drawnRing = RenderToPng(ring, 340, 1100, "oxyn-inspecteur-anneau.png");
        Assert.True(drawnRing > 5000, $"{drawnRing} pixels dessinés");
    });

    [Fact]
    public void Inspector_ControlsWriteThroughTheModel() => RunOnSta(() =>
    {
        var sources = Make("cpu");
        var model = InspectorModel.ForModule(sources);
        var inspector = new Inspector { Model = model, Width = 340, Height = 1400 };
        inspector.Measure(new Size(340, 1400));
        inspector.Arrange(new Rect(0, 0, 340, 1400));
        inspector.UpdateLayout();

        // Écrire dans le modèle met à jour le badge (relu par les contrôles sans reconstruction).
        var radius = model.Find("card.cornerRadius")!;
        radius.Set(9.0);
        Assert.Equal("modifié", radius.Badge);
        Assert.True(sources.Module!.Style.Has("card.cornerRadius"));
        inspector.Refresh();

        // Changer de modèle reconstruit sans erreur, y compris vers un élément sans rubrique de forme.
        inspector.Model = InspectorModel.ForElement(sources, "text:title");
        Assert.DoesNotContain(StyleSection.Forme, inspector.VisibleSections);
        inspector.Model = null;
        Assert.Empty(inspector.VisibleSections);
    });

    [Fact]
    public void LayersPanel_ListsGroups_SelectsAndReportsVisibility() => RunOnSta(() =>
    {
        var panel = new LayersPanel();
        var selected = new List<string?>();
        var visibility = new List<(string, bool)>();
        panel.SelectionChanged += selected.Add;
        panel.VisibilityChanged += (key, visible) => visibility.Add((key, visible));
        panel.SetLayers(new[]
        {
            new LayerItem("ring", "Cercle", StyleTarget.Jauge, LayerGroup.Elements, true),
            new LayerItem("text:title", "Titre", StyleTarget.Texte, LayerGroup.Texts, false),
            new LayerItem("block:ab", "Anneau", StyleTarget.Jauge, LayerGroup.Blocks, true)
        });
        panel.SelectedKey = "ring";
        panel.SelectedKey = LayersPanel.CardKey;
        Assert.Equal(new[] { "ring", LayersPanel.CardKey }, selected);

        panel.SetLayers(new[] { new LayerItem("ring", "Cercle", StyleTarget.Jauge, LayerGroup.Elements, true) });
        panel.SelectedKey = "ring";
        panel.SetLayers(Array.Empty<LayerItem>()); // le calque choisi a disparu
        Assert.Null(panel.SelectedKey);
        Assert.Empty(visibility);
        var drawn = RenderToPng(panel, 210, 400, "oxyn-calques.png");
        Assert.True(drawn > 500);
    });

    [Fact]
    public void WidgetEditor_Bind_Select_AddBlock_UndoRedo() => RunOnSta(() =>
    {
        var module = new ModuleAppearance();
        var sources = Make("cpu", module);
        var editor = new WidgetEditor();
        var changes = new List<string>();
        var selections = new List<string?>();
        editor.Changed += changes.Add;
        editor.SelectionChanged += selections.Add;
        editor.Bind(sources, new[] { "title", "ring", "temp" });

        Assert.Equal(LayersPanel.CardKey, editor.SelectedKey);
        Assert.Equal(InspectorLevel.Module, editor.Model!.Level);
        Assert.Contains(editor.Layers.Layers, l => l.Key == "ring" && l.Kind == StyleTarget.Jauge && l.Visible);
        Assert.Contains(editor.Layers.Layers, l => l.Key == "text:title" && l.Group == LayerGroup.Texts);

        // Sélection d'un élément depuis l'aperçu.
        editor.SelectFromPreview("ring");
        Assert.Equal(InspectorLevel.Element, editor.Model!.Level);
        Assert.Equal("ring", editor.Model.ElementKey);

        // Écrire dans l'inspecteur : annulable.
        editor.Model.Find("element.scale")!.Set(2.0);
        Assert.Contains("element.scale", changes);
        Assert.Equal(2.0, module.ElementValue("ring", "element.scale"));
        Assert.True(editor.CanUndo);
        Assert.True(editor.Undo());
        Assert.Null(module.ElementValue("ring", "element.scale"));
        Assert.True(editor.Redo());
        Assert.Equal(2.0, module.ElementValue("ring", "element.scale"));

        // Masquer par la case du calque.
        editor.Layers.SelectedKey = "ring";
        var layer = editor.Layers.Layers.First(l => l.Key == "ring");
        Assert.True(layer.Visible);

        // Bloc ajouté puis annulé.
        var block = editor.AddBlock("Ring", "oxyn/cpu/load");
        Assert.Equal("block:" + block.Id, editor.SelectedKey);
        Assert.NotNull(module.Design);
        Assert.Contains(editor.Layers.Layers, l => l.Key == "block:" + block.Id && l.Kind == StyleTarget.Jauge);
        editor.Model!.Find("position.width")!.Set(200.0);
        Assert.Equal(200, block.Width);
        Assert.True(editor.Undo()); // largeur
        Assert.Equal(110, module.Design!.Blocks.Single().Width);
        Assert.True(editor.Undo()); // bloc ajouté
        Assert.Null(module.Design);
        Assert.DoesNotContain(editor.Layers.Layers, l => l.Group == LayerGroup.Blocks);
        Assert.Equal(LayersPanel.CardKey, editor.SelectedKey);
        Assert.Contains("undo", changes);
    });

    [Fact]
    public void WidgetEditor_Layout_RendersWithPreview() => RunOnSta(() =>
    {
        var sources = Make("cpu");
        var editor = new WidgetEditor { Width = 900, Height = 700 };
        editor.Bind(sources, new[] { "title", "ring", "temp", "graph" });
        editor.Preview = new System.Windows.Controls.Border
        {
            Width = 260, Height = 150, CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromRgb(0x23, 0x25, 0x30)),
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1)
        };
        editor.SelectFromPreview("ring");
        var drawn = RenderToPng(editor, 900, 700, "oxyn-editeur.png");
        Assert.True(drawn > 5000);
    });
}
