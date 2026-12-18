using System.Windows;
using System.Windows.Media;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Tests de caractérisation de ThemeService.ApplyTheme (sur un ResourceDictionary isolé) et de l'héritage ModuleAppearance.EffectiveTheme.</summary>
public class ThemeServiceTests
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "délai dépassé");
        if (error is not null) throw new Exception("Échec sur le thread STA", error);
    }

    private static ResourceDictionary Apply(ThemeSettings theme)
    {
        var dict = new ResourceDictionary();
        ThemeService.ApplyTheme(dict, theme);
        return dict;
    }

    private static Color ColorOf(object brush) => ((SolidColorBrush)brush).Color;

    private static readonly string[] ExpectedKeys =
    {
        "GaugeStartColor", "GaugeEndColor", "GaugeGradientBrush", "GaugeGradientVerticalBrush", "AccentBrush", "AccentBrush2", "AccentColor",
        "TextBrush", "SubTextBrush", "TextFont", "NumberFont", "PanelBrush", "ButtonBrush", "TileBrush", "TileStrongBrush", "TileBorderBrush",
        "BorderBrush2", "CardBorderThickness", "CardCornerRadius", "GaugeSweepAngle", "GaugeThicknessScale", "GaugeDesign", "GaugeTicks",
        "GaugeTickDesign", "GaugeGlow", "AnimationScale", "AnimationEasing", "IntroAnimation"
    };

    [Fact]
    public void ApplyTheme_Defaut_ProduitExactementCesRessources()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings());

            Assert.Equal(ExpectedKeys.OrderBy(k => k), d.Keys.Cast<string>().OrderBy(k => k));
            Assert.Equal(Color.FromRgb(0x00, 0xE0, 0xFF), (Color)d["GaugeStartColor"]);
            Assert.Equal(Color.FromRgb(0x8B, 0x5C, 0xFF), (Color)d["GaugeEndColor"]);
            Assert.Equal(d["GaugeStartColor"], d["AccentColor"]);
            Assert.Same(d["GaugeGradientBrush"], d["AccentBrush"]);
            Assert.Same(d["AccentBrush"], d["AccentBrush2"]);
            Assert.Equal(Color.FromRgb(0xE8, 0xE9, 0xEE), ColorOf(d["TextBrush"]));
            Assert.Equal(Color.FromRgb(0x9A, 0x9D, 0xAC), ColorOf(d["SubTextBrush"]));
            Assert.Equal(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), ColorOf(d["ButtonBrush"]));
            Assert.Equal(new Thickness(1), d["CardBorderThickness"]);
            Assert.Equal(new CornerRadius(18), d["CardCornerRadius"]);
            Assert.Equal(270.0, d["GaugeSweepAngle"]);
            Assert.Equal(1.0, d["GaugeThicknessScale"]);
            Assert.Equal("Smooth", d["GaugeDesign"]);
            Assert.Equal("Lines", d["GaugeTickDesign"]);
            Assert.Equal(true, d["GaugeTicks"]);
            Assert.Equal(true, d["GaugeGlow"]);
            Assert.Equal(1.0, d["AnimationScale"]);
            Assert.Equal("Smooth", d["AnimationEasing"]);
            Assert.Equal(true, d["IntroAnimation"]);
        });

    [Fact]
    public void ApplyTheme_Pinceaux_SontGeles_EtLesDegradesOrientesCommePrevu()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings());
            foreach (var key in new[] { "GaugeGradientBrush", "GaugeGradientVerticalBrush", "TextBrush", "SubTextBrush", "PanelBrush", "ButtonBrush", "TileBrush", "BorderBrush2" })
                Assert.True(((Freezable)d[key]).IsFrozen, key);

            var h = (LinearGradientBrush)d["GaugeGradientBrush"];
            Assert.Equal(new Point(0, 0), h.StartPoint);
            Assert.Equal(new Point(1, 0), h.EndPoint);                   // horizontal : angle 0
            Assert.Equal(Color.FromRgb(0x00, 0xE0, 0xFF), h.GradientStops[0].Color);

            var v = (LinearGradientBrush)d["GaugeGradientVerticalBrush"];
            Assert.Equal(Color.FromRgb(0x8B, 0x5C, 0xFF), v.GradientStops[0].Color);   // couleurs inversées : du bas (début) vers le haut
            Assert.Equal(Color.FromRgb(0x00, 0xE0, 0xFF), v.GradientStops[1].Color);
        });

    [Fact]
    public void ApplyTheme_Fond_DegradeDeriveParDefaut_EtOpaciteSurLAlpha()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings { PanelOpacity = 0.5 });
            var panel = (LinearGradientBrush)d["PanelBrush"];
            Assert.Equal(2, panel.GradientStops.Count);
            Assert.Equal(128, panel.GradientStops[0].Color.A);            // 0,5 * 255 arrondi
            Assert.Equal(128, panel.GradientStops[1].Color.A);
            // Plus clair en haut qu'en bas.
            Assert.True(panel.GradientStops[0].Color.R > panel.GradientStops[1].Color.R);
            Assert.Equal(new Point(0, 0), panel.StartPoint);              // angle 90 : vertical, du haut vers le bas
            Assert.Equal(0, panel.EndPoint.X, 6);
            Assert.Equal(1, panel.EndPoint.Y, 6);
        });

    [Fact]
    public void ApplyTheme_Fond_DegradeChoisi_UtiliseLesDeuxCouleursEtLAngle()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings { PanelGradient = true, PanelColor = "#FF102030", PanelColor2 = "#FF405060", PanelGradientAngle = 0, PanelOpacity = 1 });
            var panel = (LinearGradientBrush)d["PanelBrush"];
            Assert.Equal(Color.FromRgb(0x10, 0x20, 0x30), panel.GradientStops[0].Color);
            Assert.Equal(Color.FromRgb(0x40, 0x50, 0x60), panel.GradientStops[1].Color);
            Assert.Equal(new Point(1, 0), panel.EndPoint);
        });

    [Theory]
    [InlineData(-1.0, 0)]
    [InlineData(0.0, 0)]
    [InlineData(0.5, 128)]
    [InlineData(1.0, 255)]
    [InlineData(9.0, 255)]
    public void ApplyTheme_OpacitePanneau_EstBorneeDansLAlpha(double opacity, int alpha)
        => RunOnSta(() =>
        {
            var panel = (LinearGradientBrush)Apply(new ThemeSettings { PanelOpacity = opacity })["PanelBrush"];
            Assert.Equal(alpha, panel.GradientStops[0].Color.A);
        });

    [Theory]
    [InlineData(-3.0, 0.0)]
    [InlineData(5.0, 5.0)]
    [InlineData(12.0, 12.0)]
    [InlineData(99.0, 12.0)]
    public void ApplyTheme_EpaisseurDuContour_EstBorneeA0_12(double thickness, double expected)
        => RunOnSta(() => Assert.Equal(new Thickness(expected), Apply(new ThemeSettings { BorderThickness = thickness })["CardBorderThickness"]));

    [Fact]
    public void ApplyTheme_Arrondi_EstBorneA0_36()
        => RunOnSta(() =>
        {
            Assert.Equal(new CornerRadius(36), Apply(new ThemeSettings { CornerRadius = 500 })["CardCornerRadius"]);
            Assert.Equal(new CornerRadius(0), Apply(new ThemeSettings { CornerRadius = -1 })["CardCornerRadius"]);
            Assert.Equal(new CornerRadius(20), Apply(new ThemeSettings { CornerRadius = 20 })["CardCornerRadius"]);
        });

    [Theory]
    [InlineData("Arc", 270.0)]
    [InlineData("Full", 360.0)]
    [InlineData("Half", 180.0)]
    [InlineData("Inconnue", 270.0)]
    [InlineData("", 270.0)]
    public void ApplyTheme_AngleDeJauge(string shape, double expected)
        => RunOnSta(() => Assert.Equal(expected, Apply(new ThemeSettings { GaugeShape = shape })["GaugeSweepAngle"]));

    [Fact]
    public void ApplyTheme_Tuiles_OpaciteBorneeEtDesactivables()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings { TileOpacity = 0.4 });
            Assert.Equal(102, ColorOf(d["TileBrush"]).A);                 // 0,4
            Assert.Equal(173, ColorOf(d["TileStrongBrush"]).A);           // 0,4 * 1,7 = 0,68
            Assert.Equal(77, ColorOf(d["TileBorderBrush"]).A);            // 0,4 * 0,75 = 0,3

            Assert.Equal(255, ColorOf(Apply(new ThemeSettings { TileOpacity = 5 })["TileBrush"]).A);
            Assert.Equal(0, ColorOf(Apply(new ThemeSettings { ShowTiles = false })["TileBrush"]).A);
            Assert.Equal(0, ColorOf(Apply(new ThemeSettings { ShowTiles = false })["TileStrongBrush"]).A);
        });

    [Fact]
    public void ApplyTheme_ContourAccent_ReprendLeDegradeSinonContourVertical()
        => RunOnSta(() =>
        {
            var solid = (LinearGradientBrush)Apply(new ThemeSettings { BorderOpacity = 0.8 })["BorderBrush2"];
            Assert.Equal(204, solid.GradientStops[0].Color.A);
            Assert.Equal(51, solid.GradientStops[1].Color.A);             // un quart en bas
            Assert.Equal(Colors.White, Color.FromRgb(solid.GradientStops[0].Color.R, solid.GradientStops[0].Color.G, solid.GradientStops[0].Color.B));

            var accent = (LinearGradientBrush)Apply(new ThemeSettings { BorderStyle = "Accent", BorderOpacity = 0.5 })["BorderBrush2"];
            Assert.Equal(Color.FromArgb(128, 0x00, 0xE0, 0xFF), accent.GradientStops[0].Color);
            Assert.Equal(Color.FromArgb(128, 0x8B, 0x5C, 0xFF), accent.GradientStops[1].Color);
        });

    [Fact]
    public void ApplyTheme_Animations_EchelleEtIntro()
        => RunOnSta(() =>
        {
            var off = Apply(new ThemeSettings { AnimationsEnabled = false, AnimationSpeed = 3, IntroAnimation = true });
            Assert.Equal(0.0, off["AnimationScale"]);
            Assert.Equal(false, off["IntroAnimation"]);                   // l'intro dépend de l'activation générale

            var on = Apply(new ThemeSettings { AnimationSpeed = 2.5, AnimationEasing = "Bounce", IntroAnimation = false });
            Assert.Equal(2.5, on["AnimationScale"]);
            Assert.Equal("Bounce", on["AnimationEasing"]);
            Assert.Equal(false, on["IntroAnimation"]);

            // vitesse hors bornes (fichier édité à la main) : ramenée entre 0,3 et 3 ; NaN -> 1
            Assert.Equal(3.0, Apply(new ThemeSettings { AnimationSpeed = 40 })["AnimationScale"]);
            Assert.Equal(0.3, Apply(new ThemeSettings { AnimationSpeed = -5 })["AnimationScale"]);
            Assert.Equal(1.0, Apply(new ThemeSettings { AnimationSpeed = double.NaN })["AnimationScale"]);
        });

    [Fact]
    public void ClampTheme_BorneLaVitesseDAnimation()
    {
        var theme = new ThemeSettings { AnimationSpeed = 50 };
        Assert.True(ConfigMigration.ClampTheme(theme));
        Assert.Equal(3.0, theme.AnimationSpeed);
        theme.AnimationSpeed = 0.01;
        Assert.True(ConfigMigration.ClampTheme(theme));
        Assert.Equal(0.3, theme.AnimationSpeed);
        theme.AnimationSpeed = double.NaN;
        Assert.True(ConfigMigration.ClampTheme(theme));
        Assert.Equal(new ThemeSettings().AnimationSpeed, theme.AnimationSpeed);
        Assert.False(ConfigMigration.ClampTheme(theme));
    }

    [Fact]
    public void ApplyTheme_StylesVidesRetombentSurLeurDefaut_EtEpaisseurDeJaugeEstBornee()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings { GaugeStyle = "", TickStyle = "", GaugeThickness = 50, ShowTicks = false, Glow = false });
            Assert.Equal("Smooth", d["GaugeDesign"]);
            Assert.Equal("Lines", d["GaugeTickDesign"]);
            Assert.Equal(3.0, d["GaugeThicknessScale"]);                    // bornée à 0,3-3
            Assert.Equal(0.3, Apply(new ThemeSettings { GaugeThickness = 0 })["GaugeThicknessScale"]);
            Assert.Equal(false, d["GaugeTicks"]);
            Assert.Equal(false, d["GaugeGlow"]);
        });

    [Fact]
    public void ApplyTheme_CouleursInvalides_RetombentSurLesDefauts()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings { GaugeStartColor = "pas une couleur", TextColor = "", PanelColor = "zzz" });
            Assert.Equal(ThemeService.DefaultGaugeStart, (Color)d["GaugeStartColor"]);
            Assert.Equal(Color.FromRgb(0xE8, 0xE9, 0xEE), ColorOf(d["TextBrush"]));
            Assert.NotNull(d["PanelBrush"]);
        });

    [Fact]
    public void ApplyTheme_Polices_SontDesFontFamily()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings { TextFont = "Consolas", NumberFont = "" });
            Assert.IsType<FontFamily>(d["TextFont"]);
            Assert.Equal("Consolas, Segoe UI", ((FontFamily)d["TextFont"]).Source);
            Assert.Equal("Segoe UI", ((FontFamily)d["NumberFont"]).Source);
        });

    [Fact]
    public void ApplyTheme_EcraseLesRessourcesExistantes_SansToucherAuxAutres()
        => RunOnSta(() =>
        {
            var d = new ResourceDictionary { ["Autre"] = 42 };
            ThemeService.ApplyTheme(d, new ThemeSettings { GaugeShape = "Half" });
            ThemeService.ApplyTheme(d, new ThemeSettings { GaugeShape = "Full" });
            Assert.Equal(360.0, d["GaugeSweepAngle"]);
            Assert.Equal(42, d["Autre"]);
            Assert.Equal(ExpectedKeys.Length + 1, d.Count);
        });

    [Fact]
    public void ApplyAccent_PoseEtRetireLeDegradePropreAUnElement()
        => RunOnSta(() =>
        {
            var d = Apply(new ThemeSettings());
            ThemeService.ApplyAccent(d, "#FFFF0000", null);               // une seule couleur : les deux bouts
            Assert.Equal(Colors.Red, (Color)d["GaugeStartColor"]);
            Assert.Equal(Colors.Red, (Color)d["GaugeEndColor"]);

            ThemeService.ApplyAccent(d, null, null);                      // retire les 7 clés d'accent
            Assert.False(d.Contains("GaugeStartColor"));
            Assert.False(d.Contains("AccentBrush"));
            Assert.True(d.Contains("TextBrush"));
        });

    [Theory]
    [InlineData("Linear", null)]
    [InlineData("Elastic", typeof(System.Windows.Media.Animation.ElasticEase))]
    [InlineData("Bounce", typeof(System.Windows.Media.Animation.BounceEase))]
    [InlineData("Back", typeof(System.Windows.Media.Animation.BackEase))]
    [InlineData("Sine", typeof(System.Windows.Media.Animation.SineEase))]
    [InlineData("Snap", typeof(System.Windows.Media.Animation.ExponentialEase))]
    [InlineData("Smooth", typeof(System.Windows.Media.Animation.CubicEase))]
    [InlineData("n'importe quoi", typeof(System.Windows.Media.Animation.CubicEase))]
    [InlineData(null, typeof(System.Windows.Media.Animation.CubicEase))]
    public void CreateEasing_ParNom(string? name, Type? expected)
    {
        var easing = ThemeService.CreateEasing(name);
        if (expected is null) Assert.Null(easing); else Assert.IsType(expected, easing);
    }

    // ---------- Héritage ModuleAppearance.EffectiveTheme ----------

    private static ThemeSettings Global() => new()
    {
        GaugeStartColor = "#FF111111", TextFont = "Arial", CornerRadius = 10, PanelColor = "#FF222222",
        GaugeShape = "Arc", GaugeThickness = 1, AnimationSpeed = 1, HoverEffect = "None", FontScale = 1
    };

    private static ThemeSettings Custom() => new()
    {
        GaugeStartColor = "#FFAAAAAA", TextFont = "Consolas", FontScale = 2, CornerRadius = 30, PanelColor = "#FFBBBBBB",
        GaugeShape = "Full", GaugeThickness = 2, AnimationSpeed = 4, HoverEffect = "Glow", ShadowEnabled = true
    };

    [Fact]
    public void EffectiveTheme_SansStylePropre_RenvoieLeThemeGlobalLuiMeme()
    {
        var global = Global();
        Assert.Same(global, new ModuleAppearance().EffectiveTheme(global));
        // Les cases cochées sans Theme ne changent rien non plus.
        Assert.Same(global, new ModuleAppearance { UseCustomTheme = true, CustomCard = true }.EffectiveTheme(global));
        // Un Theme sans aucune case cochée non plus.
        Assert.Same(global, new ModuleAppearance { Theme = Custom() }.EffectiveTheme(global));
    }

    [Fact]
    public void EffectiveTheme_CouleursEtPolices_ReprennentSeulementCeGroupe()
    {
        var global = Global();
        var e = new ModuleAppearance { Theme = Custom(), UseCustomTheme = true }.EffectiveTheme(global);

        Assert.NotSame(global, e);
        Assert.Equal("#FFAAAAAA", e.GaugeStartColor);
        Assert.Equal("Consolas", e.TextFont);
        Assert.Equal(2, e.FontScale);
        Assert.Equal(10, e.CornerRadius);              // carte : global
        Assert.Equal("Arc", e.GaugeShape);             // jauges : global
        Assert.Equal(1, e.AnimationSpeed);             // animations : global
        Assert.Equal("None", e.HoverEffect);
        Assert.Equal("Arial", global.TextFont);        // le global n'est jamais modifié
    }

    [Fact]
    public void EffectiveTheme_Carte_ReprendFondContourArrondiOmbre()
    {
        var e = new ModuleAppearance { Theme = Custom(), CustomCard = true }.EffectiveTheme(Global());
        Assert.Equal(30, e.CornerRadius);
        Assert.Equal("#FFBBBBBB", e.PanelColor);
        Assert.True(e.ShadowEnabled);
        Assert.Equal("#FF111111", e.GaugeStartColor);  // couleurs : global
        Assert.Equal("Arial", e.TextFont);
        Assert.Equal("Arc", e.GaugeShape);
    }

    [Fact]
    public void EffectiveTheme_Jauges_ReprennentFormeEpaisseurGraduationsHalo()
    {
        var e = new ModuleAppearance { Theme = Custom(), CustomGauges = true }.EffectiveTheme(Global());
        Assert.Equal("Full", e.GaugeShape);
        Assert.Equal(2, e.GaugeThickness);
        Assert.Equal(10, e.CornerRadius);
        Assert.Equal(1, e.AnimationSpeed);
    }

    [Fact]
    public void EffectiveTheme_Animations_ReprennentVitesseEntreeSurvolRepos()
    {
        var e = new ModuleAppearance { Theme = Custom(), CustomAnimations = true }.EffectiveTheme(Global());
        Assert.Equal(4, e.AnimationSpeed);
        Assert.Equal("Glow", e.HoverEffect);
        Assert.Equal("Arc", e.GaugeShape);
        Assert.Equal("#FF111111", e.GaugeStartColor);
    }

    [Fact]
    public void EffectiveTheme_QuatreGroupes_ReprennentToutLeThemeDuModule_SaufLeNonGroupe()
    {
        var custom = Custom();
        var e = new ModuleAppearance { Theme = custom, UseCustomTheme = true, CustomCard = true, CustomGauges = true, CustomAnimations = true }
            .EffectiveTheme(Global());
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(custom), System.Text.Json.JsonSerializer.Serialize(e));
    }

    [Fact]
    public void EffectiveTheme_ApplyTheme_RenduDuModuleDifferentDuGlobal()
        => RunOnSta(() =>
        {
            var module = new ModuleAppearance { Theme = Custom(), CustomGauges = true };
            var d = Apply(module.EffectiveTheme(Global()));
            Assert.Equal(360.0, d["GaugeSweepAngle"]);
            Assert.Equal(new CornerRadius(10), d["CardCornerRadius"]);
        });
}
