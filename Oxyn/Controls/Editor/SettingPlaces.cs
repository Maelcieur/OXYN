using Oxyn.Services.Styling;

namespace Oxyn.Controls.Editor;

/// <summary>Partie du widget réglée par une entrée fixe de l'éditeur (<see cref="All"/> : les écrans sans éditeur de widget, comme les alertes).</summary>
public enum ModuleScope { All, Card, Elements, Content }

/// <summary>
/// Place UNIQUE de chaque réglage dans l'éditeur de widget. Un réglage n'apparaît qu'à un endroit :
/// « Contenu » (ce que le widget affiche), « Carte » (fond, contour, ombre, taille), « Tous les éléments » (style commun) ou l'élément qui
/// le porte. Contient aussi les réglages qui n'ont de sens que si un autre est activé.
/// </summary>
public static class SettingPlaces
{
    // ---------- Options d'un module portées par un de ses éléments ----------

    private static readonly Dictionary<string, string> Owners = new(StringComparer.Ordinal)
    {
        ["visualizer.style"] = "spectrum", ["visualizer.bars"] = "spectrum", ["visualizer.sensitivity"] = "spectrum",
        ["volume.style"] = "list",
        ["temp.thickness"] = "graph", ["temp.fill"] = "graph", ["temp.min"] = "graph", ["temp.max"] = "graph",
        ["moon.style"] = "moon", ["moon.size"] = "moon", ["moon.halo"] = "moon", ["moon.haloSize"] = "moon", ["moon.haloOpacity"] = "moon", ["moon.animate"] = "moon",
        ["calendar.dayShape"] = "grid", ["calendar.dayFill"] = "grid", ["calendar.dots"] = "grid",
        ["weather.animate"] = "icon", ["weather.animateSmall"] = "icon", ["weather.hours"] = "hours",
        ["sun.animate"] = "arc",
        ["air.shape"] = "indicator", ["air.animate"] = "indicator", ["air.curveHours"] = "curve",
        ["clock.label"] = "label", ["clock.dateFormat"] = "date", ["clock.tileColor"] = "digits", ["clock.smooth"] = "secondHand",
    };

    /// <summary>Élément qui porte l'option (« moon.size » → le disque de la Lune) ; null : elle est dans « Contenu ».</summary>
    public static string? OwnerOf(string propertyKey)
        => propertyKey.StartsWith("sensorbars.", StringComparison.Ordinal) ? "bars" : Owners.GetValueOrDefault(propertyKey);

    // ---------- Éléments affichés ou masqués par une option du module ----------

    private static readonly Dictionary<(string Module, string Element), string> Flags = new()
    {
        [("moon", "phase")] = "moon.phase", [("moon", "riseset")] = "moon.riseSet", [("moon", "distance")] = "moon.distance",
        [("sun", "noon")] = "sun.noon", [("sun", "golden")] = "sun.golden", [("sun", "arc")] = "sun.arc",
        [("weather", "hours")] = "weather.hourly", [("weather", "updated")] = "weather.updated",
        [("airquality", "curve")] = "air.curve",
        [("clock", "date")] = "clock.date",
    };

    private static readonly Dictionary<string, string> ElementOfFlag = Flags.ToDictionary(f => f.Value, f => f.Key.Element, StringComparer.Ordinal);

    /// <summary>Option « afficher » qui double la case de cet élément dans la liste : la case la règle, elle n'est plus proposée ailleurs.</summary>
    public static string? FlagOf(string? moduleId, string elementKey) => moduleId is null ? null : Flags.GetValueOrDefault((moduleId, elementKey));

    /// <summary>Éléments d'un module qui ont une telle option (ils restent dans la liste même quand le widget ne les affiche pas).</summary>
    public static IEnumerable<string> FlaggedElements(string? moduleId) => Flags.Keys.Where(k => k.Module == moduleId).Select(k => k.Element);

    /// <summary>Élément concerné par une option d'un module : sa case à cocher ou ses réglages ; null si elle est dans une entrée fixe.</summary>
    public static string? ElementOf(string propertyKey) => ElementOfFlag.GetValueOrDefault(propertyKey) ?? OwnerOf(propertyKey);

    // ---------- Textes et boutons pas affichés pour l'instant ----------

    private static readonly Dictionary<(string Module, string Part), string> Holders = new()
    {
        [("media", "text:album")] = "track", [("media", "button:play")] = "controls", [("media", "button:pause")] = "controls",
        [("volumemixer", "button:muted")] = "list", [("volumemixer", "button:sound")] = "list",
        [("calendar", "text:weeknum")] = "grid", [("calendar", "text:event")] = "upcoming", [("calendar", "text:eventTime")] = "upcoming",
        [("weather", "text:day")] = "forecast", [("weather", "text:range")] = "forecast", [("weather", "text:rain")] = "forecast",
        [("weather", "text:hour")] = "hours", [("weather", "text:hourTemp")] = "hours",
        [("airquality", "text:aqi")] = "indicator", [("airquality", "text:pollutant")] = "pollutants", [("airquality", "text:curve")] = "curve",
    };

    /// <summary>Élément où ce texte ou ce bouton apparaîtra (« Heures » → « Heure par heure ») ; sert quand le widget ne l'affiche pas encore.</summary>
    public static string? HolderOf(string? moduleId, string partKey) => moduleId is null ? null : Holders.GetValueOrDefault((moduleId, partKey));

    /// <summary>Widget dont les textes dépendent du style choisi : ceux que le style n'a pas ne sont pas proposés.</summary>
    public static bool HasTextsPerStyle(string? moduleId) => moduleId == "clock";

    // ---------- Entrées fixes ----------

    /// <summary>Entrée fixe d'un réglage au niveau du widget. Une option portée par un élément absent du widget reste dans « Contenu ».</summary>
    public static ModuleScope ScopeOf(StyleProperty property)
    {
        var key = property.Key;
        if (property.Module == SurfaceStyles.Search || key.StartsWith("media.bg", StringComparison.Ordinal)) return ModuleScope.Card;
        if (property.Module is not null) return ModuleScope.Content;
        if (key.StartsWith("card.zones.", StringComparison.Ordinal)) return ModuleScope.Elements;
        return key.StartsWith("card.", StringComparison.Ordinal) || key.StartsWith("effect.shadow.", StringComparison.Ordinal)
               || key is "anim.entrance" or "anim.hover" or "anim.idle" ? ModuleScope.Card : ModuleScope.Elements;
    }

    // ---------- Doublons : jamais proposés, sauf s'ils ont déjà une valeur (pour pouvoir l'effacer) ----------

    /// <summary>Réglages sans objet : les couleurs CPU / GPU des températures sont celles de chaque courbe (Contenu › Courbes).</summary>
    public static bool IsRetired(string key) => key is "temp.cpuColor" or "temp.gpuColor";

    /// <summary>
    /// Vrai si un autre réglage de la même sélection fait déjà la même chose : « en segments » (Style de la jauge › Segments), l'épaisseur,
    /// le maximum et la surface du graphe des températures (il a les siens).
    /// </summary>
    public static bool IsDuplicate(string key, string? moduleId)
        => key == "gauge.segmented" || moduleId == "temperatures" && key is "gauge.thickness" or "gauge.max" or "temp.fill";

    // ---------- Réglages qui dépendent d'un autre ----------

    private static readonly Dictionary<string, (string Parent, Func<object, bool> Needed)> Parents = new(StringComparer.Ordinal)
    {
        ["card.color2"] = ("card.gradient", On), ["card.gradientAngle"] = ("card.gradient", On),
        ["card.border.color"] = ("card.border.style", v => v is "Solid"),
        ["card.image.opacity"] = ("card.image", Filled), ["card.image.dim"] = ("card.image", Filled),
        ["card.zones.color"] = ("card.zones.show", On), ["card.zones.opacity"] = ("card.zones.show", On),
        ["effect.shadow.color"] = ("effect.shadow.enabled", On), ["effect.shadow.size"] = ("effect.shadow.enabled", On), ["effect.shadow.opacity"] = ("effect.shadow.enabled", On),
        ["effect.haloIntensity"] = ("effect.halo", On),
        ["gauge.ticks.style"] = ("gauge.ticks.show", On),
        ["graph.fillOpacity"] = ("graph.fill", On),
        ["anim.speed"] = ("anim.enabled", On), ["anim.easing"] = ("anim.enabled", On), ["anim.fill"] = ("anim.enabled", On),
        ["media.bg.blur"] = ("media.bg", v => v is not "None"), ["media.bg.style"] = ("media.bg", v => v is "Animated"), ["media.bg.duration"] = ("media.bg", v => v is "Animated"),
        ["media.bg.zoom"] = ("media.bg.style", v => v is "KenBurns" or "Zoom"), ["media.bg.pan"] = ("media.bg.style", v => v is "KenBurns" or "Pan"),
        ["weather.windDirection"] = ("weather.wind", On), ["weather.windUnit"] = ("weather.wind", On), ["weather.animateSmall"] = ("weather.animate", On),
        ["moon.haloSize"] = ("moon.halo", On), ["moon.haloOpacity"] = ("moon.halo", On),
        ["sensorbars.segments"] = ("sensorbars.style", v => v is "Segments"),
        ["sensorbars.alertPercent"] = ("sensorbars.alert", On), ["sensorbars.alertColor"] = ("sensorbars.alert", On),
        ["alert.accent"] = ("alert.autoAccent", v => v is false),
        ["deck.apps.bg.color"] = ("deck.apps.bg.enabled", On), ["deck.apps.bg.opacity"] = ("deck.apps.bg.enabled", On),
        ["deck.tile.nameFont"] = ("deck.tile.names", On), ["deck.tile.nameSize"] = ("deck.tile.names", On), ["deck.tile.nameColor"] = ("deck.tile.names", On),
    };

    private static bool On(object value) => value is true;
    private static bool Filled(object value) => value is string { Length: > 0 };

    /// <summary>Réglage dont dépend <paramref name="key"/> (« Ombre portée » pour la taille de l'ombre), ou null.</summary>
    public static string? ParentOf(string key) => Parents.TryGetValue(key, out var p) ? p.Parent : null;

    /// <summary>Vrai si le réglage a un effet, d'après les valeurs lues par <paramref name="valueOf"/> (null : réglage absent de la sélection).</summary>
    public static bool IsRelevant(string key, Func<string, object?> valueOf)
        => !Parents.TryGetValue(key, out var p) || valueOf(p.Parent) is not { } value || p.Needed(value) && IsRelevant(p.Parent, valueOf);
}
