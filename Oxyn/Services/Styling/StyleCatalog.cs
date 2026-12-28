using Oxyn.Deck;

namespace Oxyn.Services.Styling;

/// <summary>Type d'une propriété de style.</summary>
public enum StyleType { Color, Number, Boolean, Choice, Font, Text }

/// <summary>Rubriques de l'inspecteur, toujours dans cet ordre (REFONTE-PARAMETRES.md §5.3).</summary>
public enum StyleSection { Position, Couleurs, Texte, Forme, Courbe, Effets, Animation }

/// <summary>Types d'éléments auxquels une propriété s'applique.</summary>
[Flags]
public enum StyleTarget
{
    None = 0, Carte = 1, Jauge = 2, Barre = 4, Courbe = 8, Texte = 16, Bouton = 32, Liste = 64, Image = 128, Specifique = 256,
    Tous = Carte | Jauge | Barre | Courbe | Texte | Bouton | Liste | Image
}

/// <summary>
/// Les 4 anciens groupes « Propre à ce module » (UseCustomTheme, CustomCard, CustomGauges, CustomAnimations).
/// Ils ne servent plus qu'à la migration et aux Paramètres actuels : une propriété est « modifiée » dès qu'elle est présente au niveau du module.
/// </summary>
public enum StyleGroup { None, ColorsAndFonts, Card, Gauges, Animations }

/// <summary>Valeur possible d'une propriété de type choix.</summary>
public sealed record StyleChoice(string Value, string Label);

/// <summary>
/// Déclaration d'une propriété de style (source unique : clé stable, libellé, rubrique, type, plage, choix, défaut, éléments concernés).
/// Le défaut est celui du code avant la refonte : un fichier sans réglage rend exactement comme avant.
/// </summary>
public sealed class StyleProperty
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required StyleSection Section { get; init; }
    public required StyleType Type { get; init; }
    public required object Default { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public double Step { get; init; }
    public string Unit { get; init; } = "";
    public IReadOnlyList<StyleChoice> Choices { get; init; } = Array.Empty<StyleChoice>();
    public StyleTarget Targets { get; init; } = StyleTarget.Tous;
    public StyleGroup Group { get; init; } = StyleGroup.None;

    /// <summary>
    /// Clé d'une propriété du thème dont celle-ci prend la valeur tant qu'elle n'a pas de valeur propre (la carte des alertes suit
    /// la carte du thème, le nom des tuiles la police du thème…). Null : pas de suivi, le défaut du catalogue s'applique.
    /// </summary>
    public string? Follows { get; internal set; }

    /// <summary>Module concerné pour une propriété spécifique (« media », « sensorbars »…) ; null = commune à tous les modules.</summary>
    public string? Module { get; init; }

    /// <summary>
    /// Ramène une valeur dans la plage du catalogue (un nombre non fini revient au défaut). Faux si le type de la valeur ne convient pas :
    /// la cascade passe alors au niveau suivant.
    /// </summary>
    public bool TryNormalize(object? value, out object normalized)
    {
        normalized = Default;
        switch (Type)
        {
            case StyleType.Number:
                if (value is not double d) return false;
                normalized = double.IsFinite(d) ? Math.Clamp(d, Min, Max) : Default;
                return true;
            case StyleType.Boolean:
                if (value is not bool b) return false;
                normalized = b;
                return true;
            default:
                if (value is not string s) return false;
                normalized = s;
                return true;
        }
    }

    /// <summary>
    /// Accepte une valeur du bon type SANS la borner (nombre non fini refusé) : pour les adaptateurs qui doivent redonner aux
    /// contrôles exactement la valeur enregistrée (ils bornent eux-mêmes au rendu, comme avant la refonte).
    /// </summary>
    public bool TryAccept(object? value, out object accepted)
    {
        accepted = Default;
        switch (Type)
        {
            case StyleType.Number:
                if (value is not double d || !double.IsFinite(d)) return false;
                accepted = d;
                return true;
            case StyleType.Boolean:
                if (value is not bool b) return false;
                accepted = b;
                return true;
            default:
                if (value is not string s) return false;
                accepted = s;
                return true;
        }
    }

    public string LabelOf(string choice) => Choices.FirstOrDefault(c => c.Value == choice)?.Label ?? choice;
}

/// <summary>
/// Catalogue de TOUTES les propriétés de style, déclarées une seule fois. Il borne les valeurs (une seule plage par propriété),
/// construit l'inspecteur et alimente la recherche des Paramètres.
/// </summary>
public static class StyleCatalog
{
    private static readonly List<StyleProperty> Items = new();
    private static readonly Dictionary<string, StyleProperty> ByKey = new(StringComparer.Ordinal);

    /// <summary>Période affichée d'une courbe : de 5 secondes à 2 minutes (les historiques gardent bien davantage de mesures).</summary>
    public const double GraphSecondsMin = 5, GraphSecondsMax = 120;

    public static IReadOnlyList<StyleProperty> All => Items;

    public static StyleProperty? Find(string key) => ByKey.GetValueOrDefault(key);

    public static StyleProperty Get(string key)
        => ByKey.TryGetValue(key, out var property) ? property : throw new KeyNotFoundException($"Propriété de style inconnue : {key}");

    // ---------- Construction ----------

    private static StyleChoice[] Choices(params (string Value, string Label)[] items)
        => items.Select(i => new StyleChoice(i.Value, i.Label)).ToArray();

    /// <summary>Fait suivre une propriété d'un écran (alertes, barres, Switch) par une propriété du thème.</summary>
    private static void Follow(string key, string themeKey) => ByKey[key].Follows = themeKey;

    private static void Add(StyleProperty property)
    {
        Items.Add(property);
        ByKey.Add(property.Key, property); // une clé en double lève dès le chargement du type
    }

    private static void Color(string key, string label, StyleSection section, string def, StyleGroup group = StyleGroup.None,
        StyleTarget targets = StyleTarget.Tous, string? module = null)
        => Add(new StyleProperty { Key = key, Label = label, Section = section, Type = StyleType.Color, Default = def, Group = group, Targets = targets, Module = module });

    private static void Num(string key, string label, StyleSection section, double def, double min, double max, double step, string unit = "",
        StyleGroup group = StyleGroup.None, StyleTarget targets = StyleTarget.Tous, string? module = null)
        => Add(new StyleProperty
        {
            Key = key, Label = label, Section = section, Type = StyleType.Number, Default = def, Min = min, Max = max, Step = step, Unit = unit,
            Group = group, Targets = targets, Module = module
        });

    private static void Flag(string key, string label, StyleSection section, bool def, StyleGroup group = StyleGroup.None,
        StyleTarget targets = StyleTarget.Tous, string? module = null)
        => Add(new StyleProperty { Key = key, Label = label, Section = section, Type = StyleType.Boolean, Default = def, Group = group, Targets = targets, Module = module });

    private static void Choice(string key, string label, StyleSection section, string def, StyleChoice[] choices, StyleGroup group = StyleGroup.None,
        StyleTarget targets = StyleTarget.Tous, string? module = null)
        => Add(new StyleProperty { Key = key, Label = label, Section = section, Type = StyleType.Choice, Default = def, Choices = choices, Group = group, Targets = targets, Module = module });

    private static void Font(string key, string label, StyleSection section, string def, StyleGroup group = StyleGroup.None, StyleTarget targets = StyleTarget.Texte)
        => Add(new StyleProperty { Key = key, Label = label, Section = section, Type = StyleType.Font, Default = def, Group = group, Targets = targets });

    private static void Text(string key, string label, StyleSection section, string def, StyleTarget targets = StyleTarget.Texte, string? module = null)
        => Add(new StyleProperty { Key = key, Label = label, Section = section, Type = StyleType.Text, Default = def, Targets = targets, Module = module });

    static StyleCatalog()
    {
        const StyleSection P = StyleSection.Position, C = StyleSection.Couleurs, T = StyleSection.Texte, F = StyleSection.Forme,
            E = StyleSection.Effets, A = StyleSection.Animation, Cv = StyleSection.Courbe;
        const StyleGroup Col = StyleGroup.ColorsAndFonts, Card = StyleGroup.Card, Gau = StyleGroup.Gauges, Ani = StyleGroup.Animations;
        const StyleTarget Cd = StyleTarget.Carte, Ga = StyleTarget.Jauge, Ba = StyleTarget.Barre, Cu = StyleTarget.Courbe, Tx = StyleTarget.Texte,
            Bt = StyleTarget.Bouton, Sp = StyleTarget.Specifique, Li = StyleTarget.Liste;

        // ===== Couleurs (§2.1) =====
        Color("color.accentStart", "Début du dégradé d'accent", C, "#FF00E0FF", Col);
        Color("color.accentEnd", "Fin du dégradé d'accent", C, "#FF8B5CFF", Col);
        Color("color.text", "Couleur du texte", C, "#FFE8E9EE", Col);
        Color("color.subText", "Couleur du texte secondaire", C, "#FF9A9DAC", Col);
        Color("color.button", "Couleur des boutons", C, "#22FFFFFF", Col, Bt | Cd);
        Color("card.color", "Couleur de la carte", C, "#FF232530", Card, Cd);
        Flag("card.gradient", "Carte en dégradé", C, false, Card, Cd);
        Color("card.color2", "Seconde couleur de la carte", C, "#FF101218", Card, Cd);
        Num("card.gradientAngle", "Angle du dégradé de la carte", C, 90, 0, 360, 5, "°", Card, Cd);
        Num("card.opacity", "Opacité de la carte", C, 0.88, 0, 1, 0.01, "", Card, Cd);
        Color("card.border.color", "Couleur du contour", C, "#FFFFFFFF", Card, Cd);
        Num("card.border.opacity", "Opacité du contour", C, 0.2, 0, 1, 0.01, "", Card, Cd);
        Flag("card.zones.show", "Zones affichées", C, true, Card, Cd | Tx | Li | Ba);
        Color("card.zones.color", "Couleur des zones", C, "#FFFFFFFF", Card, Cd | Tx | Li | Ba);
        Num("card.zones.opacity", "Opacité des zones", C, 0.08, 0, 1, 0.01, "", Card, Cd | Tx | Li | Ba);
        Color("effect.shadow.color", "Couleur de l'ombre", C, "#FF000000", Card, Cd);
        Color("button.textColor", "Couleur du texte du bouton", C, "#FFE8E9EE", StyleGroup.None, Bt);
        Color("button.hoverColor", "Couleur du bouton au survol", C, "#FF00E0FF", StyleGroup.None, Bt);
        Color("element.color", "Couleur de l'élément", C, "#FF00E0FF", StyleGroup.None, Ga | Ba | Cu | Tx);
        Color("card.image.tint", "Couleur du voile de l'image", C, "#FF000000", StyleGroup.None, StyleTarget.None); // réservée : le voile est celui de l'apparence de la carte

        // ===== Texte (§2.2) =====
        Font("text.font", "Police des textes", T, "Segoe UI", Col);
        Font("text.numberFont", "Police des chiffres", T, "Bahnschrift SemiBold", Col);
        Num("text.scale", "Taille du texte", T, 1, 0.5, 2, 0.05, "×", Col, Tx);
        Num("text.relativeScale", "Taille relative du texte", T, 1, 0.3, 4, 0.05, "×", StyleGroup.None, Tx);
        Num("text.size", "Taille réelle du texte (0 = automatique)", T, 0, 0, 200, 1, "pt", StyleGroup.None, Tx);
        Text("text.custom", "Texte personnalisé", T, "");
        Flag("text.uppercase", "Majuscules", T, false, StyleGroup.None, Tx);
        Text("button.glyph", "Icône du bouton", T, "", Bt);

        // ===== Position et taille (§2.3, §2.7) =====
        Num("position.x", "Position horizontale", P, 0, -4000, 4000, 1, "px", StyleGroup.None, StyleTarget.Tous | Sp);
        Num("position.y", "Position verticale", P, 0, -4000, 4000, 1, "px", StyleGroup.None, StyleTarget.Tous | Sp);
        Num("position.width", "Largeur", P, 140, 20, 4000, 1, "px", StyleGroup.None, StyleTarget.Tous | Sp);
        Num("position.height", "Hauteur", P, 24, 12, 4000, 1, "px", StyleGroup.None, StyleTarget.Tous | Sp);
        Num("element.scale", "Taille de l'élément", P, 1, 0.3, 4, 0.05, "×", StyleGroup.None, StyleTarget.Tous);
        Flag("element.hidden", "Masqué", P, false, StyleGroup.None, StyleTarget.Tous);
        Flag("card.autoSize", "Taille automatique", P, true, StyleGroup.None, Cd);
        Num("card.scale", "Taille du widget", P, 1, 0.4, 4, 0.05, "×", StyleGroup.None, Cd);
        Num("card.width", "Largeur de la carte", P, 260, 80, 900, 2, "px", StyleGroup.None, Cd);
        Num("card.height", "Hauteur de la carte", P, 120, 50, 900, 2, "px", StyleGroup.None, Cd);
        Choice("card.fit", "Adaptation du contenu", P, "Uniform",
            Choices(("Uniform", "Garder les proportions"), ("Fill", "Étirer"), ("None", "Taille réelle")), StyleGroup.None, Cd);

        // ===== Carte (§2.3) =====
        Num("card.cornerRadius", "Arrondi des coins", F, 18, 0, 36, 1, "px", Card, Cd);
        Num("card.border.thickness", "Épaisseur du contour", F, 1, 0, 12, 0.5, "px", Card, Cd);
        Choice("card.border.style", "Style du contour", F, "Solid", Choices(("Solid", "Uni"), ("Accent", "Dégradé d'accent")), Card, Cd);
        Text("card.image", "Image de fond", F, "", StyleTarget.None); // réglage de la carte (accesseur du module), pas d'un élément
        Num("card.image.opacity", "Opacité de l'image", F, 0.7, 0.05, 1, 0.05, "", StyleGroup.None, StyleTarget.None);
        Num("card.image.dim", "Voile sombre sur l'image", F, 0.35, 0, 0.9, 0.05, "", StyleGroup.None, StyleTarget.None);

        // ===== Jauges et graduations (§2.4) =====
        Choice("gauge.shape", "Forme de la jauge", F, "Arc", Choices(("Arc", "Arc 270°"), ("Full", "Cercle complet"), ("Half", "Demi-cercle")), Gau, Ga);
        Choice("gauge.style", "Style de la jauge", F, "Smooth", Choices(("Smooth", "Lisse"), ("Segments", "Segments"), ("Thin", "Fine"),
            ("Dots", "Pointillés"), ("Needle", "Compteur"), ("Pie", "Secteur"), ("Neon", "Néon"), ("Rays", "Rayons"), ("Double", "Double"),
            ("Capsule", "Capsule")), Gau, Ga | Ba);
        Num("gauge.thickness", "Épaisseur de la jauge", F, 1, 0.3, 3, 0.1, "×", Gau, Ga | Ba | Cu);
        Flag("gauge.ticks.show", "Graduations affichées", F, true, Gau, Ga);
        Choice("gauge.ticks.style", "Style des graduations", F, "Lines", Choices(("Lines", "Traits"), ("Dense", "Fines et serrées"),
            ("Majors", "Principales seules"), ("Dots", "Points"), ("Inner", "Intérieures"), ("Numbers", "Avec valeurs")), Gau, Ga);
        Num("gauge.max", "Maximum de l'échelle (0 = selon l'unité)", F, 0, 0, 100000, 1, "", StyleGroup.None, Ga | Ba | Cu);
        Flag("gauge.segmented", "Jauge en segments", F, false, StyleGroup.None, Ga | Ba);
        Flag("graph.fill", "Surface sous la courbe", Cv, true, StyleGroup.None, Cu);
        Num("graph.seconds", "Période affichée", Cv, 60, GraphSecondsMin, GraphSecondsMax, 5, "s", StyleGroup.None, Cu);
        Choice("graph.smoothing", "Lissage de la courbe", Cv, "Light", Choices(("None", "Aucun"), ("Light", "Léger"), ("Strong", "Fort")), StyleGroup.None, Cu);
        Num("graph.fillOpacity", "Opacité de la surface sous la courbe", Cv, 0.35, 0, 1, 0.05, "", StyleGroup.None, Cu);

        // ===== Halos et ombres (§2.5) =====
        Flag("effect.glow", "Halo des jauges", E, true, Gau, Ga | Ba);
        Flag("effect.shadow.enabled", "Ombre portée", E, false, Card, Cd);
        Num("effect.shadow.size", "Taille de l'ombre", E, 16, 0, 60, 1, "px", Card, Cd);
        Num("effect.shadow.opacity", "Opacité de l'ombre", E, 0.5, 0, 1, 0.05, "", Card, Cd);

        // ===== Animations (§2.6) =====
        Flag("anim.enabled", "Animations activées", A, true, Ani, StyleTarget.Tous | Sp);
        Num("anim.speed", "Durée des animations", A, 1, 0.3, 3, 0.1, "×", Ani, StyleTarget.Tous | Sp);
        Choice("anim.easing", "Style de mouvement", A, "Smooth", Choices(("Smooth", "Douce"), ("Elastic", "Élastique"), ("Bounce", "Rebond"),
            ("Back", "Dépassement"), ("Sine", "Sinusoïdale"), ("Snap", "Sèche"), ("Linear", "Linéaire")), Ani, StyleTarget.Tous | Sp);
        Flag("anim.fill", "Remplissage à l'apparition", A, true, Ani, Ga | Ba);
        Flag("effect.halo", "Halo derrière la pochette", E, false, StyleGroup.None, Cd);
        Num("effect.haloIntensity", "Opacité du halo de la pochette", E, 0.6, 0.1, 1, 0.05, "", StyleGroup.None, Cd);
        Choice("anim.entrance", "Apparition", A, "Slide", Choices(("Slide", "Glissé"), ("Fade", "Fondu"), ("Zoom", "Zoom"), ("Drop", "Chute"),
            ("Pop", "Surgir"), ("Flip", "Retourner"), ("None", "Aucune")), Ani, Cd);
        Choice("anim.hover", "Au survol", A, "None", Choices(("None", "Aucun"), ("Lift", "Soulèvement"), ("Glow", "Halo"),
            ("LiftGlow", "Soulèvement et halo")), Ani, Cd);
        Choice("anim.idle", "Au repos", A, "None", Choices(("None", "Aucun"), ("Breathe", "Respiration"), ("Float", "Flottement"),
            ("Pulse", "Contour pulsé")), Ani, Cd);

        // ===== Lecture en cours =====
        Choice("media.layout", "Disposition du lecteur", F, "Compact", Choices(("Compact", "Compacte"), ("Banner", "Bannière"), ("Vinyl", "Vinyle"),
            ("Sleeve", "Pochette et disque")), StyleGroup.None, Sp, "media");
        Choice("media.progress", "Barre de temps", F, "Line", Choices(("None", "Aucune"), ("Line", "Fine"), ("Thick", "Épaisse"),
            ("Segments", "Segments")), StyleGroup.None, Sp, "media");
        Flag("media.buttonBackground", "Fond des boutons", F, true, StyleGroup.None, Sp, "media");
        Flag("media.spin", "Rotation du disque pendant la lecture", A, true, StyleGroup.None, Sp, "media");
        Choice("media.coverCorners", "Arrondi de la pochette", F, "Auto", Choices(("Auto", "Selon la disposition"), ("Square", "Carré"), ("Small", "Léger"),
            ("Medium", "Moyen"), ("Large", "Fort"), ("Round", "Rond")), StyleGroup.None, Sp, "media");
        Choice("media.iconSet", "Jeu d'icônes", F, "Classic", Choices(("Classic", "Classique"), ("Solid", "Plein"), ("Double", "Double"),
            ("Chevron", "Chevron"), ("Neon", "Néon")), StyleGroup.None, Sp, "media");
        Choice("media.bg", "Fond de lecture", F, "None", Choices(("None", "Aucun"), ("Cover", "Pochette fixe"), ("Animated", "Pochette animée")),
            StyleGroup.None, Sp, "media");
        Num("media.bg.blur", "Flou du fond", F, 0.6, 0, 1, 0.05, "", StyleGroup.None, Sp, "media");
        Choice("media.bg.style", "Animation du fond", A, "KenBurns", Choices(("KenBurns", "Zoom et glissement"), ("Zoom", "Zoom"),
            ("Pan", "Glissement"), ("Rotate", "Rotation")), StyleGroup.None, Sp, "media");
        Num("media.bg.duration", "Durée de l'animation du fond", A, 16, 2, 60, 1, "s", StyleGroup.None, Sp, "media");
        Num("media.bg.zoom", "Amplitude du zoom", A, 0.25, 0, 0.8, 0.05, "", StyleGroup.None, Sp, "media");
        Num("media.bg.pan", "Amplitude du glissement", A, 0.06, 0, 0.25, 0.01, "", StyleGroup.None, Sp, "media");

        // ===== Visualiseur, volume, disques =====
        Choice("visualizer.style", "Forme du visualiseur", F, "Bars", Choices(("Bars", "Barres"), ("Mirror", "Onde miroir"), ("Circle", "Anneau")),
            StyleGroup.None, Sp, "visualizer");
        Num("visualizer.bars", "Nombre de barres", F, 32, 8, 96, 4, "", StyleGroup.None, Sp, "visualizer");
        Num("visualizer.sensitivity", "Sensibilité", F, 1, 0.4, 2.5, 0.1, "×", StyleGroup.None, Sp, "visualizer");
        Choice("volume.style", "Forme du volume", F, "Vertical", Choices(("Vertical", "Vertical"), ("Horizontal", "Horizontal"), ("Circle", "Cercle"),
            ("Half", "Demi-cercle"), ("Segments", "Segments"), ("Column", "Colonne épaisse"), ("Thick", "Barre épaisse"), ("Blocks", "Blocs"), ("Rays", "Égaliseur"),
            ("Neon", "Néon"), ("Dots", "Points"), ("Wave", "Onde")), StyleGroup.None, Sp, "volumemixer");
        Choice("disk.style", "Forme des disques", F, "Ring", Choices(("Ring", "Anneaux"), ("Bar", "Lignes")), StyleGroup.None, Sp, "disk");

        // ===== Barres de capteurs =====
        Choice("sensorbars.style", "Forme des barres", F, "Segments", Choices(("Solid", "Pleine"), ("Segments", "Segments"), ("Gradient", "Dégradé")),
            StyleGroup.None, Sp | Ba, "sensorbars");
        Choice("sensorbars.orientation", "Sens des barres", F, "Horizontal", Choices(("Horizontal", "Horizontal"), ("Vertical", "Vertical")),
            StyleGroup.None, Sp | Ba, "sensorbars");
        Num("sensorbars.segments", "Nombre de segments", F, 18, 4, 40, 1, "", StyleGroup.None, Sp | Ba, "sensorbars");
        Num("sensorbars.width", "Épaisseur des barres", F, 16, 6, 80, 1, "px", StyleGroup.None, Sp | Ba, "sensorbars");
        Num("sensorbars.height", "Longueur des barres", F, 220, 60, 500, 5, "px", StyleGroup.None, Sp | Ba, "sensorbars");
        Num("sensorbars.spacing", "Espacement des barres", F, 12, 4, 60, 1, "px", StyleGroup.None, Sp | Ba, "sensorbars");
        Num("sensorbars.cornerRadius", "Arrondi des barres", F, 4, 0, 40, 1, "px", StyleGroup.None, Sp | Ba, "sensorbars");
        Flag("sensorbars.glow", "Halo des barres", E, true, StyleGroup.None, Sp | Ba, "sensorbars");
        Flag("sensorbars.alert", "Barre colorée au-delà du seuil", C, true, StyleGroup.None, Sp | Ba, "sensorbars");
        Num("sensorbars.alertPercent", "Seuil d'alerte", C, 85, 10, 100, 5, "%", StyleGroup.None, Sp | Ba, "sensorbars");
        Color("sensorbars.alertColor", "Couleur d'alerte", C, "#FFFF3B30", StyleGroup.None, Sp | Ba, "sensorbars");

        // ===== Courbes de températures =====
        Num("temp.thickness", "Épaisseur des courbes", F, 2, 0.5, 8, 0.5, "px", StyleGroup.None, Sp | Cu, "temperatures");
        Flag("temp.fill", "Dégradé sous les courbes", F, true, StyleGroup.None, Sp | Cu, "temperatures");
        Num("temp.min", "Bas de l'échelle", F, 20, 0, 150, 1, "°C", StyleGroup.None, Sp | Cu, "temperatures");
        Num("temp.max", "Haut de l'échelle", F, 100, 0, 150, 1, "°C", StyleGroup.None, Sp | Cu, "temperatures");
        Color("temp.cpuColor", "Couleur de la courbe du processeur", C, "#FF00E0FF", StyleGroup.None, Sp | Cu, "temperatures");
        Color("temp.gpuColor", "Couleur de la courbe de la carte graphique", C, "#FFFF5A36", StyleGroup.None, Sp | Cu, "temperatures");

        // ===== Horloge (un seul module, plusieurs styles) =====
        Choice("clock.style", "Style de l'horloge", F, ClockStyles.Tiles, Choices(ClockStyles.All.Select(s => (s.Id, s.Label)).ToArray()), StyleGroup.None, Sp, "clock");
        Flag("clock.hour12", "Affichage sur 12 heures", T, false, StyleGroup.None, Sp, "clock");
        Flag("clock.seconds", "Afficher les secondes", T, true, StyleGroup.None, Sp, "clock");
        Flag("clock.date", "Afficher la date", T, true, StyleGroup.None, Sp, "clock");
        Choice("clock.dateFormat", "Format de la date", T, ClockFormat.DefaultDateFormat, Choices(ClockFormat.DateFormats.Select(f => (f.Id, f.Label)).ToArray()), StyleGroup.None, Sp, "clock");
        Flag("clock.smooth", "Trotteuse fluide (style rond)", A, false, StyleGroup.None, Sp, "clock");
        Choice("clock.timeZone", "Fuseau horaire", T, "", Choices(new[] { ("", "Fuseau de l'ordinateur") }.Concat(ClockFormat.SystemZones().Select(z => (z.Id, z.Label))).ToArray()), StyleGroup.None, Sp, "clock");
        Text("clock.label", "Libellé (ville)", T, "", Sp, "clock");
        Color("clock.tileColor", "Couleur des cases et volets", C, "#FFF7931E", StyleGroup.None, Sp, "clock");

        // ===== Calendrier (agenda : semaine, numéros, jours fériés, pastilles, prochains rendez-vous) =====
        Choice("calendar.layout", "Place des rendez-vous", F, "Bottom", Choices(("Bottom", "Sous le mois"), ("Side", "À droite du mois")), StyleGroup.None, Sp, "calendar");
        Choice("calendar.dayShape", "Forme des cases", F, "Round", Choices(("Round", "Rondes"), ("Square", "Carrées, coins arrondis")), StyleGroup.None, Sp, "calendar");
        Flag("calendar.dayFill", "Fond sur toutes les cases", C, false, StyleGroup.None, Sp, "calendar");
        Choice("calendar.firstDay", "Premier jour de la semaine", F, AgendaFirstDay.Monday,
            Choices((AgendaFirstDay.Monday, "Lundi"), (AgendaFirstDay.Sunday, "Dimanche")), StyleGroup.None, Sp, "calendar");
        Flag("calendar.weekNumbers", "Numéros de semaine (ISO)", T, false, StyleGroup.None, Sp, "calendar");
        Flag("calendar.holidays", "Jours fériés français", T, true, StyleGroup.None, Sp, "calendar");
        Flag("calendar.dots", "Pastilles sur les jours avec événement", C, true, StyleGroup.None, Sp, "calendar");
        Num("calendar.upcoming", "Prochains rendez-vous listés", F, ExtraWidgetSettings.DefaultCalendarUpcoming, 0, ExtraWidgetSettings.MaxCalendarUpcoming, 1, "",
            StyleGroup.None, Sp, "calendar");

        // ===== Météo (jours, heure par heure, informations, unités, icônes animées) =====
        Num("weather.days", "Jours de prévision", F, WeatherFormat.DefaultDays, 1, WeatherFormat.MaxDays, 1, "", StyleGroup.None, Sp, "weather");
        Flag("weather.hourly", "Prévision heure par heure", F, false, StyleGroup.None, Sp, "weather");
        Num("weather.hours", "Nombre d'heures affichées", F, WeatherFormat.DefaultHours, 1, WeatherFormat.MaxHours, 1, "", StyleGroup.None, Sp, "weather");
        Flag("weather.feels", "Température ressentie", T, true, StyleGroup.None, Sp, "weather");
        Flag("weather.humidity", "Humidité", T, true, StyleGroup.None, Sp, "weather");
        Flag("weather.wind", "Vitesse du vent", T, true, StyleGroup.None, Sp, "weather");
        Flag("weather.windDirection", "Direction du vent", T, true, StyleGroup.None, Sp, "weather");
        Flag("weather.rain", "Pluie (probabilité et quantité)", T, false, StyleGroup.None, Sp, "weather");
        Flag("weather.uv", "Indice UV dans la météo", T, false, StyleGroup.None, Sp, "weather");
        Flag("weather.pressure", "Pression atmosphérique", T, false, StyleGroup.None, Sp, "weather");
        Choice("weather.temperatureUnit", "Unité de température", T, WeatherUnits.Celsius,
            Choices(WeatherUnits.Temperatures.Select(u => (u.Id, u.Label)).ToArray()), StyleGroup.None, Sp, "weather");
        Choice("weather.windUnit", "Unité de vitesse du vent", T, WeatherUnits.Kmh,
            Choices(WeatherUnits.Winds.Select(u => (u.Id, u.Label)).ToArray()), StyleGroup.None, Sp, "weather");
        Flag("weather.updated", "Heure de la dernière mise à jour", T, true, StyleGroup.None, Sp, "weather");
        Flag("weather.animate", "Icônes animées", A, true, StyleGroup.None, Sp, "weather");
        Flag("weather.animateSmall", "Animer aussi les petites icônes", A, false, StyleGroup.None, Sp, "weather");

        // ===== Lune (informations, disque, halo, transition) =====
        Flag("moon.phase", "Nom de la phase", T, true, StyleGroup.None, Sp, "moon");
        Flag("moon.illumination", "Éclairement", T, true, StyleGroup.None, Sp, "moon");
        Flag("moon.age", "Âge de la Lune", T, true, StyleGroup.None, Sp, "moon");
        Choice("moon.next", "Prochaines phases", T, MoonNextModes.Three, Choices(MoonNextModes.All.Select(m => (m.Id, m.Label)).ToArray()), StyleGroup.None, Sp, "moon");
        Flag("moon.riseSet", "Lever et coucher", T, false, StyleGroup.None, Sp, "moon");
        Flag("moon.distance", "Distance à la Terre", T, false, StyleGroup.None, Sp, "moon");
        Choice("moon.style", "Style du disque", F, MoonStyles.Photo, Choices(MoonStyles.All.Select(m => (m.Id, m.Label)).ToArray()), StyleGroup.None, Sp, "moon");
        Num("moon.size", "Taille du disque", F, ExtraWidgetSettings.DefaultMoonSize, 60, 260, 2, "px", StyleGroup.None, Sp, "moon");
        Flag("moon.halo", "Halo autour du disque", E, true, StyleGroup.None, Sp, "moon");
        Num("moon.haloSize", "Étendue du halo", E, 1, 0.5, 2.5, 0.05, "×", StyleGroup.None, Sp, "moon");
        Num("moon.haloOpacity", "Intensité du halo de la Lune", E, 1, 0, 2, 0.05, "×", StyleGroup.None, Sp, "moon");
        Flag("moon.animate", "Transition animée de la phase", A, true, StyleGroup.None, Sp, "moon");

        // ===== Soleil (crépuscules, heure dorée, midi solaire, fuseau des heures, animation) =====
        Flag("sun.civil", "Crépuscule civil", T, false, StyleGroup.None, Sp, "sun");
        Flag("sun.nautical", "Crépuscule nautique", T, false, StyleGroup.None, Sp, "sun");
        Flag("sun.astronomical", "Crépuscule astronomique", T, false, StyleGroup.None, Sp, "sun");
        Flag("sun.golden", "Heure dorée", T, false, StyleGroup.None, Sp, "sun");
        Flag("sun.noon", "Midi solaire", T, false, StyleGroup.None, Sp, "sun");
        Flag("sun.dayLength", "Durée du jour", T, true, StyleGroup.None, Sp, "sun");
        Flag("sun.next", "Prochain événement", T, true, StyleGroup.None, Sp, "sun");
        Flag("sun.pcTime", "Afficher à l'heure du PC", T, false, StyleGroup.None, Sp, "sun");
        Flag("sun.arc", "Arc de la course du soleil", F, true, StyleGroup.None, Sp, "sun");
        Flag("sun.animate", "Soleil animé", A, true, StyleGroup.None, Sp, "sun");

        // ===== Qualité de l'air (indice, forme, polluants, courbe, couleurs des niveaux, anneau animé) =====
        Choice("air.scale", "Indice", T, AirScales.Eu, Choices(AirScales.All.Select(a => (a.Id, a.Label)).ToArray()), StyleGroup.None, Sp, "airquality");
        Choice("air.shape", "Forme de l'indicateur", F, AirShapes.Ring, Choices(AirShapes.All.Select(a => (a.Id, a.Label)).ToArray()), StyleGroup.None, Sp, "airquality");
        Flag("air.pm25", "PM2.5", T, true, StyleGroup.None, Sp, "airquality");
        Flag("air.pm10", "PM10", T, true, StyleGroup.None, Sp, "airquality");
        Flag("air.no2", "Dioxyde d'azote (NO₂)", T, true, StyleGroup.None, Sp, "airquality");
        Flag("air.o3", "Ozone (O₃)", T, true, StyleGroup.None, Sp, "airquality");
        Flag("air.so2", "Dioxyde de soufre (SO₂)", T, false, StyleGroup.None, Sp, "airquality");
        Flag("air.co", "Monoxyde de carbone (CO)", T, false, StyleGroup.None, Sp, "airquality");
        Flag("air.pollen", "Pollen (Europe)", T, false, StyleGroup.None, Sp, "airquality");
        Flag("air.uv", "Indice UV dans la qualité de l'air", T, false, StyleGroup.None, Sp, "airquality");
        Flag("air.curve", "Courbe d'évolution", F, false, StyleGroup.None, Sp, "airquality");
        Num("air.curveHours", "Heures de part et d'autre sur la courbe", F, AirFormat.DefaultCurveHours, AirFormat.MinCurveHours, AirFormat.MaxCurveHours, 1, "h",
            StyleGroup.None, Sp, "airquality");
        Color("air.color1", "Couleur du niveau 1 (le meilleur)", C, AirLevels.EuColors[0], StyleGroup.None, Sp, "airquality");
        Color("air.color2", "Couleur du niveau 2", C, AirLevels.EuColors[1], StyleGroup.None, Sp, "airquality");
        Color("air.color3", "Couleur du niveau 3", C, AirLevels.EuColors[2], StyleGroup.None, Sp, "airquality");
        Color("air.color4", "Couleur du niveau 4", C, AirLevels.EuColors[3], StyleGroup.None, Sp, "airquality");
        Color("air.color5", "Couleur du niveau 5", C, AirLevels.EuColors[4], StyleGroup.None, Sp, "airquality");
        Color("air.color6", "Couleur du niveau 6 (le pire)", C, AirLevels.EuColors[5], StyleGroup.None, Sp, "airquality");
        Flag("air.animate", "Anneau animé", A, true, StyleGroup.None, Sp, "airquality");

        // ===== Barre de recherche =====
        Color("search.color", "Couleur de la barre", C, "#FF1B1D22", StyleGroup.None, Sp | Cd, "searchbar");
        Num("search.opacity", "Opacité de la barre", C, 0.85, 0, 1, 0.01, "", StyleGroup.None, Sp | Cd, "searchbar");
        Color("search.border.color", "Couleur du contour de la barre", C, "#FFFFFFFF", StyleGroup.None, Sp | Cd, "searchbar");
        Num("search.border.opacity", "Opacité du contour de la barre", C, 0.2, 0, 1, 0.01, "", StyleGroup.None, Sp | Cd, "searchbar");
        Num("search.width", "Largeur de la barre", P, 420, 240, 1200, 10, "px", StyleGroup.None, Sp | Cd, "searchbar");
        Num("search.height", "Hauteur de la barre", P, 42, 28, 90, 1, "px", StyleGroup.None, Sp | Cd, "searchbar");
        Num("search.popupOpacity", "Opacité de la fenêtre de saisie", C, 0.96, 0, 1, 0.01, "", StyleGroup.None, Sp | Cd, "searchbar");

        // ===== Barre de raccourcis (dock) =====
        Color("dock.color", "Couleur de la carte du dock", C, "#FF232530", StyleGroup.None, Sp | Cd, "shortcuts");
        Num("dock.panelOpacity", "Opacité de la carte du dock", C, 0.88, 0, 1, 0.01, "", StyleGroup.None, Sp | Cd, "shortcuts");
        Color("dock.border.color", "Couleur du contour du dock", C, "#FFFFFFFF", StyleGroup.None, Sp | Cd, "shortcuts");
        Num("dock.borderOpacity", "Opacité du contour du dock", C, 0.25, 0, 1, 0.01, "", StyleGroup.None, Sp | Cd, "shortcuts");
        Num("dock.cornerRadius", "Arrondi du dock", F, 32, 0, 40, 1, "px", StyleGroup.None, Sp | Cd, "shortcuts");
        Choice("dock.orientation", "Orientation du dock", P, "Horizontal", Choices(("Horizontal", "Horizontale"), ("Vertical", "Verticale")),
            StyleGroup.None, Sp, "shortcuts");
        Choice("dock.animDirection", "Sens de l'animation des icônes", A, "Up", Choices(("Up", "Vers le haut"), ("Down", "Vers le bas"),
            ("Left", "Vers la gauche"), ("Right", "Vers la droite")), StyleGroup.None, Sp, "shortcuts");
        Num("dock.iconSize", "Taille des icônes du dock", P, 50, 16, 160, 1, "px", StyleGroup.None, Sp, "shortcuts");
        Num("dock.iconSpacing", "Espacement des icônes du dock", P, 6, 0, 60, 1, "px", StyleGroup.None, Sp, "shortcuts");

        // ===== Alertes =====
        Color("alert.color", "Couleur de la carte des alertes", C, "#FF1A1C27", StyleGroup.None, Sp | Cd, "alerts");
        Num("alert.opacity", "Opacité de la carte des alertes", C, 0.96, 0, 1, 0.01, "", StyleGroup.None, Sp | Cd, "alerts");
        Num("alert.cornerRadius", "Arrondi des alertes", F, 18, 0, 36, 1, "px", StyleGroup.None, Sp | Cd, "alerts");
        Flag("alert.autoAccent", "Couleur selon le type d'alerte", C, true, StyleGroup.None, Sp, "alerts");
        Color("alert.accent", "Couleur d'accent des alertes", C, "#FF00E0FF", StyleGroup.None, Sp, "alerts");
        Color("alert.text", "Couleur du titre des alertes", C, "#FFF2F3F7", StyleGroup.None, Sp, "alerts");
        Color("alert.subText", "Couleur du message des alertes", C, "#FF9A9DB2", StyleGroup.None, Sp, "alerts");
        Flag("alert.border", "Contour des alertes", F, true, StyleGroup.None, Sp | Cd, "alerts");
        Flag("alert.glow", "Halo des alertes", E, true, StyleGroup.None, Sp | Cd, "alerts");
        Choice("alert.position", "Position des alertes", P, "BottomRight", Choices(("BottomRight", "En bas à droite"), ("TopRight", "En haut à droite"),
            ("BottomLeft", "En bas à gauche"), ("TopLeft", "En haut à gauche")), StyleGroup.None, Sp, "alerts");
        Num("alert.scale", "Taille des alertes", P, 1, 0.7, 1.5, 0.05, "×", StyleGroup.None, Sp, "alerts");

        // ===== Tuiles et écran de la Switch =====
        Choice("deck.tile.style", "Style des tuiles", F, "Glass", Choices(("Glass", "Verre"), ("Flat", "À plat")), StyleGroup.None, Sp, "deck");
        Num("deck.tile.size", "Taille des tuiles", P, 120, DeckLimits.MinTileSize, DeckLimits.MaxTileSize, 5, "px", StyleGroup.None, Sp, "deck");
        Num("deck.tile.iconScale", "Taille des icônes des tuiles", P, 0.5, DeckLimits.MinIconScale, DeckLimits.MaxIconScale, 0.05, "×", StyleGroup.None, Sp, "deck");
        Flag("deck.tile.names", "Nom des tuiles affiché", T, true, StyleGroup.None, Sp, "deck");
        Add(new StyleProperty { Key = "deck.tile.nameFont", Label = "Police du nom des tuiles", Section = T, Type = StyleType.Font, Default = "Segoe UI", Targets = Sp, Module = "deck" });
        Num("deck.tile.nameSize", "Taille du nom des tuiles (0 = automatique)", T, 0, 0, 40, 1, "pt", StyleGroup.None, Sp, "deck");
        Color("deck.tile.nameColor", "Couleur du nom des tuiles", T, "#FFE8E9EE", StyleGroup.None, Sp, "deck");
        Color("deck.tile.color", "Fond des tuiles", C, "#FF232530", StyleGroup.None, Sp, "deck");
        Color("deck.tile.wellColor", "Couleur du creux des tuiles", C, "#FF040406", StyleGroup.None, Sp, "deck");
        Color("deck.tile.dangerColor", "Rouge d'alerte et de coupure", C, "#FFE5483E", StyleGroup.None, Sp, "deck");
        Num("deck.tile.columns", "Colonnes de tuiles (0 = automatique)", P, 0, 0, DeckLimits.MaxColumns, 1, "", StyleGroup.None, Sp, "deck");
        Num("deck.apps.opacity", "Opacité des tuiles", C, 1, 0, 1, 0.05, "", StyleGroup.None, Sp, "deck");
        Flag("deck.apps.bg.enabled", "Carte derrière les tuiles", C, false, StyleGroup.None, Sp, "deck");
        Color("deck.apps.bg.color", "Couleur de la carte des tuiles", C, "#FF1E2130", StyleGroup.None, Sp, "deck");
        Num("deck.apps.bg.opacity", "Opacité de la carte des tuiles", C, 0.6, 0, 1, 0.05, "", StyleGroup.None, Sp, "deck");
        Flag("deck.apps.wells", "Creux des tuiles", F, true, StyleGroup.None, Sp, "deck");
        Color("deck.page.color", "Couleur de fond de la page", C, "#0B0C10", StyleGroup.None, Sp, "deck");
        Num("deck.page.dim", "Assombrissement de l'image de fond", C, 0.35, 0, 0.9, 0.05, "", StyleGroup.None, Sp, "deck");
        Num("deck.clock.opacity", "Opacité de l'horloge", C, 1, 0, 1, 0.05, "", StyleGroup.None, Sp, "deck");
        Color("deck.keyboard.color", "Fond du clavier de la Switch", C, "#FF18191F", StyleGroup.None, Sp, "deck");
        Color("deck.keyboard.keyColor", "Touches du clavier de la Switch", C, "#FF2C2D35", StyleGroup.None, Sp, "deck");
        Color("deck.keyboard.textColor", "Texte du clavier de la Switch", C, "#FFF2F3F5", StyleGroup.None, Sp, "deck");

        // ===== Mode console : couleurs qui surchargent le thème console choisi (la valeur affichée est celle du thème console) =====
        Color("console.accent", "Couleur d'accent de la console", C, "#FF5B8DEF", StyleGroup.None, Sp, "console");
        Color("console.background", "Couleur de fond de la console", C, "#FF07090E", StyleGroup.None, Sp, "console");
        Color("console.text", "Couleur du texte de la console", C, "#FFFFFFFF", StyleGroup.None, Sp, "console");

        // ===== Suivi du thème : tant qu'une valeur n'est pas modifiée, elle est celle du thème =====
        Follow("search.color", "card.color");
        Follow("search.border.color", "card.border.color");
        Follow("dock.color", "card.color");
        Follow("dock.border.color", "card.border.color");
        Follow("alert.color", "card.color");
        Follow("alert.cornerRadius", "card.cornerRadius");
        Follow("alert.accent", "color.accentStart");
        Follow("alert.text", "color.text");
        Follow("alert.subText", "color.subText");
        Follow("deck.tile.nameFont", "text.font");
        Follow("deck.tile.nameColor", "color.text");
        Follow("deck.tile.color", "card.color");
    }
}
