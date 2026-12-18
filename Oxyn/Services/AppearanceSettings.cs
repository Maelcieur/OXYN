using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Oxyn.Services.Styling;

namespace Oxyn.Services;

/// <summary>Réglage sérialisable qui notifie ses changements, pour être lié directement à la fenêtre Paramètres.</summary>
public abstract class ObservableSettings : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
    }

    protected void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// Apparence complète : thème global de l'application, ou style propre d'un module quand
/// celui-ci n'hérite pas du thème global. Les couleurs sont en hexadécimal ARGB.
/// </summary>
public sealed class ThemeSettings : ObservableSettings
{
    private string _gaugeStartColor = "#FF00E0FF";
    private string _gaugeEndColor = "#FF8B5CFF";
    private string _textColor = "#FFE8E9EE";
    private string _subTextColor = "#FF9A9DAC";
    private string _textFont = "Segoe UI";
    private string _numberFont = "Bahnschrift SemiBold";
    private double _panelOpacity = 0.88;
    private double _borderOpacity = 0.2;
    private double _cornerRadius = 18;
    private string _gaugeShape = "Arc";
    private double _gaugeThickness = 1;
    private bool _showTicks = true;
    private bool _glow = true;
    private bool _animationsEnabled = true;
    private double _animationSpeed = 1;
    private string _animationEasing = "Smooth";
    private bool _introAnimation = true;
    private string _entranceStyle = "Slide";
    private string _panelColor = "#FF232530";
    private string _buttonColor = "#22FFFFFF";

    /// <summary>Couleurs du dégradé ; la couleur d'accent de toute l'interface en découle.</summary>
    public string GaugeStartColor { get => _gaugeStartColor; set => Set(ref _gaugeStartColor, value); }
    public string GaugeEndColor { get => _gaugeEndColor; set => Set(ref _gaugeEndColor, value); }
    public string TextColor { get => _textColor; set => Set(ref _textColor, value); }
    public string SubTextColor { get => _subTextColor; set => Set(ref _subTextColor, value); }
    /// <summary>Fond des boutons des modules (lecture, mixeur, sorties audio…).</summary>
    public string ButtonColor { get => _buttonColor; set => Set(ref _buttonColor, value); }
    private bool _showTiles = true;
    private string _tileColor = "#FFFFFFFF";
    private double _tileOpacity = 0.08;

    /// <summary>Bulles plus claires à l'intérieur des modules (tuiles, lignes des listes) ; faux = transparentes.</summary>
    public bool ShowTiles { get => _showTiles; set => Set(ref _showTiles, value); }
    public string TileColor { get => _tileColor; set => Set(ref _tileColor, value); }
    /// <summary>Intensité des bulles (opacité de leur couleur).</summary>
    public double TileOpacity { get => _tileOpacity; set => Set(ref _tileOpacity, value); }

    private string _borderColor = "#FFFFFFFF";
    /// <summary>Couleur du contour de la carte (son intensité reste réglée par l'opacité du contour).</summary>
    public string BorderColor { get => _borderColor; set => Set(ref _borderColor, value); }
    /// <summary>Couleur de fond de la carte ; un léger dégradé (plus clair en haut) en est dérivé.</summary>
    public string PanelColor { get => _panelColor; set => Set(ref _panelColor, value); }

    /// <summary>Nom d'une police installée, ou "@fichier#Famille" pour une police importée.</summary>
    public string TextFont { get => _textFont; set => Set(ref _textFont, value); }
    public string NumberFont { get => _numberFont; set => Set(ref _numberFont, value); }

    private double _fontScale = 1;
    /// <summary>Taille des textes (multiplicateur : 1 = taille d'origine).</summary>
    public double FontScale { get => _fontScale; set => Set(ref _fontScale, value); }

    public double PanelOpacity { get => _panelOpacity; set => Set(ref _panelOpacity, value); }
    public double BorderOpacity { get => _borderOpacity; set => Set(ref _borderOpacity, value); }
    public double CornerRadius { get => _cornerRadius; set => Set(ref _cornerRadius, value); }

    /// <summary>"Arc" (270°), "Full" (cercle complet) ou "Half" (demi-cercle).</summary>
    public string GaugeShape { get => _gaugeShape; set => Set(ref _gaugeShape, value); }
    private string _tickStyle = "Lines";
    /// <summary>Graduations : "Lines", "Dense", "Majors", "Dots", "Inner" ou "Numbers".</summary>
    public string TickStyle { get => _tickStyle; set => Set(ref _tickStyle, value); }
    private string _gaugeStyle = "Smooth";
    /// <summary>
    /// Dessin des jauges : "Smooth" (lisse), "Segments", "Thin" (fine), "Dots" (pointillés), "Needle" (compteur),
    /// "Pie" (secteur), "Neon", "Rays" (rayons), "Double" (arc + écho) ou "Capsule".
    /// </summary>
    public string GaugeStyle { get => _gaugeStyle; set => Set(ref _gaugeStyle, value); }
    /// <summary>Multiplicateur de l'épaisseur des anneaux.</summary>
    public double GaugeThickness { get => _gaugeThickness; set => Set(ref _gaugeThickness, value); }
    public bool ShowTicks { get => _showTicks; set => Set(ref _showTicks, value); }
    public bool Glow { get => _glow; set => Set(ref _glow, value); }

    public bool AnimationsEnabled { get => _animationsEnabled; set => Set(ref _animationsEnabled, value); }
    /// <summary>Multiplicateur de durée des animations (plus grand = plus lent).</summary>
    public double AnimationSpeed { get => _animationSpeed; set => Set(ref _animationSpeed, value); }
    /// <summary>"Smooth", "Elastic", "Bounce", "Back", "Sine", "Snap" ou "Linear".</summary>
    public string AnimationEasing { get => _animationEasing; set => Set(ref _animationEasing, value); }
    /// <summary>Remplissage des jauges depuis zéro à l'apparition.</summary>
    public bool IntroAnimation { get => _introAnimation; set => Set(ref _introAnimation, value); }
    /// <summary>
    /// Apparition d'un module : "Slide" (fondu glissé, comme avant), "Fade" (fondu seul), "Zoom" (léger
    /// agrandissement), "Drop" (tombe d'en haut), "Pop" (surgit en grossissant), "Flip" (se déplie) ou "None".
    /// Une valeur inconnue est traitée comme "Slide".
    /// </summary>
    public string EntranceStyle
    {
        get => _entranceStyle;
        set
        {
            if (_entranceStyle == value) return;
            _entranceStyle = value;
            Raise(nameof(EntranceStyle));
            Raise(nameof(FadeIn));
        }
    }

    /// <summary>
    /// Ancien réglage « apparition en fondu », dérivé de <see cref="EntranceStyle"/> et conservé pour deux raisons :
    /// les anciennes configs (FadeIn=false) migrent vers "None", et une version précédente d'OXYN relit encore ce champ.
    /// </summary>
    public bool FadeIn
    {
        get => _entranceStyle != "None";
        set
        {
            if (FadeIn == value) return;
            EntranceStyle = value ? "Slide" : "None";
        }
    }

    private string _hoverEffect = "None";
    /// <summary>
    /// Survol à la souris (bureau seulement) : "None", "Lift" (léger agrandissement), "Glow" (contour plus lumineux)
    /// ou "LiftGlow" (les deux).
    /// </summary>
    public string HoverEffect { get => _hoverEffect; set => Set(ref _hoverEffect, value); }

    private string _idleEffect = "None";
    /// <summary>
    /// Animation continue au repos (bureau seulement) : "None", "Breathe" (respire doucement), "Float" (flotte de
    /// haut en bas) ou "Pulse" (contour qui s'allume et s'éteint). À faible cadence pour ménager le processeur.
    /// </summary>
    public string IdleEffect { get => _idleEffect; set => Set(ref _idleEffect, value); }

    private bool _panelGradient;
    private string _panelColor2 = "#FF101218";
    private double _panelGradientAngle = 90;
    private double _borderThickness = 1;
    private string _borderStyle = "Solid";
    private bool _shadowEnabled;
    private string _shadowColor = "#FF000000";
    private double _shadowSize = 16;
    private double _shadowOpacity = 0.5;

    /// <summary>Vrai : fond de carte en dégradé de <see cref="PanelColor"/> vers <see cref="PanelColor2"/> ; faux : léger dégradé dérivé de PanelColor (rendu d'origine).</summary>
    public bool PanelGradient { get => _panelGradient; set => Set(ref _panelGradient, value); }
    /// <summary>Seconde couleur du dégradé de fond (ARGB) ; l'opacité du fond s'applique aux deux couleurs.</summary>
    public string PanelColor2 { get => _panelColor2; set => Set(ref _panelColor2, value); }
    /// <summary>Direction du dégradé de fond en degrés : 0 = gauche vers droite, 90 = haut vers bas.</summary>
    public double PanelGradientAngle { get => _panelGradientAngle; set => Set(ref _panelGradientAngle, value); }
    /// <summary>Épaisseur du contour de la carte, en pixels.</summary>
    public double BorderThickness { get => _borderThickness; set => Set(ref _borderThickness, value); }
    /// <summary>"Solid" (couleur du contour, comme avant) ou "Accent" (dégradé d'accent GaugeStartColor vers GaugeEndColor).</summary>
    public string BorderStyle { get => _borderStyle; set => Set(ref _borderStyle, value); }
    /// <summary>Ombre portée autour de la carte (bureau seulement) ; calque statique, sans effet recalculé.</summary>
    public bool ShadowEnabled { get => _shadowEnabled; set => Set(ref _shadowEnabled, value); }
    public string ShadowColor { get => _shadowColor; set => Set(ref _shadowColor, value); }
    /// <summary>Étendue de l'ombre autour de la carte, en pixels.</summary>
    public double ShadowSize { get => _shadowSize; set => Set(ref _shadowSize, value); }
    /// <summary>Intensité de l'ombre contre la carte (0 à 1).</summary>
    public double ShadowOpacity { get => _shadowOpacity; set => Set(ref _shadowOpacity, value); }

    // Aller-retour JSON plutôt que MemberwiseClone, qui copierait aussi les abonnés de PropertyChanged.
    public ThemeSettings Clone()
        => System.Text.Json.JsonSerializer.Deserialize<ThemeSettings>(System.Text.Json.JsonSerializer.Serialize(this))!;

    // Groupes de réglages qu'un module peut reprendre à son compte indépendamment les uns des autres.

    public void CopyColorsAndFontsFrom(ThemeSettings s)
    {
        GaugeStartColor = s.GaugeStartColor; GaugeEndColor = s.GaugeEndColor;
        TextColor = s.TextColor; SubTextColor = s.SubTextColor; ButtonColor = s.ButtonColor;
        TextFont = s.TextFont; NumberFont = s.NumberFont; FontScale = s.FontScale;
    }

    public void CopyCardFrom(ThemeSettings s)
    {
        ShowTiles = s.ShowTiles; TileColor = s.TileColor; TileOpacity = s.TileOpacity;
        PanelColor = s.PanelColor; BorderColor = s.BorderColor; PanelOpacity = s.PanelOpacity; BorderOpacity = s.BorderOpacity; CornerRadius = s.CornerRadius;
        PanelGradient = s.PanelGradient; PanelColor2 = s.PanelColor2; PanelGradientAngle = s.PanelGradientAngle;
        BorderThickness = s.BorderThickness; BorderStyle = s.BorderStyle;
        ShadowEnabled = s.ShadowEnabled; ShadowColor = s.ShadowColor; ShadowSize = s.ShadowSize; ShadowOpacity = s.ShadowOpacity;
    }

    public void CopyGaugesFrom(ThemeSettings s)
    {
        GaugeShape = s.GaugeShape; GaugeStyle = s.GaugeStyle; GaugeThickness = s.GaugeThickness; ShowTicks = s.ShowTicks; TickStyle = s.TickStyle; Glow = s.Glow;
    }

    public void CopyAnimationsFrom(ThemeSettings s)
    {
        AnimationsEnabled = s.AnimationsEnabled; AnimationSpeed = s.AnimationSpeed; AnimationEasing = s.AnimationEasing;
        IntroAnimation = s.IntroAnimation; EntranceStyle = s.EntranceStyle; HoverEffect = s.HoverEffect; IdleEffect = s.IdleEffect;
    }
}


/// <summary>Apparence propre à un module (widget).</summary>
public sealed class ModuleAppearance : ObservableSettings
{
    private bool _autoSize = true;
    private double _width = 260;
    private double _height = 120;
    private string _stretchMode = "Uniform";
    private string? _backgroundImage;
    private double _backgroundImageOpacity = 0.7;
    private double _backgroundDim = 0.35;
    private bool _useCustomTheme;
    private ThemeSettings? _theme;

    public ModuleAppearance()
    {
        _style.PropertyChanged += OnStyleChanged;
    }

    /// <summary>Taille naturelle du contenu ; sinon le contenu est mis à l'échelle dans Width × Height.</summary>
    public bool AutoSize { get => _autoSize; set => Set(ref _autoSize, value); }
    public double Width { get => _width; set => Set(ref _width, value); }
    public double Height { get => _height; set => Set(ref _height, value); }
    /// <summary>"Uniform" (garde les proportions), "Fill" (étire le contenu) ou "None" (taille réelle, espace libre autour).</summary>
    public string StretchMode { get => _stretchMode; set => Set(ref _stretchMode, value); }

    /// <summary>Copie de l'image gérée par OXYN (dossier Backgrounds), ou null.</summary>
    public string? BackgroundImage { get => _backgroundImage; set => Set(ref _backgroundImage, value); }
    public double BackgroundImageOpacity { get => _backgroundImageOpacity; set => Set(ref _backgroundImageOpacity, value); }
    /// <summary>Voile sombre posé sur l'image pour garder les textes lisibles (0 à 1).</summary>
    public double BackgroundDim { get => _backgroundDim; set => Set(ref _backgroundDim, value); }

    private string _mediaBackground = "None";
    private double _mediaBlur = 0.6;
    private string _mediaAnimStyle = "KenBurns";
    private double _mediaAnimDuration = 16;
    private double _mediaAnimZoom = 0.25;
    private double _mediaAnimPan = 0.06;

    /// <summary>Lecture en cours : "None", "Cover" (pochette fixe en fond) ou "Animated" (pochette en mouvement lent).</summary>
    public string MediaBackground { get => _mediaBackground; set => Set(ref _mediaBackground, value); }
    /// <summary>Intensité du flou de la pochette de fond, de 0 (nette) à 1 (très floue).</summary>
    public double MediaBlur { get => _mediaBlur; set => Set(ref _mediaBlur, value); }
    /// <summary>Animation de la pochette : "KenBurns" (zoom + glissement), "Zoom", "Pan" (glissement) ou "Rotate".</summary>
    public string MediaAnimStyle { get => _mediaAnimStyle; set => Set(ref _mediaAnimStyle, value); }
    /// <summary>Durée d'un aller de l'animation, en secondes (plus petit = plus rapide).</summary>
    public double MediaAnimDuration { get => _mediaAnimDuration; set => Set(ref _mediaAnimDuration, value); }
    /// <summary>Amplitude du zoom (0,25 = jusqu'à +25 %).</summary>
    public double MediaAnimZoom { get => _mediaAnimZoom; set => Set(ref _mediaAnimZoom, value); }
    /// <summary>Amplitude du glissement, en fraction de la taille du module.</summary>
    public double MediaAnimPan { get => _mediaAnimPan; set => Set(ref _mediaAnimPan, value); }

    private string _volumeStyle = "Vertical";
    private string _mediaIconSet = "Classic";
    private string _diskStyle = "Ring";

    /// <summary>Disques : "Ring" (anneaux) ou "Bar" (lignes horizontales).</summary>
    public string DiskStyle { get => _diskStyle; set => Set(ref _diskStyle, value); }

    private string _visualizerStyle = "Bars";
    private int _visualizerBars = 32;
    private double _visualizerSensitivity = 1;

    /// <summary>Visualiseur audio : "Bars" (barres verticales), "Mirror" (onde miroir) ou "Circle" (anneau).</summary>
    public string VisualizerStyle { get => _visualizerStyle; set => Set(ref _visualizerStyle, value); }
    /// <summary>Nombre de bandes de fréquences affichées.</summary>
    public int VisualizerBars { get => _visualizerBars; set => Set(ref _visualizerBars, value); }
    /// <summary>Amplification des niveaux (1 = normale).</summary>
    public double VisualizerSensitivity { get => _visualizerSensitivity; set => Set(ref _visualizerSensitivity, value); }

    /// <summary>Volume par application : "Vertical", "Horizontal", "Circle", "Half" ou "Segments".</summary>
    public string VolumeStyle { get => _volumeStyle; set => Set(ref _volumeStyle, value); }
    /// <summary>Lecture en cours, icônes des boutons : "Classic", "Solid", "Double", "Chevron" ou "Neon".</summary>
    public string MediaIconSet { get => _mediaIconSet; set => Set(ref _mediaIconSet, value); }

    private string _mediaLayout = "Compact", _mediaProgress = "Line";
    private bool _mediaButtonBackground = true;
    /// <summary>Lecture en cours, disposition : "Compact", "Banner" (bannière), "Vinyl" (vinyle) ou "Sleeve" (pochette et disque).</summary>
    public string MediaLayout { get => _mediaLayout; set => Set(ref _mediaLayout, value); }
    /// <summary>Barre de temps : "None", "Line" (fine), "Thick" (épaisse avec curseur) ou "Segments".</summary>
    public string MediaProgress { get => _mediaProgress; set => Set(ref _mediaProgress, value); }
    /// <summary>Faux : boutons sans fond (seulement l'icône).</summary>
    public bool MediaButtonBackground { get => _mediaButtonBackground; set => Set(ref _mediaButtonBackground, value); }

    private bool _mediaSpin = true;
    private string _mediaCoverCorners = "Auto";
    /// <summary>Faux : le disque ou le vinyle reste immobile pendant la lecture (module « Lecture en cours »).</summary>
    public bool MediaSpin { get => _mediaSpin; set => Set(ref _mediaSpin, value); }
    /// <summary>Arrondi de la pochette carrée : "Auto" (celui de la disposition), "Square", "Small", "Medium", "Large" ou "Round".</summary>
    public string MediaCoverCorners { get => _mediaCoverCorners; set => Set(ref _mediaCoverCorners, Oxyn.Widgets.MediaCoverCorners.Normalize(value)); }

    private double _fontScale = 1;
    /// <summary>Taille des textes de ce module, multipliée par celle du thème (1 = inchangée).</summary>
    public double FontScale { get => _fontScale; set => Set(ref _fontScale, value); }

    // ====================================================================================================
    // Style en cascade (thème global > module > élément) : voir REFONTE-PARAMETRES.md §7 et Services/Styling.
    // ====================================================================================================

    private StyleValues _style = new();
    private bool _followDesktop = true;

    /// <summary>
    /// Valeurs de style propres à ce module (clairsemé : une clé absente est héritée du thème global). Remplace les anciens groupes
    /// « Propre à ce module » : une propriété est « modifiée » dès qu'elle est présente ici.
    /// </summary>
    public StyleValues Style
    {
        get => _style;
        set
        {
            value ??= new StyleValues();
            if (ReferenceEquals(_style, value)) return;
            _style.PropertyChanged -= OnStyleChanged;
            _style = value;
            _style.PropertyChanged += OnStyleChanged;
            Raise(nameof(Style));
        }
    }

    private void OnStyleChanged(object? sender, PropertyChangedEventArgs e) => Raise(nameof(Style));

    /// <summary>
    /// Valeurs de style propres à un élément du module : clé d'un élément déplaçable (« ring », « block:ab12cd34 »,
    /// « list#id »), d'un texte (« text:title ») ou d'un bouton (« button:play »).
    /// </summary>
    public Dictionary<string, StyleValues> ElementStyles { get; set; } = new();

    /// <summary>
    /// Module de la Switch : vrai (par défaut) = ses styles viennent du module du bureau (positions et tailles restent propres à la Switch).
    /// Les modules déjà présents dans une ancienne configuration gardent leur apparence propre (faux, posé par la migration).
    /// </summary>
    public bool FollowDesktop { get => _followDesktop; set => Set(ref _followDesktop, value); }

    /// <summary>Signale un changement fait directement dans <see cref="ElementStyles"/>.</summary>
    public void NotifyElementStylesChanged() => Raise(nameof(ElementStyles));

    /// <summary>Valeur propre à un élément (texte, nombre ou booléen), ou null si l'élément ne la modifie pas.</summary>
    public object? ElementValue(string elementKey, string key)
        => ElementStyles is not null && ElementStyles.TryGetValue(elementKey, out var values) && values is not null ? values.GetRaw(key) : null;

    /// <summary>Pose (ou, avec null, retire) une valeur propre à un élément ; l'entrée de l'élément disparaît quand elle est vide.</summary>
    public void SetElementValue(string elementKey, string key, object? value)
    {
        ElementStyles ??= new();
        ElementStyles.TryGetValue(elementKey, out var values);
        if (value is null)
        {
            if (values is null || !values.Clear(key)) return;
            if (values.Count == 0) ElementStyles.Remove(elementKey);
        }
        else
        {
            if (values is null) ElementStyles[elementKey] = values = new StyleValues();
            values.Set(key, value);
        }
        Raise(nameof(ElementStyles));
    }

    /// <summary>Efface toutes les valeurs propres d'un élément.</summary>
    public void ClearElement(string elementKey)
    {
        if (ElementStyles is not null && ElementStyles.Remove(elementKey)) Raise(nameof(ElementStyles));
    }

    /// <summary>Vrai si le module modifie au moins un réglage de thème (couleurs, carte, jauges ou animations).</summary>
    [JsonIgnore]
    public bool HasAnyCustomStyle
        => StyleAdapters.ThemeLinks.Any(l => Style.Has(l.Key)) || (Theme is not null && (UseCustomTheme || CustomCard || CustomGauges || CustomAnimations));

    /// <summary>Efface tous les réglages de thème du module : il suit entièrement le thème global.</summary>
    public void ClearOwnTheme()
    {
        var keys = StyleAdapters.ThemeLinks.Select(l => l.Key).ToHashSet();
        Style.ClearWhere(keys.Contains);
        UseCustomTheme = CustomCard = CustomGauges = CustomAnimations = false;
        Theme = null;
    }

    /// <summary>Thème réellement appliqué : le thème global dont chaque valeur propre au module est remplacée (le thème global lui-même s'il n'y en a aucune).</summary>
    public ThemeSettings EffectiveTheme(ThemeSettings global)
    {
        MigrateLegacyTheme(global);
        return StyleAdapters.Overlay(global, Style);
    }

    // ====================================================================================================
    // Anciens réglages (lus une dernière fois, puis vidés) : thème du module, textes, boutons, éléments.
    // ====================================================================================================

    /// <summary>
    /// ANCIEN format : réglages de chaque texte. Lu au chargement puis vidé par <see cref="MigrateLegacyParts"/> ;
    /// le style d'un texte se règle par <see cref="GetText"/> (valeurs dans <see cref="ElementStyles"/>).
    /// </summary>
    public Dictionary<string, TextPartStyle> Texts { get; set; } = new();

    /// <summary>ANCIEN format : style de chaque bouton (même principe que <see cref="Texts"/>).</summary>
    public Dictionary<string, ButtonPartStyle> Buttons { get; set; } = new();

    private readonly Dictionary<string, TextPartStyle> _textViews = new();
    private readonly Dictionary<string, ButtonPartStyle> _buttonViews = new();

    /// <summary>Réglages d'un texte du module (afficher, police, couleur, taille, libellé) : une vue sur <see cref="ElementStyles"/>.</summary>
    public TextPartStyle GetText(string key)
    {
        MigrateLegacyParts();
        if (!_textViews.TryGetValue(key, out var view)) _textViews[key] = view = new TextPartStyle(this, key);
        return view;
    }

    public void ResetTexts()
    {
        Texts.Clear();
        var keys = ElementStyles.Keys.Where(k => k.StartsWith("text:", StringComparison.Ordinal)).ToList();
        foreach (var key in keys) ElementStyles.Remove(key);
        foreach (var view in _textViews.Values) view.NotifyAll();
        Raise(nameof(Texts));
        Raise(nameof(ElementStyles));
    }

    /// <summary>Style d'un bouton du module (fond, texte, survol, icône, masquage) : une vue sur <see cref="ElementStyles"/>.</summary>
    public ButtonPartStyle GetButton(string key)
    {
        MigrateLegacyParts();
        if (!_buttonViews.TryGetValue(key, out var view)) _buttonViews[key] = view = new ButtonPartStyle(this, key);
        return view;
    }

    public void ResetButtons()
    {
        Buttons ??= new();
        Buttons.Clear();
        var keys = ElementStyles.Keys.Where(k => k.StartsWith("button:", StringComparison.Ordinal)).ToList();
        foreach (var key in keys) ElementStyles.Remove(key);
        foreach (var view in _buttonViews.Values) view.NotifyAll();
        Raise(nameof(Buttons));
        Raise(nameof(ElementStyles));
    }

    /// <summary>Clés des textes masqués, des boutons masqués ou des éléments masqués (liste « Éléments masqués » des Paramètres).</summary>
    public IEnumerable<string> HiddenElementKeys(string? prefix)
        => ElementStyles.Where(p => p.Value?.GetBool("element.hidden") == true
                                    && (prefix is null ? !p.Key.StartsWith("text:", StringComparison.Ordinal) && !p.Key.StartsWith("button:", StringComparison.Ordinal)
                                        : p.Key.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(p => prefix is null ? p.Key : p.Key[prefix.Length..]).ToList();

    /// <summary>
    /// ANCIEN format : thème propre au module, appliqué groupe par groupe selon les 4 cases ci-dessous. Lu au chargement puis vidé par
    /// <see cref="MigrateLegacyTheme"/> (seules les valeurs qui diffèrent du thème global passent dans <see cref="Style"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSettings? Theme
    {
        get => _theme;
        set
        {
            if (ReferenceEquals(_theme, value)) return;
            _theme = value;
            Raise(nameof(Theme));
        }
    }

    /// <summary>ANCIEN format : couleurs et polices du module prises dans <see cref="Theme"/> (voir <see cref="IsCustom"/> pour le nouveau).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseCustomTheme { get => _useCustomTheme; set => Set(ref _useCustomTheme, value); }
    private bool _customCard, _customGauges, _customAnimations;
    /// <summary>ANCIEN format : carte propre au module.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CustomCard { get => _customCard; set => Set(ref _customCard, value); }
    /// <summary>ANCIEN format : jauges propres au module.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CustomGauges { get => _customGauges; set => Set(ref _customGauges, value); }
    /// <summary>ANCIEN format : animations propres au module.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CustomAnimations { get => _customAnimations; set => Set(ref _customAnimations, value); }

    /// <summary>
    /// Migre l'ancien thème du module : pour chaque groupe coché, les valeurs qui diffèrent de <paramref name="global"/> deviennent des
    /// valeurs de <see cref="Style"/> ; puis les anciens champs sont vidés. Sans effet (idempotent) quand il n'y a plus d'ancien thème.
    /// </summary>
    public bool MigrateLegacyTheme(ThemeSettings global)
    {
        if (Theme is null && !UseCustomTheme && !CustomCard && !CustomGauges && !CustomAnimations) return false;

        if (Theme is { } old)
        {
            var groups = new List<StyleGroup>();
            if (UseCustomTheme) groups.Add(StyleGroup.ColorsAndFonts);
            if (CustomCard) groups.Add(StyleGroup.Card);
            if (CustomGauges) groups.Add(StyleGroup.Gauges);
            if (CustomAnimations) groups.Add(StyleGroup.Animations);
            foreach (var link in StyleAdapters.ThemeLinks.Where(l => groups.Contains(l.Group)))
            {
                var own = link.Get(old);
                if (!Equals(own, link.Get(global))) Style.Set(link.Key, own);
            }
        }

        Theme = null;
        UseCustomTheme = CustomCard = CustomGauges = CustomAnimations = false;
        return true;
    }

    /// <summary>
    /// Migre les anciens réglages de textes, de boutons et d'éléments (taille, masquage, dégradé, forme de jauge) vers
    /// <see cref="ElementStyles"/>, puis les vide. Idempotent. La position (X, Y) reste dans <see cref="Elements"/>.
    /// </summary>
    public bool MigrateLegacyParts()
    {
        var changed = false;
        ElementStyles ??= new();
        Texts ??= new();
        Buttons ??= new();

        if (Texts.Count > 0)
        {
            foreach (var (key, old) in Texts.ToList())
            {
                if (old is null) continue;
                var k = StyleAdapters.TextKey(key);
                if (old.LegacyHidden) PutElement(k, "element.hidden", true);
                if (!string.IsNullOrEmpty(old.LegacyFont)) PutElement(k, "text.font", old.LegacyFont);
                if (Math.Abs(old.LegacyScale - 1) >= 0.001) PutElement(k, "text.relativeScale", old.LegacyScale);
                if (!string.IsNullOrWhiteSpace(old.LegacyCustomText)) PutElement(k, "text.custom", old.LegacyCustomText);
                if (!string.IsNullOrEmpty(old.LegacyColor)) PutElement(k, "color.text", old.LegacyColor);
            }
            Texts.Clear();
            changed = true;
        }

        if (Buttons.Count > 0)
        {
            foreach (var (key, old) in Buttons.ToList())
            {
                if (old is null) continue;
                var k = StyleAdapters.ButtonKey(key);
                if (old.LegacyHidden) PutElement(k, "element.hidden", true);
                if (!string.IsNullOrWhiteSpace(old.LegacyGlyph)) PutElement(k, "button.glyph", old.LegacyGlyph);
                if (!string.IsNullOrWhiteSpace(old.LegacyBackground)) PutElement(k, "color.button", old.LegacyBackground);
                if (!string.IsNullOrWhiteSpace(old.LegacyForeground)) PutElement(k, "button.textColor", old.LegacyForeground);
                if (!string.IsNullOrWhiteSpace(old.LegacyHover)) PutElement(k, "button.hoverColor", old.LegacyHover);
            }
            Buttons.Clear();
            changed = true;
        }

        changed |= LinkElements();
        return changed;
    }

    private void PutElement(string elementKey, string key, object value)
    {
        if (!ElementStyles.TryGetValue(elementKey, out var values) || values is null) ElementStyles[elementKey] = values = new StyleValues();
        values.Set(key, value);
    }

    /// <summary>Migre tout l'ancien format (thème de module par rapport à <paramref name="global"/>, textes, boutons, éléments).</summary>
    public bool MigrateLegacy(ThemeSettings global) => MigrateLegacyTheme(global) | MigrateLegacyParts();

    /// <summary>Copie indépendante (aller-retour JSON : les abonnés de PropertyChanged ne sont pas copiés).</summary>
    public ModuleAppearance Clone()
        => System.Text.Json.JsonSerializer.Deserialize<ModuleAppearance>(System.Text.Json.JsonSerializer.Serialize(this))!;

    /// <summary>
    /// Remet ce module dans l'état de <paramref name="other"/> (copie issue de <see cref="Clone"/>, qui ne sert plus ensuite) en gardant la même
    /// instance : les cartes et les Paramètres qui l'observent sont prévenus. Sert à l'annulation de l'éditeur de widget.
    /// </summary>
    public void RestoreFrom(ModuleAppearance other)
    {
        AutoSize = other.AutoSize; Width = other.Width; Height = other.Height; StretchMode = other.StretchMode;
        BackgroundImage = other.BackgroundImage; BackgroundImageOpacity = other.BackgroundImageOpacity; BackgroundDim = other.BackgroundDim;
        MediaBackground = other.MediaBackground; MediaBlur = other.MediaBlur; MediaAnimStyle = other.MediaAnimStyle;
        MediaAnimDuration = other.MediaAnimDuration; MediaAnimZoom = other.MediaAnimZoom; MediaAnimPan = other.MediaAnimPan;
        MediaLayout = other.MediaLayout; MediaProgress = other.MediaProgress; MediaButtonBackground = other.MediaButtonBackground;
        MediaSpin = other.MediaSpin; MediaCoverCorners = other.MediaCoverCorners;
        MediaIconSet = other.MediaIconSet; VolumeStyle = other.VolumeStyle; DiskStyle = other.DiskStyle;
        VisualizerStyle = other.VisualizerStyle; VisualizerBars = other.VisualizerBars; VisualizerSensitivity = other.VisualizerSensitivity;
        FontScale = other.FontScale; FollowDesktop = other.FollowDesktop;

        Style.CopyFrom(other.Style);

        ElementStyles ??= new();
        ElementStyles.Clear();
        foreach (var (key, values) in other.ElementStyles)
            if (values is not null) ElementStyles[key] = values;

        // Positions recréées seules : elles se rattachent à CE module au prochain accès (voir LinkElements).
        _elements.Clear();
        foreach (var (key, layout) in other._elements)
            if (layout is not null) _elements[key] = new ElementLayout { X = layout.X, Y = layout.Y };

        Design = other.Design;
        Raise(nameof(ElementStyles));
        Raise(nameof(Elements));
        Raise(nameof(Design));
    }

    private ModuleDesign? _design;
    /// <summary>Disposition et éléments ajoutés (anneaux, barres, courbes…) ; null = disposition d'origine.</summary>
    public ModuleDesign? Design { get => _design; set => Set(ref _design, value); }

    /// <summary>Signale un changement fait directement dans <see cref="Design"/> (Paramètres).</summary>
    public void NotifyDesignChanged() => Raise(nameof(Design));

    private Dictionary<string, ElementLayout> _elements = new();

    /// <summary>Position (X, Y) personnalisée des éléments du module, par clé (Movable.Key). Taille, masquage et accent sont dans <see cref="ElementStyles"/>.</summary>
    public Dictionary<string, ElementLayout> Elements
    {
        get { LinkElements(); return _elements; }
        set => _elements = value ?? new();
    }

    /// <summary>Rattache chaque position à ce module (et migre ses anciens champs de taille, masquage, accent et forme de jauge).</summary>
    private bool LinkElements()
    {
        var changed = false;
        foreach (var (key, layout) in _elements)
            if (layout is not null && !ReferenceEquals(layout.Owner, this))
            {
                layout.Bind(this, key);
                changed = true;
            }
        return changed;
    }

    public ElementLayout GetElement(string key)
    {
        MigrateLegacyParts();
        if (!_elements.TryGetValue(key, out var layout) || layout is null)
        {
            _elements[key] = layout = new ElementLayout();
            layout.Bind(this, key);
        }
        return layout;
    }

    public void ResetLayout()
    {
        _elements.Clear();
        var keys = ElementStyles.Keys.Where(k => !k.StartsWith("text:", StringComparison.Ordinal) && !k.StartsWith("button:", StringComparison.Ordinal)).ToList();
        foreach (var key in keys) ElementStyles.Remove(key);
        Raise(nameof(Elements));
        Raise(nameof(ElementStyles));
    }

    /// <summary>Signale un changement fait directement sur un <see cref="ElementLayout"/> (liste des éléments des Paramètres).</summary>
    public void NotifyElementsChanged() => Raise(nameof(Elements));

    public void ShowAllElements()
    {
        foreach (var key in HiddenElementKeys(null)) SetElementValue(key, "element.hidden", null);
        Raise(nameof(Elements));
    }
}

/// <summary>
/// Affichage, police, couleur, taille et libellé d'un texte de module. Obtenu par <see cref="ModuleAppearance.GetText"/>, c'est une VUE sur
/// <see cref="ModuleAppearance.ElementStyles"/> (clé « text:… ») ; un objet créé seul (ancien format JSON, tests) garde ses valeurs dans ses champs.
/// </summary>
public sealed class TextPartStyle : ObservableSettings
{
    private readonly ModuleAppearance? _owner;
    private readonly string _key = "";

    private bool _hidden;
    private string? _font;
    private double _scale = 1;
    private string? _customText;
    private string? _color;

    public TextPartStyle() { }

    internal TextPartStyle(ModuleAppearance owner, string partKey)
    {
        _owner = owner;
        _key = StyleAdapters.TextKey(partKey);
    }

    private object? Read(string key) => _owner?.ElementValue(_key, key);

    private void Write(string key, object? value, params string[] raised)
    {
        _owner!.SetElementValue(_key, key, value);
        foreach (var name in raised) Raise(name);
    }

    /// <summary>Rafraîchit les liaisons (le style a été remplacé en bloc).</summary>
    internal void NotifyAll() => Raise(null);

    public bool Hidden
    {
        get => _owner is null ? _hidden : Read("element.hidden") is true;
        set
        {
            if (_owner is null) { Set(ref _hidden, value); Raise(nameof(Visible)); }
            else { Write("element.hidden", value ? true : null, nameof(Hidden), nameof(Visible)); }
        }
    }

    /// <summary>Pour l'interrupteur « afficher » des Paramètres.</summary>
    [JsonIgnore]
    public bool Visible { get => !Hidden; set => Hidden = !value; }

    /// <summary>Police propre à ce texte ; vide ou null = police du thème.</summary>
    public string? Font
    {
        get => _owner is null ? _font : Read("text.font") as string;
        set
        {
            if (_owner is null) Set(ref _font, value);
            else Write("text.font", string.IsNullOrEmpty(value) ? null : value, nameof(Font));
        }
    }

    /// <summary>Taille propre à ce texte (multiplicateur, cumulé avec la taille du module et du thème).</summary>
    public double Scale
    {
        get => _owner is null ? _scale : Read("text.relativeScale") is double d && double.IsFinite(d) ? d : 1;
        set
        {
            if (_owner is null) Set(ref _scale, value);
            else Write("text.relativeScale", Math.Abs(value - 1) < 0.001 ? null : value, nameof(Scale));
        }
    }

    /// <summary>Texte de remplacement (textes fixes uniquement : titres, libellés) ; vide = texte d'origine.</summary>
    public string? CustomText
    {
        get => _owner is null ? _customText : Read("text.custom") as string;
        set
        {
            var clean = string.IsNullOrWhiteSpace(value) ? null : value;
            if (_owner is null) Set(ref _customText, clean);
            else Write("text.custom", clean, nameof(CustomText));
        }
    }

    /// <summary>Couleur propre à ce texte (hexadécimal) ; null = couleur du thème.</summary>
    public string? Color
    {
        get => _owner is null ? _color : Read("color.text") as string;
        set
        {
            if (_owner is null) { Set(ref _color, value); Raise(nameof(HasColor)); }
            else Write("color.text", string.IsNullOrEmpty(value) ? null : value, nameof(Color), nameof(HasColor));
        }
    }

    [JsonIgnore]
    public bool HasColor => !string.IsNullOrEmpty(Color);

    // Valeurs de l'ancien format, lues par la migration (un texte créé seul garde ses valeurs dans ces champs).
    internal bool LegacyHidden => _hidden;
    internal string? LegacyFont => _font;
    internal double LegacyScale => _scale;
    internal string? LegacyCustomText => _customText;
    internal string? LegacyColor => _color;

    /// <summary>Retour au texte d'origine : affiché, police et couleur du thème, taille et libellé d'origine.</summary>
    public void Reset()
    {
        Hidden = false;
        Font = null;
        Scale = 1;
        CustomText = null;
        Color = null;
    }
}

/// <summary>
/// Style d'un bouton de module : masquage, icône de remplacement et couleurs (fond, texte, survol). Tout est vide par défaut : le
/// bouton garde alors exactement son rendu d'origine. Obtenu par <see cref="ModuleAppearance.GetButton"/>, c'est une VUE sur
/// <see cref="ModuleAppearance.ElementStyles"/> (clé « button:… »).
/// </summary>
public sealed class ButtonPartStyle : ObservableSettings
{
    private readonly ModuleAppearance? _owner;
    private readonly string _key = "";

    private bool _hidden;
    private string? _glyph;
    private string? _background;
    private string? _foreground;
    private string? _hoverBackground;

    public ButtonPartStyle() { }

    internal ButtonPartStyle(ModuleAppearance owner, string partKey)
    {
        _owner = owner;
        _key = StyleAdapters.ButtonKey(partKey);
    }

    private object? Read(string key) => _owner?.ElementValue(_key, key);

    private void Write(string key, object? value, params string[] raised)
    {
        _owner!.SetElementValue(_key, key, value);
        foreach (var name in raised) Raise(name);
    }

    internal void NotifyAll() => Raise(null);

    public bool Hidden
    {
        get => _owner is null ? _hidden : Read("element.hidden") is true;
        set
        {
            if (_owner is null) { Set(ref _hidden, value); Raise(nameof(Visible)); }
            else Write("element.hidden", value ? true : null, nameof(Hidden), nameof(Visible));
        }
    }

    /// <summary>Pour l'interrupteur « Afficher » des Paramètres.</summary>
    [JsonIgnore]
    public bool Visible { get => !Hidden; set => Hidden = !value; }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Icône à la place du contenu d'origine : symbole Segoe, émoji ou chemin d'une image ; null = contenu d'origine.</summary>
    public string? Glyph
    {
        get => _owner is null ? _glyph : Read("button.glyph") as string;
        set
        {
            if (_owner is null) { Set(ref _glyph, Clean(value)); Raise(nameof(HasGlyph)); }
            else Write("button.glyph", Clean(value), nameof(Glyph), nameof(HasGlyph));
        }
    }

    /// <summary>Fond du bouton (hexadécimal) ; null = couleur du thème.</summary>
    public string? Background
    {
        get => _owner is null ? _background : Read("color.button") as string;
        set
        {
            if (_owner is null) Set(ref _background, Clean(value));
            else Write("color.button", Clean(value), nameof(Background));
        }
    }

    /// <summary>Couleur du texte ou de l'icône (hexadécimal) ; null = couleur du thème.</summary>
    public string? Foreground
    {
        get => _owner is null ? _foreground : Read("button.textColor") as string;
        set
        {
            if (_owner is null) Set(ref _foreground, Clean(value));
            else Write("button.textColor", Clean(value), nameof(Foreground));
        }
    }

    /// <summary>Fond au survol (hexadécimal) ; null = couleur d'accent du thème.</summary>
    public string? HoverBackground
    {
        get => _owner is null ? _hoverBackground : Read("button.hoverColor") as string;
        set
        {
            if (_owner is null) Set(ref _hoverBackground, Clean(value));
            else Write("button.hoverColor", Clean(value), nameof(HoverBackground));
        }
    }

    [JsonIgnore]
    public bool HasGlyph => !string.IsNullOrEmpty(Glyph);

    /// <summary>Vrai si rien n'est personnalisé (rendu d'origine).</summary>
    [JsonIgnore]
    public bool IsDefault => !Hidden && Glyph is null && Background is null && Foreground is null && HoverBackground is null;

    internal bool LegacyHidden => _hidden;
    internal string? LegacyGlyph => _glyph;
    internal string? LegacyBackground => _background;
    internal string? LegacyForeground => _foreground;
    internal string? LegacyHover => _hoverBackground;

    public void Reset()
    {
        Hidden = false;
        Glyph = null;
        Background = null;
        Foreground = null;
        HoverBackground = null;
    }
}

/// <summary>
/// Décalage (en pixels du contenu) d'un élément de module. Sa taille, sa visibilité, son dégradé d'accent et la forme de sa jauge sont des
/// valeurs de style : dans <see cref="ModuleAppearance.ElementStyles"/> une fois rattaché à un module (propriétés ci-dessous), dans ses
/// anciens champs JSON tant qu'il est seul (ancien fichier, tests), jusqu'à ce que le module les migre.
/// </summary>
public sealed class ElementLayout
{
    public double X { get; set; }
    public double Y { get; set; }

    internal ModuleAppearance? Owner { get; private set; }
    private string _key = "";

    // Anciens champs (format d'avant la refonte) : seules les valeurs lues dans un ancien fichier y subsistent.
    [JsonPropertyName("Scale"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LegacyScale { get; set; }
    [JsonPropertyName("Hidden"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyHidden { get; set; }
    [JsonPropertyName("AccentStart"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyAccentStart { get; set; }
    [JsonPropertyName("AccentEnd"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyAccentEnd { get; set; }
    [JsonPropertyName("GaugeSweep"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LegacyGaugeSweep { get; set; }

    /// <summary>Rattache la position à un module : les anciens champs de style sont migrés vers <see cref="ModuleAppearance.ElementStyles"/>.</summary>
    internal void Bind(ModuleAppearance owner, string key)
    {
        Owner = owner;
        _key = key;
        if (LegacyScale is { } scale && Math.Abs(scale - 1) >= 0.001) owner.SetElementValue(key, "element.scale", scale);
        if (LegacyHidden == true) owner.SetElementValue(key, "element.hidden", true);
        if (!string.IsNullOrEmpty(LegacyAccentStart)) owner.SetElementValue(key, "color.accentStart", LegacyAccentStart);
        if (!string.IsNullOrEmpty(LegacyAccentEnd)) owner.SetElementValue(key, "color.accentEnd", LegacyAccentEnd);
        if (LegacyGaugeSweep is { } sweep) owner.SetElementValue(key, "gauge.shape", StyleAdapters.ShapeOf(sweep));
        LegacyScale = null; LegacyHidden = null; LegacyAccentStart = LegacyAccentEnd = null; LegacyGaugeSweep = null;
    }

    private object? Read(string key) => Owner?.ElementValue(_key, key);

    /// <summary>Taille de l'élément (1 = d'origine).</summary>
    [JsonIgnore]
    public double Scale
    {
        get => Owner is null ? LegacyScale ?? 1 : Read("element.scale") is double d && double.IsFinite(d) ? d : 1;
        set
        {
            if (Owner is null) LegacyScale = value;
            else Owner.SetElementValue(_key, "element.scale", Math.Abs(value - 1) < 0.001 ? null : value);
        }
    }

    [JsonIgnore]
    public bool Hidden
    {
        get => Owner is null ? LegacyHidden == true : Read("element.hidden") is true;
        set
        {
            if (Owner is null) LegacyHidden = value;
            else Owner.SetElementValue(_key, "element.hidden", value ? true : null);
        }
    }

    /// <summary>Dégradé propre à l'élément (jauges, graphes, boutons qu'il contient) ; null = celui du thème.</summary>
    [JsonIgnore]
    public string? AccentStart
    {
        get => Owner is null ? LegacyAccentStart : Read("color.accentStart") as string;
        set { if (Owner is null) LegacyAccentStart = value; else Owner.SetElementValue(_key, "color.accentStart", string.IsNullOrEmpty(value) ? null : value); }
    }

    [JsonIgnore]
    public string? AccentEnd
    {
        get => Owner is null ? LegacyAccentEnd : Read("color.accentEnd") as string;
        set { if (Owner is null) LegacyAccentEnd = value; else Owner.SetElementValue(_key, "color.accentEnd", string.IsNullOrEmpty(value) ? null : value); }
    }

    /// <summary>Forme des jauges circulaires de l'élément : 270, 360 ou 180 degrés ; null = forme d'origine.</summary>
    [JsonIgnore]
    public double? GaugeSweep
    {
        get => Owner is null ? LegacyGaugeSweep : StyleAdapters.SweepOf(Read("gauge.shape") as string);
        set
        {
            if (Owner is null) LegacyGaugeSweep = value;
            else Owner.SetElementValue(_key, "gauge.shape", value is { } sweep ? StyleAdapters.ShapeOf(sweep) : null);
        }
    }

    [JsonIgnore]
    public bool IsDefault => X == 0 && Y == 0 && Math.Abs(Scale - 1) < 0.001;
}
