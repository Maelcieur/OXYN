using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Oxyn.Controls;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Oxyn.Widgets;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// Étape 2C : le rendu lit la cascade thème &gt; module &gt; élément. Une valeur posée au niveau élément change la propriété du contrôle
/// de CET élément seul, une valeur du module s'applique à tous ses éléments, effacer une valeur revient à celle du dessus,
/// et rien de posé = rendu d'origine.
/// </summary>
public class StyleCascadeRenderTests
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

    /// <summary>Racine d'un module : ressources du thème et style implicite des jauges, comme App.xaml (qui n'est pas chargé dans les tests).</summary>
    private sealed class Rig
    {
        public readonly Grid Root = new();
        public readonly ModuleAppearance Module = new();
        public readonly ThemeSettings Global = new();
        public readonly List<(string Key, Border Element, RadialGauge Gauge)> Rings = new();

        public Rig(params string[] keys)
        {
            ThemeService.ApplyTheme(Root.Resources, Global);
            var style = new Style(typeof(RadialGauge));
            void Dyn(DependencyProperty property, string key) => style.Setters.Add(new Setter(property, new DynamicResourceExtension(key)));
            Dyn(RadialGauge.SweepAngleProperty, "GaugeSweepAngle");
            Dyn(RadialGauge.ThicknessScaleProperty, "GaugeThicknessScale");
            Dyn(RadialGauge.DesignProperty, "GaugeDesign");
            Dyn(RadialGauge.TickDesignProperty, "GaugeTickDesign");
            Dyn(RadialGauge.TicksEnabledProperty, "GaugeTicks");
            Dyn(RadialGauge.GlowEnabledProperty, "GaugeGlow");
            Dyn(RadialGauge.AnimationScaleProperty, "AnimationScale");
            Dyn(RadialGauge.EasingProperty, "AnimationEasing");
            Dyn(RadialGauge.IntroAnimationProperty, "IntroAnimation");
            Root.Resources[typeof(RadialGauge)] = _ringStyle = style;
            foreach (var key in keys)
            {
                var gauge = new RadialGauge { Value = 40, Maximum = 100 };
                var element = new Border { Child = gauge };
                Movable.SetKey(element, key);
                Root.Children.Add(element);
                Rings.Add((key, element, gauge));
            }
        }

        public RadialGauge Gauge(string key) => Rings.First(r => r.Key == key).Gauge;

        /// <summary>Ce que fait la carte : ressources du module (thème effectif + réglages hors thème), puis style de chaque élément.</summary>
        public void ApplyAll(ModuleAppearance? source = null)
        {
            source ??= Module;
            Root.Resources.Clear();
            var theme = source.EffectiveTheme(Global);
            ThemeService.ApplyTheme(Root.Resources, theme);
            ThemeService.ApplyExtras(Root.Resources, source.Style);
            Root.Resources[typeof(RadialGauge)] = _ringStyle;
            foreach (var (key, element, _) in Rings)
                Movable.Apply(element, null, StyleAdapters.ElementLookOf(source, key, theme));
            Root.Measure(new Size(300, 300));
            Root.Arrange(new Rect(0, 0, 300, 300));
            Root.UpdateLayout();
        }

        private readonly Style _ringStyle;
    }

    private static Rig NewRig(params string[] keys)
    {
        var rig = new Rig(keys);
        _ = rig.Gauge(keys[0]);
        return rig;
    }

    [Fact]
    public void SansReglage_LaJaugeGardeLeRenduDOrigine()
        => RunOnSta(() =>
        {
            var rig = NewRig("ring", "other");
            rig.ApplyAll();
            foreach (var key in new[] { "ring", "other" })
            {
                var gauge = rig.Gauge(key);
                Assert.Equal("Smooth", gauge.Design);
                Assert.Equal(1.0, gauge.ThicknessScale);
                Assert.True(gauge.GlowEnabled);
                Assert.True(gauge.TicksEnabled);
                Assert.Equal(0.0, gauge.MaxOverride);
                Assert.False(gauge.Segmented);
            }
        });

    [Fact]
    public void Element_PropriétésDeJauge_ChangentCetÉlémentSeul()
        => RunOnSta(() =>
        {
            var rig = NewRig("ring", "other");
            rig.Module.SetElementValue("ring", "gauge.style", "Neon");
            rig.Module.SetElementValue("ring", "gauge.thickness", 2.0);
            rig.Module.SetElementValue("ring", "gauge.ticks.show", false);
            rig.Module.SetElementValue("ring", "gauge.ticks.style", "Dots");
            rig.Module.SetElementValue("ring", "effect.glow", false);
            rig.Module.SetElementValue("ring", "gauge.max", 250.0);
            rig.Module.SetElementValue("ring", "gauge.segmented", true);
            rig.Module.SetElementValue("ring", "anim.enabled", false);
            rig.Module.SetElementValue("ring", "anim.easing", "Bounce");
            rig.ApplyAll();

            var ring = rig.Gauge("ring");
            Assert.Equal("Neon", ring.Design);
            Assert.Equal(2.0, ring.ThicknessScale);
            Assert.False(ring.TicksEnabled);
            Assert.Equal("Dots", ring.TickDesign);
            Assert.False(ring.GlowEnabled);
            Assert.Equal(250.0, ring.MaxOverride);
            Assert.True(ring.Segmented);
            Assert.Equal(0.0, ring.AnimationScale);
            Assert.Equal("Bounce", ring.Easing);

            var other = rig.Gauge("other");
            Assert.Equal("Smooth", other.Design);
            Assert.Equal(1.0, other.ThicknessScale);
            Assert.True(other.GlowEnabled);
            Assert.Equal(0.0, other.MaxOverride);
            Assert.Equal(1.0, other.AnimationScale);
        });

    [Fact]
    public void Module_ValeurAppliqueeATousLesElements_EtElementPrimeSurModule()
        => RunOnSta(() =>
        {
            var rig = NewRig("ring", "other");
            rig.Module.Style.Set("gauge.style", "Rays");
            rig.Module.Style.Set("gauge.max", 80.0);
            rig.Module.SetElementValue("other", "gauge.style", "Pie");
            rig.ApplyAll();

            Assert.Equal("Rays", rig.Gauge("ring").Design);
            Assert.Equal("Pie", rig.Gauge("other").Design); // l'élément prime sur le module
            Assert.Equal(80.0, rig.Gauge("ring").MaxOverride);
            Assert.Equal(80.0, rig.Gauge("other").MaxOverride); // seul le style change : le maximum du module reste hérité
        });

    [Fact]
    public void Effacement_RevientAuModule_PuisAuTheme()
        => RunOnSta(() =>
        {
            var rig = NewRig("ring");
            rig.Global.GaugeStyle = "Dots";
            rig.Module.Style.Set("gauge.style", "Rays");
            rig.Module.SetElementValue("ring", "gauge.style", "Pie");
            rig.ApplyAll();
            Assert.Equal("Pie", rig.Gauge("ring").Design);

            rig.Module.SetElementValue("ring", "gauge.style", null);
            rig.ApplyAll();
            Assert.Equal("Rays", rig.Gauge("ring").Design);

            rig.Module.Style.Clear("gauge.style");
            rig.ApplyAll();
            Assert.Equal("Dots", rig.Gauge("ring").Design);
        });

    [Fact]
    public void Element_ResourcesPosees_PuisRetireesSansToucherCellesDuXaml()
        => RunOnSta(() =>
        {
            var rig = NewRig("ring");
            var element = rig.Rings[0].Element;
            element.Resources["TextBrush"] = Brushes.Red; // définie par le XAML de l'élément
            rig.Module.SetElementValue("ring", "color.subText", "#FF123456");
            rig.ApplyAll();
            Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), ((SolidColorBrush)element.Resources["SubTextBrush"]).Color);
            Assert.Same(Brushes.Red, element.Resources["TextBrush"]);

            rig.Module.SetElementValue("ring", "color.subText", null);
            rig.ApplyAll();
            Assert.False(element.Resources.Contains("SubTextBrush"));
            Assert.Same(Brushes.Red, element.Resources["TextBrush"]);
        });

    [Fact]
    public void Element_ZonesPolicesEtCouleurs_SontDesRessourcesLocales()
        => RunOnSta(() =>
        {
            var rig = NewRig("list");
            var element = rig.Rings[0].Element;
            rig.Module.SetElementValue("list", "card.zones.color", "#FFFF0000");
            rig.Module.SetElementValue("list", "card.zones.opacity", 0.5);
            rig.Module.SetElementValue("list", "text.numberFont", "Consolas");
            rig.Module.SetElementValue("list", "color.text", "#FF00FF00");
            rig.ApplyAll();

            var tile = ((SolidColorBrush)element.Resources["TileBrush"]).Color;
            Assert.Equal(Color.FromArgb(0x80, 0xFF, 0, 0), tile);
            Assert.StartsWith("Consolas", ((FontFamily)element.Resources["NumberFont"]).Source);
            Assert.Equal(Color.FromRgb(0, 0xFF, 0), ((SolidColorBrush)element.Resources["TextBrush"]).Color);
            Assert.False(element.Resources.Contains("GaugeDesign")); // ce que l'élément ne règle pas reste hérité
        });

    [Fact]
    public void Barre_Courbe_LisentEpaisseurSurfaceEtMaximum()
        => RunOnSta(() =>
        {
            var root = new Grid();
            var linear = new LinearGauge { Height = 6 };
            var spark = new Sparkline { Height = 40 };
            var chart = new TemperatureChart { Height = 40 };
            var element = new StackPanel { Children = { linear, spark, chart } };
            root.Children.Add(element);
            var own = new StyleValues();
            own.Set("gauge.thickness", 2.0);
            own.Set("graph.fill", false);
            own.Set("gauge.max", 500.0);
            own.Set("gauge.segmented", true);
            ThemeService.ApplyElementStyle(element.Resources, new ThemeSettings { GaugeThickness = 2 }, own);
            root.Measure(new Size(200, 200));
            root.Arrange(new Rect(0, 0, 200, 200));

            Assert.Equal(2.0, linear.ThicknessScale);
            Assert.Equal(2.0, spark.ThicknessScale);
            Assert.Equal(2.0, chart.ThicknessScale);
            Assert.False(spark.FillEnabled);
            Assert.False(chart.FillEnabled);
            Assert.Equal(500.0, spark.MaxOverride);
            Assert.Equal(500.0, linear.MaxOverride);
            Assert.True(linear.Segmented);

            ThemeService.ApplyElementStyle(element.Resources, null, null);
            Assert.Equal(1.0, linear.ThicknessScale);
            Assert.True(spark.FillEnabled);
            Assert.Equal(0.0, spark.MaxOverride);
        });

    [Fact]
    public void Jauge_MaximumDuStyle_ChangeLeDessin()
        => RunOnSta(() =>
        {
            // Même valeur, maximum plus petit : l'arc est plus rempli ; un maximum identique à celui du module ne change rien.
            byte[] Render(double max)
            {
                var gauge = new RadialGauge
                {
                    Width = 80, Height = 80, AnimationScale = 0, Maximum = 100, Value = 40, DisplayValue = 40, MaxOverride = max,
                    ShowTicks = false, GlowEnabled = false
                };
                gauge.Measure(new Size(80, 80));
                gauge.Arrange(new Rect(0, 0, 80, 80));
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(80, 80, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(gauge);
                var pixels = new byte[80 * 80 * 4];
                bitmap.CopyPixels(pixels, 80 * 4, 0);
                return pixels;
            }
            var plain = Render(0);
            Assert.Equal(plain, Render(100));
            Assert.NotEqual(plain, Render(50));
        });

    [Fact]
    public void Texte_Majuscules_ConvertitPuisRestitue_SaufTexteLie()
        => RunOnSta(() =>
        {
            var text = new TextBlock { Text = "Charge" };
            TextOverrides.ApplyUppercase(text, true);
            Assert.Equal("CHARGE", text.Text);
            text.Text = "temp";
            Assert.Equal("TEMP", text.Text); // une valeur mise à jour ensuite par le module est convertie aussi

            TextOverrides.ApplyUppercase(text, false);
            Assert.Equal("temp", text.Text);

            var bound = new TextBlock();
            System.Windows.Data.BindingOperations.SetBinding(bound, TextBlock.TextProperty, new System.Windows.Data.Binding("X") { Source = new { X = "abc" } });
            TextOverrides.ApplyUppercase(bound, true);
            Assert.Equal("abc", bound.Text); // lié : jamais écrasé
        });

    [Fact]
    public void Majuscules_Cascade_ElementPuisModulePuisTheme()
    {
        var theme = new StyleValues();
        var module = new ModuleAppearance();
        var resolver = new StyleResolver(theme);
        Assert.False(resolver.Get<bool>("text.uppercase", module, "text:title"));

        theme.Set("text.uppercase", true);
        Assert.True(resolver.Get<bool>("text.uppercase", module, "text:title"));

        module.Style.Set("text.uppercase", false);
        Assert.False(resolver.Get<bool>("text.uppercase", module, "text:title"));

        module.SetElementValue("text:title", "text.uppercase", true);
        Assert.True(resolver.Get<bool>("text.uppercase", module, "text:title"));
        Assert.False(resolver.Get<bool>("text.uppercase", module, "text:other"));
    }

    [Fact]
    public void Bouton_Disque_NeDetournePlusLAccent()
        => RunOnSta(() =>
        {
            var info = ButtonPart.ByModule["media"].First(i => i.Key == "play");
            var button = new Button();
            var look = new StyleAdapters.ButtonLook(false, null, "#FF112233", "#FFFFFFFF", null);
            ButtonPart.Apply(button, info, look);

            Assert.False(button.Resources.Contains("GaugeGradientBrush"));
            Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), ((SolidColorBrush)ButtonPart.GetDiscBrush(button)!).Color);
            Assert.True(ButtonPart.GetHasDiscBrush(button));

            ButtonPart.Apply(button, info, StyleAdapters.ButtonLook.None);
            Assert.Null(ButtonPart.GetDiscBrush(button));
            Assert.False(ButtonPart.GetHasDiscBrush(button));
        });

    [Fact]
    public void Bouton_Disque_ModeleXamlSeCharge_EtLeFondChoisiRemplaceLAccent()
        => RunOnSta(() =>
        {
            var template = Oxyn.Widgets.MediaIcons.PlayTemplate();
            Assert.Contains(template.Triggers, t => t is Trigger { Property: var p } && p == ButtonPart.HasDiscBrushProperty);

            var button = new Button { Template = template, Width = 40, Height = 40 };
            var holder = new Grid { Children = { button } };
            holder.Resources["GaugeGradientBrush"] = Brushes.Blue;
            holder.Measure(new Size(40, 40));
            holder.Arrange(new Rect(0, 0, 40, 40));
            button.ApplyTemplate();
            var disc = (System.Windows.Shapes.Ellipse)template.FindName("Bg", button);
            Assert.Same(Brushes.Blue, disc.Fill);

            var chosen = new SolidColorBrush(Colors.Green);
            chosen.Freeze();
            button.SetValue(ButtonPart.DiscBrushProperty, chosen);
            button.SetValue(ButtonPart.HasDiscBrushProperty, true);
            Assert.Same(chosen, disc.Fill);
            button.SetValue(ButtonPart.HasDiscBrushProperty, false);
            Assert.Same(Brushes.Blue, disc.Fill);
        });

    [Fact]
    public void Bouton_AccentPropre_SertAuDisqueEtAuxIconesNeon()
        => RunOnSta(() =>
        {
            var info = ButtonPart.ByModule["media"].First(i => i.Key == "next");
            var button = new Button();
            ButtonPart.Apply(button, info, new StyleAdapters.ButtonLook(false, null, null, "#FFABCDEF", null, "#FF010203", "#FF040506"));

            Assert.Equal(Color.FromRgb(1, 2, 3), (Color)button.Resources["GaugeStartColor"]);
            Assert.Equal(Color.FromRgb(4, 5, 6), (Color)button.Resources["GaugeEndColor"]);
            Assert.Equal(Color.FromRgb(0xAB, 0xCD, 0xEF), ((SolidColorBrush)button.Resources["TextBrush"]).Color);
            // Le dégradé d'accent n'est plus remplacé par la couleur du texte.
            var gradient = Assert.IsType<LinearGradientBrush>(button.Resources["GaugeGradientBrush"]);
            Assert.Equal(Color.FromRgb(1, 2, 3), gradient.GradientStops[0].Color);
        });

    [Fact]
    public void Accent_ElementColor_ServiDeCouleurUniqueSansAccentPropre()
    {
        var module = new ModuleAppearance();
        module.SetElementValue("ring", "element.color", "#FF445566");
        var look = StyleAdapters.ElementLookOf(module, "ring");
        Assert.Equal("#FF445566", look.AccentStart);
        Assert.Equal("#FF445566", look.AccentEnd);

        module.SetElementValue("ring", "color.accentStart", "#FF111111");
        look = StyleAdapters.ElementLookOf(module, "ring");
        Assert.Equal("#FF111111", look.AccentStart);
        Assert.Equal("#FF445566", look.AccentEnd);
    }

    // ---------- Switch : FollowDesktop ----------

    [Fact]
    public void FollowDesktop_LeStyleVientDuBureau_LesPositionsRestentCellesDeLaSwitch()
        => RunOnSta(() =>
        {
            var rig = NewRig("ring");
            var desktop = new ModuleAppearance();
            desktop.Style.Set("gauge.style", "Neon");
            desktop.SetElementValue("ring", "gauge.thickness", 2.5);
            var deck = new ModuleAppearance { FollowDesktop = true };
            deck.Style.Set("gauge.style", "Dots"); // ignoré : le module de la Switch suit le bureau
            deck.GetElement("ring").X = 30;

            var source = StyleResolver.Source(deck, desktop)!;
            rig.ApplyAll(source);
            Assert.Equal("Neon", rig.Gauge("ring").Design);
            Assert.Equal(2.5, rig.Gauge("ring").ThicknessScale);
            Assert.Equal(30, deck.Elements["ring"].X); // la position reste celle de la Switch

            deck.FollowDesktop = false; // les modules existants (migrés à faux) gardent leur style propre
            rig.ApplyAll(StyleResolver.Source(deck, desktop)!);
            Assert.Equal("Dots", rig.Gauge("ring").Design);
            Assert.Equal(1.0, rig.Gauge("ring").ThicknessScale);
        });

    [Fact]
    public void FollowDesktop_ParDefautPourUnNouveauModule()
        => Assert.True(new ModuleAppearance().FollowDesktop);

    // ---------- Aucun réglage : mêmes ressources qu'avant ----------

    [Fact]
    public void ApplyElementStyle_SansValeur_NePoseAucuneRessource()
        => RunOnSta(() =>
        {
            var element = new Border();
            ThemeService.ApplyElementStyle(element.Resources, new ThemeSettings(), null);
            Assert.Empty(element.Resources);
            var accentOnly = new StyleValues();
            accentOnly.Set("color.accentStart", "#FF010101");
            ThemeService.ApplyElementStyle(element.Resources, new ThemeSettings(), accentOnly);
            Assert.Empty(element.Resources); // l'accent a son propre chemin (ApplyAccent)
        });

    // ---------- Étape 4E : finitions (blocs, courbes, animations, halo du visualiseur) ----------

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var found in Logical<T>(child)) yield return found;
    }

    /// <summary>Un module qui affiche des blocs ajoutés, avec le style implicite des jauges de l'application (App.xaml).</summary>
    private sealed class BlockRig
    {
        public readonly Grid Root = new();
        public readonly ModuleAppearance Module = new();
        public readonly ThemeSettings Global = new();
        public readonly BuiltWidgetContent Content = new();
        public readonly BuilderBlock Block;
        private readonly Style _linear = new(typeof(LinearGauge));

        public BlockRig(BuilderBlock block)
        {
            Block = block;
            block.Id = "b1";
            block.Source = "oxyn/cpu/load";
            Module.Design = new ModuleDesign { Blocks = new List<BuilderBlock> { block } };
            void Dyn(DependencyProperty property, string key) => _linear.Setters.Add(new Setter(property, new DynamicResourceExtension(key)));
            Dyn(LinearGauge.DesignProperty, "GaugeDesign");
            Dyn(LinearGauge.StartColorProperty, "GaugeStartColor");
            Dyn(LinearGauge.EndColorProperty, "GaugeEndColor");
            Dyn(LinearGauge.GlowEnabledProperty, "GaugeGlow");
            Dyn(LinearGauge.AnimationScaleProperty, "AnimationScale");
            Root.Children.Add(Content);
            Content.Apply(Module.Design);
            ApplyAll();
        }

        public FrameworkElement Element => Logical<FrameworkElement>(Content).First(e => Movable.GetKey(e) == "block:b1");

        public LinearGauge Gauge => Logical<LinearGauge>(Content).Single();

        /// <summary>Ce que fait la carte : ressources du module, puis style de l'élément ; les blocs sont reconstruits.</summary>
        public void ApplyAll(bool rebuild = false)
        {
            Root.Resources.Clear();
            var theme = Module.EffectiveTheme(Global);
            ThemeService.ApplyTheme(Root.Resources, theme);
            ThemeService.ApplyExtras(Root.Resources, Module.Style);
            Root.Resources[typeof(LinearGauge)] = _linear;
            if (rebuild) Content.Apply(Module.Design!);
            Movable.Apply(Element, null, StyleAdapters.ElementLookOf(Module, "block:b1", theme));
            Content.Update(new Dictionary<string, SensorReading> { ["oxyn/cpu/load"] = new("oxyn/cpu/load", "Processeur", "Charge", "%", 40f) });
            Root.Measure(new Size(400, 300));
            Root.Arrange(new Rect(0, 0, 400, 300));
            Root.UpdateLayout();
        }
    }

    [Fact]
    public void BlocBarre_EstUneVraieJauge_QuiSuitLaCascade()
        => RunOnSta(() =>
        {
            var rig = new BlockRig(new BuilderBlock { Type = "Bar", Width = 200, Height = 30 });
            var gauge = rig.Gauge;
            Assert.Equal(40, gauge.Value);
            Assert.Equal(100, gauge.Maximum);
            Assert.Equal("Smooth", gauge.Design);
            Assert.Equal(1.0, gauge.ThicknessScale);
            Assert.True(gauge.GlowEnabled);
            Assert.Equal(1.0, gauge.AnimationScale);
            Assert.False(gauge.Segmented);

            // Module : style de jauge et animations coupées pour toutes ses jauges.
            rig.Module.Style.Set("gauge.style", "Neon");
            rig.Module.Style.Set("anim.enabled", false);
            rig.ApplyAll();
            Assert.Equal("Neon", rig.Gauge.Design);
            Assert.Equal(0.0, rig.Gauge.AnimationScale);

            // Élément : halo, dégradé d'accent et vitesse propres ; l'élément prime sur le module.
            rig.Module.SetElementValue("block:b1", "effect.glow", false);
            rig.Module.SetElementValue("block:b1", "color.accentStart", "#FF112233");
            rig.Module.SetElementValue("block:b1", "color.accentEnd", "#FF445566");
            rig.Module.SetElementValue("block:b1", "anim.enabled", true);
            rig.Module.SetElementValue("block:b1", "anim.speed", 2.0);
            rig.ApplyAll();
            Assert.False(rig.Gauge.GlowEnabled);
            Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), rig.Gauge.StartColor);
            Assert.Equal(Color.FromRgb(0x44, 0x55, 0x66), rig.Gauge.EndColor);
            Assert.Equal(2.0, rig.Gauge.AnimationScale);

            // Une valeur effacée revient à celle du dessus.
            rig.Module.SetElementValue("block:b1", "effect.glow", null);
            rig.ApplyAll();
            Assert.True(rig.Gauge.GlowEnabled);
        });

    [Fact]
    public void BlocBarre_ReglagesDuBloc_PrimentSurLaCascade()
        => RunOnSta(() =>
        {
            var rig = new BlockRig(new BuilderBlock { Type = "Bar", Width = 200, Height = 30, Design = "Dots", Thickness = 2, Color = "#FFFF0000", Max = 50 });
            rig.Module.Style.Set("gauge.style", "Neon");
            rig.ApplyAll(rebuild: true);
            var gauge = rig.Gauge;
            Assert.Equal("Dots", gauge.Design);
            Assert.Equal(2.0, gauge.ThicknessScale);
            Assert.Equal(Color.FromRgb(255, 0, 0), gauge.StartColor);
            Assert.Equal(Color.FromRgb(255, 0, 0), gauge.EndColor);
            Assert.Equal(50, gauge.Maximum);

            rig.Block.Design = null;
            rig.Block.Segmented = true;
            rig.Block.Thickness = 1;
            rig.Block.Color = null;
            rig.ApplyAll(rebuild: true);
            Assert.True(rig.Gauge.Segmented);
            Assert.Equal(1.0, rig.Gauge.ThicknessScale);
            Assert.Equal("Neon", rig.Gauge.Design); // sans dessin propre, la cascade décide
            Assert.NotEqual(Color.FromRgb(255, 0, 0), rig.Gauge.StartColor);
        });

    [Fact]
    public void BlocCourbe_EpaisseurEtDefilement_SuiventLesReglages()
        => RunOnSta(() =>
        {
            var rig = new BlockRig(new BuilderBlock { Type = "Graph", Width = 200, Height = 70, Thickness = 2 });
            Assert.Equal(4.0, Logical<System.Windows.Shapes.Path>(rig.Content).First(p => p.Stroke is not null && p.StrokeThickness > 1).StrokeThickness);
            // Le glissement ne tourne que dans l'arbre visuel affiché (hors fenêtre, comme pour la Switch : rendu statique).
            var window = new Window { Width = 420, Height = 320, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -3000, Top = -3000, Content = rig.Root };
            window.Show();
            window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => { });
            try
            {
            // Le glissement est piloté par un minuteur de la vue : il est permis (CanScroll) tant que les animations sont actives.
            var field = typeof(SessionActivity).GetField("PausedChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            var view = (field.GetValue(null) as Delegate)!.GetInvocationList().Select(d => d.Target)
                .First(t => t?.GetType().Name == "GraphView" && ReferenceEquals(t.GetType().GetField("_b", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(t), rig.Block))!;
            var canScroll = view.GetType().GetMethod("CanScroll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var scrolling = () => (bool)canScroll.Invoke(view, null)!;

            rig.ApplyAll();
            Assert.True(scrolling()); // affichée et animée : la courbe glisse

            rig.Module.Style.Set("anim.enabled", false);
            rig.ApplyAll();
            Assert.False(scrolling()); // animations coupées : rendu statique, la dernière mesure est au bord

            rig.Module.Style.Clear("anim.enabled");
            rig.ApplyAll();
            Assert.True(scrolling());
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        });

    [Fact]
    public void BlocTitreEtTexte_Majuscules()
        => RunOnSta(() =>
        {
            var header = new BlockRig(new BuilderBlock { Type = "Header", Label = "Processeur", Text = "i7", Uppercase = true });
            var texts = Logical<TextBlock>(header.Content).Select(t => t.Text).ToList();
            Assert.Contains("PROCESSEUR", texts);
            Assert.Contains("I7", texts);

            var plain = new BlockRig(new BuilderBlock { Type = "Header", Label = "Processeur" });
            Assert.Contains("Processeur", Logical<TextBlock>(plain.Content).Select(t => t.Text));

            var text = new BlockRig(new BuilderBlock { Type = "Text", Text = "charge {valeur} atteinte", Uppercase = true });
            Assert.Contains(Logical<TextBlock>(text.Content), t => t.Text.StartsWith("CHARGE ", StringComparison.Ordinal) && t.Text.EndsWith("ATTEINTE", StringComparison.Ordinal));
        });

    [Fact]
    public void Courbes_DureeAffichee_ReduitLaFenetre_SansReglageGardeLeRenduDOrigine()
        => RunOnSta(() =>
        {
            var start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            var spark = new Sparkline { Height = 40 };
            var chart = new TemperatureChart { Height = 40 };
            var series = new[] { Colors.Red };
            chart.Colors = series;
            for (var i = 0; i < 300; i++)
            {
                spark.Push(i, 1, start.AddSeconds(i));
                chart.Push(new double?[] { 40 + i % 10 }, start.AddSeconds(i));
            }
            // Sans durée réglée : les 40 (courbe réseau) ou 120 (températures) dernières mesures, comme avant.
            Assert.Equal(40, spark.VisibleSamples);
            Assert.Equal(120, chart.VisibleSamples);

            var element = new StackPanel { Children = { spark, chart } };
            var root = new Grid { Children = { element } };
            var own = new StyleValues();
            own.Set("graph.seconds", 30.0);
            ThemeService.ApplyElementStyle(element.Resources, null, own);
            root.Measure(new Size(300, 200));
            root.Arrange(new Rect(0, 0, 300, 200));
            Assert.Equal(30.0, spark.SecondsOverride);
            Assert.Equal(31, spark.VisibleSamples); // 30 s de mesures d'une seconde, bornes comprises
            Assert.Equal(31, chart.VisibleSamples);

            own.Set("graph.seconds", 120.0);
            ThemeService.ApplyElementStyle(element.Resources, null, own);
            Assert.Equal(121, spark.VisibleSamples); // plus que les 40 d'origine : l'historique est gardé (maximum : 2 minutes)
            Assert.Equal(121, chart.VisibleSamples);
            own.Set("graph.seconds", 5000.0); // au-delà de la plage : ramené à 2 minutes
            ThemeService.ApplyElementStyle(element.Resources, null, own);
            Assert.Equal(121, spark.VisibleSamples);

            ThemeService.ApplyElementStyle(element.Resources, null, null);
            Assert.Equal(40, spark.VisibleSamples);
            Assert.Equal(120, chart.VisibleSamples);
        });

    [Fact]
    public void Courbes_DureeAffichee_ChangeLeDessin()
        => RunOnSta(() =>
        {
            byte[] Render(double seconds)
            {
                var start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
                var spark = new Sparkline { Width = 160, Height = 50, SecondsOverride = seconds };
                for (var i = 0; i < 100; i++) spark.Push(i % 17, 3, start.AddSeconds(i));
                spark.Measure(new Size(160, 50));
                spark.Arrange(new Rect(0, 0, 160, 50));
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(160, 50, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(spark);
                var pixels = new byte[160 * 50 * 4];
                bitmap.CopyPixels(pixels, 160 * 4, 0);
                return pixels;
            }
            Assert.NotEqual(Render(0), Render(30));
            Assert.NotEqual(Render(30), Render(90));
            Assert.Equal(Render(30), Render(30));
        });

    [Fact]
    public void Horloge_TrotteuseFluide_SuitLesAnimations()
        => RunOnSta(() =>
        {
            var settings = new ExtraWidgetSettings { ClockStyle = ClockStyles.Round, ClockSmooth = true, ClockSeconds = true };
            bool Gliding(double scale)
            {
                var clock = new ClockWidgetContent(settings);
                var root = new Grid { Children = { clock } };
                root.Resources["AnimationScale"] = scale;
                clock.Tick(DateTime.Now);
                return Logical<System.Windows.Shapes.Line>(clock).Any(l => l.RenderTransform is RotateTransform { HasAnimatedProperties: true });
            }
            Assert.True(Gliding(1.0));
            Assert.False(Gliding(0.0)); // animations coupées : la trotteuse saute de seconde en seconde
        });

    [Fact]
    public void Visualiseur_Spectre_SuitAccentEtHalo_DeSonElement()
        => RunOnSta(() =>
        {
            var root = new Grid();
            var style = new Style(typeof(SpectrumVisualizer));
            style.Setters.Add(new Setter(SpectrumVisualizer.StartColorProperty, new DynamicResourceExtension("GaugeStartColor")));
            style.Setters.Add(new Setter(SpectrumVisualizer.EndColorProperty, new DynamicResourceExtension("GaugeEndColor")));
            style.Setters.Add(new Setter(SpectrumVisualizer.GlowEnabledProperty, new DynamicResourceExtension("GaugeGlow")));
            var volumeStyle = new Style(typeof(VolumeControl));
            volumeStyle.Setters.Add(new Setter(VolumeControl.StartColorProperty, new DynamicResourceExtension("GaugeStartColor")));
            volumeStyle.Setters.Add(new Setter(VolumeControl.EndColorProperty, new DynamicResourceExtension("GaugeEndColor")));
            var spectrum = new SpectrumVisualizer();
            var volume = new VolumeControl();
            Movable.SetKey(spectrum, "spectrum");
            Movable.SetKey(volume, "list");
            root.Children.Add(spectrum);
            root.Children.Add(volume);
            var module = new ModuleAppearance();

            void Apply()
            {
                root.Resources.Clear();
                var theme = module.EffectiveTheme(new ThemeSettings());
                ThemeService.ApplyTheme(root.Resources, theme);
                root.Resources[typeof(SpectrumVisualizer)] = style;
                root.Resources[typeof(VolumeControl)] = volumeStyle;
                foreach (var element in new FrameworkElement[] { spectrum, volume })
                    Movable.Apply(element, null, StyleAdapters.ElementLookOf(module, Movable.GetKey(element)!, theme));
                root.Measure(new Size(300, 300));
                root.Arrange(new Rect(0, 0, 300, 300));
            }

            Apply();
            Assert.True(spectrum.GlowEnabled);
            Assert.Equal(ThemeService.DefaultGaugeStart, spectrum.StartColor);

            module.SetElementValue("spectrum", "color.accentStart", "#FF102030");
            module.SetElementValue("spectrum", "color.accentEnd", "#FF405060");
            module.SetElementValue("spectrum", "effect.glow", false);
            module.SetElementValue("list", "element.color", "#FF0A0B0C");
            Apply();
            Assert.Equal(Color.FromRgb(0x10, 0x20, 0x30), spectrum.StartColor);
            Assert.Equal(Color.FromRgb(0x40, 0x50, 0x60), spectrum.EndColor);
            Assert.False(spectrum.GlowEnabled);
            // Le volume ne prend que l'accent de son élément ; l'autre élément garde celui du thème.
            Assert.Equal(Color.FromRgb(0x0A, 0x0B, 0x0C), volume.StartColor);
            Assert.Equal(Color.FromRgb(0x0A, 0x0B, 0x0C), volume.EndColor);
        });
}
