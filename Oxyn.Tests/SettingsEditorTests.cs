using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Oxyn.Controls;
using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Étape 2B : intégration de l'éditeur dans les Paramètres (blocs, Switch, thème global, taille en points, recherche par le catalogue).</summary>
public class SettingsEditorTests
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

    private static InspectorSources Make(string moduleId = "cpu", ModuleAppearance? module = null, ModuleAppearance? desktop = null)
        => new()
        {
            Theme = StyleAdapters.CreateDefault(), Module = module ?? new ModuleAppearance(), Desktop = desktop, ModuleId = moduleId,
            Extra = new ExtraWidgetSettings(), SensorBars = new SensorBarsSettings(), Search = new SearchBarSettings()
        };

    private static readonly SourceOption[] Options =
    {
        new("oxyn/cpu/load", "Processeur · Charge (%)", "Processeur"),
        new("oxyn/ram/load", "Mémoire · Charge (%)", "Mémoire"),
        new("oxyn/net/down", "Réseau · Réception (Mo/s)", "Réseau")
    };

    // ---------- Taille de texte en vrais points ----------

    [Theory]
    [InlineData(16.0, 12.0), InlineData(13.0, 9.75), InlineData(40.0, 30.0)]
    public void Points_AreThreeQuartersOfDip(double dip, double points)
    {
        Assert.Equal(points, InspectorModel.ToPoints(dip), 6);
        Assert.Equal(dip, InspectorModel.ToDip(points), 3);
    }

    [Fact]
    public void TextSize_WritesDipAndReadsPoints_WithBaseSizeFromThePreview()
    {
        var sources = new InspectorSources
        {
            Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = "cpu",
            BaseTextSize = key => key == "text:title" ? 16 : null // taille d'origine lue sur l'aperçu, en DIP
        };
        var size = InspectorModel.ForElement(sources, "text:title").Find("text.size")!;
        Assert.Equal(12.0, size.Value); // 16 DIP = 12 pt
        Assert.False(size.IsModified);

        size.Set(18.0);
        Assert.Equal(24.0, sources.Module!.ElementValue("text:title", "text.size")); // 18 pt = 24 DIP
        Assert.Equal(18.0, InspectorModel.ForElement(sources, "text:title").Find("text.size")!.Value);

        size.Set(500.0); // au-delà : bornée à 150 pt (200 DIP)
        Assert.Equal(150.0, size.Value);
        Assert.Equal(200.0, sources.Module.ElementValue("text:title", "text.size"));
    }

    [Fact]
    public void TextSizeProbe_ReadsTheOriginalSizeOfATextPart() => RunOnSta(() =>
    {
        var text = new TextBlock { Text = "CPU", FontSize = 15 };
        TextPart.SetKey(text, "title");
        var root = new StackPanel { Children = { text } };
        var window = new Window { Content = root, Width = 200, Height = 100, ShowActivated = false };
        window.Show();
        try
        {
            var sources = Make();
            Assert.Equal(15.0, TextSizeProbe.Find(root, "title", sources)); // jamais redimensionné : taille d'origine
            FontScaler.ApplyAll(root, 2.0);
            Assert.Equal(30.0, text.FontSize);
            Assert.Equal(15.0, TextSizeProbe.Find(root, "title", sources)); // la taille d'origine mémorisée, pas la taille affichée
            Assert.Null(TextSizeProbe.Find(root, "absent", sources));
        }
        finally { window.Close(); }
    });

    // ---------- Switch : apparence propre ----------

    [Fact]
    public void SwitchLook_FirstTimeCopiesDesktopStyle_ThenKeepsItsOwn()
    {
        var desktop = new ModuleAppearance();
        desktop.Style.Set("card.cornerRadius", 5.0);
        desktop.SetElementValue("ring", "gauge.style", "Neon");
        var onSwitch = new ModuleAppearance();
        Assert.True(onSwitch.FollowDesktop); // par défaut, la Switch suit le bureau

        Assert.True(SwitchLook.SetOwn(onSwitch, desktop, own: true));
        Assert.False(onSwitch.FollowDesktop);
        Assert.Equal(5.0, onSwitch.Style.GetNumber("card.cornerRadius"));
        Assert.Equal("Neon", onSwitch.ElementValue("ring", "gauge.style"));

        desktop.Style.Set("card.cornerRadius", 30.0); // le bureau change ensuite : la copie ne bouge pas
        Assert.Equal(5.0, onSwitch.Style.GetNumber("card.cornerRadius"));

        onSwitch.Style.Set("card.cornerRadius", 9.0);
        Assert.False(SwitchLook.SetOwn(onSwitch, desktop, own: false)); // décoché : retour au bureau, styles propres conservés
        Assert.True(onSwitch.FollowDesktop);
        Assert.False(SwitchLook.SetOwn(onSwitch, desktop, own: true)); // déjà des styles propres : pas de nouvelle copie
        Assert.Equal(9.0, onSwitch.Style.GetNumber("card.cornerRadius"));
    }

    [Fact]
    public void Inspector_OnFollowingSwitchModule_WritesIntoTheDesktopModule()
    {
        var desktop = new ModuleAppearance();
        var onSwitch = new ModuleAppearance { FollowDesktop = true };
        var model = InspectorModel.ForModule(Make("cpu", onSwitch, desktop));
        model.Find("card.cornerRadius")!.Set(7.0);
        Assert.Equal(7.0, desktop.Style.GetNumber("card.cornerRadius"));
        Assert.Null(onSwitch.Style.GetNumber("card.cornerRadius"));

        SwitchLook.SetOwn(onSwitch, desktop, own: true);
        var own = InspectorModel.ForModule(Make("cpu", onSwitch, desktop));
        own.Find("card.cornerRadius")!.Set(11.0);
        Assert.Equal(7.0, desktop.Style.GetNumber("card.cornerRadius"));
        Assert.Equal(11.0, onSwitch.Style.GetNumber("card.cornerRadius"));
    }

    [Fact]
    public void History_RestoresDesktopStyles_WhenTheSwitchModuleFollowsIt()
    {
        var desktop = new ModuleAppearance();
        var sources = Make("cpu", new ModuleAppearance { FollowDesktop = true }, desktop);
        var history = new EditorHistory(() => EditorSnapshot.Capture(sources), s => s.Restore(sources));
        history.Record();
        InspectorModel.ForModule(sources).Find("card.cornerRadius")!.Set(3.0);
        Assert.Equal(3.0, desktop.Style.GetNumber("card.cornerRadius"));
        Assert.True(history.Undo());
        Assert.Null(desktop.Style.GetNumber("card.cornerRadius"));
    }

    // ---------- Blocs : type et donnée, duplication ----------

    [Fact]
    public void AddBlockPanel_ChoosesTypeAndSource() => RunOnSta(() =>
    {
        var panel = new AddBlockPanel(Options, "ram");
        var confirmed = new List<(string Type, string? Source)>();
        panel.Confirmed += (type, source) => confirmed.Add((type, source));
        Assert.Equal("Graph", panel.SelectedType);
        Assert.Equal("oxyn/ram/load", panel.SelectedSource); // les données du module en premier

        panel.SelectType("Ring");
        panel.Confirm();
        panel.SelectType("Header");
        Assert.Null(panel.SelectedSource); // un titre n'a pas de donnée
        panel.Confirm();
        Assert.Equal(new (string, string?)[] { ("Ring", "oxyn/ram/load"), ("Header", null) }, confirmed);
    });

    [Fact]
    public void WidgetEditor_AddBlockWithSource_DuplicateAndUndo() => RunOnSta(() =>
    {
        var module = new ModuleAppearance();
        var sources = Make("cpu", module);
        var editor = new WidgetEditor { SourceProvider = () => Options };
        editor.Bind(sources, new[] { "ring" });

        var block = editor.AddBlock("Bar", "oxyn/net/down");
        Assert.Equal("oxyn/net/down", block.Source);
        module.SetElementValue("block:" + block.Id, "element.color", "#FFFF0000");
        block.MoreSources = new List<string> { "oxyn/cpu/load" };
        block.Combine = "Max";

        var copy = editor.DuplicateBlock("block:" + block.Id)!;
        Assert.NotEqual(block.Id, copy.Id);
        Assert.Equal(("Bar", "oxyn/net/down", "Max"), (copy.Type, copy.Source, copy.Combine));
        Assert.Equal(new[] { "oxyn/cpu/load" }, copy.MoreSources);
        Assert.Equal(block.X + 12, copy.X);
        Assert.Equal("#FFFF0000", module.ElementValue("block:" + copy.Id, "element.color")); // réglages de style copiés aussi
        Assert.Equal("block:" + copy.Id, editor.SelectedKey);
        Assert.Equal(2, module.Design!.Blocks.Count);
        Assert.Equal(2, editor.Layers.Layers.Count(l => l.Group == LayerGroup.Blocks));

        Assert.True(editor.Undo());
        Assert.Single(module.Design!.Blocks);
        Assert.Null(editor.DuplicateBlock("ring")); // seul un bloc se duplique
    });

    [Fact]
    public void WidgetEditor_BlockSelection_ShowsDataEditorAndActions() => RunOnSta(() =>
    {
        var module = new ModuleAppearance();
        var editor = new WidgetEditor { SourceProvider = () => Options };
        editor.Bind(Make("cpu", module), new[] { "ring" });
        var block = editor.AddBlock("Ring", "oxyn/cpu/load");
        var window = new Window { Content = editor, Width = 1000, Height = 600, ShowActivated = false };
        window.Show();
        try
        {
            window.UpdateLayout();
            var buttons = Descendants(editor).OfType<Button>().Select(b => b.Content as string).ToList();
            Assert.Contains("Dupliquer", buttons);
            Assert.Contains("Supprimer", buttons);
            Assert.Contains("+ Ajouter une autre donnée", buttons);

            editor.SelectFromPreview("ring"); // un élément d'origine n'a ni données ni duplication
            window.UpdateLayout();
            Assert.DoesNotContain("Dupliquer", Descendants(editor).OfType<Button>().Select(b => b.Content as string));
            Assert.NotNull(block);
        }
        finally { window.Close(); }
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }

    // ---------- Thème global : un inspecteur au niveau global ----------

    [Fact]
    public void GlobalInspector_EditsTheCompleteTheme_AndEmbedsWithoutOwnScroll() => RunOnSta(() =>
    {
        var theme = StyleAdapters.CreateDefault();
        var model = InspectorModel.ForGlobal(new InspectorSources { Theme = theme });
        var inspector = new Inspector { Embedded = true, Model = model };
        var window = new Window { Content = new ScrollViewer { Content = inspector }, Width = 600, Height = 500, ShowActivated = false };
        window.Show();
        try
        {
            window.UpdateLayout();
            Assert.Empty(((Grid)inspector.Content).Children.OfType<ScrollViewer>()); // c'est la page qui défile
            Assert.Equal(new[] { StyleSection.Couleurs, StyleSection.Texte, StyleSection.Forme, StyleSection.Courbe, StyleSection.Effets, StyleSection.Animation },
                inspector.VisibleSections);

            model.Find("card.cornerRadius")!.Set(25.0);
            Assert.Equal(25.0, theme.GetNumber("card.cornerRadius"));
            Assert.NotNull(inspector.RevealRow("effect.glow")); // la recherche mène à la ligne
            Assert.NotNull(inspector.RevealRow("gauge.max")); // réglage de jauge hors thème, posable sur le thème
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Inspector_ChooseButtonAppearsOnlyForPickerKeys_AndWritesThePickedValue() => RunOnSta(() =>
    {
        var module = new ModuleAppearance();
        var model = InspectorModel.ForModule(Make("cpu", module));
        var inspector = new Inspector { Model = model, CanChoose = key => key == "card.image", ChooseValue = property => "C:\\images\\fond.png" };
        var window = new Window { Content = inspector, Width = 400, Height = 800, ShowActivated = false };
        window.Show();
        try
        {
            window.UpdateLayout();
            var choose = Descendants(inspector).OfType<Button>().Where(b => b.Content as string == "Choisir…").ToList();
            Assert.Single(choose);
            choose[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("C:\\images\\fond.png", module.BackgroundImage);
        }
        finally { window.Close(); }
    });

    // ---------- Recherche : le catalogue des propriétés ----------

    private static IReadOnlyList<SettingsSearch.CatalogEntry> Entries()
        => SettingsSearch.CatalogEntries(id => WidgetManager.AllWidgets.FirstOrDefault(w => w.Id == id)?.Label ?? id);

    private static IEnumerable<string> Find(string query)
    {
        var terms = SettingsSearch.Tokenize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => " " + t).ToArray();
        return Entries().Where(e => terms.All((SettingsSearch.Tokenize(e.Title) + SettingsSearch.Tokenize(e.Keywords)).Contains))
            .Select(e => e.Property.Key).ToList();
    }

    [Theory]
    [InlineData("halo", "effect.glow")]
    [InlineData("arrondi", "card.cornerRadius")]
    [InlineData("graduations", "gauge.ticks.style")]
    [InlineData("ombre", "effect.shadow.size")]
    [InlineData("contour", "card.border.thickness")]
    [InlineData("police", "text.font")]
    [InlineData("neon", "gauge.style")] // une valeur possible d'un choix
    [InlineData("pulsé", "anim.idle")]
    public void CatalogSearch_FindsThePropertyByItsWordsAndSection(string query, string expected)
        => Assert.Contains(expected, Find(query));

    [Fact]
    public void CatalogSearch_ThemePropertiesLeadToTheThemePage_OthersToTheEditor()
    {
        var entries = Entries().ToDictionary(e => e.Property.Key);
        Assert.True(entries["effect.glow"].Global);
        Assert.StartsWith("Thème › ", entries["effect.glow"].Path);
        Assert.True(entries["gauge.max"].Global);
        Assert.StartsWith("Thème › ", entries["gauge.max"].Path);
        Assert.DoesNotContain(entries.Keys, k => k.StartsWith("dock.") || k.StartsWith("alert.") || k.StartsWith("deck.")); // pages indexées à part
        Assert.Equal(entries.Count, entries.Values.Select(e => e.Property.Key).Distinct().Count());
    }

    // ---------- Aperçu visuel ----------

    private static string Scratch => Path.Combine(TestEnvironment.DataDir, "png"); // nettoyé à la sortie ; OXYN_PNG_DIR pour les garder

    /// <summary>Rend la page Personnaliser (module cpu) et la page Thème dans deux PNG, pour la vérification visuelle.</summary>
    [Fact]
    public void Pages_Personnaliser_And_Theme_RenderToPng() => RunOnSta(() =>
    {
        var directory = Environment.GetEnvironmentVariable("OXYN_PNG_DIR") ?? Scratch;
        Directory.CreateDirectory(directory);

        // Page Personnaliser : en-tête (module, cible), éditeur à trois colonnes, aperçu de la carte, entrée Contenu masquée.
        var module = new ModuleAppearance();
        module.Design = new ModuleDesign { Blocks = { new BuilderBlock { Id = "b1", Type = "Graph", Source = "oxyn/cpu/load", X = 8, Y = 8 } } };
        module.SetElementValue("text:title", "color.text", "#FF00E0FF");
        var sources = new InspectorSources
        {
            Theme = StyleAdapters.CreateDefault(), Module = module, ModuleId = "cpu",
            BaseTextSize = key => key == "text:title" ? 16 : null
        };
        var preview = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x23, 0x25, 0x30)), CornerRadius = new CornerRadius(18), Width = 260, Height = 130,
            Child = new TextBlock { Text = "CPU  42 %", Foreground = Brushes.White, FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        var editor = new WidgetEditor { FillPreview = true, SourceProvider = () => Options };
        editor.Preview = new Viewbox { Child = preview, Stretch = Stretch.Uniform };
        editor.Bind(sources, new[] { "title", "ring", "graph", "list" });
        editor.SelectFromPreview("text:title");

        var header = new StackPanel
        {
            Margin = new Thickness(24, 16, 24, 8), Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = "Modules  ›  Processeur", FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 24, 0) },
                new TextBlock { Text = "Apparence pour :  Bureau | Switch", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        var page = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1B, 0x1F)) };
        DockPanel.SetDock(header, Dock.Top);
        editor.Margin = new Thickness(24, 0, 26, 16);
        page.Children.Add(header);
        page.Children.Add(editor);
        var personnaliser = Render(page, 1180, 720, Path.Combine(directory, "page-personnaliser-cpu.png"));
        Assert.True(personnaliser > 20_000);

        // Entrée « Carte » (propriétés de la carte) pour voir l'autre état de l'inspecteur.
        editor.SelectFromPreview(LayersPanel.CardKey);
        var carte = Render(page, 1180, 720, Path.Combine(directory, "page-personnaliser-cpu-carte.png"));
        Assert.True(carte > 20_000);

        // Page Thème : inspecteur au niveau global, intégré dans la page qui défile.
        var theme = StyleAdapters.CreateDefault();
        var model = InspectorModel.ForGlobal(new InspectorSources { Theme = theme });
        var inspector = new Inspector { Embedded = true, Model = model };
        inspector.ExpandAll();
        var content = new StackPanel
        {
            Margin = new Thickness(28, 20, 28, 20),
            Children =
            {
                new TextBlock { Text = "Thème", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
                new TextBlock { Text = "Le style commun à tous les widgets : palette, polices, carte, jauges, effets et animations.", Foreground = Brushes.Gray, Margin = new Thickness(0, 4, 0, 14) },
                inspector
            }
        };
        var themePage = new ScrollViewer { Content = content, Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1B, 0x1F)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var drawn = Render(themePage, 760, 900, Path.Combine(directory, "page-theme.png"));
        Assert.True(drawn > 20_000);
    });

    /// <summary>Affiche l'élément dans une fenêtre, le rend dans un PNG et renvoie le nombre de pixels non vides.</summary>
    private static int Render(FrameworkElement element, int width, int height, string path)
    {
        var window = new Window
        {
            Content = element, Width = width, Height = height, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Left = -20000, Top = 0, Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1B, 0x1F))
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            element.Measure(new Size(width, height));
            element.Arrange(new Rect(0, 0, width, height));
            element.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            var filled = 0;
            for (var i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) filled++;
            return filled;
        }
        finally { window.Close(); }
    }
}
