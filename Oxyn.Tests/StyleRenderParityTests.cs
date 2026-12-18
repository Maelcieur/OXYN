using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// « Rendu identique » : pour une configuration de référence remplie (ancien format), ce que produisent ThemeService, les styles de texte,
/// de bouton et d'élément est le même par l'ancien chemin (ancien code rejoué tel quel) et par le nouveau (migration puis cascade).
/// </summary>
public class StyleRenderParityTests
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

    // Configuration de référence : thème global rempli, 4 modules aux groupes cochés différemment, textes, boutons, éléments, Switch.
    private const string Reference = """
    {
      "Theme": {"GaugeStartColor":"#FF112233","GaugeEndColor":"#FF445566","TextColor":"#FFEEEEEE","SubTextColor":"#FF888888","ButtonColor":"#33FFFFFF",
                "TextFont":"Consolas","NumberFont":"Arial","FontScale":1.2,"ShowTiles":true,"TileColor":"#FFAAAAAA","TileOpacity":0.2,
                "PanelColor":"#FF303030","BorderColor":"#FFCCCCCC","PanelOpacity":0.7,"BorderOpacity":0.4,"CornerRadius":12,"PanelGradient":true,
                "PanelColor2":"#FF101010","PanelGradientAngle":45,"BorderThickness":2,"BorderStyle":"Accent","ShadowEnabled":true,"ShadowColor":"#FF010101",
                "ShadowSize":20,"ShadowOpacity":0.6,"GaugeShape":"Full","GaugeStyle":"Neon","GaugeThickness":1.5,"ShowTicks":false,"TickStyle":"Dots","Glow":false,
                "AnimationsEnabled":true,"AnimationSpeed":1.5,"AnimationEasing":"Bounce","IntroAnimation":false,"EntranceStyle":"Zoom","HoverEffect":"Lift","IdleEffect":"Pulse"},
      "Modules": {
        "cpu": {"UseCustomTheme":true,"CustomCard":false,"CustomGauges":true,"CustomAnimations":false,"FontScale":1.1,
                "Theme":{"GaugeStartColor":"#FFAA0000","TextColor":"#FF00AA00","TextFont":"Segoe UI","FontScale":1.5,"CornerRadius":2,"PanelColor":"#FFFF00FF",
                         "GaugeShape":"Half","GaugeStyle":"Rays","GaugeThickness":2,"Glow":true,"AnimationSpeed":3,"HoverEffect":"Glow"},
                "Texts":{"title":{"Hidden":false,"Font":"Arial","Scale":1.5,"CustomText":"UC","Color":"#FF00FF00"},"load":{"Hidden":true}},
                "Elements":{"ring":{"X":5,"Y":-3,"Scale":1.4,"AccentStart":"#FFFF0000","AccentEnd":"#FF0000FF","GaugeSweep":360},
                            "temp":{"Hidden":true},"name":{"X":8,"Y":2},"list#a":{"Scale":0.8}}},
        "gpu": {"UseCustomTheme":false,"CustomCard":true,"CustomGauges":false,"CustomAnimations":true,
                "Theme":{"CornerRadius":30,"PanelOpacity":0.3,"BorderThickness":6,"ShadowEnabled":false,"AnimationsEnabled":false,"EntranceStyle":"None","IdleEffect":"Float"}},
        "ram": {"UseCustomTheme":true,"CustomCard":true,"CustomGauges":true,"CustomAnimations":true,
                "Theme":{"TextColor":"#FF0000FF","PanelColor":"#FF00AA00","GaugeStyle":"Pie","AnimationSpeed":0.5}},
        "media": {"Buttons":{"play":{"Background":"#FF123456","Foreground":"#FFFFFFFF","Glyph":""},"next":{"Hidden":true,"HoverBackground":"#FF654321"}},
                  "Texts":{"track":{"Scale":0.7}}}
      },
      "Deck": {"Modules": {"cpu": {"UseCustomTheme":true,"Theme":{"GaugeStartColor":"#FF999999"},"Elements":{"ring":{"Scale":2}}}}}
    }
    """;

    // ----- Ancien chemin : le code d'avant la refonte, rejoué sur les objets lus tels quels dans le fichier -----

    private static ThemeSettings OldEffective(ThemeSettings global, ModuleLegacy m)
    {
        if (m.Theme is null || !(m.Colors || m.Card || m.Gauges || m.Animations)) return global;
        var effective = global.Clone();
        if (m.Colors) effective.CopyColorsAndFontsFrom(m.Theme);
        if (m.Card) effective.CopyCardFrom(m.Theme);
        if (m.Gauges) effective.CopyGaugesFrom(m.Theme);
        if (m.Animations) effective.CopyAnimationsFrom(m.Theme);
        return effective;
    }

    private sealed record ModuleLegacy(ThemeSettings? Theme, bool Colors, bool Card, bool Gauges, bool Animations);

    private static ModuleLegacy LegacyOf(JsonElement module)
    {
        bool Flag(string name) => module.TryGetProperty(name, out var v) && v.GetBoolean();
        return new ModuleLegacy(
            module.TryGetProperty("Theme", out var t) ? t.Deserialize<ThemeSettings>() : null,
            Flag("UseCustomTheme"), Flag("CustomCard"), Flag("CustomGauges"), Flag("CustomAnimations"));
    }

    // ----- Description comparable d'une ressource WPF -----

    private static string Describe(object? value) => value switch
    {
        SolidColorBrush s => $"solid({s.Color})",
        LinearGradientBrush g => $"linear({g.StartPoint},{g.EndPoint},{string.Join(";", g.GradientStops.Select(x => $"{x.Color}@{x.Offset.ToString(CultureInfo.InvariantCulture)}"))})",
        FontFamily f => $"font({f.Source})",
        Color c => c.ToString(),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        null => "null",
        _ => value.ToString() ?? ""
    };

    private static Dictionary<string, string> Snapshot(ResourceDictionary dict)
        => dict.Keys.Cast<string>().ToDictionary(k => k, k => Describe(dict[k]));

    private static Dictionary<string, string> Resources(ThemeSettings theme)
    {
        var dict = new ResourceDictionary();
        ThemeService.ApplyTheme(dict, theme);
        return Snapshot(dict);
    }

    private static AppConfig LoadNew()
    {
        var config = JsonSerializer.Deserialize<AppConfig>(Reference)!;
        config.MigrateLegacySettings();
        return config;
    }

    [Fact]
    public void ThemeService_ThemeGlobal_MemesRessourcesAvantEtApresMigration()
        => RunOnSta(() =>
        {
            var oldGlobal = JsonDocument.Parse(Reference).RootElement.GetProperty("Theme").Deserialize<ThemeSettings>()!;
            var config = LoadNew();

            var before = Resources(oldGlobal);
            var after = Resources(StyleAdapters.ToTheme(config.Style));
            Assert.Equal(before, after);
            Assert.Equal(before, Resources(config.Theme));      // la liaison Theme / Style donne la même chose
        });

    [Theory]
    [InlineData("cpu")]
    [InlineData("gpu")]
    [InlineData("ram")]
    [InlineData("media")]
    public void ThemeService_ThemeDesModules_MemesRessourcesAvantEtApresMigration(string id)
        => RunOnSta(() =>
        {
            var root = JsonDocument.Parse(Reference).RootElement;
            var oldGlobal = root.GetProperty("Theme").Deserialize<ThemeSettings>()!;
            var oldEffective = OldEffective(oldGlobal, LegacyOf(root.GetProperty("Modules").GetProperty(id)));

            var config = LoadNew();
            var newEffective = config.Modules[id].EffectiveTheme(StyleAdapters.ToTheme(config.Style));

            Assert.Equal(Resources(oldEffective), Resources(newEffective));
            // Les propriétés lues par ModuleCard (halo, hover, repos, apparition, ombre) sont les mêmes aussi.
            Assert.Equal(JsonSerializer.Serialize(oldEffective), JsonSerializer.Serialize(newEffective));
        });

    [Fact]
    public void Switch_ModuleDejaPresent_MemesRessources_EtNeSuitPasLeBureau()
        => RunOnSta(() =>
        {
            var root = JsonDocument.Parse(Reference).RootElement;
            var oldGlobal = root.GetProperty("Theme").Deserialize<ThemeSettings>()!;
            var oldEffective = OldEffective(oldGlobal, LegacyOf(root.GetProperty("Deck").GetProperty("Modules").GetProperty("cpu")));

            var config = LoadNew();
            var deck = config.Deck.Modules["cpu"];
            Assert.False(deck.FollowDesktop);
            Assert.Equal(Resources(oldEffective), Resources(deck.EffectiveTheme(config.Theme)));
            Assert.Equal(2.0, StyleAdapters.ElementLookOf(deck, "ring").Scale);
        });

    [Fact]
    public void Textes_StyleEffectif_IdentiqueAvantEtApres()
    {
        var root = JsonDocument.Parse(Reference).RootElement;
        var cpuTexts = root.GetProperty("Modules").GetProperty("cpu").GetProperty("Texts");
        var config = LoadNew();
        var cpu = config.Modules["cpu"];

        foreach (var key in new[] { "title", "load", "temp", "name" })
        {
            // Ancien : les champs du TextPartStyle lu dans le fichier (absent = rendu d'origine).
            var old = cpuTexts.TryGetProperty(key, out var json) ? json.Deserialize<TextPartStyle>()! : new TextPartStyle();
            var expected = new StyleAdapters.TextLook(
                old.Hidden,
                string.IsNullOrEmpty(old.Font) ? null : old.Font,
                string.IsNullOrEmpty(old.Color) ? null : old.Color,
                old.CustomText,
                old.Scale,
                0);
            Assert.Equal(expected, StyleAdapters.TextLookOf(cpu, key));
        }

        // Taille effective d'un texte : facteur du thème (module ou global) × facteur du module × facteur du texte, comme avant.
        var oldGlobal = root.GetProperty("Theme").Deserialize<ThemeSettings>()!;
        var oldTheme = OldEffective(oldGlobal, LegacyOf(root.GetProperty("Modules").GetProperty("cpu")));
        var oldFactor = Math.Clamp(oldTheme.FontScale, 0.4, 3) * Math.Clamp(1.1, 0.4, 3) * Math.Clamp(1.5, 0.3, 4);
        var newTheme = cpu.EffectiveTheme(config.Theme);
        var newFactor = Math.Clamp(newTheme.FontScale, 0.4, 3) * Math.Clamp(cpu.FontScale, 0.4, 3)
                        * Math.Clamp(StyleAdapters.TextLookOf(cpu, "title").RelativeScale, 0.3, 4);
        Assert.Equal(oldFactor, newFactor, 12);
        Assert.Equal(1.5 * 1.1 * 1.5, newFactor, 12);
    }

    [Fact]
    public void Boutons_StyleEffectif_IdentiqueAvantEtApres_EtMemesRessourcesPosees()
        => RunOnSta(() =>
        {
            var root = JsonDocument.Parse(Reference).RootElement;
            var buttons = root.GetProperty("Modules").GetProperty("media").GetProperty("Buttons");
            var config = LoadNew();
            var media = config.Modules["media"];

            foreach (var key in new[] { "play", "next", "pause" })
            {
                var old = buttons.TryGetProperty(key, out var json) ? json.Deserialize<ButtonPartStyle>()! : new ButtonPartStyle();
                var expected = new StyleAdapters.ButtonLook(old.Hidden, old.Glyph, old.Background, old.Foreground, old.HoverBackground);
                var actual = StyleAdapters.ButtonLookOf(media, key);
                Assert.Equal(expected, actual);
                Assert.Equal(!old.IsDefault, !actual.IsDefault);

                // Ressources posées sur le bouton (fond, survol, texte, dégradé des icônes) et masquage.
                var infos = ButtonPart.ByModule["media"];
                var info = infos.First(i => i.Key == key);
                var viaOld = new Button();
                var viaNew = new Button();
                ButtonPart.Apply(viaOld, info, expected);
                ButtonPart.Apply(viaNew, info, actual);
                Assert.Equal(Snapshot(viaOld.Resources), Snapshot(viaNew.Resources));
                Assert.Equal(viaOld.Visibility, viaNew.Visibility);
            }
        });

    private static (string Transform, double Opacity, bool HitTest, Dictionary<string, string> Resources) OldApply(
        double x, double y, double scale, bool hidden, string? accentStart, string? accentEnd)
    {
        // Ancien Movable.Apply, rejoué tel quel.
        var element = new Border();
        var isDefault = x == 0 && y == 0 && Math.Abs(scale - 1) < 0.001;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = isDefault
            ? Transform.Identity
            : new TransformGroup { Children = { new ScaleTransform(scale, scale), new TranslateTransform(x, y) } };
        element.Opacity = hidden ? 0 : 1;
        element.IsHitTestVisible = !hidden;
        ThemeService.ApplyAccent(element.Resources, accentStart, accentEnd);
        return (element.RenderTransform.Value.ToString(CultureInfo.InvariantCulture), element.Opacity, element.IsHitTestVisible, Snapshot(element.Resources));
    }

    [Fact]
    public void Elements_Movable_MemeRenduAvantEtApres()
        => RunOnSta(() =>
        {
            var root = JsonDocument.Parse(Reference).RootElement;
            var elements = root.GetProperty("Modules").GetProperty("cpu").GetProperty("Elements");
            var config = LoadNew();
            var cpu = config.Modules["cpu"];

            foreach (var key in new[] { "ring", "temp", "name", "list#a", "absent" })
            {
                double x = 0, y = 0, scale = 1;
                var hidden = false;
                string? start = null, end = null;
                if (elements.TryGetProperty(key, out var e))
                {
                    if (e.TryGetProperty("X", out var vx)) x = vx.GetDouble();
                    if (e.TryGetProperty("Y", out var vy)) y = vy.GetDouble();
                    if (e.TryGetProperty("Scale", out var vs)) scale = vs.GetDouble();
                    if (e.TryGetProperty("Hidden", out var vh)) hidden = vh.GetBoolean();
                    if (e.TryGetProperty("AccentStart", out var a1)) start = a1.GetString();
                    if (e.TryGetProperty("AccentEnd", out var a2)) end = a2.GetString();
                }
                var expected = OldApply(x, y, scale, hidden, start, end);

                var element = new Border();
                cpu.Elements.TryGetValue(key, out var layout);
                Movable.Apply(element, layout, StyleAdapters.ElementLookOf(cpu, key));
                var actual = (element.RenderTransform.Value.ToString(CultureInfo.InvariantCulture), element.Opacity, element.IsHitTestVisible, Snapshot(element.Resources));

                Assert.Equal(expected.Transform, actual.Item1);
                Assert.Equal(expected.Opacity, actual.Item2);
                Assert.Equal(expected.HitTest, actual.Item3);
                Assert.Equal(expected.Resources, actual.Item4);
            }

            // Forme de jauge propre à l'élément : 360 pour « ring », rien ailleurs.
            Assert.Equal(360.0, StyleAdapters.ElementLookOf(cpu, "ring").GaugeSweep);
            Assert.Null(StyleAdapters.ElementLookOf(cpu, "temp").GaugeSweep);
        });

    [Fact]
    public void ModificationDesParametres_EcritDansLaCascade_EtLeRenduSuit()
        => RunOnSta(() =>
        {
            var config = LoadNew();
            var cpu = config.Modules["cpu"];
            var global = config.Theme;

            // Une valeur écrite dans le style du module est visible dans le thème effectif ; le global n'a pas bougé.
            cpu.Style.Set("card.cornerRadius", 25.0);
            Assert.Equal(25, cpu.EffectiveTheme(global).CornerRadius);
            Assert.Equal(12, global.CornerRadius);

            // Valeur effacée : le module suit de nouveau le thème.
            cpu.Style.Clear("card.cornerRadius");
            Assert.Equal(12, cpu.EffectiveTheme(global).CornerRadius);

            // Texte masqué depuis l'onglet Textes : visible par le style effectif.
            cpu.GetText("temp").Hidden = true;
            Assert.True(StyleAdapters.TextLookOf(cpu, "temp").Hidden);
            cpu.GetText("temp").Hidden = false;
            Assert.False(cpu.ElementStyles.ContainsKey("text:temp"));

            // Élément déplacé et agrandi : position dans ElementLayout, taille dans le style.
            var layout = cpu.GetElement("value");
            layout.X = 4; layout.Scale = 1.5;
            Assert.Equal(1.5, StyleAdapters.ElementLookOf(cpu, "value").Scale);
            Assert.Equal(4, cpu.Elements["value"].X);
        });
}
