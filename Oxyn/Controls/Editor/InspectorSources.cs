using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Tout ce que l'éditeur lit et écrit pour un widget : le thème global, l'apparence du module (et celle du bureau pour un module de la
/// Switch), les réglages propres à certains modules (hors cascade) et la taille d'origine des textes. Pur : aucun contrôle WPF.
/// </summary>
public sealed class InspectorSources
{
    /// <summary>Thème global (<c>AppConfig.Style</c>, complet).</summary>
    public required StyleValues Theme { get; init; }

    /// <summary>Apparence du module édité ; null pour l'édition du seul thème global.</summary>
    public ModuleAppearance? Module { get; init; }

    /// <summary>Module du bureau correspondant, pour un module de la Switch : s'il suit le bureau, ses styles viennent de lui.</summary>
    public ModuleAppearance? Desktop { get; init; }

    /// <summary>Identifiant du module (« cpu », « media »…), pour les réglages propres et la table des types d'éléments.</summary>
    public string? ModuleId { get; init; }

    /// <summary>Horloge à cases, courbes de températures (globaux : bureau et Switch).</summary>
    public ExtraWidgetSettings? Extra { get; init; }

    /// <summary>Barres de capteurs.</summary>
    public SensorBarsSettings? SensorBars { get; init; }

    /// <summary>Barre de recherche.</summary>
    public SearchBarSettings? Search { get; init; }

    /// <summary>Configuration complète : réglages du dock qui ne sont pas des styles (opacités, orientation, icônes, animation).</summary>
    public AppConfig? Config { get; init; }

    /// <summary>Réglages de la Switch : l'apparence de la page affichée (tuiles, fond, horloge) et celle de la Switch entière.</summary>
    public Oxyn.Deck.DeckSettings? Deck { get; init; }

    /// <summary>Mode console : couleurs propres qui surchargent le thème console choisi.</summary>
    public ConsoleSettings? Console { get; init; }

    /// <summary>Appelé quand une valeur de la Switch change et que l'écran doit être redessiné (tuiles, fond).</summary>
    public Action? DeckChanged { get; init; }

    /// <summary>
    /// Taille d'origine (lue dans le XAML au premier affichage) d'un texte, EN DIP (pixels WPF), par clé « text:… » ; null si inconnue.
    /// Sert à afficher la taille réelle en points (× 0,75) quand le texte n'a pas de taille propre (§7.3). <see cref="TextSizeProbe"/> la lit
    /// sur l'élément <c>TextPart</c> de l'aperçu.
    /// </summary>
    public Func<string, double?>? BaseTextSize { get; init; }

    /// <summary>Couleur et police d'un texte telles qu'on les voit dans l'aperçu, par clé « text:… » (null si inconnues).</summary>
    public Func<string, (string? Color, string? Font)>? TextLook { get; init; }

    /// <summary>Carte affichée dans l'aperçu : complète le relevé des éléments (lignes d'une liste, prévisions…).</summary>
    public Func<System.Windows.DependencyObject?>? LiveCard { get; init; }

    /// <summary>
    /// Familles d'éléments du widget (jauge, barre, courbe, bouton…) : posées par l'appelant (widget connu), sinon relevées en construisant
    /// le widget (<see cref="WidgetFamilies.ForModule"/>, refait quand l'apparence qui change sa structure change) et complétées par les blocs
    /// ajoutés. Null : inconnues, l'inspecteur propose tout.
    /// </summary>
    public WidgetFamilies? Families { get; init; }

    private WidgetFamilies? _scanned;
    private string? _scanSignature;

    public WidgetFamilies? ResolveFamilies()
    {
        if (ModuleId is null || SurfaceStyles.IsSurface(ModuleId)) return null;
        var baseFamilies = Families;
        if (baseFamilies is null)
        {
            var m = Module;
            var signature = string.Join('|', ModuleId, m?.MediaLayout, m?.MediaProgress, m?.DiskStyle, m?.VolumeStyle, m?.VisualizerStyle,
                Extra?.ClockStyle, Extra?.AirShape, Extra?.WeatherHourly, Extra?.CalendarUpcoming);
            if (signature != _scanSignature)
            {
                _scanned = WidgetFamilies.ForModule(ModuleId, m, Extra);
                _scanSignature = signature;
            }
            baseFamilies = _scanned;
        }
        if (baseFamilies is not null && LiveCard?.Invoke() is { } card) baseFamilies = baseFamilies.With(WidgetFamilies.Scan(card).WithKinds(ModuleId, Module));
        return baseFamilies?.WithBlocks(Module?.Design?.Blocks);
    }

    public StyleResolver Resolver => new(Theme);

    /// <summary>Module qui détient les styles (celui du bureau si le module de la Switch le suit).</summary>
    public ModuleAppearance? StyleOwner => StyleResolver.Source(Module, Desktop);
}

/// <summary>Type d'un élément d'un module, déduit de sa clé (voir <see cref="StyleTarget"/> : Jauge, Barre, Courbe, Liste, Texte, Bouton, Image…).</summary>
public static class ElementKinds
{
    /// <summary>Clés d'éléments déplaçables communes à plusieurs modules.</summary>
    private static readonly Dictionary<string, StyleTarget> Common = new(StringComparer.Ordinal)
    {
        ["ring"] = StyleTarget.Jauge,
        ["graph"] = StyleTarget.Courbe,
        ["list"] = StyleTarget.Liste,
        ["controls"] = StyleTarget.Bouton,
        ["progress"] = StyleTarget.Barre,
        ["disc"] = StyleTarget.Image,
        ["spectrum"] = StyleTarget.Specifique,
        ["title"] = StyleTarget.Texte, ["name"] = StyleTarget.Texte, ["value"] = StyleTarget.Texte, ["temp"] = StyleTarget.Texte,
        ["total"] = StyleTarget.Texte, ["status"] = StyleTarget.Texte, ["track"] = StyleTarget.Texte, ["tiles"] = StyleTarget.Texte,
        ["rates"] = StyleTarget.Texte, ["session"] = StyleTarget.Texte, ["usageToday"] = StyleTarget.Texte, ["lifetime"] = StyleTarget.Texte,
        ["projection"] = StyleTarget.Texte, ["details"] = StyleTarget.Texte, ["clock"] = StyleTarget.Texte, ["fps"] = StyleTarget.Texte,
        ["gpuClock"] = StyleTarget.Texte, ["memClock"] = StyleTarget.Texte, ["vram"] = StyleTarget.Texte, ["week"] = StyleTarget.Texte,
        ["ping"] = StyleTarget.Texte, ["link"] = StyleTarget.Texte, ["ip"] = StyleTarget.Texte,
        ["digits"] = StyleTarget.Texte, ["time"] = StyleTarget.Texte, ["seconds"] = StyleTarget.Texte, ["period"] = StyleTarget.Texte,
        ["date"] = StyleTarget.Texte, ["label"] = StyleTarget.Texte, ["legend"] = StyleTarget.Texte,
        ["desc"] = StyleTarget.Texte, ["info"] = StyleTarget.Texte, ["updated"] = StyleTarget.Texte,
        ["icon"] = StyleTarget.Specifique, ["hours"] = StyleTarget.Specifique, ["forecast"] = StyleTarget.Specifique,
        ["month"] = StyleTarget.Texte, ["nav"] = StyleTarget.Specifique, ["weekdays"] = StyleTarget.Specifique,
        ["grid"] = StyleTarget.Specifique, ["upcoming"] = StyleTarget.Specifique,
    };

    /// <summary>Table par module : ce qui diffère de <see cref="Common"/> (une clé absente prend le type commun).</summary>
    private static readonly Dictionary<string, Dictionary<string, StyleTarget>> ByModule = new(StringComparer.Ordinal)
    {
        ["media"] = new() { ["progress"] = StyleTarget.Barre, ["controls"] = StyleTarget.Bouton, ["disc"] = StyleTarget.Image },
        ["volumemixer"] = new() { ["list"] = StyleTarget.Liste },
        ["audio"] = new() { ["list"] = StyleTarget.Liste },
        ["disk"] = new() { ["list"] = StyleTarget.Liste },
        ["visualizer"] = new() { ["spectrum"] = StyleTarget.Specifique },
        ["temperatures"] = new() { ["graph"] = StyleTarget.Courbe },
        ["network"] = new() { ["graph"] = StyleTarget.Courbe, ["rates"] = StyleTarget.Texte },
    };

    /// <summary>
    /// Type de l'élément : « text:… » est un texte, « button:… » un bouton, « block:Id » dépend de la forme du bloc (anneau, barre, courbe,
    /// sinon texte), « drive:X » est une jauge ; le reste vient de la table du module puis de la table commune (inconnu : spécifique).
    /// </summary>
    public static StyleTarget Of(string? moduleId, string elementKey, ModuleAppearance? module = null)
    {
        if (elementKey.StartsWith("text:", StringComparison.Ordinal)) return StyleTarget.Texte;
        if (elementKey.StartsWith("button:", StringComparison.Ordinal)) return StyleTarget.Bouton;
        if (elementKey.StartsWith("block:", StringComparison.Ordinal))
            return BlockOf(module, elementKey) is { } block ? OfBlock(block.Type) : StyleTarget.Specifique;
        if (elementKey.StartsWith("drive:", StringComparison.Ordinal)) return StyleTarget.Jauge;
        // Ligne d'une liste (« list#identifiant ») : même type que la liste.
        var key = elementKey.Contains('#') ? elementKey[..elementKey.IndexOf('#')] : elementKey;
        if (moduleId is not null && ByModule.TryGetValue(moduleId, out var own) && own.TryGetValue(key, out var kind)) return kind;
        return Common.GetValueOrDefault(key, StyleTarget.Specifique);
    }

    /// <summary>Type d'un bloc ajouté selon sa forme : anneau → jauge, barre, courbe ; les autres formes sont des textes.</summary>
    public static StyleTarget OfBlock(string blockType) => blockType switch
    {
        "Ring" => StyleTarget.Jauge,
        "Bar" => StyleTarget.Barre,
        "Graph" => StyleTarget.Courbe,
        "Action" => StyleTarget.Bouton,
        "Widget" => StyleTarget.Specifique,
        _ => StyleTarget.Texte
    };

    public static BuilderBlock? BlockOf(ModuleAppearance? module, string elementKey)
        => elementKey.StartsWith("block:", StringComparison.Ordinal) && module?.Design?.Blocks is { } blocks
            ? blocks.FirstOrDefault(b => b.Id == elementKey[6..])
            : null;

    /// <summary>Nom du type pour le titre de l'inspecteur.</summary>
    public static string LabelOf(StyleTarget kind) => kind switch
    {
        StyleTarget.Carte => "Carte",
        StyleTarget.Jauge => "Jauge",
        StyleTarget.Barre => "Barre",
        StyleTarget.Courbe => "Courbe",
        StyleTarget.Liste => "Liste",
        StyleTarget.Texte => "Texte",
        StyleTarget.Bouton => "Bouton",
        StyleTarget.Image => "Image",
        _ => "Élément"
    };
}
