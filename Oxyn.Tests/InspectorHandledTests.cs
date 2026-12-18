using Oxyn.Controls.Editor;
using Oxyn.Services;
using Oxyn.Services.Styling;
using Xunit;

namespace Oxyn.Tests;

/// <summary>
/// Étape 4E : l'inspecteur ne propose que des propriétés QUI ONT UN EFFET. Pour chaque type d'élément, la liste des propriétés de style
/// gérées est écrite ici en toutes lettres : ajouter une propriété à un type, ou en retirer une, oblige à modifier ce test (donc à
/// vérifier que le rendu la lit vraiment, voir StyleCascadeRenderTests).
/// </summary>
public class InspectorHandledTests
{
    private static InspectorSources Make(string moduleId, BuilderBlock? block = null, WidgetFamilies? families = null)
    {
        var module = new ModuleAppearance();
        if (block is not null) module.Design = new ModuleDesign { Blocks = new List<BuilderBlock> { block } };
        var deck = new Oxyn.Deck.DeckSettings();
        deck.Migrate();
        var config = new AppConfig();
        return new InspectorSources
        {
            Theme = StyleAdapters.CreateDefault(), Module = module, ModuleId = moduleId, Families = families,
            Extra = new ExtraWidgetSettings(), SensorBars = new SensorBarsSettings(), Search = new SearchBarSettings(),
            // Alertes, barres, Switch et console : leurs réglages sont gérés par l'inspecteur au niveau de leur écran.
            Config = config, Deck = deck, Console = new ConsoleSettings()
        };
    }

    private static string[] Words(string keys) => keys.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderBy(k => k, StringComparer.Ordinal).ToArray();

    /// <summary>Propriétés de la cascade (celles qui ne sont pas propres à un module) proposées pour un élément.</summary>
    private static string[] Offered(string moduleId, string elementKey, BuilderBlock? block = null, WidgetFamilies? families = null)
    {
        var model = InspectorModel.ForElement(Make(moduleId, block, families), elementKey);
        // Les réglages propres d'un module (météo, horloge…) sont toujours rangés sous leur module.
        Assert.All(model.Properties.Where(p => p.Property.Module is not null), p => Assert.Equal(moduleId, p.Property.Module));
        return model.Properties.Where(p => p.Property.Module is null).Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    private const string Accent = "color.accentStart color.accentEnd";
    private const string Texts = "color.text color.subText";
    private const string Place = "position.x position.y element.scale element.hidden";
    private const string Zones = "card.zones.show card.zones.color card.zones.opacity";
    private const string Anim = "anim.enabled anim.speed";
    private const string Fonts = "text.font text.numberFont";

    [Fact]
    public void Jauge_ProprietesGerees()
        => Assert.Equal(Words($"{Accent} {Texts} {Fonts} element.color {Place} gauge.shape gauge.style gauge.thickness gauge.ticks.show gauge.ticks.style gauge.max gauge.segmented effect.glow {Anim} anim.easing anim.fill"),
            Offered("cpu", "ring"));

    [Fact]
    public void Courbe_DuModule_ProprietesGerees()
        // Sans texte ; la courbe glisse entre deux mesures (animation).
        => Assert.Equal(Words($"{Accent} element.color {Place} gauge.thickness gauge.max graph.fill graph.seconds graph.smoothing graph.fillOpacity {Anim}"), Offered("network", "graph"));

    [Fact]
    public void Liste_ProprietesGerees()
    {
        // Une liste est un conteneur : ses textes et ses zones. Ses barres de charge sont des éléments à part (« drive:C »), avec
        // leurs propres réglages de jauge ; la liste elle-même ne propose ni dégradé d'accent ni animation.
        Assert.Equal(Words($"{Texts} {Fonts} {Zones} {Place}"), Offered("disk", "list"));
        Assert.Equal(Words($"{Texts} {Fonts} {Zones} {Place}"), Offered("volumemixer", "list"));
        // Avec les familles réelles du widget (barre de charge dans la liste du mélangeur : curseur), l'accent apparaît.
        var withSlider = WidgetFamilies.From(new Dictionary<string, ElementFamily> { ["list"] = ElementFamily.List | ElementFamily.Text | ElementFamily.Slider | ElementFamily.Accent });
        Assert.Contains("color.accentStart", Offered("volumemixer", "list", families: withSlider));
    }

    [Fact]
    public void Texte_ProprietesGerees()
    {
        // Texte de la carte (TextPart) : ni position, ni échelle (sa taille est en points), ni accent, ni animation.
        Assert.Equal(Words($"{Texts} element.color text.font text.numberFont text.size text.custom text.uppercase element.hidden"), Offered("cpu", "text:name"));
        // Élément déplaçable de type texte (conteneur) : pas de taille, de texte ni de majuscules propres, et PAS de dégradé d'accent
        // (un texte n'en a pas : l'accent n'était proposé que parce que « texte » rimait avec « élément déplaçable »).
        Assert.Equal(Words($"{Texts} element.color text.font text.numberFont {Zones} {Place}"), Offered("cpu", "name"));
    }

    [Fact]
    public void Bouton_ProprietesGerees()
        // Un bouton n'est pas déplaçable ni mis à l'échelle, et ne s'anime pas.
        => Assert.Equal(Words($"{Accent} color.button button.textColor button.hoverColor button.glyph element.hidden"), Offered("media", "button:next"));

    [Fact]
    public void BarreDeLecture_ProprietesGerees()
        // Dessinée à part : accent, piste de zone et textes ; pas de réglages de jauge ni d'animation.
        => Assert.Equal(Words($"{Accent} {Texts} {Fonts} {Zones} element.color {Place}"), Offered("media", "progress"));

    [Fact]
    public void Image_ProprietesGerees()
        // L'image de fond est un réglage de la carte, jamais d'un élément (card.image.*).
        // Le halo derrière la pochette se règle sur elle ; ses autres réglages (disposition, arrondi, rotation) sont ceux du lecteur, hors cascade.
        => Assert.Equal(Words($"{Accent} {Place} {Anim} effect.halo effect.haloIntensity"), Offered("media", "disc"));

    [Fact]
    public void Visualiseur_ProprietesGerees()
    {
        Assert.Equal(Words($"{Accent} {Place} effect.glow"), Offered("visualizer", "spectrum"));
        var model = InspectorModel.ForElement(Make("visualizer"), "spectrum");
        Assert.NotNull(model.Find("visualizer.style"));
        Assert.NotNull(model.Find("visualizer.bars"));
        Assert.NotNull(model.Find("visualizer.sensitivity"));
    }

    [Fact]
    public void ElementSpecifique_AnimationSeulementSiUneFamilleAnimeeEstPresente()
    {
        // Icône météo : dessin animé. Grille du calendrier : du texte seulement (et le jour courant peint avec l'accent).
        var icon = WidgetFamilies.From(new Dictionary<string, ElementFamily> { ["icon"] = ElementFamily.Animated });
        var grid = WidgetFamilies.From(new Dictionary<string, ElementFamily> { ["grid"] = ElementFamily.Text | ElementFamily.Accent });
        Assert.Contains("anim.enabled", Offered("weather", "icon", families: icon));
        Assert.DoesNotContain("anim.enabled", Offered("calendar", "grid", families: grid));
        Assert.Contains("color.accentStart", Offered("calendar", "grid", families: grid));
        Assert.DoesNotContain("gauge.style", Offered("calendar", "grid", families: grid));
    }

    [Theory]
    [InlineData("Ring", "color.accentStart color.accentEnd color.text color.subText text.font text.numberFont element.color position.x position.y position.width position.height element.scale element.hidden gauge.shape gauge.style gauge.thickness gauge.ticks.show gauge.ticks.style gauge.max gauge.segmented effect.glow anim.enabled anim.speed anim.easing anim.fill")]
    [InlineData("Bar", "color.accentStart color.accentEnd color.text color.subText text.font text.numberFont element.color position.x position.y position.width position.height element.scale element.hidden gauge.style gauge.thickness gauge.max gauge.segmented effect.glow anim.enabled anim.speed anim.easing anim.fill")]
    [InlineData("Graph", "color.accentStart color.accentEnd color.text color.subText text.font text.numberFont element.color position.x position.y position.width position.height element.scale element.hidden gauge.thickness gauge.max graph.fill graph.seconds graph.smoothing graph.fillOpacity anim.enabled anim.speed")]
    // Lignes, chiffres et textes libres n'utilisent pas le dégradé d'accent et ne s'animent pas.
    [InlineData("Value", "color.text color.subText element.color text.font text.numberFont text.size text.custom text.uppercase position.x position.y position.width position.height element.scale element.hidden")]
    [InlineData("Big", "color.text color.subText element.color text.font text.numberFont text.size text.custom text.uppercase position.x position.y position.width position.height element.scale element.hidden")]
    [InlineData("Text", "color.text color.subText element.color text.font text.numberFont text.size text.custom text.uppercase position.x position.y position.width position.height element.scale element.hidden")]
    // Le titre a son point d'accent.
    [InlineData("Header", "color.accentStart color.accentEnd color.text color.subText element.color text.font text.numberFont text.size text.custom text.uppercase position.x position.y position.width position.height element.scale element.hidden")]
    public void BlocAjoute_ProprietesGerees(string type, string expected)
        => Assert.Equal(Words(expected), Offered("cpu", "block:b1", new BuilderBlock { Id = "b1", Type = type }));

    [Fact]
    public void ElementColor_NEstPasProposeAuNiveauDuModuleNiDuTheme()
    {
        // La couleur d'un élément n'a de sens que pour lui : au niveau du module ou du thème, ce sont les couleurs d'accent et de texte.
        var sources = Make("cpu");
        Assert.Null(InspectorModel.ForModule(sources).Find("element.color"));
        Assert.Null(InspectorModel.ForGlobal(sources).Find("element.color"));
        Assert.NotNull(InspectorModel.ForModule(sources).Find("color.accentStart"));
    }

    [Fact]
    public void ReglagesDeLaCarte_SeulementAuNiveauDuModule()
    {
        var sources = Make("cpu");
        var module = InspectorModel.ForModule(sources);
        foreach (var key in new[] { "card.image", "card.image.opacity", "card.image.dim" }) Assert.NotNull(module.Find(key));
        Assert.Null(InspectorModel.ForGlobal(sources).Find("card.image"));
        foreach (var key in new[] { "element.hidden", "element.scale", "text.size", "text.custom", "text.uppercase", "button.glyph" })
        {
            Assert.Null(module.Find(key));
            Assert.Null(InspectorModel.ForGlobal(sources).Find(key));
        }
        // Aucun élément ne propose l'image de fond ni son voile.
        foreach (var (id, key) in new[] { ("media", "disc"), ("cpu", "ring"), ("cpu", "text:name"), ("media", "progress") })
            Assert.DoesNotContain(Offered(id, key), k => k.StartsWith("card.image", StringComparison.Ordinal));
    }

    [Fact]
    public void Catalogue_AucunePropriete_Orpheline()
    {
        // Toute propriété du catalogue est proposée quelque part (thème, carte, un type d'élément ou le module qui la porte), sauf celles
        // réservées, listées ici : une propriété que l'inspecteur ne montre nulle part n'a aucun effet.
        var offered = new HashSet<string>(StringComparer.Ordinal);
        var modules = StyleCatalog.All.Select(p => p.Module).Where(m => m is not null).Distinct().Cast<string>().ToList();
        modules.Add("cpu");
        foreach (var id in modules)
        {
            var sources = Make(id);
            foreach (var p in InspectorModel.ForModule(sources).Properties) offered.Add(p.Key);
            foreach (var (module, key) in new[] { (id, "ring"), (id, "graph"), (id, "list"), (id, "text:name"), (id, "name"), (id, "button:next"), (id, "progress"), (id, "disc"), (id, "spectrum"), (id, "icon") })
                foreach (var p in InspectorModel.ForElement(Make(module), key).Properties) offered.Add(p.Key);
        }
        foreach (var p in InspectorModel.ForGlobal(Make("cpu")).Properties) offered.Add(p.Key);
        foreach (var type in new[] { "Ring", "Bar", "Graph", "Value", "Big", "Header", "Text" })
            foreach (var p in InspectorModel.ForElement(Make("cpu", new BuilderBlock { Id = "b1", Type = type }), "block:b1").Properties) offered.Add(p.Key);

        var orphans = StyleCatalog.All.Select(p => p.Key).Where(k => !offered.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        // Étape 5 : les clés deck.*, alert.*, dock.*, search.* et console.* ne sont plus « réservées », l'inspecteur les gère toutes.
        // Restent seulement card.image.tint (réservée) et text.relativeScale (lue dans les anciens fichiers, remplacée par la taille en points).
        var expected = orphans.Where(k => k is "card.image.tint" or "text.relativeScale").ToList();
        Assert.Empty(orphans.Except(expected));
        Assert.Contains("card.image.tint", orphans);
        foreach (var prefix in new[] { "deck.", "alert.", "dock.", "search.", "console." })
            Assert.DoesNotContain(orphans, k => k.StartsWith(prefix, StringComparison.Ordinal));
    }
}
