using System.ComponentModel;
using System.Globalization;
using Oxyn.Services;
using Oxyn.Services.Styling;

namespace Oxyn.Controls.Editor;

/// <summary>Niveau visé par l'inspecteur : le thème global, un module (la « Carte » du widget) ou un élément du module.</summary>
public enum InspectorLevel { Global, Module, Element }

/// <summary>Une rubrique de l'inspecteur (toujours dans l'ordre Position et taille, Couleurs, Texte, Forme, Effets, Animation).</summary>
public sealed class InspectorSection
{
    internal InspectorSection(StyleSection section, IReadOnlyList<InspectorProperty> properties, string? title = null)
    {
        Title = title ?? TitleOf(section);
        Section = section;
        Properties = properties;
    }

    public StyleSection Section { get; }
    public IReadOnlyList<InspectorProperty> Properties { get; }
    public string Title { get; }

    public static string TitleOf(StyleSection section) => section switch
    {
        StyleSection.Position => "Position et taille",
        StyleSection.Couleurs => "Couleurs",
        StyleSection.Texte => "Texte",
        StyleSection.Forme => "Forme",
        StyleSection.Courbe => "Courbe",
        StyleSection.Effets => "Effets",
        _ => "Animation"
    };
}

/// <summary>
/// Une ligne de l'inspecteur : une propriété du catalogue avec sa valeur effective, son origine et les actions Set et Reset (↺).
/// Écrire passe par <c>StyleValues.Set</c> / <c>ModuleAppearance.SetElementValue</c> (ou l'accesseur du réglage), donc le rendu suit par les
/// notifications existantes. Notifie quand la valeur, l'origine ou le badge changent.
/// </summary>
public sealed class InspectorProperty : INotifyPropertyChanged
{
    internal sealed class Binding
    {
        public required Func<object> Read { get; init; }
        public required Func<bool> IsSet { get; init; }
        public required Func<StyleOrigin> Origin { get; init; }
        public required Action<object> Write { get; init; }
        public required Action Clear { get; init; }
        public bool ShowBadge { get; init; } = true;
        public bool Resettable { get; init; } = true;
        public double? MinOverride { get; init; }
        public double? MaxOverride { get; init; }
        public string? UnitOverride { get; init; }
    }

    private readonly InspectorModel _model;
    private readonly Binding _binding;
    private object _value;
    private bool _isSet;
    private StyleOrigin _origin;

    internal InspectorProperty(InspectorModel model, StyleProperty property, Binding binding)
    {
        _model = model;
        _binding = binding;
        Property = property;
        _value = binding.Read();
        _isSet = binding.IsSet();
        _origin = binding.Origin();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public StyleProperty Property { get; }
    public string Key => Property.Key;
    public string Label => _model.LabelOf(Property);

    /// <summary>Faux si le réglage n'a aucun effet pour l'instant (taille d'une ombre désactivée…) : sa ligne est cachée.</summary>
    public bool IsRelevant => _model.IsRelevant(Key);

    /// <summary>Libellé propre à un module quand le réglage partagé y a un sens précis (calendrier : l'accent peint le jour actuel).</summary>
    internal static string LabelIn(string? moduleId, StyleProperty property) => (moduleId, property.Key) switch
    {
        ("calendar", "color.accentStart") => "Couleur du jour actuel",
        ("calendar", "color.accentEnd") => "Couleur du jour actuel (dégradé)",
        _ => property.Label
    };
    public StyleType Type => Property.Type;
    public StyleSection Section => Property.Section;
    public double Min => _binding.MinOverride ?? Property.Min;
    public double Max => _binding.MaxOverride ?? Property.Max;
    public double Step => Property.Step;
    public string Unit => _binding.UnitOverride ?? (IsPercent ? "%" : Property.Unit);

    /// <summary>
    /// Opacité enregistrée de 0 à 1 mais affichée en pourcentage partout (« 88 % »). Reconnue à sa plage 0-1 sans unité et à son nom
    /// (« Opacité … », clé « …opacity » / « …Opacity »).
    /// </summary>
    public bool IsPercent => IsPercentProperty(Property);

    public static bool IsPercentProperty(StyleProperty property)
        => property.Type == StyleType.Number && property.Min >= 0 && property.Max == 1 && property.Unit.Length == 0
           && (property.Label.StartsWith("Opacité", StringComparison.Ordinal) || property.Key.EndsWith("opacity", StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<StyleChoice> Choices => Property.Choices;

    /// <summary>Valeur effective (texte, nombre ou booléen). La taille d'un texte est exprimée en points réels.</summary>
    public object Value => _value;

    /// <summary>Le réglage a une valeur à CE niveau (celle que ↺ effacerait) ; au niveau global : différente de la valeur par défaut.</summary>
    public bool IsModified => _isSet;

    public bool CanReset => _isSet && _binding.Resettable;

    /// <summary>Vrai si la propriété s'affiche avec un badge (pas au niveau global, ni pour une position).</summary>
    public bool HasBadge => _model.Level != InspectorLevel.Global && _binding.ShowBadge;

    /// <summary>Texte du badge : « modifié », « thème », « module » (valeur héritée du module) ou « défaut » ; vide sans badge.</summary>
    public string Badge
    {
        get
        {
            if (!HasBadge) return "";
            if (_isSet) return "modifié";
            return _origin switch
            {
                StyleOrigin.Module => "module",
                StyleOrigin.Default when _model.IsOutsideCascade(Key) || Property.Module is not null => "défaut",
                _ => "thème"
            };
        }
    }

    /// <summary>
    /// Lit une durée saisie : « 90 », « 90s », « 1m30 », « 1:30 », « 1 min 30 », « 2m ». Faux si le texte n'en est pas une.
    /// Le résultat est en secondes entières, non borné (le catalogue le ramène dans la plage).
    /// </summary>
    public static bool TryParseSpan(string? text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().ToLowerInvariant();
        var clock = System.Text.RegularExpressions.Regex.Match(t, @"^(\d+)\s*:\s*(\d{1,2})$");
        if (clock.Success)
        {
            seconds = int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture);
            return true;
        }
        var words = System.Text.RegularExpressions.Regex.Match(t, @"^(?:(\d+)\s*(?:minutes?|min|mn|m))?\s*(?:(\d+)\s*(?:secondes?|sec|s)?)?$");
        if (words.Success && (words.Groups[1].Success || words.Groups[2].Success))
        {
            seconds = (words.Groups[1].Success ? int.Parse(words.Groups[1].Value, CultureInfo.InvariantCulture) * 60 : 0)
                      + (words.Groups[2].Success ? int.Parse(words.Groups[2].Value, CultureInfo.InvariantCulture) : 0);
            return true;
        }
        return double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && double.IsFinite(seconds) && (seconds = Math.Round(seconds)) >= 0;
    }

    /// <summary>Période d'une courbe au-delà d'une minute : « 1 min 30 », « 2 min ».</summary>
    public static string FormatSpan(double seconds)
    {
        var total = (int)Math.Round(seconds);
        var minutes = total / 60;
        var rest = total % 60;
        return rest == 0 ? $"{minutes} min" : $"{minutes} min {rest}";
    }

    /// <summary>
    /// Pose une valeur (bornée par le catalogue). Faux si le type ne convient pas. Chaque écriture prévient le modèle
    /// (<see cref="InspectorModel.Changing"/> avant, <see cref="InspectorModel.Changed"/> après).
    /// </summary>
    public bool Set(object value)
    {
        if (value is int or float or long or decimal) value = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (value is double invalid && !double.IsFinite(invalid)) return false;
        if (value is double raw && double.IsFinite(raw) && Type == StyleType.Number)
        {
            var low = Min;
            value = Math.Round(Math.Clamp(raw, Math.Max(low, Property.Min), Math.Min(Max, Property.Max)), 6);
        }
        if (Type == StyleType.Text && value is string { Length: 0 })
        {
            Reset(); // un texte vidé revient à la valeur d'origine plutôt que d'enregistrer une chaîne vide
            return true;
        }
        if (!Property.TryNormalize(value, out var normalized)) return false;
        if (Type == StyleType.Number) normalized = Math.Round((double)normalized, 6);
        if (Equals(normalized, _value) && _isSet) return true;
        _model.RaiseChanging(Key);
        _binding.Write(normalized);
        _model.Refresh();
        _model.RaiseChanged(Key);
        return true;
    }

    /// <summary>↺ : efface la valeur à ce niveau (le réglage revient à celle du niveau supérieur) ; au niveau global, rétablit la valeur par défaut du catalogue.</summary>
    public void Reset()
    {
        if (!CanReset) return;
        _model.RaiseChanging(Key);
        _binding.Clear();
        _model.Refresh();
        _model.RaiseChanged(Key);
    }

    /// <summary>Efface la valeur sans prévenir (le modèle le fait une seule fois pour tout un lot).</summary>
    internal void ResetSilently()
    {
        if (CanReset) _binding.Clear();
    }

    /// <summary>Relit la valeur, l'origine et le badge (après une écriture ou un changement venu d'ailleurs).</summary>
    internal void Refresh()
    {
        var value = _binding.Read();
        var isSet = _binding.IsSet();
        var origin = _binding.Origin();
        var valueChanged = !Equals(value, _value);
        var stateChanged = isSet != _isSet || origin != _origin;
        _value = value;
        _isSet = isSet;
        _origin = origin;
        if (valueChanged) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
        if (stateChanged)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsModified)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanReset)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Badge)));
        }
    }
}

/// <summary>
/// Modèle de l'inspecteur (pur, sans WPF) : pour une cible (thème global, module ou élément), la liste des propriétés du catalogue qui
/// s'y appliquent, rangées dans les 6 rubriques et dans l'ordre fixe du §5.3 (une rubrique vide n'existe pas).
/// Créer avec <see cref="ForGlobal"/>, <see cref="ForModule"/> ou <see cref="ForElement"/>.
/// </summary>
public sealed class InspectorModel
{
    private readonly InspectorSources _sources;
    private readonly List<InspectorProperty> _all = new();
    private readonly HashSet<string> _outsideCascade = new(StringComparer.Ordinal);
    private readonly WidgetFamilies? _families;

    private InspectorModel(InspectorSources sources, InspectorLevel level, string? elementKey, StyleTarget kind,
        ModuleScope scope = ModuleScope.All, string? textKey = null, bool ownsTexts = false, IReadOnlySet<string>? elements = null)
    {
        _sources = sources;
        Scope = scope;
        TextKey = textKey;
        OwnsTexts = ownsTexts;
        _elements = elements;
        _families = level == InspectorLevel.Global ? null : sources.ResolveFamilies();
        Level = level;
        ElementKey = elementKey;
        Kind = kind;
        Title = level switch
        {
            InspectorLevel.Global => "Thème",
            InspectorLevel.Module => "Carte",
            _ => elementKey ?? ""
        };
        Build();
        // « Contenu » : une seule liste d'options, dans l'ordre du catalogue.
        Sections = scope == ModuleScope.Content
            ? _all.Count == 0 ? Array.Empty<InspectorSection>() : new[] { new InspectorSection(StyleSection.Forme, _all, "Options") }
            : StyleSectionOrder.Select(section => new InspectorSection(section, _all.Where(p => p.Section == section).ToList()))
            .Where(s => s.Properties.Count > 0).ToList();
    }

    private static readonly StyleSection[] StyleSectionOrder =
    {
        StyleSection.Position, StyleSection.Couleurs, StyleSection.Texte, StyleSection.Forme, StyleSection.Courbe, StyleSection.Effets, StyleSection.Animation
    };

    // ---------- Création ----------

    /// <summary>Thème global : les propriétés du thème, au niveau de <c>sources.Theme</c> (↺ = valeur par défaut du catalogue).</summary>
    public static InspectorModel ForGlobal(InspectorSources sources) => new(sources, InspectorLevel.Global, null, StyleTarget.None);

    /// <summary>
    /// Module entier : une des entrées fixes de l'éditeur (<paramref name="scope"/>), ou tout à la fois pour un écran sans éditeur (alertes,
    /// barre de raccourcis). <paramref name="elements"/> : éléments du widget, pour ne pas répéter ici une option portée par l'un d'eux.
    /// </summary>
    public static InspectorModel ForModule(InspectorSources sources, ModuleScope scope = ModuleScope.All, IReadOnlySet<string>? elements = null)
        => new(sources.Module is null ? throw new ArgumentException("Un module est requis.", nameof(sources)) : sources,
            InspectorLevel.Module, null, StyleTarget.Carte, scope, elements: elements);

    /// <summary>
    /// Élément d'un module : clé d'un élément déplaçable, « text:clé », « button:clé » ou « block:Id ». <paramref name="textKey"/> : le seul
    /// texte de l'élément, réglé avec lui (« Titre » : position et écriture ensemble). <paramref name="ownsTexts"/> : ses textes ont leur propre
    /// ligne sous lui, leur écriture ne se règle que là.
    /// </summary>
    public static InspectorModel ForElement(InspectorSources sources, string elementKey, string? textKey = null, bool ownsTexts = false)
        => new(sources.Module is null ? throw new ArgumentException("Un module est requis.", nameof(sources)) : sources,
            InspectorLevel.Element, elementKey, ElementKinds.Of(sources.ModuleId, elementKey, sources.Module), textKey: textKey, ownsTexts: ownsTexts);

    // ---------- Contenu ----------

    public InspectorLevel Level { get; }

    /// <summary>Partie du widget montrée au niveau du module.</summary>
    public ModuleScope Scope { get; }

    /// <summary>Texte réglé avec l'élément (« text:title » pour « title »), ou null.</summary>
    public string? TextKey { get; }

    /// <summary>Les textes de l'élément ont leur propre ligne : ils ne se règlent pas ici.</summary>
    public bool OwnsTexts { get; }

    private readonly IReadOnlySet<string>? _elements;

    /// <summary>L'élément est un simple texte (seul, ou réglé avec son conteneur).</summary>
    private bool IsText => TextKey is not null || ElementKey?.StartsWith("text:", StringComparison.Ordinal) == true;

    /// <summary>Un réglage dépendant d'un autre (« Taille de l'ombre ») n'est montré que quand il a un effet.</summary>
    internal bool IsRelevant(string key) => SettingPlaces.IsRelevant(key, k => _all.FirstOrDefault(p => p.Key == k)?.Value);

    /// <summary>Libellé dans cette sélection : un texte a UNE couleur et UNE police, une courbe n'a pas une « épaisseur de la jauge ».</summary>
    internal string LabelOf(StyleProperty property)
    {
        if (Level == InspectorLevel.Global) return property.Label;
        if (Level == InspectorLevel.Element)
        {
            if (IsText || ElementKey!.StartsWith("block:", StringComparison.Ordinal))
                switch (property.Key)
                {
                    case "color.text" when IsText: return "Couleur";
                    case "text.font" when IsText: return "Police";
                    case "text.size": return "Taille du texte";
                    case "text.custom": return "Texte affiché";
                }
            switch (property.Key)
            {
                case "color.accentStart" or "color.accentEnd" when _sources.ModuleId == "calendar": return InspectorProperty.LabelIn("calendar", property);
                case "color.button" when ElementKey!.StartsWith("button:", StringComparison.Ordinal): return "Fond du bouton";
                case "color.accentStart": return "Couleur, début du dégradé";
                case "color.accentEnd": return "Couleur, fin du dégradé";
                case "element.scale": return "Taille";
            }
        }
        var families = Level == InspectorLevel.Element ? FamiliesOfElement(ElementKey!, ElementKinds.BlockOf(_sources.Module, ElementKey!)?.Type)
            : _families?.Present ?? ElementFamily.Gauge;
        if ((families & ElementFamily.Gauge) == 0)
        {
            var bar = (families & ElementFamily.Bar) != 0;
            switch (property.Key)
            {
                case "gauge.thickness": return bar ? "Épaisseur de la barre" : "Épaisseur de la courbe";
                case "gauge.style" when bar: return "Style de la barre";
                case "effect.glow": return "Halo des barres";
            }
        }
        return InspectorProperty.LabelIn(_sources.ModuleId, property);
    }

    /// <summary>Clé de l'élément visé (niveau élément seulement).</summary>
    public string? ElementKey { get; }

    /// <summary>Type de l'élément (Carte au niveau module, rien au niveau global).</summary>
    public StyleTarget Kind { get; }

    /// <summary>Titre affiché en tête de l'inspecteur ; l'hôte peut le remplacer par un nom lisible.</summary>
    public string Title { get; set; }

    /// <summary>Précision affichée sous le titre d'un élément ; null : son type.</summary>
    public string? Subtitle { get; set; }

    /// <summary>Rubriques non vides, dans l'ordre fixe.</summary>
    public IReadOnlyList<InspectorSection> Sections { get; }

    public IReadOnlyList<InspectorProperty> Properties => _all;

    public InspectorSources Sources => _sources;

    /// <summary>Levé avant chaque écriture (clé de la propriété) : l'éditeur y enregistre l'état à annuler.</summary>
    public event Action<string>? Changing;

    /// <summary>Levé après chaque écriture (clé de la propriété).</summary>
    public event Action<string>? Changed;

    internal void RaiseChanging(string key) => Changing?.Invoke(key);
    internal void RaiseChanged(string key) => Changed?.Invoke(key);

    /// <summary>
    /// ↺ pour tout : efface tous les réglages de cette sélection (un seul pas d'annulation). Au niveau global, rétablit les valeurs par défaut
    /// du catalogue. Rien ne se passe si rien n'est modifié.
    /// </summary>
    public void ResetAll()
    {
        if (!_all.Any(p => p.CanReset)) return;
        RaiseChanging("*");
        foreach (var property in _all) property.ResetSilently();
        Refresh();
        RaiseChanged("*");
    }

    /// <summary>Relit toutes les valeurs (après une annulation, un déplacement dans l'aperçu ou toute modification venue d'ailleurs).</summary>
    public void Refresh()
    {
        foreach (var property in _all) property.Refresh();
    }

    /// <summary>Vrai si la propriété n'est pas dans la cascade (réglage propre à un module : pas de thème dont hériter).</summary>
    internal bool IsOutsideCascade(string key) => _outsideCascade.Contains(key);

    // ---------- Construction des propriétés ----------

    private void Build()
    {
        foreach (var property in StyleCatalog.All)
        {
            var binding = Level switch
            {
                InspectorLevel.Global => ForGlobalProperty(property),
                InspectorLevel.Module => ForModuleProperty(property),
                _ => ForElementProperty(property)
            };
            if (binding is not null) _all.Add(new InspectorProperty(this, property, binding));
        }
    }

    private static bool InCascade(StyleProperty property) => StyleAdapters.LinkOfKey(property.Key) is not null;

    /// <summary>Réglage de jauge ou de courbe hors thème (maximum, segments, courbe) : posable sur le thème, un module ou un élément.</summary>
    private static bool InStyle(StyleProperty property) => InCascade(property) || ThemeService.IsExtra(property.Key);

    /// <summary>Niveau Carte : un paramètre partagé n'est proposé que si une famille qui l'utilise est présente dans CE widget.</summary>
    private bool CardNeeds(StyleProperty property) => _families is null || StyleFamilies.Needed(property.Key, _families.Present);

    private InspectorProperty.Binding? ForGlobalProperty(StyleProperty property)
    {
        if (!InStyle(property)) return null;
        var theme = _sources.Theme;
        var resolver = _sources.Resolver;
        return Unless(SettingPlaces.IsDuplicate(property.Key, null), new InspectorProperty.Binding
        {
            Read = () => resolver.Get<object>(property),
            IsSet = () => !Same(resolver.Get<object>(property), property.Default),
            Origin = () => resolver.Origin(property),
            Write = value => theme.Set(property.Key, value),
            Clear = () => theme.Set(property.Key, property.Default)
        });
    }

    private InspectorProperty.Binding? ForModuleProperty(StyleProperty property)
    {
        // Alertes, barres, Switch et console : l'inspecteur n'affiche que les réglages de l'écran lui-même, pas tout le thème.
        if (SurfaceStyles.IsSurface(_sources.ModuleId) && property.Module != _sources.ModuleId) return null;
        // Pochette, boutons : réglés sur l'élément lui-même (une seule place), plus au niveau Carte.
        if (_sources.ModuleId == "media" && MovedToElements.Contains(property.Key)) return null;
        if (Scope != ModuleScope.All)
        {
            if (SettingPlaces.ScopeOf(property) != Scope || SettingPlaces.IsRetired(property.Key)) return null;
            if (property.Module is not null && SettingPlaces.ElementOf(property.Key) is { } holder && _elements?.Contains(holder) == true) return null;
        }
        if (property.Module is not null)
        {
            if (property.Module != _sources.ModuleId) return null;
            var specific = SpecificAccessors.ForModule(property.Key, _sources);
            // Alertes, barres, Switch : le réglage est une valeur de style du module, en cascade (thème, puis valeur propre).
            if (specific is null && SurfaceStyles.IsSurface(property.Module)) return _sources.Module is null ? null : Cascade(property, null);
            return FromAccessor(property, specific, null);
        }
        // Switch : la carte épouse le cadre posé sur l'écran, ces réglages de taille n'y ont aucun effet.
        if (property.Key is "card.autoSize" or "card.scale" or "card.width" or "card.height" or "card.fit" && _sources.Desktop is not null) return null;
        // Taille : un seul des deux jeux de réglages agit à la fois, l'autre n'est pas proposé.
        if (_sources.Module is { } sized && (property.Key == "card.scale" && !sized.AutoSize || property.Key is "card.width" or "card.height" or "card.fit" && sized.AutoSize)) return null;
        if (SpecificAccessors.ForModule(property.Key, _sources) is { } accessor) return FromAccessor(property, accessor, null);
        return InStyle(property) && CardNeeds(property) ? Unless(SettingPlaces.IsDuplicate(property.Key, _sources.ModuleId), Cascade(property, null)) : null;
    }

    /// <summary>Un réglage de trop (<paramref name="redundant"/>) n'est gardé que s'il a déjà une valeur ici, pour qu'on puisse encore l'effacer.</summary>
    private static InspectorProperty.Binding? Unless(bool redundant, InspectorProperty.Binding? binding)
        => redundant && binding is not null && !binding.IsSet() ? null : binding;

    /// <summary>Réglages de la pochette et des boutons de lecture : proposés sur la pochette et les boutons (media), pas au niveau Carte.</summary>
    internal static readonly IReadOnlyList<string> CoverKeys = new[] { "media.coverCorners", "media.spin", "effect.halo", "effect.haloIntensity" };
    internal static readonly IReadOnlyList<string> TransportKeys = new[] { "media.iconSet", "media.buttonBackground" };
    private static readonly HashSet<string> MovedToElements = new(CoverKeys.Concat(TransportKeys), StringComparer.Ordinal);

    /// <summary>Rôle d'un élément du lecteur (module « Lecture en cours ») : pochette ou boutons de lecture (tous ensemble : le réglage leur est commun).</summary>
    internal enum MediaRole { None, Cover, Transport }

    internal static MediaRole MediaRoleOf(string? moduleId, string elementKey)
    {
        if (moduleId == "media")
            return elementKey == "disc" ? MediaRole.Cover
                : elementKey == "controls" ? MediaRole.Transport : MediaRole.None;
        return MediaRole.None;
    }

    private InspectorProperty.Binding? ForElementProperty(StyleProperty property)
    {
        var key = ElementKey!;
        if (property.Key is "text.scale" or "text.relativeScale") return null; // remplacées par la taille réelle en points
        if (property.Key == "element.hidden") return null; // c'est la case de l'élément dans la liste

        // Pochette et boutons de lecture : leurs réglages (disposition, arrondi, rotation, halo ; jeu d'icônes, fond) sont ceux du lecteur.
        var role = MediaRoleOf(_sources.ModuleId, key);
        if (role == MediaRole.Cover && CoverKeys.Contains(property.Key) || role == MediaRole.Transport && TransportKeys.Contains(property.Key))
        {
            if (property.Module is null) return CardNeeds(property) ? Cascade(property, null) : null; // halo : réglage du style du module
            return FromAccessor(property, SpecificAccessors.ForModule(property.Key, _sources), null);
        }

        if (property.Module is not null)
        {
            // Une option du module n'est proposée que sur l'élément qui la porte, pas sur tous.
            if (property.Module != _sources.ModuleId || SettingPlaces.IsRetired(property.Key)) return null;
            if (SettingPlaces.FlagOf(_sources.ModuleId, key) == property.Key || SettingPlaces.OwnerOf(property.Key) != key) return null;
            return Unless(SettingPlaces.IsDuplicate(property.Key, _sources.ModuleId), FromAccessor(property, SpecificAccessors.ForModule(property.Key, _sources), key));
        }

        if (SpecificAccessors.ForElement(property.Key, _sources, key) is { } accessor)
            return AppliesToKind(property) ? FromAccessor(property, accessor, key) : null;
        if (property.Key.StartsWith("position.", StringComparison.Ordinal)) return null; // texte, bouton : pas de position propre
        if (IsText && WritingKeys.Contains(property.Key)) return Writing(property, TextKey ?? key);
        if (!AppliesToKind(property)) return null;
        if (property.Key == "text.size" && Kind == StyleTarget.Texte) return TextSize(key);
        return Unless(IsRedundantHere(property.Key, key), Cascade(property, key));
    }

    /// <summary>Écriture d'un texte : ce que <c>TextLook</c> lit (une couleur, une police, une taille, le texte, les majuscules).</summary>
    private static readonly HashSet<string> WritingKeys = new(StringComparer.Ordinal) { "color.text", "text.font", "text.size", "text.custom", "text.uppercase" };

    /// <summary>
    /// Réglages sans effet ou en double sur cet élément : un texte n'a qu'une couleur et qu'une police ; les textes d'un conteneur se règlent sur
    /// leur propre ligne ; « Couleur de l'élément » ne fait que remplacer le dégradé.
    /// </summary>
    private bool IsRedundantHere(string property, string key)
        => SettingPlaces.IsDuplicate(property, _sources.ModuleId)
           || property == "element.color"
           || IsText && property is "color.subText" or "text.numberFont" or "element.scale"
           || OwnsTexts && property is "color.text" or "color.subText" or "text.font" or "text.numberFont";

    /// <summary>Réglage d'écriture d'un texte ; une ancienne valeur posée sur son conteneur compte aussi, et part avec ↺.</summary>
    private InspectorProperty.Binding? Writing(StyleProperty property, string textKey)
    {
        // Seul un texte fixe (titre, libellé) peut être renommé : une valeur serait aussitôt réécrite par le widget.
        if (property.Key == "text.custom" && !(_sources.ModuleId is { } id && TextPart.IsEditable(id, textKey["text:".Length..]))) return null;
        if (property.Key == "text.size") return TextSize(textKey);
        var own = Cascade(property, textKey);
        var container = ElementKey != textKey ? Cascade(property, ElementKey) : null;
        // Valeur affichée tant que rien n'est modifié : celle du texte à l'écran (un libellé est gris, pas de la couleur du texte principal).
        object Shown() => own.IsSet() || container?.IsSet() == true ? (own.IsSet() ? own : container!).Read()
            : property.Key switch { "color.text" => _sources.TextLook?.Invoke(textKey).Color, "text.font" => _sources.TextLook?.Invoke(textKey).Font, _ => null } ?? own.Read();
        return new InspectorProperty.Binding
        {
            Read = Shown,
            IsSet = () => own.IsSet() || container?.IsSet() == true,
            Origin = () => own.IsSet() || container is null ? own.Origin() : container.Origin(),
            Write = value => { container?.Clear(); own.Write(value); },
            Clear = () => { container?.Clear(); own.Clear(); }
        };
    }

    /// <summary>Une propriété « pour tous » (position, masquage, animation…) s'applique à tout élément ; les autres à leur type seulement.</summary>
    private bool AppliesToKind(StyleProperty property)
    {
        var key = ElementKey ?? "";
        var blockType = ElementKinds.BlockOf(_sources.Module, key)?.Type;
        bool byType;
        if (StyleFamilies.DependsOnFamily(property.Key))
            byType = StyleFamilies.Needed(property.Key, FamiliesOfElement(key, blockType));
        else
            byType = (property.Targets & StyleTarget.Tous) == StyleTarget.Tous || (property.Targets & Kind) != 0;
        return byType && InspectorApplicability.Applies(property, Kind, key, _sources.ModuleId, blockType);
    }

    /// <summary>Familles d'un élément : relevées dans le widget (bloc : celles de sa forme) ; sinon approchées d'après son type.</summary>
    private ElementFamily FamiliesOfElement(string key, string? blockType)
    {
        if (blockType is not null) return WidgetFamilies.OfBlock(blockType);
        if (Kind == StyleTarget.Image) return ElementFamily.Image; // une pochette ne propose pas les réglages des textes qu'elle peut contenir
        if (key.StartsWith("text:", StringComparison.Ordinal)) return ElementFamily.Text;
        if (key.StartsWith("button:", StringComparison.Ordinal)) return ElementFamily.Button;
        return _families is not null && _families.Knows(key) ? _families.OfElement(key) : InspectorApplicability.FamiliesOfKind(Kind, key, _sources.ModuleId, null);
    }

    /// <summary>Propriété lue dans la cascade : écrite dans le style du module (<paramref name="elementKey"/> null) ou de l'élément.</summary>
    private InspectorProperty.Binding Cascade(StyleProperty property, string? elementKey, IReadOnlyList<string>? alsoWrite = null)
    {
        var resolver = _sources.Resolver;
        var module = _sources.Module;
        var desktop = _sources.Desktop;
        var owner = _sources.StyleOwner!;
        var key = property.Key;
        // Un booléen « vrai seulement » (masqué) s'efface plutôt que d'être écrit à faux : le style reste clairsemé.
        var sparseFlag = key == "element.hidden";

        return new InspectorProperty.Binding
        {
            Read = () => resolver.Get<object>(property, module, elementKey, desktop),
            IsSet = () => elementKey is null
                ? property.TryNormalize(owner.Style.GetRaw(key), out _)
                : property.TryNormalize(owner.ElementValue(elementKey, key), out _),
            Origin = () => resolver.Origin(property, module, elementKey, desktop),
            Write = value =>
            {
                if (elementKey is null) owner.Style.Set(key, value);
                else
                {
                    owner.SetElementValue(elementKey, key, sparseFlag && value is false ? null : value);
                    foreach (var other in alsoWrite ?? Array.Empty<string>()) owner.SetElementValue(other, key, value);
                }
            },
            Clear = () =>
            {
                if (elementKey is null) owner.Style.Clear(key);
                else
                {
                    owner.SetElementValue(elementKey, key, null);
                    foreach (var other in alsoWrite ?? Array.Empty<string>()) owner.SetElementValue(other, key, null);
                }
            }
        };
    }

    /// <summary>
    /// Taille d'un texte en VRAIS points : WPF mesure en pixels indépendants de l'appareil (DIP, 96 par pouce) ; un point vaut 1/72 de pouce,
    /// donc 1 DIP = 0,75 pt. Les valeurs enregistrées (<c>text.size</c> d'un élément, <c>FontSize</c> d'un bloc) restent en DIP, comme le
    /// rendu les lit ; l'inspecteur affiche × 0,75 et réécrit ÷ 0,75.
    /// </summary>
    public const double PointsPerDip = 0.75;

    public static double ToPoints(double dip) => Math.Round(dip * PointsPerDip, 2);

    public static double ToDip(double points) => Math.Round(points / PointsPerDip, 4);

    /// <summary>Plus grande taille réglable en points (le catalogue borne la valeur enregistrée à 200 DIP).</summary>
    private static double MaxPoints => StyleCatalog.Get("text.size").Max * PointsPerDip;

    /// <summary>
    /// Facteur par lequel la carte multiplie la taille d'origine d'un texte sans taille propre : taille relative du texte, taille du module
    /// (réglage et ancien multiplicateur) et taille du thème, exactement comme la carte l'applique.
    /// </summary>
    public static double TextScaleFactor(InspectorSources sources, string elementKey)
    {
        var resolver = sources.Resolver;
        var module = sources.Module;
        var relative = resolver.Get<double>("text.relativeScale", module, elementKey, sources.Desktop);
        var scale = Math.Clamp(resolver.Get<double>("text.scale", module, null, sources.Desktop), 0.4, 3)
                    * Math.Clamp(module?.FontScale ?? 1, 0.4, 3);
        return Math.Clamp(relative, 0.3, 4) * scale;
    }

    /// <summary>
    /// Taille d'un texte en points réels (§7.3) : sa taille propre si elle en a une, sinon la taille d'origine (fournie par l'hôte,
    /// <see cref="InspectorSources.BaseTextSize"/>) multipliée par <see cref="TextScaleFactor"/>.
    /// </summary>
    private InspectorProperty.Binding TextSize(string elementKey)
    {
        var resolver = _sources.Resolver;
        var module = _sources.Module;
        var desktop = _sources.Desktop;
        var owner = _sources.StyleOwner!;

        double Own() => owner.ElementValue(elementKey, "text.size") is double size && double.IsFinite(size) && size > 0 ? size : 0;

        return new InspectorProperty.Binding
        {
            Read = () =>
            {
                var own = Own();
                if (own > 0) return ToPoints(own);
                var baseSize = _sources.BaseTextSize?.Invoke(elementKey) ?? DefaultTextSize;
                return Math.Max(4, ToPoints(baseSize * TextScaleFactor(_sources, elementKey)));
            },
            IsSet = () => Own() > 0,
            Origin = () => Own() > 0 ? StyleOrigin.Element : resolver.Origin("text.scale", module, null, desktop),
            Write = value => owner.SetElementValue(elementKey, "text.size", ToDip((double)value)),
            Clear = () => owner.SetElementValue(elementKey, "text.size", null),
            MinOverride = 4,
            MaxOverride = MaxPoints,
            UnitOverride = "pt"
        };
    }

    /// <summary>Taille d'origine supposée (en DIP) d'un texte dont l'hôte ne connaît pas la taille d'origine.</summary>
    public const double DefaultTextSize = 13;

    /// <summary>Propriété lue et écrite par un accesseur (champ hors cascade).</summary>
    private InspectorProperty.Binding? FromAccessor(StyleProperty property, Accessor? accessor, string? elementKey)
    {
        if (accessor is null) return null;
        var resolver = _sources.Resolver;
        var module = _sources.Module;
        var desktop = _sources.Desktop;
        var inheritable = accessor.Inherits || InCascade(property);
        if (!inheritable) _outsideCascade.Add(property.Key);

        object Fallback() => inheritable
            ? resolver.Get<object>(property, module, elementKey, desktop)
            : property.Default;

        // Taille de texte d'un bloc : enregistrée en DIP, affichée en points.
        var points = property.Key == "text.size";
        object Shown(object value) => points && value is double dip ? ToPoints(dip) : value;

        return new InspectorProperty.Binding
        {
            Read = () => Shown(Coerce(property, accessor.Read(_sources, elementKey) ?? (accessor.Inherits ? Fallback() : property.Default))),
            IsSet = () => accessor.IsSet(_sources, elementKey),
            Origin = () => accessor.IsSet(_sources, elementKey)
                ? (elementKey is null ? StyleOrigin.Module : StyleOrigin.Element)
                : inheritable ? resolver.Origin(property, module, elementKey, desktop) : StyleOrigin.Default,
            Write = value => accessor.Write(_sources, elementKey, points && value is double pt ? ToDip(pt) : value),
            Clear = () => accessor.Write(_sources, elementKey, null),
            ShowBadge = accessor.ShowBadge,
            Resettable = accessor.Resettable,
            MinOverride = points ? 4 : null,
            MaxOverride = points ? MaxPoints : null,
            UnitOverride = points ? "pt" : null
        };
    }

    /// <summary>Ramène une valeur lue au type du catalogue (un entier lu devient un nombre ; une chaîne vide reste vide).</summary>
    private static object Coerce(StyleProperty property, object value) => property.Type switch
    {
        StyleType.Number => value is double ? value : Convert.ToDouble(value, CultureInfo.InvariantCulture),
        StyleType.Boolean => value is bool ? value : Convert.ToBoolean(value, CultureInfo.InvariantCulture),
        _ => value as string ?? value.ToString() ?? ""
    };

    private static bool Same(object? a, object? b)
        => a is double x && b is double y ? Math.Abs(x - y) < 1e-9 : Equals(a, b);
}
