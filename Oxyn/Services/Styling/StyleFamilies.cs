namespace Oxyn.Services.Styling;

/// <summary>
/// Famille d'un élément d'un widget : ce qu'il est réellement (texte, jauge ronde, barre, courbe, liste, bouton…). Un élément porte
/// plusieurs familles à la fois (un anneau = jauge + texte). Les familles d'un widget sont déduites de son arbre visuel
/// (<c>WidgetFamilies</c>), jamais écrites à la main pour chaque widget.
/// </summary>
[Flags]
public enum ElementFamily
{
    None = 0,
    /// <summary>Texte (TextBlock).</summary>
    Text = 1,
    /// <summary>Jauge ronde (RadialGauge).</summary>
    Gauge = 2,
    /// <summary>Barre de charge (LinearGauge).</summary>
    Bar = 4,
    /// <summary>Courbe d'historique (Sparkline, courbe de températures, courbe de qualité de l'air).</summary>
    Curve = 8,
    /// <summary>Liste de lignes (disques, applications, périphériques).</summary>
    List = 16,
    /// <summary>Bouton réglable (ButtonPart).</summary>
    Button = 32,
    /// <summary>Image ou disque de pochette.</summary>
    Image = 64,
    /// <summary>Icône ou dessin animé (météo, Lune, Soleil, anneau de la qualité de l'air, trotteuse).</summary>
    Animated = 128,
    /// <summary>Spectre audio.</summary>
    Spectrum = 256,
    /// <summary>Barre de temps du lecteur.</summary>
    TimeBar = 512,
    /// <summary>Curseur de volume.</summary>
    Slider = 1024,
    /// <summary>Déclaré explicitement : l'élément se peint avec le dégradé d'accent (jour du calendrier, éclair de la souris…).</summary>
    Accent = 2048,
    /// <summary>Halo coloré derrière la pochette (module « Lecture en cours »).</summary>
    Halo = 8192,
    /// <summary>Zone teintée (case de statistique, piste) : fond « TileBrush ».</summary>
    Zone = 16384
}

/// <summary>
/// Table UNIQUE « paramètre partagé → familles qui l'utilisent ». Un paramètre n'est proposé (au niveau Carte ou pour un élément) que si
/// au moins une de ces familles est présente dans le widget (ou dans l'élément). Les paramètres absents de la table ne dépendent pas
/// d'une famille (carte, position, taille, masquage) : leurs règles restent dans le catalogue (<see cref="StyleProperty.Targets"/>).
/// </summary>
public static class StyleFamilies
{
    private const ElementFamily Painted = ElementFamily.Gauge | ElementFamily.Bar | ElementFamily.Curve | ElementFamily.Spectrum
        | ElementFamily.TimeBar | ElementFamily.Slider | ElementFamily.Accent | ElementFamily.Image | ElementFamily.Button;

    private const ElementFamily Moving = ElementFamily.Gauge | ElementFamily.Bar | ElementFamily.Curve | ElementFamily.Animated | ElementFamily.Image;

    private static readonly Dictionary<string, ElementFamily> Table = new(StringComparer.Ordinal)
    {
        // Couleurs
        ["color.accentStart"] = Painted,
        ["color.accentEnd"] = Painted,
        ["color.text"] = ElementFamily.Text,
        ["color.subText"] = ElementFamily.Text,
        ["color.button"] = ElementFamily.Button,
        ["button.textColor"] = ElementFamily.Button,
        ["button.hoverColor"] = ElementFamily.Button,
        ["button.glyph"] = ElementFamily.Button,
        ["element.color"] = ElementFamily.Gauge | ElementFamily.Bar | ElementFamily.Curve | ElementFamily.Text,
        ["card.zones.show"] = ElementFamily.Zone,
        ["card.zones.color"] = ElementFamily.Zone,
        ["card.zones.opacity"] = ElementFamily.Zone,
        // Texte
        ["text.font"] = ElementFamily.Text,
        ["text.numberFont"] = ElementFamily.Text,
        ["text.scale"] = ElementFamily.Text,
        ["text.relativeScale"] = ElementFamily.Text,
        ["text.size"] = ElementFamily.Text,
        ["text.custom"] = ElementFamily.Text,
        ["text.uppercase"] = ElementFamily.Text,
        // Jauges, barres, courbes
        ["gauge.shape"] = ElementFamily.Gauge,
        ["gauge.ticks.show"] = ElementFamily.Gauge,
        ["gauge.ticks.style"] = ElementFamily.Gauge,
        ["gauge.style"] = ElementFamily.Gauge | ElementFamily.Bar,
        ["gauge.segmented"] = ElementFamily.Gauge | ElementFamily.Bar,
        ["gauge.thickness"] = ElementFamily.Gauge | ElementFamily.Bar | ElementFamily.Curve,
        ["gauge.max"] = ElementFamily.Gauge | ElementFamily.Bar | ElementFamily.Curve,
        ["graph.fill"] = ElementFamily.Curve,
        ["graph.seconds"] = ElementFamily.Curve,
        ["graph.smoothing"] = ElementFamily.Curve,
        ["graph.fillOpacity"] = ElementFamily.Curve,
        // Effets et animations
        ["effect.glow"] = ElementFamily.Gauge | ElementFamily.Bar | ElementFamily.Spectrum,
        ["anim.enabled"] = Moving,
        ["anim.speed"] = Moving,
        ["anim.easing"] = ElementFamily.Gauge | ElementFamily.Bar,
        ["anim.fill"] = ElementFamily.Gauge | ElementFamily.Bar,
        ["effect.halo"] = ElementFamily.Halo,
        ["effect.haloIntensity"] = ElementFamily.Halo,
    };

    public static bool DependsOnFamily(string key) => Table.ContainsKey(key);

    /// <summary>Vrai si une des <paramref name="present"/> familles utilise le paramètre (ou si le paramètre ne dépend d'aucune famille).</summary>
    public static bool Needed(string key, ElementFamily present) => !Table.TryGetValue(key, out var users) || (users & present) != 0;
}
