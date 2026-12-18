using System.Text.Json;
using Oxyn.Deck;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// Filet de sécurité avant refonte : Profile.Capture / ApplyTo (ce qui est inclus ou exclu), sérialisation des
/// BuilderBlock / ModuleDesign, DesignPresets, et registre statique des modules de WidgetManager.
/// </summary>
public class SafetyNetTests
{
    // ---------- Profile.Capture / ApplyTo ----------

    private static AppConfig RichConfig()
    {
        var c = new AppConfig { Theme = new ThemeSettings { CornerRadius = 4, GaugeShape = "Half" } };
        c.Deck.Migrate();
        c.DockPanelOpacity = 0.3; c.DockOrientation = "Vertical"; c.DockIconSize = 70;
        c.Layout.Add(new WidgetPosition { Id = "cpu", X = 1, Y = 2, Visible = true });
        c.Modules["cpu"] = new ModuleAppearance { Width = 301, UseCustomTheme = true, Theme = new ThemeSettings { TextColor = "#FF010101" } };
        c.Deck.Modules["gpu"] = new ModuleAppearance { Width = 99 };
        c.Obs.Password = "pwd"; c.Obs.Host = "10.1.1.1";
        c.Twitch.Enabled = true; c.Twitch.AccessToken = "tok";
        c.Power.PricePerKwh = 0.77;
        c.Weather.City = "Brest";
        c.WidgetsLocked = true;
        c.HiddenAudioDeviceIds.Add("dev");
        c.AudioDevices["dev"] = new AudioDeviceCustom { Name = "N" };
        c.CustomStyles.Add(new CustomStyle { Name = "S" });
        c.Deck.Brightness = 11;
        c.Deck.Pages[0].Apps.Add(new Oxyn.Models.ShortcutItem { Name = "Tuile", Hotkey = "Ctrl+X" });
        return c;
    }

    [Fact]
    public void Capture_EstUneCopieProfonde()
    {
        var config = RichConfig();
        var profile = Profile.Capture(config);

        config.Theme!.CornerRadius = 99;
        config.Modules["cpu"].Width = 1;
        config.Layout[0].X = 500;

        Assert.Equal(4, profile.Theme.CornerRadius);
        Assert.Equal(301, profile.Modules["cpu"].Width);
        Assert.Equal(1, profile.Layout[0].X);
        Assert.Equal(99, profile.DeckModules["gpu"].Width);
    }

    [Fact]
    public void Capture_NeContientNiSecretsNiAutresReglages()
    {
        var json = JsonSerializer.Serialize(Profile.Capture(RichConfig()));
        foreach (var absent in new[] { "pwd", "tok", "Password", "Twitch", "0.77", "Brest", "Ctrl+X", "Tuile", "10.1.1.1", "dev", "CustomStyles" })
            Assert.DoesNotContain(absent, json);
    }

    [Fact]
    public void Capture_ContientCeQuiFaitUnStyle()
    {
        var p = Profile.Capture(RichConfig());
        Assert.Equal(Profile.CurrentFormat, p.FormatVersion);
        Assert.Equal("Half", p.Theme.GaugeShape);
        Assert.Equal(0.3, p.Dock.PanelOpacity);
        Assert.Equal("Vertical", p.Dock.Orientation);
        Assert.Equal(70, p.Dock.IconSize);
        Assert.NotNull(p.DeckScreen);
        Assert.Equal("#0B0C10", p.DeckScreen!.BackgroundColor);
        Assert.Equal(DeckTileStyle.Glass, p.DeckScreen.TileStyle);
        Assert.Equal("", p.Name);                                         // le nom est donné par ProfileService
    }

    [Fact]
    public void ApplyTo_SansDisposition_LaisseLaDispositionEtToutLeResteIntact()
    {
        var source = Profile.Capture(RichConfig());
        source.Theme.CornerRadius = 25;
        source.Layout = new() { new WidgetPosition { Id = "ram", X = 9, Y = 9 } };
        source.Dock.IconSize = 100;

        var target = RichConfig();
        var theme = target.Theme;
        source.ApplyTo(target, includeLayout: false);

        Assert.Same(theme, target.Theme);                                 // instance conservée (abonnés prévenus)
        Assert.Equal(25, target.Theme!.CornerRadius);
        Assert.Equal(100, target.DockIconSize);
        Assert.Equal("cpu", target.Layout.Single().Id);                   // disposition inchangée
        // Exclus de l'application :
        Assert.Equal("pwd", target.Obs.Password);
        Assert.Equal("tok", target.Twitch.AccessToken);
        Assert.Equal(0.77, target.Power.PricePerKwh);
        Assert.Equal("Brest", target.Weather.City);
        Assert.True(target.WidgetsLocked);
        Assert.Equal(11, target.Deck.Brightness);
        Assert.Equal("Tuile", target.Deck.Pages[0].Apps.Single().Name);
        Assert.Equal("S", target.CustomStyles.Single().Name);
        Assert.Equal("Ctrl+X", target.Deck.Pages[0].Apps[0].Hotkey);
    }

    [Fact]
    public void ApplyTo_AvecDisposition_RemplaceLaListe()
    {
        var source = Profile.Capture(RichConfig());
        source.Layout = new() { new WidgetPosition { Id = "ram", X = 9, Y = 8, Visible = false } };
        var target = RichConfig();
        source.ApplyTo(target, includeLayout: true);

        var only = Assert.Single(target.Layout);
        Assert.Equal(("ram", 9.0, 8.0, false), (only.Id, only.X, only.Y, only.Visible));
        Assert.NotSame(source.Layout[0], only);                           // copie, pas partage
    }

    [Fact]
    public void ApplyTo_ModuleAbsentDuProfil_RevientAuxValeursParDefautSurLInstanceExistante()
    {
        var target = RichConfig();
        var existing = target.Modules["cpu"];
        var profile = new Profile { DeckScreen = null };                  // aucun module
        profile.ApplyTo(target, includeLayout: false);

        Assert.Same(existing, target.Modules["cpu"]);                     // l'instance reste (abonnés)
        Assert.Equal(260, existing.Width);
        Assert.False(existing.UseCustomTheme);
        // Apparences Switch absentes : retirées (recréées à la demande depuis le bureau).
        Assert.Empty(target.Deck.Modules);
    }

    [Fact]
    public void ApplyTo_ProfilAncienSansEcranSwitch_NeToucheAuFondDeLaSwitch()
    {
        var target = RichConfig();
        target.Deck.BackgroundColor = "#FF445566";
        new Profile { DeckScreen = null }.ApplyTo(target, false);
        Assert.Equal("#FF445566", target.Deck.BackgroundColor);
    }

    [Fact]
    public void ApplyTo_EcranSwitch_EstAppliqueATouteLesPages_EtBorne()
    {
        var target = RichConfig();
        target.Deck.Pages.Add(new DeckPage { Name = "2", OwnLook = true, BackgroundColor = "#FF000001" });
        var profile = new Profile
        {
            DeckScreen = new ProfileDeckScreen
            {
                BackgroundColor = " ", BackgroundDim = 7, ClockOpacity = double.NaN, AppsOpacity = -2,
                TileStyle = (DeckTileStyle)77, TileIconScale = 9, ShowTileNames = false
            }
        };
        profile.ApplyTo(target, false);

        Assert.All(target.Deck.Pages, p =>
        {
            Assert.Equal("#0B0C10", p.BackgroundColor);                   // couleur vide : défaut
            Assert.Equal(0.9, p.BackgroundDim);                           // même borne que ClampLook (0 - 0,9)
            Assert.Equal(1, p.ClockOpacity);
            Assert.Equal(0, p.AppsOpacity);
            Assert.Equal(DeckTileStyle.Glass, p.TileStyle);               // style invalide ignoré : inchangé
            Assert.Equal(1, p.TileIconScale);
            Assert.False(p.ShowTileNames);
        });
    }

    [Fact]
    public void ApplyTo_DockHorsPlage_EstBorne()
    {
        var target = RichConfig();
        new Profile
        {
            DeckScreen = null,
            Dock = new ProfileDock { PanelOpacity = 5, BorderOpacity = -1, Orientation = "Diagonale", AnimationDirection = "Haut", IconSize = 1000, IconSpacing = -9 }
        }.ApplyTo(target, false);

        Assert.Equal(1, target.DockPanelOpacity);
        Assert.Equal(0, target.DockBorderOpacity);
        Assert.Equal("Horizontal", target.DockOrientation);
        Assert.Equal("Up", target.DockAnimationDirection);
        Assert.Equal(160, target.DockIconSize);
        Assert.Equal(0, target.DockIconSpacing);
    }

    [Fact]
    public void ApplyTo_ProfilAvecNull_EstNormalise()
    {
        var target = RichConfig();
        var profile = JsonSerializer.Deserialize<Profile>("""{"Theme":null,"Modules":{"cpu":null},"DeckModules":null,"Dock":null,"Layout":[null],"DeckScreen":null}""")!;
        profile.ApplyTo(target, includeLayout: true);
        Assert.Empty(target.Layout);
        Assert.Equal(0.88, target.DockPanelOpacity);                      // ProfileDock par défaut
    }

    [Fact]
    public void Profile_AllerRetourJson()
    {
        var p = Profile.Capture(RichConfig());
        p.Name = "Test";
        var back = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(p))!;
        Assert.Equal(JsonSerializer.Serialize(p), JsonSerializer.Serialize(back));
    }

    // ---------- ModuleDesign / BuilderBlock ----------

    [Fact]
    public void BuilderBlock_ValeursParDefaut()
    {
        var b = new BuilderBlock();
        Assert.Equal(8, b.Id.Length);
        Assert.Equal("Value", b.Type);
        Assert.Equal("Average", b.Combine);
        Assert.Equal((140.0, 24.0), (b.Width, b.Height));
        Assert.Equal(270, b.Sweep);
        Assert.Equal(13, b.FontSize);
        Assert.Equal(1, b.Thickness);
        Assert.True(b.ShowLabel);
        Assert.True(b.Fill);
        Assert.Equal(60, b.HistorySeconds);
        Assert.NotEqual(new BuilderBlock().Id, b.Id);
    }

    [Fact]
    public void BuilderBlock_AllerRetourJsonComplet()
    {
        var b = new BuilderBlock
        {
            Id = "abc", Type = "Ring", Source = "s/1", MoreSources = new() { "s/2", "" }, Combine = "Each", Label = "L", Text = "T {valeur}",
            X = 1.5, Y = 2.5, Width = 111, Height = 112, Max = 99, Sweep = 180, Segmented = true, Uppercase = true, Color = "#FF010203",
            FontSize = 21, Glyph = "", Design = "Neon", Ticks = "Dots", Thickness = 2, ShowLabel = false, Fill = false, HistorySeconds = 300
        };
        var back = JsonSerializer.Deserialize<BuilderBlock>(JsonSerializer.Serialize(b))!;

        Assert.Equal(JsonSerializer.Serialize(b), JsonSerializer.Serialize(back));
        Assert.Equal(new[] { "s/1", "s/2" }, back.AllSources().ToArray());   // la source vide est ignorée
        Assert.Equal("Neon", back.Design);
        Assert.False(back.ShowLabel);
    }

    [Fact]
    public void BuilderBlock_JsonAncien_PrendLesDefauts()
    {
        var b = JsonSerializer.Deserialize<BuilderBlock>("""{"Type":"Bar","Source":"a"}""")!;
        Assert.Equal("Bar", b.Type);
        Assert.Equal(60, b.HistorySeconds);
        Assert.Null(b.MoreSources);
        Assert.Equal(new[] { "a" }, b.AllSources().ToArray());
    }

    [Fact]
    public void BuilderBlock_Copy_ClonelaListeDeSources_MaisGardeLId()
    {
        var b = new BuilderBlock { Source = "a", MoreSources = new() { "b" } };
        var c = b.Copy();
        c.MoreSources!.Add("z");
        Assert.Single(b.MoreSources);
        Assert.Equal(b.Id, c.Id);
        Assert.NotSame(b, c);
    }

    [Theory]
    [InlineData("Ring", 110, 110)]
    [InlineData("Bar", 180, 30)]
    [InlineData("Graph", 200, 70)]
    [InlineData("Big", 110, 64)]
    [InlineData("Header", 260, 26)]
    [InlineData("Value", 180, 22)]
    [InlineData("Inconnu", 180, 22)]
    public void BuilderBlock_TailleParDefaut(string type, double w, double h) => Assert.Equal((w, h), BuilderBlock.DefaultSize(type));

    [Fact]
    public void ModuleDesign_Defaut_ClassiqueVide_320x180()
    {
        var d = new ModuleDesign();
        Assert.True(d.IsClassic);
        Assert.True(d.IsEmpty);
        Assert.Equal((320.0, 180.0), (d.Width, d.Height));
        d.Layout = "Sheet";
        Assert.False(d.IsClassic);
        Assert.False(d.IsEmpty is false && d.Blocks.Count == 0 && d.IsClassic);
        Assert.False(d.IsEmpty);   // une disposition non classique n'est jamais « vide », même sans élément
    }

    [Fact]
    public void ModuleDesign_Json_BlocksNull_EstEmptyEnClassique()
    {
        var d = JsonSerializer.Deserialize<ModuleDesign>("""{"Blocks":null}""")!;
        Assert.True(d.IsEmpty);
    }

    [Theory]
    [InlineData("cpu", "Processeur", 5)]
    [InlineData("gpu", "Carte graphique", 5)]
    [InlineData("ram", "Mémoire", 5)]
    [InlineData("disk", "Disques", 5)]
    [InlineData("network", "Réseau", 5)]
    public void DesignPresets_IdsEtNomsDesDispositions(string module, string group, int count)
    {
        _ = group;
        var presets = DesignPresets.For(module);
        Assert.Equal(count, presets.Count);
        Assert.Equal(new[] { "Classic", "Sheet", "Dashboard", "Compact", "Graphs" }, presets.Select(p => p.Id).ToArray());
        Assert.Equal(new[] { "Classique", "Fiche technique", "Tableau de bord", "Compacte", "Courbes" }, presets.Select(p => p.Name).ToArray());
        Assert.All(presets, p => Assert.False(string.IsNullOrWhiteSpace(p.Description)));
    }

    [Fact]
    public void DesignPresets_Create_RenvoieUneInstanceNeuveACHaqueAppel()
    {
        var preset = DesignPresets.For("cpu")[1];
        var a = preset.Create();
        var b = preset.Create();
        Assert.NotSame(a, b);
        Assert.NotSame(a.Blocks[0], b.Blocks[0]);
        Assert.NotEqual(a.Blocks[0].Id, b.Blocks[0].Id);                 // identifiants aléatoires : à neutraliser pour comparer
    }

    [Fact]
    public void DesignPresets_ContenuDesDispositionsDuProcesseur()
    {
        var cpu = DesignPresets.For("cpu");
        var sheet = cpu[1].Create();
        Assert.Equal(("Sheet", 330.0, 170.0), (sheet.Layout, sheet.Width, sheet.Height));
        Assert.Equal(new[] { "Header", "Ring", "Value", "Value", "Value", "Value" }, sheet.Blocks.Select(b => b.Type).ToArray());
        Assert.Equal(360, sheet.Blocks[1].Sweep);
        Assert.Equal(SensorCatalog.CpuLoad, sheet.Blocks[1].Source);
        Assert.Equal("Température", sheet.Blocks[2].Label);
        Assert.All(sheet.Blocks.Skip(2), b => Assert.True(b.Uppercase));

        var dash = cpu[2].Create();
        Assert.Equal(("Dashboard", 370.0, 44 + 5 * 34 + 14.0), (dash.Layout, dash.Width, dash.Height));
        Assert.Equal(1 + 1 + 5, dash.Blocks.Count);
        Assert.True(dash.Blocks[1].Segmented);

        var compact = cpu[3].Create();
        Assert.Equal(new[] { "Big", "Big", "Big" }, compact.Blocks.Select(b => b.Type).ToArray());

        var graphs = cpu[4].Create();
        Assert.Equal(new[] { "Header", "Graph", "Graph" }, graphs.Blocks.Select(b => b.Type).ToArray());
        Assert.All(graphs.Blocks.Skip(1), b => Assert.Equal(100, b.Max));
    }

    [Fact]
    public void DesignPresets_ModulesSansDonneesMaterielles_SeulementClassique()
    {
        foreach (var id in new[] { "weather", "media", "mouse", "power", "", "inconnu" })
            Assert.Equal(ModuleDesign.Classic, Assert.Single(DesignPresets.For(id)).Id);
    }

    [Fact]
    public void DesignPresets_TousLesPresets_ResistentAuJson()
    {
        foreach (var module in new[] { "cpu", "gpu", "ram", "disk", "network" })
            foreach (var preset in DesignPresets.For(module))
            {
                var design = preset.Create();
                var back = JsonSerializer.Deserialize<ModuleDesign>(JsonSerializer.Serialize(design))!;
                Assert.Equal(JsonSerializer.Serialize(design), JsonSerializer.Serialize(back));
            }
    }

    [Fact]
    public void BuilderSources_Groupes_EtIdentifiants()
    {
        Assert.Equal("Processeur", BuilderSources.GroupOf("cpu"));
        Assert.Equal("Carte graphique", BuilderSources.GroupOf("gpu"));
        Assert.Equal("Mémoire", BuilderSources.GroupOf("ram"));
        Assert.Equal("Disques", BuilderSources.GroupOf("disk"));
        Assert.Equal("Réseau", BuilderSources.GroupOf("network"));
        Assert.Null(BuilderSources.GroupOf("weather"));
        Assert.Equal("oxyn/disk/C/usage", BuilderSources.DiskUsage("C"));
        Assert.Equal("oxyn/disk/C/free", BuilderSources.DiskFree("C"));
    }

    // ---------- WidgetManager : registre statique (la construction elle-même n'est pas testable, voir le rapport) ----------

    [Fact]
    public void WidgetManager_AllWidgets_ListeDesModules()
    {
        var ids = WidgetManager.AllWidgets.Select(w => w.Id).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.Equal(new[]
        {
            "cpu", "gpu", "ram", "network", "disk", "media", "volumemixer", "mouse", "audio", "power", "claude", "visualizer",
            "clock", "calendar", "weather", "temperatures", "airquality", "sensorbars", "moon", "sun",
            "searchbar", "shortcuts"
        }.OrderBy(x => x), ids.OrderBy(x => x));
        Assert.All(WidgetManager.AllWidgets, w => Assert.False(string.IsNullOrWhiteSpace(w.Label)));
    }
}
