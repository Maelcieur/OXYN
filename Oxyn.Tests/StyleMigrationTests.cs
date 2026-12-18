using System.Text.Json;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Migration vers le style en cascade (REFONTE-PARAMETRES.md §7.4) : à sens unique, idempotente, anciens champs vidés.</summary>
public class StyleMigrationTests
{
    private static AppConfig Load(string json)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(json)!;
        config.MigrateLegacySettings();
        return config;
    }

    private const string GlobalTheme = """{"GaugeStartColor":"#FF111111","TextFont":"Arial","CornerRadius":10,"PanelColor":"#FF222222","GaugeShape":"Arc","AnimationSpeed":1}""";

    private const string OwnTheme = """{"GaugeStartColor":"#FFAAAAAA","TextFont":"Consolas","FontScale":1.5,"CornerRadius":30,"PanelColor":"#FFBBBBBB","GaugeShape":"Full","GaugeStyle":"Rays","AnimationSpeed":2,"HoverEffect":"Glow"}""";

    private static AppConfig WithModule(bool colors, bool card, bool gauges, bool animations)
        => Load("""
        {"Theme":@GLOBAL,
         "Modules":{"cpu":{"UseCustomTheme":@C,"CustomCard":@K,"CustomGauges":@G,"CustomAnimations":@A,"Theme":@OWN}}}
        """.Replace("@GLOBAL", GlobalTheme).Replace("@OWN", OwnTheme).Replace("@C", Json(colors)).Replace("@K", Json(card))
            .Replace("@G", Json(gauges)).Replace("@A", Json(animations)));

    private static string Json(bool b) => b ? "true" : "false";

    [Fact]
    public void ThemeGlobal_DevientStyleComplet()
    {
        var config = Load("""{"Theme":{"GaugeStartColor":"#FF010203","CornerRadius":7,"PanelGradient":true,"EntranceStyle":"Zoom"}}""");
        Assert.Equal("#FF010203", config.Style.GetString("color.accentStart"));
        Assert.Equal(7.0, config.Style.GetNumber("card.cornerRadius"));
        Assert.Equal(true, config.Style.GetBool("card.gradient"));
        Assert.Equal("Zoom", config.Style.GetString("anim.entrance"));
        Assert.All(StyleAdapters.ThemeLinks, l => Assert.True(config.Style.Has(l.Key), l.Key));   // complet
        Assert.Equal(ConfigMigration.SurfaceStyleVersion, config.StyleVersion);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, false)]
    public void ThemeDuModule_SeulsLesGroupesCochesEtLesValeursDifferentes(bool colors, bool card, bool gauges, bool animations)
    {
        var config = WithModule(colors, card, gauges, animations);
        var module = config.Modules["cpu"];

        Assert.Equal(colors, module.Style.HasAny(StyleAdapters.GroupKeys(StyleGroup.ColorsAndFonts)));
        Assert.Equal(card, module.Style.HasAny(StyleAdapters.GroupKeys(StyleGroup.Card)));
        Assert.Equal(gauges, module.Style.HasAny(StyleAdapters.GroupKeys(StyleGroup.Gauges)));
        Assert.Equal(animations, module.Style.HasAny(StyleAdapters.GroupKeys(StyleGroup.Animations)));

        // Ni thème, ni case : les anciens champs sont vidés.
        Assert.Null(module.Theme);
        Assert.False(module.UseCustomTheme || module.CustomCard || module.CustomGauges || module.CustomAnimations);

        // Seules les valeurs différentes du global sont écrites (PanelColor etc. restent hors du module si le groupe n'est pas coché).
        Assert.Equal(colors, module.Style.GetString("color.accentStart") == "#FFAAAAAA");
        Assert.Equal(card, module.Style.GetNumber("card.cornerRadius") == 30.0);
        Assert.Equal(gauges, module.Style.GetString("gauge.shape") == "Full");
        Assert.Equal(animations, module.Style.GetNumber("anim.speed") == 2.0);
        // Hover : groupe Animations ; les valeurs identiques au global (non listées dans le global) ne sont pas copiées.
        Assert.Equal(animations, module.Style.Has("anim.hover"));
        Assert.False(module.Style.Has("anim.entrance"));
        Assert.False(module.Style.Has("gauge.ticks.show"));
    }

    [Fact]
    public void ThemeDuModule_ValeurEgaleAuGlobal_NEstPasEcrite()
    {
        var config = Load("""
        {"Theme":{"CornerRadius":10,"TextFont":"Arial"},
         "Modules":{"cpu":{"UseCustomTheme":true,"CustomCard":true,"Theme":{"CornerRadius":10,"TextFont":"Arial","PanelOpacity":0.5}}}}
        """);
        var style = config.Modules["cpu"].Style;
        Assert.Equal(new[] { "card.opacity" }, style.Keys.ToArray());
    }

    [Fact]
    public void Textes_PassentDansElementStyles_AvecLeurPrefixe()
    {
        var config = Load("""
        {"Modules":{"cpu":{"Texts":{
          "title":{"Hidden":true,"Font":"Arial","Scale":1.5,"CustomText":"UC","Color":"#FF00FF00"},
          "load":{"Hidden":false,"Scale":1},
          "temp":{"Scale":0.8}}}}}
        """);
        var module = config.Modules["cpu"];
        Assert.Empty(module.Texts);                                         // ancien champ vidé
        Assert.False(module.ElementStyles.ContainsKey("text:load"));       // rien de personnalisé : aucune entrée

        var title = StyleAdapters.TextLookOf(module, "title");
        Assert.True(title.Hidden);
        Assert.Equal("Arial", title.Font);
        Assert.Equal("UC", title.CustomText);
        Assert.Equal("#FF00FF00", title.Color);
        Assert.Equal(1.5, title.RelativeScale);
        Assert.Equal(0.8, StyleAdapters.TextLookOf(module, "temp").RelativeScale);
        Assert.Equal(StyleAdapters.TextLook.None, StyleAdapters.TextLookOf(module, "load"));

        // La même vue pour les Paramètres.
        Assert.Equal("UC", module.GetText("title").CustomText);
        Assert.True(module.GetText("title").Hidden);
    }

    [Fact]
    public void Boutons_PassentDansElementStyles()
    {
        var config = Load("""
        {"Modules":{"media":{"Buttons":{
          "play":{"Background":"#FF123456","Foreground":"#FFFFFFFF","Glyph":""},
          "next":{"Hidden":true,"HoverBackground":"#FF654321"},
          "stop":{}}}}}
        """);
        var media = config.Modules["media"];
        Assert.Empty(media.Buttons);
        var play = StyleAdapters.ButtonLookOf(media, "play");
        Assert.Equal(new StyleAdapters.ButtonLook(false, "", "#FF123456", "#FFFFFFFF", null), play);
        Assert.Equal(new StyleAdapters.ButtonLook(true, null, null, null, "#FF654321"), StyleAdapters.ButtonLookOf(media, "next"));
        Assert.True(StyleAdapters.ButtonLookOf(media, "stop").IsDefault);
        Assert.Equal("", media.GetButton("play").Glyph);
    }

    [Fact]
    public void Elements_TailleMasquageAccentEtJauge_PassentDansElementStyles_PositionReste()
    {
        var config = Load("""
        {"Modules":{"cpu":{"Elements":{
          "ring":{"X":5,"Y":-3,"Scale":1.4,"Hidden":false,"AccentStart":"#FFFF0000","AccentEnd":"#FF0000FF","GaugeSweep":360},
          "temp":{"X":0,"Y":0,"Hidden":true},
          "half":{"GaugeSweep":180},
          "arc":{"GaugeSweep":270},
          "name":{"X":2}}}}}
        """);
        var cpu = config.Modules["cpu"];

        var ring = StyleAdapters.ElementLookOf(cpu, "ring");
        Assert.Equal(1.4, ring.Scale);
        Assert.False(ring.Hidden);
        Assert.Equal("#FFFF0000", ring.AccentStart);
        Assert.Equal("#FF0000FF", ring.AccentEnd);
        Assert.Equal(360.0, ring.GaugeSweep);
        Assert.True(StyleAdapters.ElementLookOf(cpu, "temp").Hidden);
        Assert.Equal(180.0, StyleAdapters.ElementLookOf(cpu, "half").GaugeSweep);
        Assert.Equal(270.0, StyleAdapters.ElementLookOf(cpu, "arc").GaugeSweep);
        Assert.Equal(StyleAdapters.ElementLook.None, StyleAdapters.ElementLookOf(cpu, "name"));

        // La position reste dans ElementLayout ; les anciens champs sont vidés.
        Assert.Equal(5, cpu.Elements["ring"].X);
        Assert.Equal(-3, cpu.Elements["ring"].Y);
        Assert.Null(cpu.Elements["ring"].LegacyScale);
        Assert.Null(cpu.Elements["ring"].LegacyGaugeSweep);
        // Et les façades lisent la cascade.
        Assert.Equal(1.4, cpu.GetElement("ring").Scale);
        Assert.True(cpu.GetElement("temp").Hidden);
        Assert.False(cpu.GetElement("ring").IsDefault);
    }

    [Fact]
    public void ModulesSwitch_DejaPresents_GardentLeurApparencePropre_LesNouveauxSuiventLeBureau()
    {
        var config = Load("""{"Deck":{"Modules":{"cpu":{"Width":300}}}}""");
        Assert.False(config.Deck.Modules["cpu"].FollowDesktop);
        config.Deck.Modules["gpu"] = new ModuleAppearance();
        Assert.True(config.Deck.Modules["gpu"].FollowDesktop);

        // Idempotent : un second passage ne touche pas aux modules ajoutés depuis.
        config.MigrateLegacySettings();
        Assert.True(config.Deck.Modules["gpu"].FollowDesktop);
    }

    [Fact]
    public void Migration_Idempotente_EtSensUnique_JsonEcritSansAncienFormat()
    {
        var config = WithModule(true, true, true, true);
        config.Modules["cpu"].GetText("title").Hidden = true;
        var first = JsonSerializer.Serialize(config);

        Assert.False(config.MigrateLegacySettings());              // rien à refaire
        Assert.Equal(first, JsonSerializer.Serialize(config));

        using var doc = JsonDocument.Parse(first);
        var root = doc.RootElement;
        Assert.False(root.TryGetProperty("Theme", out _));
        Assert.True(root.TryGetProperty("Style", out var style) && style.ValueKind == JsonValueKind.Object);
        var cpu = root.GetProperty("Modules").GetProperty("cpu");
        Assert.False(cpu.TryGetProperty("Theme", out _));
        Assert.False(cpu.TryGetProperty("UseCustomTheme", out _));
        Assert.False(cpu.TryGetProperty("CustomCard", out _));
        Assert.Empty(cpu.GetProperty("Texts").EnumerateObject());
        Assert.True(cpu.GetProperty("ElementStyles").TryGetProperty("text:title", out _));

        // Relu : mêmes valeurs.
        var again = Load(first);
        Assert.True(config.Style.ContentEquals(again.Style));
        Assert.True(config.Modules["cpu"].Style.ContentEquals(again.Modules["cpu"].Style));
        Assert.Equal(first, JsonSerializer.Serialize(again));
    }

    [Fact]
    public void TresAnciensReglages_PremierNiveauDuFichier_SontReprisSeulementSansThemeNiStyle()
    {
        var old = Load("""{"PanelOpacity":0.55,"BorderOpacity":0.11,"GaugeStartColorHex":"#FF111111","GaugeEndColorHex":"#FF222222"}""");
        Assert.Equal(0.55, old.Style.GetNumber("card.opacity"));
        Assert.Equal("#FF222222", old.Style.GetString("color.accentEnd"));

        var withTheme = Load("""{"PanelOpacity":0.55,"Theme":{"PanelOpacity":0.3}}""");
        Assert.Equal(0.3, withTheme.Style.GetNumber("card.opacity"));
    }

    [Fact]
    public void StylesPersonnels_AncienFormat_DeviennentUnStyleComplet()
    {
        var config = Load("""{"CustomStyles":[{"Name":"Mien","Theme":{"CornerRadius":3,"GaugeStyle":"Neon"}}]}""");
        var mine = Assert.Single(config.CustomStyles);
        Assert.Equal(3.0, mine.Style.GetNumber("card.cornerRadius"));
        Assert.Equal("Neon", mine.Style.GetString("gauge.style"));
        Assert.True(StyleAdapters.ThemeLinks.All(l => mine.Style.Has(l.Key)));
        Assert.Equal(3, mine.Theme.CornerRadius);

        var json = JsonSerializer.Serialize(config.CustomStyles);
        Assert.DoesNotContain("\"Theme\"", json);
        Assert.Equal(3.0, JsonSerializer.Deserialize<List<CustomStyle>>(json)![0].Style.GetNumber("card.cornerRadius"));
    }

    [Fact]
    public void Profil_AncienFormat_EstMigre_AvecSesModulesDeLaSwitch()
    {
        var profile = JsonSerializer.Deserialize<Profile>("""
        {"Name":"Ancien","Theme":@GLOBAL,
         "Modules":{"cpu":{"UseCustomTheme":true,"Theme":@OWN,"Texts":{"title":{"Hidden":true}},"Elements":{"ring":{"Scale":2}}}},
         "DeckModules":{"cpu":{"Width":280}}}
        """.Replace("@GLOBAL", GlobalTheme).Replace("@OWN", OwnTheme))!;
        profile.Normalize();

        Assert.Equal(10.0, profile.Style.GetNumber("card.cornerRadius"));
        Assert.Equal(10, profile.Theme.CornerRadius);
        var cpu = profile.Modules["cpu"];
        Assert.Equal("#FFAAAAAA", cpu.Style.GetString("color.accentStart"));
        Assert.False(cpu.Style.Has("card.cornerRadius"));
        Assert.True(cpu.GetText("title").Hidden);
        Assert.Equal(2.0, StyleAdapters.ElementLookOf(cpu, "ring").Scale);
        Assert.False(profile.DeckModules["cpu"].FollowDesktop);

        // Un profil au nouveau format : rien n'est réécrit, la Switch garde son réglage.
        var json = JsonSerializer.Serialize(profile);
        Assert.DoesNotContain("\"Theme\"", json);
        var again = JsonSerializer.Deserialize<Profile>(json)!;
        again.DeckModules["cpu"].FollowDesktop = true;
        again.Normalize();
        Assert.True(again.DeckModules["cpu"].FollowDesktop);
        Assert.True(profile.Style.ContentEquals(again.Style));
    }

    [Fact]
    public void ProfilCapture_ApplyTo_RestitueLeStyleEtLesModules()
    {
        var config = new AppConfig();
        config.Theme.CornerRadius = 4;
        var cpu = new ModuleAppearance();
        cpu.Style.Set("gauge.style", "Rays");
        cpu.GetText("title").CustomText = "X";
        config.Modules["cpu"] = cpu;

        var profile = Profile.Capture(config);
        config.Theme.CornerRadius = 20;
        cpu.Style.ClearAll();
        cpu.ResetTexts();

        profile.ApplyTo(config, includeLayout: false);
        Assert.Equal(4, config.Theme.CornerRadius);
        Assert.Same(cpu, config.Modules["cpu"]);
        Assert.Equal("Rays", cpu.Style.GetString("gauge.style"));
        Assert.Equal("X", cpu.GetText("title").CustomText);
    }
}
