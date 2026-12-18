using System.Text.Json;
using System.Text.RegularExpressions;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;
using Xunit.Abstractions;

namespace Oxyn.Tests;

/// <summary>Catalogue des propriétés, valeurs clairsemées, résolution en cascade.</summary>
public class StyleCatalogTests
{
    private readonly ITestOutputHelper _output;

    public StyleCatalogTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Catalogue_AucuneCleEnDouble_EtCleStable()
    {
        Assert.Equal(StyleCatalog.All.Count, StyleCatalog.All.Select(p => p.Key).Distinct(StringComparer.Ordinal).Count());
        foreach (var property in StyleCatalog.All)
        {
            Assert.Matches(new Regex(@"^[a-z][A-Za-z0-9]*(\.[a-z][A-Za-z0-9]*)+$"), property.Key);
            Assert.Same(property, StyleCatalog.Get(property.Key));
        }
        Assert.Null(StyleCatalog.Find("n'existe.pas"));
        Assert.Throws<KeyNotFoundException>(() => StyleCatalog.Get("n'existe.pas"));
    }

    [Fact]
    public void Catalogue_DefautsDansLesPlages_ChoixCoherents()
    {
        foreach (var p in StyleCatalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Label), p.Key);
            switch (p.Type)
            {
                case StyleType.Number:
                    var d = Assert.IsType<double>(p.Default);
                    Assert.True(p.Min < p.Max, $"{p.Key} : plage vide");
                    Assert.InRange(d, p.Min, p.Max);
                    Assert.True(p.Step > 0 && p.Step <= p.Max - p.Min, $"{p.Key} : pas invalide");
                    break;
                case StyleType.Boolean:
                    Assert.IsType<bool>(p.Default);
                    break;
                case StyleType.Choice:
                    Assert.IsType<string>(p.Default);
                    Assert.NotEmpty(p.Choices);
                    Assert.Equal(p.Choices.Count, p.Choices.Select(c => c.Value).Distinct().Count());
                    Assert.Contains(p.Choices, c => c.Value == (string)p.Default);
                    Assert.All(p.Choices, c => Assert.False(string.IsNullOrWhiteSpace(c.Label)));
                    break;
                case StyleType.Color:
                    Assert.Matches(new Regex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$"), (string)p.Default);
                    break;
                default:
                    Assert.IsType<string>(p.Default);
                    break;
            }
        }
    }

    [Fact]
    public void Catalogue_DefautsIdentiquesAuThemeParDefaut()
    {
        var theme = new ThemeSettings();
        foreach (var link in StyleAdapters.ThemeLinks)
            Assert.Equal(link.Get(theme), link.Catalog.Default);
        // Chaque réglage du thème a sa clé, et inversement pour les 4 groupes.
        Assert.Equal(StyleAdapters.ThemeLinks.Count, StyleAdapters.ThemeLinks.Select(l => l.Key).Distinct().Count());
        Assert.All(StyleAdapters.ThemeLinks, l => Assert.NotEqual(StyleGroup.None, l.Group));
        Assert.Equal(8, StyleAdapters.GroupKeys(StyleGroup.ColorsAndFonts).Count());
        Assert.Equal(17, StyleAdapters.GroupKeys(StyleGroup.Card).Count());
        Assert.Equal(6, StyleAdapters.GroupKeys(StyleGroup.Gauges).Count());
        Assert.Equal(7, StyleAdapters.GroupKeys(StyleGroup.Animations).Count());
        // Toutes les propriétés publiques de ThemeSettings (hors FadeIn, dérivée) sont couvertes.
        var covered = StyleAdapters.ThemeLinks.Select(l => l.Property).ToHashSet();
        var all = typeof(ThemeSettings).GetProperties().Where(p => p.CanWrite && p.Name != nameof(ThemeSettings.FadeIn)).Select(p => p.Name);
        Assert.Empty(all.Except(covered));
    }

    [Fact]
    public void Catalogue_PlagesAlignéesSurCellesDuCode()
    {
        // Les bornes du catalogue sont celles que le code appliquait déjà (ConfigMigration) : aucune valeur existante n'est modifiée.
        Assert.Equal(ConfigMigration.MaxCornerRadius, StyleCatalog.Get("card.cornerRadius").Max);
        Assert.Equal(ConfigMigration.MinGaugeThickness, StyleCatalog.Get("gauge.thickness").Min);
        Assert.Equal(ConfigMigration.MaxGaugeThickness, StyleCatalog.Get("gauge.thickness").Max);
        Assert.Equal(ConfigMigration.MinFontScale, StyleCatalog.Get("text.scale").Min);
        Assert.Equal(ConfigMigration.MaxFontScale, StyleCatalog.Get("text.scale").Max);
        Assert.Equal(ConfigMigration.MinAnimationSpeed, StyleCatalog.Get("anim.speed").Min);
        Assert.Equal(ConfigMigration.MaxAnimationSpeed, StyleCatalog.Get("anim.speed").Max);
        Assert.Equal(ConfigMigration.MaxBorderThickness, StyleCatalog.Get("card.border.thickness").Max);
    }

    [Fact]
    public void Catalogue_ChaqueRubriqueEstRepresentee_ComptagePourLeRapport()
    {
        foreach (var section in Enum.GetValues<StyleSection>())
        {
            var count = StyleCatalog.InSection(section).Count();
            Assert.True(count > 0, section.ToString());
            _output.WriteLine($"{section} : {count}");
        }
        _output.WriteLine($"Total : {StyleCatalog.All.Count}");
    }

    [Fact]
    public void Normalisation_BorneLesNombres_EtRefuseLeMauvaisType()
    {
        var radius = StyleCatalog.Get("card.cornerRadius");
        Assert.True(radius.TryNormalize(500.0, out var big)); Assert.Equal(36.0, big);
        Assert.True(radius.TryNormalize(-3.0, out var small)); Assert.Equal(0.0, small);
        Assert.True(radius.TryNormalize(double.NaN, out var nan)); Assert.Equal(18.0, nan);
        Assert.False(radius.TryNormalize("12", out _));
        Assert.False(StyleCatalog.Get("effect.glow").TryNormalize(1.0, out _));
        Assert.False(StyleCatalog.Get("gauge.style").TryNormalize(true, out _));
    }
}

public class StyleValuesTests
{
    [Fact]
    public void SetGetHasClear_AvecAccesTypes()
    {
        var v = new StyleValues();
        v.Set("card.cornerRadius", 12);
        v.Set("gauge.style", "Neon");
        v.Set("effect.glow", false);

        Assert.True(v.Has("card.cornerRadius"));
        Assert.Equal(12.0, v.GetNumber("card.cornerRadius"));
        Assert.True(v.TryGet<int>("card.cornerRadius", out var asInt)); Assert.Equal(12, asInt);
        Assert.Equal("Neon", v.GetString("gauge.style"));
        Assert.False(v.GetBool("effect.glow"));
        Assert.False(v.TryGet<string>("card.cornerRadius", out _));   // type différent
        Assert.Null(v.GetString("absent"));

        Assert.True(v.Clear("gauge.style"));
        Assert.False(v.Clear("gauge.style"));
        Assert.False(v.Has("gauge.style"));
        Assert.Equal(2, v.Count);
        Assert.Throws<ArgumentException>(() => v.Set("x", new object()));
    }

    [Fact]
    public void Notifie_ChaqueChangement_ParLaCle()
    {
        var v = new StyleValues();
        var raised = new List<string?>();
        v.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        v.Set("a.b", 1.0);
        v.Set("a.b", 1.0);      // même valeur : rien
        v.Set("a.b", 2.0);
        v.Clear("a.b");
        v.Clear("a.b");         // déjà absente : rien
        v.Set("c.d", true);
        v.ClearAll();

        Assert.Equal(new string?[] { "a.b", "a.b", "a.b", "c.d", null }, raised);
    }

    [Fact]
    public void Clone_EstIndependant_EtCopyFromGardeLInstance()
    {
        var a = new StyleValues();
        a.Set("color.text", "#FF000000");
        var copy = a.Clone();
        copy.Set("color.text", "#FFFFFFFF");
        Assert.Equal("#FF000000", a.GetString("color.text"));

        var target = new StyleValues();
        var events = 0;
        target.PropertyChanged += (_, _) => events++;
        target.CopyFrom(a);
        Assert.Equal("#FF000000", target.GetString("color.text"));
        Assert.Equal(1, events);
        target.CopyFrom(a);                 // identique : aucune notification
        Assert.Equal(1, events);
        target.CopyFrom(null);
        Assert.Equal(0, target.Count);
        Assert.True(a.ContentEquals(a.Clone()));
    }

    [Fact]
    public void Json_AllerRetour_TextesNombresBooleens()
    {
        var v = new StyleValues();
        v.Set("card.cornerRadius", 12.5);
        v.Set("gauge.style", "Néon \"spécial\"");
        v.Set("effect.glow", false);

        var json = JsonSerializer.Serialize(v);
        Assert.Contains("\"card.cornerRadius\":12.5", json);
        var back = JsonSerializer.Deserialize<StyleValues>(json)!;
        Assert.True(v.ContentEquals(back));
        Assert.Equal(false, back.GetBool("effect.glow"));

        // Valeur inconnue (objet, tableau, null) ignorée ; objet vide et null acceptés.
        var odd = JsonSerializer.Deserialize<StyleValues>("""{"a":{"x":1},"b":[1,2],"c":null,"d":3}""")!;
        Assert.Equal(new[] { "d" }, odd.Keys.ToArray());
        Assert.Equal(0, JsonSerializer.Deserialize<StyleValues>("{}")!.Count);
        Assert.Null(JsonSerializer.Deserialize<StyleValues>("null"));   // comportement standard du sérialiseur ; ModuleAppearance.Style remplace null par un style vide
        Assert.Equal(0, JsonSerializer.Deserialize<ModuleAppearance>("{\"Style\":null}")!.Style.Count);
    }

    [Fact]
    public void ModuleAppearance_ConserveStyle_ElementStyles_Et_FollowDesktop_EnJson()
    {
        var a = new ModuleAppearance { FollowDesktop = false };
        a.Style.Set("card.cornerRadius", 5.0);
        a.SetElementValue("ring", "gauge.style", "Rays");
        a.GetText("title").CustomText = "Salut";

        var back = JsonSerializer.Deserialize<ModuleAppearance>(JsonSerializer.Serialize(a))!;
        Assert.False(back.FollowDesktop);
        Assert.Equal(5.0, back.Style.GetNumber("card.cornerRadius"));
        Assert.Equal("Rays", back.ElementValue("ring", "gauge.style"));
        Assert.Equal("Salut", back.GetText("title").CustomText);
        Assert.True(new ModuleAppearance().FollowDesktop);
    }

    [Fact]
    public void ThemeBridge_ModifieLeThemeEcritLeStyle_Et_Inversement()
    {
        var config = new AppConfig();
        var theme = config.Theme;
        Assert.Same(theme, config.Theme);

        theme.CornerRadius = 9;
        Assert.Equal(9.0, config.Style.GetNumber("card.cornerRadius"));

        config.Style.Set("gauge.style", "Rays");
        Assert.Equal("Rays", theme.GaugeStyle);

        var events = new List<string?>();
        theme.PropertyChanged += (_, e) => events.Add(e.PropertyName);
        config.Style.CopyFrom(StyleAdapters.CreateDefault());
        Assert.Equal(18.0, theme.CornerRadius);
        Assert.Contains("CornerRadius", events);

        // Affecter un thème en reprend les valeurs.
        config.Theme = new ThemeSettings { PanelColor = "#FF010203" };
        Assert.Equal("#FF010203", config.Style.GetString("card.color"));
        Assert.Equal("#FF010203", config.Theme.PanelColor);
    }
}

public class StyleResolverTests
{
    private static ModuleAppearance Module(Action<ModuleAppearance> setup)
    {
        var m = new ModuleAppearance();
        setup(m);
        return m;
    }

    [Fact]
    public void Cascade_Element_Module_Theme_Defaut()
    {
        var theme = new StyleValues();
        var resolver = new StyleResolver(theme);
        var module = Module(m => { m.Style.Set("gauge.style", "Neon"); m.SetElementValue("ring", "gauge.style", "Rays"); });

        // Défaut du catalogue : rien nulle part.
        Assert.Equal("Smooth", resolver.Get<string>("gauge.style"));
        Assert.Equal(StyleOrigin.Default, resolver.Origin("gauge.style"));

        theme.Set("gauge.style", "Thin");
        Assert.Equal("Thin", resolver.Get<string>("gauge.style"));
        Assert.Equal(StyleOrigin.Theme, resolver.Origin("gauge.style", new ModuleAppearance()));

        Assert.Equal("Neon", resolver.Get<string>("gauge.style", module));
        Assert.Equal(StyleOrigin.Module, resolver.Origin("gauge.style", module, "autre"));

        Assert.Equal("Rays", resolver.Get<string>("gauge.style", module, "ring"));
        Assert.Equal(StyleOrigin.Element, resolver.Origin("gauge.style", module, "ring"));
        Assert.True(resolver.IsModified("gauge.style", module, "ring"));
        Assert.False(resolver.IsModified("gauge.style"));
    }

    [Fact]
    public void Resolution_BorneLesValeurs_EtIgnoreLeMauvaisType()
    {
        var theme = new StyleValues();
        theme.Set("card.cornerRadius", 500.0);
        theme.Set("anim.speed", "vite");              // mauvais type : ignoré, défaut
        var resolver = new StyleResolver(theme);
        var module = Module(m => m.Style.Set("card.opacity", double.NaN));

        Assert.Equal(36.0, resolver.Get<double>("card.cornerRadius"));
        Assert.Equal(1.0, resolver.Get<double>("anim.speed"));
        Assert.Equal(StyleOrigin.Default, resolver.Origin("anim.speed"));
        Assert.Equal(0.88, resolver.Get<double>("card.opacity", module));   // NaN : défaut du catalogue
        Assert.Equal(36, resolver.Get<int>("card.cornerRadius"));
        Assert.Throws<InvalidCastException>(() => resolver.Get<bool>("card.cornerRadius"));
    }

    [Fact]
    public void ModuleSwitch_SuitLeBureau_SaufSiFollowDesktopEstFaux()
    {
        var resolver = new StyleResolver(new StyleValues());
        var desktop = Module(m => m.Style.Set("card.cornerRadius", 4.0));
        var deck = Module(m => m.Style.Set("card.cornerRadius", 30.0));

        Assert.True(deck.FollowDesktop);
        Assert.Equal(4.0, resolver.Get<double>("card.cornerRadius", deck, null, desktop));
        deck.FollowDesktop = false;
        Assert.Equal(30.0, resolver.Get<double>("card.cornerRadius", deck, null, desktop));
        Assert.Same(deck, StyleResolver.Source(deck, null));
    }
}
