using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.ConsoleMode;
using Oxyn.Controls.Editor;
using Oxyn.Deck;
using Oxyn.Models;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// Étape 5 : le thème s'applique aux alertes, aux deux barres, à la Switch et (en couleurs seulement) à la console. Migration des anciens
/// réglages sans changement d'apparence, cascade thème &gt; écran &gt; élément lue par le rendu, plages des curseurs égales à celles du modèle.
/// </summary>
public class SurfaceStyleTests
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

    private static AppConfig Load(string json)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(json)!;
        config.MigrateLegacySettings();
        return config;
    }

    // ---------- Alertes ----------

    private const string OldAlerts = """
        {"Alerts":{"BackgroundColor":"#FF112233","BackgroundOpacity":0.7,"CornerRadius":9,"AutoAccent":false,"AccentColor":"#FFAA5500",
        "ShowBorder":false,"ShowGlow":false,"Position":"TopLeft","Scale":1.25,"SoundEnabled":false,"DurationSeconds":12}}
        """;

    [Fact]
    public void Alertes_AncienFormat_ApparenceIdentique()
    {
        var look = Load(OldAlerts).Alerts.ResolveLook();
        Assert.Equal("#FF112233", look.Color);
        Assert.Equal(0.7, look.Opacity);
        Assert.Equal(9, look.CornerRadius);
        Assert.False(look.AutoAccent);
        Assert.Equal("#FFAA5500", look.Accent);
        Assert.False(look.Border);
        Assert.False(look.Glow);
        Assert.Equal("TopLeft", look.Position);
        Assert.Equal(1.25, look.Scale);
        // Les textes étaient en dur : ils gardent leurs couleurs d'origine même si le thème a d'autres couleurs de texte.
        Assert.Equal("#FFF2F3F7", look.Text);
        Assert.Equal("#FF9A9DB2", look.SubText);
    }

    [Fact]
    public void Alertes_AncienFormat_ResteFigeQuandLeThemeChange()
    {
        var config = Load(OldAlerts);
        config.Style.Set("card.color", "#FF778899");
        config.Style.Set("card.cornerRadius", 30.0);
        config.Style.Set("color.text", "#FF010203");
        var look = config.Alerts.ResolveLook();
        Assert.Equal("#FF112233", look.Color);
        Assert.Equal(9, look.CornerRadius);
        Assert.Equal("#FFF2F3F7", look.Text);
    }

    [Fact]
    public void Alertes_MigrationAutresReglagesEtAncienChampsVides()
    {
        var config = Load(OldAlerts);
        Assert.False(config.Alerts.SoundEnabled);
        Assert.Equal(12, config.Alerts.DurationSeconds);
        Assert.Null(config.Alerts.LegacyBackgroundColor);
        Assert.Null(config.Alerts.LegacyScale);
        var json = JsonSerializer.Serialize(config.Alerts);
        Assert.DoesNotContain("\"AutoAccent\"", json);
        Assert.DoesNotContain("\"ShowGlow\"", json);
        // Idempotent : une seconde migration ne change rien.
        Assert.False(config.Alerts.MigrateLook());
    }

    [Fact]
    public void Alertes_Neuves_SuiventLeTheme()
    {
        var config = new AppConfig();
        config.Style.Set("card.color", "#FF445566");
        config.Style.Set("card.cornerRadius", 12.0);
        config.Style.Set("color.accentStart", "#FF11AA55");
        config.Style.Set("color.text", "#FFEEEE00");
        var look = config.Alerts.ResolveLook();
        Assert.Equal("#FF445566", look.Color);
        Assert.Equal(12, look.CornerRadius);
        Assert.Equal("#FF11AA55", look.Accent);
        Assert.Equal("#FFEEEE00", look.Text);
        // Modifier une valeur chez les alertes la détache du thème ; l'effacer la rattache.
        config.Alerts.Look.Style.Set("alert.color", "#FF000001");
        config.Style.Set("card.color", "#FF999999");
        Assert.Equal("#FF000001", config.Alerts.ResolveLook().Color);
        config.Alerts.ResetLook();
        Assert.Equal("#FF999999", config.Alerts.ResolveLook().Color);
    }

    [Fact]
    public void Alertes_ThemeRemplace_StyleSuiviParLaConfiguration()
    {
        var config = new AppConfig { Style = StyleAdapters.CreateDefault() };
        config.Style.Set("card.color", "#FF123456");
        Assert.Equal("#FF123456", config.Alerts.ResolveLook().Color);
        Assert.Equal("#FF123456", config.SearchBar.BarColor);
        Assert.Equal("#FF123456", config.Deck.Resolve<string>("deck.tile.color"));
    }

    [Fact]
    public void Alertes_ValeursHorsPlage_RamenéesDansLeCatalogue()
    {
        var config = Load("""{"Alerts":{"CornerRadius":500,"BackgroundOpacity":9,"Scale":0.01,"Position":"Ailleurs"}}""");
        var look = config.Alerts.ResolveLook();
        Assert.Equal(36, look.CornerRadius);
        Assert.Equal(1, look.Opacity);
        Assert.Equal(0.7, look.Scale);
        Assert.Equal("BottomRight", look.Position);
    }

    // ---------- Barre de recherche ----------

    [Fact]
    public void Recherche_AncienFormat_CouleursFigees_NeuveSuitLaCarte()
    {
        var old = Load("""{"SearchBar":{"BarColor":"#FF202020","BorderColor":"#FFABCDEF","BarOpacity":0.5}}""");
        old.Style.Set("card.color", "#FF445566");
        Assert.Equal("#FF202020", old.SearchBar.BarColor);
        Assert.Equal("#FFABCDEF", old.SearchBar.BorderColor);
        Assert.Equal(0.5, old.SearchBar.BarOpacity);
        Assert.Null(old.SearchBar.LegacyBarColor);
        // Les couleurs sont rangées dans le module « searchbar » : l'éditeur du widget et le rendu lisent la même source.
        Assert.Same(old.Modules["searchbar"], old.SearchBar.Look);
        Assert.Equal("#FF202020", old.Modules["searchbar"].Style.GetString("search.color"));

        var fresh = new AppConfig();
        fresh.Style.Set("card.color", "#FF445566");
        fresh.Style.Set("card.border.color", "#FF778899");
        Assert.Equal("#FF445566", fresh.SearchBar.BarColor);
        Assert.Equal("#FF778899", fresh.SearchBar.BorderColor);
        var json = JsonSerializer.Serialize(fresh.SearchBar);
        Assert.DoesNotContain("BarColor", json);
    }

    [Fact]
    public void Recherche_ResetLook_RedonneLeThemeEtLesTailles()
    {
        var config = new AppConfig();
        config.SearchBar.BarColor = "#FF010101";
        config.SearchBar.BarWidth = 900;
        config.SearchBar.ResetLook();
        config.Style.Set("card.color", "#FF334455");
        Assert.Equal("#FF334455", config.SearchBar.BarColor);
        Assert.Equal(420, config.SearchBar.BarWidth);
    }

    // ---------- Barre de raccourcis ----------

    [Fact]
    public void Dock_AncienneConfig_ThemePersonnalise_GardeLesCouleursEnDur()
    {
        var config = Load("""{"DockPanelOpacity":0.5,"Style":{"card.color":"#FF445566","card.border.color":"#FF00FF00"}}""");
        Assert.Equal("#FF232530", config.DockLook.Style.GetString("dock.color"));
        Assert.Equal("#FFFFFFFF", config.DockLook.Style.GetString("dock.border.color"));
        Assert.Equal(0.5, config.DockPanelOpacity);
        Assert.Equal(ConfigMigration.SurfaceStyleVersion, config.StyleVersion);
    }

    [Fact]
    public void Dock_AncienneConfig_ThemeParDefaut_RienAFiger_PuisSuitLeTheme()
    {
        var config = Load("""{"DockIconSize":50}""");
        Assert.False(config.DockLook.Style.Has("dock.color"));
        Assert.False(config.DockLook.Style.Has("dock.border.color"));
        config.Style.Set("card.color", "#FF445566");
        Assert.Equal("#FF445566", new StyleResolver(config.Style).Get<string>("dock.color", config.DockLook));
    }

    [Fact]
    public void Dock_CarteEcriteDansLesRessources() => RunOnSta(() =>
    {
        var config = new AppConfig();
        config.Style.Set("card.color", "#FF102030");
        config.Style.Set("card.border.color", "#FFFF0000");
        var resources = new ResourceDictionary();
        ThemeService.ApplyDock(resources, config.Style, config.DockLook, 0.5, 0.25);
        var panel = ((SolidColorBrush)resources["DockPanelBrush"]).Color;
        Assert.Equal((0x10, 0x20, 0x30), (panel.R, panel.G, panel.B));
        Assert.InRange((int)panel.A, 127, 128);
        var border = ((SolidColorBrush)resources["DockBorderBrush"]).Color;
        Assert.Equal((0xFF, 0, 0), (border.R, border.G, border.B));
        Assert.Equal(new CornerRadius(32), resources["DockCornerRadius"]);

        config.DockLook.Style.Set("dock.cornerRadius", 8.0);
        ThemeService.ApplyDock(resources, config.Style, config.DockLook, 0.5, 0.25);
        Assert.Equal(new CornerRadius(8), resources["DockCornerRadius"]);
        Assert.Equal(new CornerRadius(10), resources["DockOuterCornerRadius"]);
    });

    // ---------- Switch ----------

    [Fact]
    public void Tuile_HideName_FusionneDansShowName()
    {
        var oldHidden = JsonSerializer.Deserialize<ShortcutItem>("""{"Name":"A","HideName":true}""")!;
        Assert.False(oldHidden.ShowName);
        Assert.True(oldHidden.HideName);
        var bothSet = JsonSerializer.Deserialize<ShortcutItem>("""{"Name":"B","HideName":true,"ShowName":true}""")!;
        Assert.True(bothSet.ShowName);
        var nullAfter = JsonSerializer.Deserialize<ShortcutItem>("""{"Name":"C","HideName":true,"ShowName":null}""")!;
        Assert.False(nullAfter.ShowName);
        var json = JsonSerializer.Serialize(oldHidden);
        Assert.DoesNotContain("HideName", json);
        Assert.Contains("\"ShowName\":false", json);
        // Poser faux remet la tuile sur le réglage de la page.
        oldHidden.HideName = false;
        Assert.Null(oldHidden.ShowName);
    }

    private static (DeckShortcutsPanel Panel, DeckSettings Settings) TilePanel(Action<DeckSettings>? setup = null, params ShortcutItem[] tiles)
    {
        var settings = new DeckSettings { TileStyle = DeckTileStyle.Flat, TileIconScale = 0.4 };
        settings.Migrate();
        settings.TileStyle = DeckTileStyle.Flat;
        settings.TileIconScale = 0.4;
        setup?.Invoke(settings);
        var panel = new DeckShortcutsPanel(() => tiles, null, () => 120, look: () => settings) { Width = 132 * Math.Max(1, tiles.Length), Height = 132 };
        panel.Resources["PanelBrush"] = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x29));
        panel.Resources["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0x5B, 0x8D, 0xEF));
        panel.Resources["TextBrush"] = Brushes.White;
        panel.Resources["BorderBrush2"] = Brushes.Gray;
        panel.Rebuild();
        return (panel, settings);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }

    private static TextBlock NameOf(DeckShortcutsPanel panel, string name)
        => Descendants<TextBlock>(panel).First(t => t.Text == name);

    [Fact]
    public void Tuiles_NomSansReglage_GardeLeRenduDOrigine() => RunOnSta(() =>
    {
        var (panel, _) = TilePanel(null, new ShortcutItem { Name = "Alpha", IconGlyph = "" });
        var name = NameOf(panel, "Alpha");
        Assert.Equal(Math.Max(11, 120 * 0.11), name.FontSize);
        Assert.Equal(DependencyProperty.UnsetValue, name.ReadLocalValue(TextBlock.FontFamilyProperty));
        Assert.False(name.ReadLocalValue(TextBlock.ForegroundProperty) is SolidColorBrush);   // couleur du thème par ressource
    });

    [Fact]
    public void Tuiles_NomPolicTailleCouleur_SuiventLaSwitch() => RunOnSta(() =>
    {
        var (panel, settings) = TilePanel(s =>
        {
            s.Look.Style.Set("deck.tile.nameFont", "Consolas");
            s.Look.Style.Set("deck.tile.nameSize", 18.0);
            s.Look.Style.Set("deck.tile.nameColor", "#FFFF8800");
        }, new ShortcutItem { Name = "Beta", IconGlyph = "" });
        var name = NameOf(panel, "Beta");
        Assert.Equal(18 / 0.75, name.FontSize, 3);
        Assert.StartsWith("Consolas", name.FontFamily.Source);
        Assert.Equal(Color.FromRgb(0xFF, 0x88, 0x00), ((SolidColorBrush)name.Foreground).Color);
        Assert.True(settings.IsOwn("deck.tile.nameColor"));
    });

    [Fact]
    public void Tuiles_FondEtRougeDeCoupure_SuiventLaSwitch() => RunOnSta(() =>
    {
        var (panel, _) = TilePanel(s =>
        {
            s.Look.Style.Set("deck.tile.color", "#FF334455");
            s.Look.Style.Set("deck.tile.dangerColor", "#FF00AA00");
        }, new ShortcutItem { Name = "Gamma", IconGlyph = "" });
        var background = Descendants<Border>(panel).First(b => b.Background is SolidColorBrush { Color.R: 0x33 });
        Assert.Equal(Color.FromRgb(0x33, 0x44, 0x55), ((SolidColorBrush)background.Background).Color);
        // La tuile garde sa couleur propre : elle passe avant celle de la Switch.
        var (own, _) = TilePanel(s => s.Look.Style.Set("deck.tile.color", "#FF334455"), new ShortcutItem { Name = "Delta", IconGlyph = "", TileColor = "#FF800000" });
        Assert.DoesNotContain(Descendants<Border>(own), b => b.Background is SolidColorBrush { Color.R: 0x33 });
    });

    [Fact]
    public void Deck_CouleursDePageEtDuWidget_UneSeuleSource()
    {
        var settings = new DeckSettings();
        settings.Migrate();
        Assert.Equal(DeckSettings.DefaultPageColor, settings.PageColor);
        settings.Look.Style.Set("deck.page.color", "#FF101010");
        Assert.Equal("#FF101010", settings.PageColor);
        // Une page qui avait sa propre couleur la garde tant que celle de la Switch n'est pas posée par l'éditeur.
        settings.BackgroundColor = "#FF222222";
        Assert.Equal("#FF222222", settings.PageColor);
        // L'éditeur écrit au niveau de la Switch et remet les pages sur la couleur d'origine.
        var sources = new InspectorSources { Theme = StyleAdapters.CreateDefault(), Module = settings.Look, ModuleId = "deck", Deck = settings };
        var model = InspectorModel.ForModule(sources);
        model.Find("deck.page.color")!.Set("#FF303030");
        Assert.Equal("#FF303030", settings.PageColor);
        Assert.Equal(DeckSettings.DefaultPageColor, settings.BackgroundColor);
        Assert.True(model.Find("deck.page.color")!.IsModified);
        model.Find("deck.page.color")!.Reset();
        Assert.Equal(DeckSettings.DefaultPageColor, settings.PageColor);
    }

    [Fact]
    public void Deck_InspecteurEcritLaPageAffichee_EtLaSwitch()
    {
        var settings = new DeckSettings();
        settings.Migrate();
        var changes = 0;
        var sources = new InspectorSources { Theme = StyleAdapters.CreateDefault(), Module = settings.Look, ModuleId = "deck", Deck = settings, DeckChanged = () => changes++ };
        var model = InspectorModel.ForModule(sources);
        model.Find("deck.tile.size")!.Set(300.0);
        model.Find("deck.tile.columns")!.Set(16.0);
        model.Find("deck.tile.style")!.Set("Flat");
        model.Find("deck.tile.nameSize")!.Set(14.0);
        Assert.Equal(300, settings.TileSize);
        Assert.Equal(16, settings.Page.AppsColumns);
        Assert.Equal(DeckTileStyle.Flat, settings.TileStyle);
        Assert.Equal(14, settings.Look.Style.GetNumber("deck.tile.nameSize"));
        Assert.True(changes >= 3);
        // Les valeurs de la page sont celles que ses accesseurs bornent : jamais plus que le modèle.
        model.Find("deck.tile.size")!.Set(5000.0);
        Assert.Equal(DeckLimits.MaxTileSize, settings.TileSize);
    }

    [Fact]
    public void Migration_ReglagesDeLaSwitch_Inchanges()
    {
        var config = Load("""{"Deck":{"TileSize":90,"TileStyle":"Flat","BackgroundColor":"#FF123456","ShowTileNames":false}}""");
        Assert.All(config.Deck.Pages, p =>
        {
            Assert.Equal(90, p.TileSize);
            Assert.Equal(DeckTileStyle.Flat, p.TileStyle);
            Assert.Equal("#FF123456", p.BackgroundColor);
            Assert.False(p.ShowTileNames);
        });
        Assert.Equal("#FF123456", config.Deck.PageColor);
        Assert.Equal(0, config.Deck.Look.Style.Count);
    }

    // ---------- Profils ----------

    [Fact]
    public void Profil_AncienFormat_ApplicationNeChangePasLesEcrans()
    {
        var config = new AppConfig();
        config.Alerts.Look.Style.Set("alert.color", "#FF010203");
        config.DockLook.Style.Set("dock.cornerRadius", 5.0);
        var profile = JsonSerializer.Deserialize<Profile>("""{"Name":"vieux","Dock":{"PanelOpacity":0.4,"IconSize":70}}""")!;
        profile.ApplyTo(config, includeLayout: false);
        Assert.Equal("#FF010203", config.Alerts.Look.Style.GetString("alert.color"));
        Assert.Equal(0.4, config.DockPanelOpacity);
        Assert.Equal(70, config.DockIconSize);
    }

    [Fact]
    public void Profil_Surfaces_CapturesEtAppliquees()
    {
        var source = new AppConfig();
        source.Alerts.Look.Style.Set("alert.color", "#FF0A0B0C");
        source.DockLook.Style.Set("dock.cornerRadius", 12.0);
        source.Deck.Look.Style.Set("deck.tile.wellColor", "#FF101010");
        source.Console.Colors.Set("console.accent", "#FFFF0000");
        var profile = Profile.Capture(source);
        var json = JsonSerializer.Serialize(profile);
        var read = JsonSerializer.Deserialize<Profile>(json)!;

        var target = new AppConfig();
        read.ApplyTo(target, includeLayout: false);
        Assert.Equal("#FF0A0B0C", target.Alerts.Look.Style.GetString("alert.color"));
        Assert.Equal(12, target.DockLook.Style.GetNumber("dock.cornerRadius"));
        Assert.Equal("#FF101010", target.Deck.Look.Style.GetString("deck.tile.wellColor"));
        Assert.Equal("#FFFF0000", target.Console.Colors.GetString("console.accent"));
        // Pas d'effet de bord : la capture est une copie.
        source.Alerts.Look.Style.Set("alert.color", "#FFFFFFFF");
        Assert.Equal("#FF0A0B0C", target.Alerts.Look.Style.GetString("alert.color"));
    }

    [Fact]
    public void Profil_Surfaces_ValeursInvalidesNormalisees()
    {
        var profile = JsonSerializer.Deserialize<Profile>("""
            {"Name":"x","Surfaces":{"Alerts":{"alert.cornerRadius":900,"alert.inconnue":1,"alert.color":5,"dock.color":"#FF000000"}}}
            """)!;
        profile.Normalize();
        var style = profile.Surfaces!.Alerts;
        Assert.Equal(36, style.GetNumber("alert.cornerRadius"));
        Assert.False(style.Has("alert.inconnue"));
        Assert.False(style.Has("alert.color"));   // mauvais type
        Assert.False(style.Has("dock.color"));    // clé d'un autre écran
    }

    // ---------- Console ----------

    [Fact]
    public void Console_CouleursSurchargentLeTheme_SansToucherAuReste()
    {
        var plain = ConsoleThemes.Resolve("glitch", new StyleValues());
        Assert.Same(ConsoleThemes.Find("glitch"), plain);

        var colors = new StyleValues();
        colors.Set("console.accent", "#FF00FF00");
        colors.Set("console.background", "#FF101010");
        colors.Set("console.text", "#FFEEEEEE");
        var themed = ConsoleThemes.Resolve("glitch", colors);
        var original = ConsoleThemes.Find("glitch");
        Assert.Equal(Color.FromRgb(0, 0xFF, 0), themed.Accent);
        Assert.Equal(Color.FromRgb(0x10, 0x10, 0x10), themed.Bg);
        Assert.Equal(Color.FromRgb(0xEE, 0xEE, 0xEE), themed.Text);
        // Bruitages Néon glitch, décor, coins, police : ceux du thème choisi.
        Assert.True(themed.Glitch);
        Assert.Equal(original.Ambient, themed.Ambient);
        Assert.Equal(original.Corner, themed.Corner);
        Assert.Equal(original.Font, themed.Font);
        Assert.Equal(original.SubText, themed.SubText);
        Assert.Equal(21, ConsoleThemes.All.Count);
    }

    [Fact]
    public void Console_CouleurIllisibleIgnoree_ThemesInchanges()
    {
        var colors = new StyleValues();
        colors.Set("console.accent", "pas une couleur");
        Assert.Equal(ConsoleThemes.Find("nuit"), ConsoleThemes.Resolve("nuit", colors));
        Assert.Equal(21, ConsoleThemes.All.Count);
        Assert.Equal(ConsoleThemes.Find("nuit").Accent, new ConsoleSettings().ResolveTheme().Accent);
    }

    [Fact]
    public void Console_InspecteurMontreLaCouleurDuThemeChoisi()
    {
        var console = new ConsoleSettings { ThemeId = "or" };
        var sources = new InspectorSources { Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = "console", Console = console };
        var model = InspectorModel.ForModule(sources);
        var accent = model.Find("console.accent")!;
        Assert.Equal("#FFE8C26A", accent.Value);
        Assert.False(accent.IsModified);
        accent.Set("#FF112233");
        Assert.Equal("#FF112233", console.ResolveTheme().Accent.ToString().Length > 0 ? "#FF112233" : "");
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), console.ResolveTheme().Accent);
        accent.Reset();
        Assert.Equal(ConsoleThemes.Find("or").Accent, console.ResolveTheme().Accent);
        console.ThemeId = "nuit";
        model.Refresh();
        Assert.Equal("#FF5B8DEF", model.Find("console.accent")!.Value);
    }

    // ---------- Éditeur ----------

    [Theory]
    [InlineData("alerts", "alert.")]
    [InlineData("shortcuts", "dock.")]
    [InlineData("searchbar", "search.")]
    [InlineData("deck", "deck.")]
    [InlineData("console", "console.")]
    public void Editeur_CarteDeChaqueEcran_ProposeTousSesReglagesEtRienDautre(string module, string prefix)
    {
        var deck = new DeckSettings();
        deck.Migrate();
        var sources = new InspectorSources
        {
            Theme = StyleAdapters.CreateDefault(), Module = new ModuleAppearance(), ModuleId = module, Search = new SearchBarSettings(),
            Config = new AppConfig(), Deck = deck, Console = new ConsoleSettings()
        };
        var offered = InspectorModel.ForModule(sources).Properties.Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var expected = StyleCatalog.All.Where(p => p.Module == module).Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(expected, offered);
        Assert.All(offered, key => Assert.StartsWith(prefix, key, StringComparison.Ordinal));
    }

    [Fact]
    public void Editeur_Alertes_BadgeThemeTantQueNonModifie()
    {
        var config = new AppConfig();
        var sources = new InspectorSources { Theme = config.Style, Module = config.Alerts.Look, ModuleId = "alerts" };
        var model = InspectorModel.ForModule(sources);
        var color = model.Find("alert.color")!;
        Assert.Equal("thème", color.Badge);
        Assert.Equal(StyleOrigin.Theme, color.Origin);
        Assert.Equal(config.Style.GetString("card.color"), color.Value);
        color.Set("#FF010101");
        Assert.Equal("modifié", color.Badge);
        Assert.Equal("#FF010101", config.Alerts.ResolveLook().Color);
        color.Reset();
        Assert.Equal("thème", color.Badge);
        // Un réglage sans équivalent dans le thème porte « défaut ».
        Assert.Equal("défaut", model.Find("alert.opacity")!.Badge);
    }

    [Fact]
    public void Editeur_Dock_OpacitesEtIconesViennentDeLaConfiguration()
    {
        var config = new AppConfig();
        var sources = new InspectorSources { Theme = config.Style, Module = config.DockLook, ModuleId = "shortcuts", Config = config };
        var model = InspectorModel.ForModule(sources);
        model.Find("dock.iconSize")!.Set(160.0);
        model.Find("dock.iconSpacing")!.Set(60.0);
        model.Find("dock.orientation")!.Set("Vertical");
        model.Find("dock.panelOpacity")!.Set(0.3);
        model.Find("dock.cornerRadius")!.Set(40.0);
        Assert.Equal(160, config.DockIconSize);
        Assert.Equal(60, config.DockIconSpacing);
        Assert.Equal("Vertical", config.DockOrientation);
        Assert.Equal(0.3, config.DockPanelOpacity);
        Assert.Equal(40, config.DockLook.Style.GetNumber("dock.cornerRadius"));
    }

    // ---------- Plages : l'interface accepte ce que le modèle accepte ----------

    private static StyleProperty P(string key) => StyleCatalog.Get(key);

    [Fact]
    public void Plages_CatalogueEgalAuModele()
    {
        // Switch
        Assert.Equal((DeckLimits.MinTileSize, DeckLimits.MaxTileSize), (P("deck.tile.size").Min, P("deck.tile.size").Max));
        Assert.Equal((300.0, 60.0), (DeckLimits.MaxTileSize, DeckLimits.MinTileSize));
        Assert.Equal((double)TileGrid.MaxColumns, P("deck.tile.columns").Max);
        Assert.Equal(16, TileGrid.MaxColumns);
        Assert.Equal((DeckSettings.MinIconScale, DeckSettings.MaxIconScale), (P("deck.tile.iconScale").Min, P("deck.tile.iconScale").Max));
        // Barre de raccourcis
        Assert.Equal((ConfigMigration.MinDockIconSize, ConfigMigration.MaxDockIconSize), (P("dock.iconSize").Min, P("dock.iconSize").Max));
        Assert.Equal(ConfigMigration.MaxDockIconSpacing, P("dock.iconSpacing").Max);
        // Carte et alertes : même arrondi maximal, même épaisseur de contour que ConfigMigration
        Assert.Equal(ConfigMigration.MaxCornerRadius, P("card.cornerRadius").Max);
        Assert.Equal(ConfigMigration.MaxCornerRadius, P("alert.cornerRadius").Max);
        Assert.Equal(ConfigMigration.MaxBorderThickness, P("card.border.thickness").Max);
        Assert.Equal((ConfigMigration.MinGaugeThickness, ConfigMigration.MaxGaugeThickness), (P("gauge.thickness").Min, P("gauge.thickness").Max));
        Assert.Equal((ConfigMigration.MinFontScale, ConfigMigration.MaxFontScale), (P("text.scale").Min, P("text.scale").Max));
        Assert.Equal((ConfigMigration.MinAnimationSpeed, ConfigMigration.MaxAnimationSpeed), (P("anim.speed").Min, P("anim.speed").Max));
        // Barre de recherche : le modèle borne comme le catalogue
        var search = new SearchBarSettings { BarWidth = 99999, BarHeight = 1, PopupOpacity = 5 };
        Assert.Equal(P("search.width").Max, search.BarWidth);
        Assert.Equal(P("search.height").Min, search.BarHeight);
        Assert.Equal(P("search.popupOpacity").Max, search.PopupOpacity);
    }

    [Fact]
    public void Plages_ToutesLesPropriétésNumeriques_ValeurParDefautDansLaPlage()
    {
        foreach (var property in StyleCatalog.All.Where(p => p.Type == StyleType.Number))
        {
            Assert.True(property.Min < property.Max, property.Key);
            Assert.InRange((double)property.Default, property.Min, property.Max);
        }
    }

    private static string XamlText()
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "Oxyn", "Windows", "SettingsWindow.xaml")))
            folder = Path.GetDirectoryName(folder);
        Assert.NotNull(folder);
        return File.ReadAllText(Path.Combine(folder!, "Oxyn", "Windows", "SettingsWindow.xaml"));
    }

    private static (double Min, double Max) SliderRange(string xaml, string name)
    {
        var at = xaml.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
        Assert.True(at >= 0, name);
        var end = xaml.IndexOf("/>", at, StringComparison.Ordinal);
        var tag = xaml[at..end];
        double Read(string attribute) => double.Parse(System.Text.RegularExpressions.Regex.Match(tag, attribute + "=\"([^\"]+)\"").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        return (Read("Minimum"), Read("Maximum"));
    }

    [Fact]
    public void Plages_CurseursDeLInterface_EgalLeModele()
    {
        var xaml = XamlText();
        Assert.Equal((double)DeckLimits.MinNightBrightness, SliderRange(xaml, "DeckNightBrightnessSlider").Min);
        Assert.Equal((double)DeckLimits.MaxNightBrightness, SliderRange(xaml, "DeckNightBrightnessSlider").Max);
        Assert.Equal(((double)DeckLimits.MinFps, (double)DeckLimits.MaxFps), SliderRange(xaml, "DeckFpsSlider"));
        Assert.Equal(((double)DeckLimits.MinBrightness, (double)DeckLimits.MaxBrightness), SliderRange(xaml, "DeckBrightnessSlider"));
        // Les anciens curseurs de la taille des tuiles, des colonnes, du dock et des alertes (plages plus étroites que le modèle) n'existent plus :
        // ces réglages passent par l'inspecteur, dont la plage est celle du catalogue.
        foreach (var gone in new[] { "DeckTileSlider", "DeckAppsColumnsBox", "DeckIconScaleSlider", "IconSizeSlider", "IconSpacingSlider", "DockPanelOpacitySlider" })
            Assert.DoesNotContain($"x:Name=\"{gone}\"", xaml);
        Assert.DoesNotContain("Binding BackgroundOpacity", xaml);
    }

    [Fact]
    public void Plages_LuminositeDeNuit_ModeleEtControleurAcceptentLaMemePlage()
    {
        var settings = new DeckSettings { NightBrightness = 100 };
        settings.Migrate();
        Assert.Equal(100, settings.NightBrightness);
        settings.NightBrightness = 500;
        settings.Migrate();
        Assert.Equal(DeckLimits.MaxNightBrightness, settings.NightBrightness);
    }
}
