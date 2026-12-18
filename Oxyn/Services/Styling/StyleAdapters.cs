using System.ComponentModel;

namespace Oxyn.Services.Styling;

/// <summary>
/// Adaptateurs entre la cascade de styles et les objets que lisent les contrôles et les Paramètres actuels
/// (<see cref="ThemeSettings"/>, styles de texte, de bouton et d'élément).
/// </summary>
public static class StyleAdapters
{
    /// <summary>Lien entre une propriété de <see cref="ThemeSettings"/> et une propriété du catalogue.</summary>
    public sealed record ThemeLink(string Property, string Key, Func<ThemeSettings, object> Get, Action<ThemeSettings, object> Set)
    {
        public StyleProperty Catalog => StyleCatalog.Get(Key);
        public StyleGroup Group => Catalog.Group;
    }

    private static ThemeLink Str(string property, string key, Func<ThemeSettings, string> get, Action<ThemeSettings, string> set)
        => new(property, key, t => get(t), (t, v) => set(t, (string)v));

    private static ThemeLink Num(string property, string key, Func<ThemeSettings, double> get, Action<ThemeSettings, double> set)
        => new(property, key, t => get(t), (t, v) => set(t, (double)v));

    private static ThemeLink Flag(string property, string key, Func<ThemeSettings, bool> get, Action<ThemeSettings, bool> set)
        => new(property, key, t => get(t), (t, v) => set(t, (bool)v));

    /// <summary>Les 38 réglages d'un thème et leur clé au catalogue.</summary>
    public static readonly IReadOnlyList<ThemeLink> ThemeLinks = new[]
    {
        Str(nameof(ThemeSettings.GaugeStartColor), "color.accentStart", t => t.GaugeStartColor, (t, v) => t.GaugeStartColor = v),
        Str(nameof(ThemeSettings.GaugeEndColor), "color.accentEnd", t => t.GaugeEndColor, (t, v) => t.GaugeEndColor = v),
        Str(nameof(ThemeSettings.TextColor), "color.text", t => t.TextColor, (t, v) => t.TextColor = v),
        Str(nameof(ThemeSettings.SubTextColor), "color.subText", t => t.SubTextColor, (t, v) => t.SubTextColor = v),
        Str(nameof(ThemeSettings.ButtonColor), "color.button", t => t.ButtonColor, (t, v) => t.ButtonColor = v),
        Str(nameof(ThemeSettings.TextFont), "text.font", t => t.TextFont, (t, v) => t.TextFont = v),
        Str(nameof(ThemeSettings.NumberFont), "text.numberFont", t => t.NumberFont, (t, v) => t.NumberFont = v),
        Num(nameof(ThemeSettings.FontScale), "text.scale", t => t.FontScale, (t, v) => t.FontScale = v),

        Flag(nameof(ThemeSettings.ShowTiles), "card.zones.show", t => t.ShowTiles, (t, v) => t.ShowTiles = v),
        Str(nameof(ThemeSettings.TileColor), "card.zones.color", t => t.TileColor, (t, v) => t.TileColor = v),
        Num(nameof(ThemeSettings.TileOpacity), "card.zones.opacity", t => t.TileOpacity, (t, v) => t.TileOpacity = v),
        Str(nameof(ThemeSettings.PanelColor), "card.color", t => t.PanelColor, (t, v) => t.PanelColor = v),
        Str(nameof(ThemeSettings.BorderColor), "card.border.color", t => t.BorderColor, (t, v) => t.BorderColor = v),
        Num(nameof(ThemeSettings.PanelOpacity), "card.opacity", t => t.PanelOpacity, (t, v) => t.PanelOpacity = v),
        Num(nameof(ThemeSettings.BorderOpacity), "card.border.opacity", t => t.BorderOpacity, (t, v) => t.BorderOpacity = v),
        Num(nameof(ThemeSettings.CornerRadius), "card.cornerRadius", t => t.CornerRadius, (t, v) => t.CornerRadius = v),
        Flag(nameof(ThemeSettings.PanelGradient), "card.gradient", t => t.PanelGradient, (t, v) => t.PanelGradient = v),
        Str(nameof(ThemeSettings.PanelColor2), "card.color2", t => t.PanelColor2, (t, v) => t.PanelColor2 = v),
        Num(nameof(ThemeSettings.PanelGradientAngle), "card.gradientAngle", t => t.PanelGradientAngle, (t, v) => t.PanelGradientAngle = v),
        Num(nameof(ThemeSettings.BorderThickness), "card.border.thickness", t => t.BorderThickness, (t, v) => t.BorderThickness = v),
        Str(nameof(ThemeSettings.BorderStyle), "card.border.style", t => t.BorderStyle, (t, v) => t.BorderStyle = v),
        Flag(nameof(ThemeSettings.ShadowEnabled), "effect.shadow.enabled", t => t.ShadowEnabled, (t, v) => t.ShadowEnabled = v),
        Str(nameof(ThemeSettings.ShadowColor), "effect.shadow.color", t => t.ShadowColor, (t, v) => t.ShadowColor = v),
        Num(nameof(ThemeSettings.ShadowSize), "effect.shadow.size", t => t.ShadowSize, (t, v) => t.ShadowSize = v),
        Num(nameof(ThemeSettings.ShadowOpacity), "effect.shadow.opacity", t => t.ShadowOpacity, (t, v) => t.ShadowOpacity = v),

        Str(nameof(ThemeSettings.GaugeShape), "gauge.shape", t => t.GaugeShape, (t, v) => t.GaugeShape = v),
        Str(nameof(ThemeSettings.GaugeStyle), "gauge.style", t => t.GaugeStyle, (t, v) => t.GaugeStyle = v),
        Num(nameof(ThemeSettings.GaugeThickness), "gauge.thickness", t => t.GaugeThickness, (t, v) => t.GaugeThickness = v),
        Flag(nameof(ThemeSettings.ShowTicks), "gauge.ticks.show", t => t.ShowTicks, (t, v) => t.ShowTicks = v),
        Str(nameof(ThemeSettings.TickStyle), "gauge.ticks.style", t => t.TickStyle, (t, v) => t.TickStyle = v),
        Flag(nameof(ThemeSettings.Glow), "effect.glow", t => t.Glow, (t, v) => t.Glow = v),

        Flag(nameof(ThemeSettings.AnimationsEnabled), "anim.enabled", t => t.AnimationsEnabled, (t, v) => t.AnimationsEnabled = v),
        Num(nameof(ThemeSettings.AnimationSpeed), "anim.speed", t => t.AnimationSpeed, (t, v) => t.AnimationSpeed = v),
        Str(nameof(ThemeSettings.AnimationEasing), "anim.easing", t => t.AnimationEasing, (t, v) => t.AnimationEasing = v),
        Flag(nameof(ThemeSettings.IntroAnimation), "anim.fill", t => t.IntroAnimation, (t, v) => t.IntroAnimation = v),
        Str(nameof(ThemeSettings.EntranceStyle), "anim.entrance", t => t.EntranceStyle, (t, v) => t.EntranceStyle = v),
        Str(nameof(ThemeSettings.HoverEffect), "anim.hover", t => t.HoverEffect, (t, v) => t.HoverEffect = v),
        Str(nameof(ThemeSettings.IdleEffect), "anim.idle", t => t.IdleEffect, (t, v) => t.IdleEffect = v),
    };

    private static readonly Dictionary<string, ThemeLink> LinkByProperty = ThemeLinks.ToDictionary(l => l.Property);
    private static readonly Dictionary<string, ThemeLink> LinkByKey = ThemeLinks.ToDictionary(l => l.Key);

    public static ThemeLink? LinkOfProperty(string? property) => property is not null ? LinkByProperty.GetValueOrDefault(property) : null;

    public static ThemeLink? LinkOfKey(string key) => LinkByKey.GetValueOrDefault(key);

    /// <summary>Clés du catalogue qui appartiennent à un des 4 anciens groupes.</summary>
    public static IEnumerable<string> GroupKeys(StyleGroup group) => ThemeLinks.Where(l => l.Group == group).Select(l => l.Key);

    // ---------- Thème complet <-> style ----------

    /// <summary>Style complet (toutes les clés du thème présentes) tel que le décrit <paramref name="theme"/>.</summary>
    public static StyleValues ToStyle(ThemeSettings theme)
    {
        var style = new StyleValues();
        WriteTo(theme, style);
        return style;
    }

    /// <summary>Style complet aux valeurs par défaut du catalogue (un thème neuf).</summary>
    public static StyleValues CreateDefault() => ToStyle(new ThemeSettings());

    /// <summary>Écrit toutes les valeurs de <paramref name="theme"/> dans <paramref name="style"/>.</summary>
    public static void WriteTo(ThemeSettings theme, StyleValues style)
    {
        foreach (var link in ThemeLinks) style.Set(link.Key, link.Get(theme));
    }

    /// <summary>Ajoute à <paramref name="style"/> les clés du thème absentes, avec leur défaut. Vrai si quelque chose a été ajouté.</summary>
    public static bool EnsureComplete(StyleValues style)
    {
        var changed = false;
        foreach (var link in ThemeLinks)
        {
            if (link.Catalog.TryAccept(style.GetRaw(link.Key), out _)) continue;
            style.Set(link.Key, link.Catalog.Default);
            changed = true;
        }
        return changed;
    }

    /// <summary>Thème construit depuis un style complet (une clé absente ou invalide prend son défaut ; les nombres sont bornés par le catalogue).</summary>
    public static ThemeSettings ToTheme(StyleValues style)
    {
        var theme = new ThemeSettings();
        foreach (var link in ThemeLinks)
            link.Set(theme, Read(style, link.Catalog));
        return theme;
    }

    private static object Read(StyleValues style, StyleProperty property)
        => property.TryAccept(style.GetRaw(property.Key), out var value) ? value : property.Default;

    /// <summary>
    /// Thème effectif d'un module : le thème global dont chaque valeur présente dans le style du module est remplacée.
    /// Renvoie <paramref name="global"/> lui-même quand le module ne modifie rien.
    /// </summary>
    public static ThemeSettings Overlay(ThemeSettings global, StyleValues? moduleStyle)
    {
        if (moduleStyle is null || moduleStyle.Count == 0 || !ThemeLinks.Any(l => moduleStyle.Has(l.Key))) return global;
        var effective = global.Clone();
        foreach (var link in ThemeLinks)
            if (link.Catalog.TryAccept(moduleStyle.GetRaw(link.Key), out var value))
                link.Set(effective, value);
        return effective;
    }

    // ---------- Éléments : clés et lecture ----------

    /// <summary>Clé d'un texte (TextPart.Key) dans <c>ElementStyles</c> : préfixée pour ne pas se confondre avec un élément déplaçable de même nom.</summary>
    public static string TextKey(string partKey) => "text:" + partKey;

    /// <summary>Clé d'un bouton (ButtonPart.Key) dans <c>ElementStyles</c>.</summary>
    public static string ButtonKey(string partKey) => "button:" + partKey;

    /// <summary>Rendu voulu d'un texte de module (seulement ce qui est propre au texte : le reste vient du thème).</summary>
    public readonly record struct TextLook(bool Hidden, string? Font, string? Color, string? CustomText, double RelativeScale, double AbsoluteSize)
    {
        public static readonly TextLook None = new(false, null, null, null, 1, 0);
    }

    public static TextLook TextLookOf(ModuleAppearance? module, string partKey)
    {
        if (module is null || !module.ElementStyles.TryGetValue(TextKey(partKey), out var s) || s is null) return TextLook.None;
        return new TextLook(
            s.GetBool("element.hidden") == true,
            Clean(s.GetString("text.font")),
            Clean(s.GetString("color.text")) ?? Clean(s.GetString("element.color")),
            Clean(s.GetString("text.custom")),
            Number(s, "text.relativeScale"),
            Number(s, "text.size"));
    }

    /// <summary>Rendu voulu d'un bouton de module : tout est vide par défaut, le bouton garde alors son rendu d'origine.</summary>
    /// <param name="AccentStart">Dégradé d'accent propre au bouton (le disque et les icônes « Néon » le prennent) ; null = celui de l'élément ou du thème.</param>
    /// <param name="Theme">Thème du module surchargé par les valeurs du bouton (null si le bouton n'en change aucune).</param>
    /// <param name="Own">Valeurs propres du bouton qui concernent le thème (police, couleurs, zones, animations), null s'il n'y en a pas.</param>
    public readonly record struct ButtonLook(bool Hidden, string? Glyph, string? Background, string? Foreground, string? HoverBackground,
        string? AccentStart = null, string? AccentEnd = null, ThemeSettings? Theme = null, StyleValues? Own = null)
    {
        public static readonly ButtonLook None = default;
        public bool IsDefault => !Hidden && Glyph is null && Background is null && Foreground is null && HoverBackground is null
            && AccentStart is null && AccentEnd is null && Own is null;
    }

    /// <param name="moduleTheme">Thème effectif du module : les valeurs de thème propres au bouton le surchargent (voir <see cref="ButtonLook.Theme"/>).</param>
    public static ButtonLook ButtonLookOf(ModuleAppearance? module, string partKey, ThemeSettings? moduleTheme = null)
    {
        if (module is null || !module.ElementStyles.TryGetValue(ButtonKey(partKey), out var s) || s is null) return ButtonLook.None;
        var own = s.HasAny(ButtonResourceKeys) ? s : null;
        return new ButtonLook(
            s.GetBool("element.hidden") == true,
            Clean(s.GetString("button.glyph")),
            Clean(s.GetString("color.button")),
            Clean(s.GetString("button.textColor")),
            Clean(s.GetString("button.hoverColor")),
            Clean(s.GetString("color.accentStart")) ?? Clean(s.GetString("element.color")),
            Clean(s.GetString("color.accentEnd")) ?? Clean(s.GetString("element.color")),
            own is not null && moduleTheme is not null ? Overlay(moduleTheme, s) : null,
            own);
    }

    /// <summary>
    /// Rendu voulu d'un élément déplaçable : taille, masquage, dégradé d'accent et forme de jauge propres, plus les valeurs de style
    /// que les contrôles qu'il contient lisent par leurs ressources (voir <see cref="ThemeService.ApplyElementStyle"/>).
    /// </summary>
    /// <param name="Theme">Thème du module surchargé par les valeurs de l'élément (null si l'élément n'en change aucune).</param>
    /// <param name="Own">Valeurs propres de l'élément qui concernent le rendu des contrôles (jauge, courbe, texte, zones, animations), null s'il n'y en a pas.</param>
    public readonly record struct ElementLook(double Scale, bool Hidden, string? AccentStart, string? AccentEnd, double? GaugeSweep,
        ThemeSettings? Theme = null, StyleValues? Own = null)
    {
        public static readonly ElementLook None = new(1, false, null, null, null);
    }

    public static ElementLook ElementLookOf(ModuleAppearance? module, string key, ThemeSettings? moduleTheme = null)
    {
        if (module is null || !module.ElementStyles.TryGetValue(key, out var s) || s is null) return ElementLook.None;
        var scale = s.GetNumber("element.scale");
        var own = ThemeOverrides(s) ? s : null;
        return new ElementLook(
            scale is { } v && double.IsFinite(v) ? v : 1,
            s.GetBool("element.hidden") == true,
            Clean(s.GetString("color.accentStart")) ?? Clean(s.GetString("element.color")),
            Clean(s.GetString("color.accentEnd")) ?? Clean(s.GetString("element.color")),
            SweepOf(s.GetString("gauge.shape")),
            own is not null && moduleTheme is not null ? Overlay(moduleTheme, s) : null,
            own);
    }

    /// <summary>Valeurs de style propres à un élément (texte, bouton, déplaçable) du module qui fait foi, ou null s'il n'en a pas.</summary>
    public static StyleValues? ElementOwn(ModuleAppearance? module, string key)
        => module is not null && module.ElementStyles.TryGetValue(key, out var s) && s is not null && ThemeOverrides(s) ? s : null;

    /// <summary>
    /// Clés de style qui se lisent par les ressources des contrôles (hors dégradé d'accent et forme de jauge, traités à part) :
    /// thème (police, couleurs, zones, jauges, animations) et réglages de jauge, de courbe et de texte hors thème.
    /// </summary>
    public static readonly IReadOnlySet<string> ResourceKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "color.text", "color.subText", "text.font", "text.numberFont", "color.button",
        "card.zones.show", "card.zones.color", "card.zones.opacity",
        "gauge.thickness", "gauge.style", "gauge.ticks.show", "gauge.ticks.style", "effect.glow",
        "anim.enabled", "anim.speed", "anim.easing", "anim.fill",
        "gauge.max", "gauge.segmented", "graph.fill", "graph.seconds", "graph.smoothing", "graph.fillOpacity",
    };

    /// <summary>Pour un bouton, « color.button » est son fond propre (<see cref="ButtonLook.Background"/>) : il n'est pas relu par les ressources.</summary>
    private static readonly string[] ButtonResourceKeys = ResourceKeys.Where(k => k != "color.button").ToArray();

    private static bool ThemeOverrides(StyleValues s) => s.HasAny(ResourceKeys);

    /// <summary>Angle d'une forme de jauge : 270 (Arc), 360 (Full), 180 (Half) ; null pour « comme à l'origine » ou une valeur inconnue.</summary>
    public static double? SweepOf(string? shape) => shape switch { "Arc" => 270.0, "Full" => 360.0, "Half" => 180.0, _ => null };

    public static string? ShapeOf(double sweep) => sweep >= 350 ? "Full" : sweep <= 200 ? "Half" : "Arc";

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static double Number(StyleValues s, string key)
    {
        var property = StyleCatalog.Get(key);
        return property.TryNormalize(s.GetRaw(key), out var v) ? (double)v : (double)property.Default;
    }

    // ---------- Liaison d'un ThemeSettings à un StyleValues ----------

    /// <summary>
    /// Garde un <see cref="ThemeSettings"/> et un <see cref="StyleValues"/> synchronisés dans les deux sens : modifier le thème écrit dans le style,
    /// modifier le style met le thème à jour. Pour les Paramètres actuels, qui lient leurs champs à un ThemeSettings.
    /// </summary>
    public sealed class ThemeBridge
    {
        private readonly StyleValues _style;
        private readonly Func<ThemeSettings?>? _fallback;
        private bool _busy;

        public ThemeSettings Theme { get; private set; }

        /// <param name="style">Style écrit par le thème.</param>
        /// <param name="fallback">Thème qui fournit les valeurs absentes du style (thème global pour un module) ; null : défauts du catalogue.</param>
        /// <param name="adopt">Thème existant à utiliser (ses valeurs sont écrites dans le style) ; sinon un thème est construit depuis le style.</param>
        public ThemeBridge(StyleValues style, Func<ThemeSettings?>? fallback = null, ThemeSettings? adopt = null)
        {
            _style = style;
            _fallback = fallback;
            Theme = adopt ?? Build();
            if (adopt is not null) WriteBack(null);
            Theme.PropertyChanged += OnThemeChanged;
            style.PropertyChanged += OnStyleChanged;
        }

        /// <summary>Remplace le thème lié (ses valeurs sont écrites dans le style).</summary>
        public void Adopt(ThemeSettings theme)
        {
            if (ReferenceEquals(theme, Theme)) return;
            Theme.PropertyChanged -= OnThemeChanged;
            Theme = theme;
            Theme.PropertyChanged += OnThemeChanged;
            WriteBack(null);
        }

        /// <summary>Relit toutes les valeurs depuis le style (et le thème de repli).</summary>
        public void Refresh() => ReadAll();

        private ThemeSettings Build()
        {
            var theme = _fallback?.Invoke()?.Clone() ?? new ThemeSettings();
            foreach (var link in ThemeLinks)
                if (link.Catalog.TryAccept(_style.GetRaw(link.Key), out var value)) link.Set(theme, value);
            return theme;
        }

        private void ReadAll()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var fallback = _fallback?.Invoke();
                foreach (var link in ThemeLinks)
                {
                    object value = link.Catalog.TryAccept(_style.GetRaw(link.Key), out var own) ? own
                        : fallback is not null ? link.Get(fallback) : link.Catalog.Default;
                    if (!Equals(link.Get(Theme), value)) link.Set(Theme, value);
                }
            }
            finally { _busy = false; }
        }

        private void WriteBack(string? property)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                if (property is null) { foreach (var link in ThemeLinks) _style.Set(link.Key, link.Get(Theme)); }
                else if (LinkOfProperty(property) is { } link) _style.Set(link.Key, link.Get(Theme));
            }
            finally { _busy = false; }
        }

        private void OnThemeChanged(object? sender, PropertyChangedEventArgs e) => WriteBack(e.PropertyName);

        private void OnStyleChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_busy) return;
            if (e.PropertyName is { } key && LinkOfKey(key) is { } link)
            {
                _busy = true;
                try
                {
                    var fallback = _fallback?.Invoke();
                    object value = link.Catalog.TryAccept(_style.GetRaw(key), out var own) ? own
                        : fallback is not null ? link.Get(fallback) : link.Catalog.Default;
                    if (!Equals(link.Get(Theme), value)) link.Set(Theme, value);
                }
                finally { _busy = false; }
            }
            else if (e.PropertyName is null) ReadAll();
        }
    }
}
