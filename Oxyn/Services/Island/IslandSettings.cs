namespace Oxyn.Services;

/// <summary>Une page de l'île dépliée : nom, icône de l'onglet et éléments (identifiants de <see cref="IslandCatalog"/>) dans l'ordre.</summary>
public sealed class IslandPage
{
    public string Name { get; set; } = "Page";
    public string Glyph { get; set; } = "\uE8A5";
    public List<string> Items { get; set; } = new();

    /// <summary>Place choisie de chaque élément (clé : voir <see cref="IslandBoard.KeysOf"/>) ; null = rangement automatique.</summary>
    public Dictionary<string, IslandPlace>? Places { get; set; }
    /// <summary>Largeur de la page quand les places ont été choisies : elles suivent si l'île change de largeur.</summary>
    public double PlacesWidth { get; set; }

    /// <summary>Retire un élément en gardant la place des autres.</summary>
    public void RemoveAt(int index)
    {
        if (index < 0 || index >= Items.Count) return;
        var places = Places is { } p ? IslandBoard.KeysOf(Items).Select(k => p.GetValueOrDefault(k)).ToList() : null;
        Items.RemoveAt(index);
        if (places is null) return;
        places.RemoveAt(index);
        Places = IslandBoard.KeysOf(Items).Zip(places).Where(x => x.Second is not null).ToDictionary(x => x.First, x => x.Second!);
        if (Places.Count == 0) Places = null;
    }
}

/// <summary>Place et taille d'un élément dans une page de l'île ; un widget est à l'échelle <see cref="Scale"/> de sa taille naturelle.</summary>
public sealed class IslandPlace
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double Scale { get; set; } = 1;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => new[] { X, Y, Width, Height, Scale }.All(double.IsFinite) && Width > 0 && Height >= 0 && Scale > 0;
}

/// <summary>Apparence et options d'un widget dans l'île, indépendantes du bureau et de la Switch.</summary>
public sealed class IslandLook
{
    public ModuleAppearance Appearance { get; set; } = new();
    /// <summary>Options du module (horloge, calendrier, météo…) ; null s'il n'en a pas.</summary>
    public ExtraWidgetSettings? Extra { get; set; }
    /// <summary>Barres de capteurs seulement.</summary>
    public SensorBarsSettings? Bars { get; set; }
    /// <summary>Cadre (fond, contour, image, ombre) ; null = réglage général de l'île.</summary>
    public bool? Frame { get; set; }
}

/// <summary>Réglages de l'île (barre en haut de l'écran, façon Dynamic Island). Tout changement s'applique tout de suite.</summary>
public sealed class IslandSettings : ObservableSettings
{
    public const string Notch = "Notch", Floating = "Floating";
    public const string OpenOnHover = "Hover", OpenOnClick = "Click";
    /// <summary>Disposition du lecteur ou de la pochette : la même que le module « Lecture en cours ».</summary>
    public const string SameAsWidget = "Widget";

    private bool _enabled = true, _topmost = true, _hideInFullscreen = true, _autoHide, _rememberPage = true, _wheelVolume = true,
        _searchApps = true, _glowFromCover, _widgetFrames, _showStatus = true, _showTrack = true, _showVolume = true, _showDevice = true, _showAlerts = true, _outputNames = true;
    private string _shape = Notch, _screen = "", _openMode = OpenOnHover, _playerLayout = SameAsWidget, _coverStyle = SameAsWidget, _barStyle = "Horizontal",
        _background = "#FF000000", _borderColor = "#FFFFFFFF", _glowColor = "#FF00E0FF", _textColor = "#FFFFFFFF", _searchHotkey = "";
    private double _offsetX, _offsetY = 8, _openDelay = 0.12, _closeDelay = 0.6, _autoHideDelay = 5, _morphMs = 380, _bounce = 0.3,
        _width = 480, _height = 34, _scale = 1, _indicatorScale = 1, _widgetScale = 1, _opacity = 1, _openOpacity = 1, _borderOpacity = 0.12, _borderThickness = 1,
        _glowSize, _glowOpacity = 0.6, _radius = 17, _openRadius = 28, _outerRadius = 10, _activitySeconds = 2.5;

    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }

    // ---------- Forme et place ----------

    /// <summary>« Notch » (encoche collée en haut, coins extérieurs creux) ou « Floating » (pilule détachée du bord).</summary>
    public string Shape { get => _shape; set => Set(ref _shape, value == Floating ? Floating : Notch); }
    /// <summary>Nom de l'écran (« \\.\DISPLAY2 ») ; vide = écran principal.</summary>
    public string Screen { get => _screen; set => Set(ref _screen, value ?? ""); }
    public double OffsetX { get => _offsetX; set => Set(ref _offsetX, Bound(value, -3000, 3000, 0)); }
    /// <summary>Écart avec le haut de l'écran (forme flottante seulement).</summary>
    public double OffsetY { get => _offsetY; set => Set(ref _offsetY, Bound(value, 0, 300, 8)); }
    /// <summary>Devant toutes les fenêtres ; sinon derrière, comme les widgets.</summary>
    public bool Topmost { get => _topmost; set => Set(ref _topmost, value); }
    public bool HideInFullscreen { get => _hideInFullscreen; set => Set(ref _hideInFullscreen, value); }

    /// <summary>Largeur de l'île dépliée.</summary>
    public double Width { get => _width; set => Set(ref _width, Bound(value, 320, 900, 480)); }
    /// <summary>Hauteur de l'île repliée.</summary>
    public double Height { get => _height; set => Set(ref _height, Bound(value, 24, 64, 34)); }
    /// <summary>Taille des icônes et des valeurs (repliée et dépliée).</summary>
    public double IndicatorScale { get => _indicatorScale; set => Set(ref _indicatorScale, Bound(value, 0.7, 1.6, 1)); }
    public double Scale { get => _scale; set => Set(ref _scale, Bound(value, 0.7, 1.8, 1)); }
    public double Radius { get => _radius; set => Set(ref _radius, Bound(value, 0, 32, 17)); }
    public double OpenRadius { get => _openRadius; set => Set(ref _openRadius, Bound(value, 0, 60, 28)); }
    /// <summary>Arrondi creux des coins qui rejoignent le haut de l'écran (encoche).</summary>
    public double OuterRadius { get => _outerRadius; set => Set(ref _outerRadius, Bound(value, 0, 32, 10)); }

    // ---------- Comportement ----------

    public string OpenMode { get => _openMode; set => Set(ref _openMode, value == OpenOnClick ? OpenOnClick : OpenOnHover); }
    /// <summary>Temps de survol avant l'ouverture, en secondes.</summary>
    public double OpenDelay { get => _openDelay; set => Set(ref _openDelay, Bound(value, 0, 2, 0.12)); }
    /// <summary>Temps avant le repli une fois la souris sortie, en secondes.</summary>
    public double CloseDelay { get => _closeDelay; set => Set(ref _closeDelay, Bound(value, 0, 15, 0.6)); }
    /// <summary>L'île repliée s'efface dans le bord de l'écran quand on ne s'en sert pas.</summary>
    public bool AutoHide { get => _autoHide; set => Set(ref _autoHide, value); }
    public double AutoHideDelay { get => _autoHideDelay; set => Set(ref _autoHideDelay, Bound(value, 1, 120, 5)); }
    public double MorphMs { get => _morphMs; set => Set(ref _morphMs, Bound(value, 0, 1200, 380)); }
    public double Bounce { get => _bounce; set => Set(ref _bounce, Bound(value, 0, 1, 0.3)); }
    /// <summary>Rouvrir la dernière page utilisée (sinon la première).</summary>
    public bool RememberPage { get => _rememberPage; set => Set(ref _rememberPage, value); }
    /// <summary>La molette sur l'île repliée règle le volume.</summary>
    public bool WheelVolume { get => _wheelVolume; set => Set(ref _wheelVolume, value); }
    public string SearchHotkey { get => _searchHotkey; set => Set(ref _searchHotkey, value ?? ""); }
    /// <summary>Proposer les applications installées dans la recherche de l'île.</summary>
    public bool SearchApps { get => _searchApps; set => Set(ref _searchApps, value); }

    // ---------- Couleurs ----------

    public string Background { get => _background; set => Set(ref _background, value); }
    public double Opacity { get => _opacity; set => Set(ref _opacity, Bound(value, 0, 1, 1)); }
    public double OpenOpacity { get => _openOpacity; set => Set(ref _openOpacity, Bound(value, 0, 1, 1)); }
    public string TextColor { get => _textColor; set => Set(ref _textColor, value); }
    public string BorderColor { get => _borderColor; set => Set(ref _borderColor, value); }
    public double BorderOpacity { get => _borderOpacity; set => Set(ref _borderOpacity, Bound(value, 0, 1, 0.12)); }
    public double BorderThickness { get => _borderThickness; set => Set(ref _borderThickness, Bound(value, 0, 6, 1)); }
    public string GlowColor { get => _glowColor; set => Set(ref _glowColor, value); }
    /// <summary>Étendue de la lueur (0 = aucune).</summary>
    public double GlowSize { get => _glowSize; set => Set(ref _glowSize, Bound(value, 0, 40, 0)); }
    public double GlowOpacity { get => _glowOpacity; set => Set(ref _glowOpacity, Bound(value, 0, 1, 0.6)); }
    /// <summary>Pendant la lecture, la lueur prend la couleur dominante de la pochette.</summary>
    public bool GlowFromCover { get => _glowFromCover; set => Set(ref _glowFromCover, value); }

    // ---------- Contenu ----------

    /// <summary>Disposition du lecteur : « Widget » (comme le module), « Compact », « Banner », « Vinyl » ou « Sleeve ».</summary>
    public string PlayerLayout { get => _playerLayout; set => Set(ref _playerLayout, Layout(value)); }
    /// <summary>Pochette de l'île repliée : mêmes formes que le module (« Compact » = petit disque, « Banner » = carré arrondi).</summary>
    public string CoverStyle { get => _coverStyle; set => Set(ref _coverStyle, Layout(value)); }
    public double WidgetScale { get => _widgetScale; set => Set(ref _widgetScale, Bound(value, 0.5, 1.6, 1)); }
    /// <summary>Garder le cadre (fond et contour) des widgets dans l'île.</summary>
    public bool WidgetFrames { get => _widgetFrames; set => Set(ref _widgetFrames, value); }
    /// <summary>Rangée de petites icônes avec valeurs de l'île dépliée ; coupée, sa composition (<see cref="Status"/>) est gardée.</summary>
    public bool ShowStatus { get => _showStatus; set => Set(ref _showStatus, value); }

    /// <summary>Dessin des réglettes de l'île (volume, luminosité, applications) : une forme de <see cref="Controls.VolumeControl.HorizontalShapes"/>.</summary>
    public string BarStyle { get => _barStyle; set => Set(ref _barStyle, Controls.VolumeControl.IsHorizontal(value) ? value : "Horizontal"); }
    /// <summary>Nom sous l'icône des boutons de sortie audio.</summary>
    public bool OutputNames { get => _outputNames; set => Set(ref _outputNames, value); }
    /// <summary>Vrai une fois le widget « Sortie audio » des pages remplacé par les boutons : il peut ensuite être remis à la main.</summary>
    public bool OutputButtonsPlaced { get; set; }

    public bool ShowTrack { get => _showTrack; set => Set(ref _showTrack, value); }
    public bool ShowVolume { get => _showVolume; set => Set(ref _showVolume, value); }
    public bool ShowDevice { get => _showDevice; set => Set(ref _showDevice, value); }
    public bool ShowAlerts { get => _showAlerts; set => Set(ref _showAlerts, value); }
    public double ActivitySeconds { get => _activitySeconds; set => Set(ref _activitySeconds, Bound(value, 1, 15, 2.5)); }

    public List<string> Left { get; set; } = DefaultLeft();
    public List<string> Center { get; set; } = DefaultCenter();
    public List<string> Right { get; set; } = DefaultRight();
    /// <summary>Petites icônes avec leur valeur, sous les onglets de l'île dépliée.</summary>
    public List<string> Status { get; set; } = DefaultStatus();
    public List<IslandPage> Pages { get; set; } = DefaultPages();

    /// <summary>Widgets personnalisés pour l'île seule, par module ; les autres suivent le bureau.</summary>
    public Dictionary<string, IslandLook> Looks { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<ModuleAppearance> Appearances => Looks.Values.Select(l => l.Appearance);

    /// <summary>Indicateurs de l'île repliée modifiés.</summary>
    public void IndicatorsChanged() => Raise(nameof(Left));

    /// <summary>Pages ou éléments modifiés.</summary>
    public void PagesChanged() => Raise(nameof(Pages));

    /// <summary>Éléments déplacés ou redimensionnés dans l'île : à enregistrer, sans reconstruire la page.</summary>
    public void PlacesChanged() => Raise("Places");

    /// <summary>Remplace une valeur illisible (NaN d'un fichier modifié à la main) et borne les autres.</summary>
    private static double Bound(double value, double min, double max, double fallback)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static string Layout(string? value) => value is "Compact" or "Banner" or "Vinyl" or "Sleeve" ? value : SameAsWidget;

    public static List<string> DefaultLeft() => new() { "media", "cpu", "ram" };
    public static List<string> DefaultCenter() => new() { "time" };
    public static List<string> DefaultRight() => new() { "mouse", "pad", "weather" };
    public static List<string> DefaultStatus() => new() { "cpu", "cputemp", "gpu", "ram", "mouse", "pad" };

    public static List<IslandPage> DefaultPages() => new()
    {
        new() { Name = "Musique", Glyph = "\uE8D6", Items = { "widget:media" } },
        new()
        {
            Name = "Contrôles", Glyph = "\uE9E9",
            Items = { "tile:wifi", "tile:bluetooth", "tile:mute", "tile:mic", "tile:sleep", "outputs", "bar:volume", "bar:brightness", "widget:volumemixer", "widget:mouse" }
        },
        new() { Name = "Recherche", Glyph = "\uE721", Items = { "search", "shortcuts" } },
        new() { Name = "Agenda", Glyph = "\uE787", Items = { "widget:calendar", "widget:weather" } },
        new() { Name = "Outils", Glyph = "\uE90F", Items = { "timer", "tile:capture", "tile:taskmgr", "tile:lock", "tile:screenoff", "tile:dark", "alerts" } },
    };

    /// <summary>Listes absentes ou abîmées d'un fichier modifié à la main : complétées ; éléments inconnus retirés. Vrai si quelque chose a changé.</summary>
    public bool Repair()
    {
        var changed = false;
        if (Left is null) { Left = DefaultLeft(); changed = true; }
        if (Center is null) { Center = DefaultCenter(); changed = true; }
        if (Right is null) { Right = DefaultRight(); changed = true; }
        if (Status is null) { Status = DefaultStatus(); changed = true; }
        if (Pages is null || Pages.Count == 0) { Pages = DefaultPages(); changed = true; }
        changed |= Pages.RemoveAll(p => p is null) > 0;
        changed |= PlaceOutputButtons();
        Looks ??= new();
        foreach (var id in Looks.Where(l => l.Value?.Appearance is null || !IslandCatalog.IsElement("widget:" + l.Key)).Select(l => l.Key).ToList()) changed |= Looks.Remove(id);
        foreach (var page in Pages)
        {
            page.Items ??= new();
            page.Name ??= "Page";
            page.Glyph ??= "\uE8A5";
            for (var i = page.Items.Count - 1; i >= 0; i--)
            {
                if (IslandCatalog.IsElement(page.Items[i])) continue;
                page.RemoveAt(i);
                changed = true;
            }
            if (page.Places is not { } places) continue;
            foreach (var key in places.Where(p => p.Value is not { IsValid: true }).Select(p => p.Key).ToList()) changed |= places.Remove(key);
            if (places.Count == 0) page.Places = null;
        }
        foreach (var list in new[] { Left, Center, Right, Status }) changed |= list.RemoveAll(i => !IslandCatalog.IsIndicator(i)) > 0;
        return changed;
    }

    /// <summary>Une seule fois : les boutons de sortie audio prennent la place du widget « Sortie audio ».</summary>
    private bool PlaceOutputButtons()
    {
        if (OutputButtonsPlaced) return false;
        OutputButtonsPlaced = true;
        const string widget = "widget:audio", buttons = "outputs";
        if (Pages.Any(p => p.Items?.Contains(buttons) == true)) return true;
        foreach (var page in Pages)
        {
            var index = page.Items?.IndexOf(widget) ?? -1;
            if (index < 0) continue;
            page.Items![index] = buttons;
            // Un second widget de la même page serait renuméroté : sa place suit.
            if (page.Places is not { } places) continue;
            if (places.Remove(widget, out var place)) places[buttons] = place;
            if (places.Remove(widget + "#2", out var second)) places[widget] = second;
        }
        return true;
    }
}

/// <summary>Élément proposé dans l'île : identifiant enregistré, nom affiché, icône.</summary>
public sealed record IslandItem(string Id, string Label, string Glyph);

/// <summary>Tout ce que l'île sait afficher : indicateurs (repliée), boutons, réglettes, widgets et outils (dépliée).</summary>
public static class IslandCatalog
{
    /// <summary>Préfixe d'un indicateur branché sur un capteur quelconque (identifiant du capteur à la suite).</summary>
    public const string SensorPrefix = "sensor:";

    public static readonly IReadOnlyList<IslandItem> Indicators = new IslandItem[]
    {
        new("time", "Heure", "\uE916"),
        new("date", "Date", "\uE787"),
        new("media", "Pochette et titre", "\uE8D6"),
        new("cover", "Pochette seule", "\uE93C"),
        new("visualizer", "Visualiseur (musique)", "\uE9D9"),
        new("weather", "Météo", "\uE753"),
        new("cputemp", "Processeur : température", "\uE950"),
        new("cpu", "Processeur : charge", "\uE950"),
        new("gputemp", "Carte graphique : température", "\uE7F4"),
        new("gpu", "Carte graphique : charge", "\uE7F4"),
        new("ram", "Mémoire", "\uE964"),
        new("netdown", "Réseau : réception", "\uE896"),
        new("netup", "Réseau : envoi", "\uE898"),
        new("mouse", "Batterie de la souris", "\uE962"),
        new("pad", "Batterie de la manette", "\uE7FC"),
        new("battery", "Batterie du PC", "\uE83F"),
        new("volume", "Volume", "\uE767"),
        new("output", "Sortie audio", "\uE7F5"),
        new("wifi", "Wi-Fi", "\uE701"),
        new("bluetooth", "Bluetooth", "\uE702"),
        new("mic", "Micro", "\uE720"),
        new("event", "Prochain rendez-vous", "\uE787"),
        new("timer", "Minuteur", "\uE916"),
    };

    public static readonly IReadOnlyList<IslandItem> Tiles = new IslandItem[]
    {
        new("tile:wifi", "Wi-Fi", "\uE701"),
        new("tile:bluetooth", "Bluetooth", "\uE702"),
        new("tile:mute", "Son", "\uE767"),
        new("tile:mic", "Micro", "\uE720"),
        new("tile:sleep", "Veille", "\uE708"),
        new("tile:lock", "Verrouiller", "\uE72E"),
        new("tile:screenoff", "Écran éteint", "\uE7F4"),
        new("tile:dark", "Mode sombre", "\uE793"),
        new("tile:capture", "Capture", "\uE7A8"),
        new("tile:taskmgr", "Tâches", "\uE9D9"),
        new("tile:desktop", "Bureau", "\uE8FC"),
        new("tile:winsettings", "Windows", "\uE713"),
        new("tile:console", "Mode console", "\uE7FC"),
        new("tile:oxyn", "OXYN", "\uE771"),
    };

    public static readonly IReadOnlyList<IslandItem> Tools = new IslandItem[]
    {
        new("bar:volume", "Volume général", "\uE767"),
        new("bar:brightness", "Luminosité", "\uE706"),
        new("bar:apps", "Volume des applications (réglettes)", "\uE9E9"),
        new("outputs", "Sorties audio (boutons)", "\uE7F6"),
        new("search", "Recherche (web, favoris, applications)", "\uE721"),
        new("shortcuts", "Raccourcis de la barre", "\uE71D"),
        new("timer", "Minuteur", "\uE916"),
        new("alerts", "Dernières alertes", "\uEA8F"),
    };

    /// <summary>Icône proposée pour l'onglet d'une page ; son nom sert aussi de nom à une page créée dans l'île.</summary>
    public sealed record PageIcon(string Glyph, string Name);

    public static readonly IReadOnlyList<PageIcon> PageIcons = new PageIcon[]
    {
        new("\uE8D6", "Musique"), new("\uE9E9", "Réglettes"), new("\uE721", "Recherche"), new("\uE787", "Agenda"), new("\uE90F", "Outils"), new("\uE80F", "Maison"),
        new("\uE950", "Processeur"), new("\uE9D9", "Mesures"), new("\uE753", "Météo"), new("\uE767", "Son"), new("\uE7FC", "Jeux"), new("\uE734", "Favoris"),
        new("\uE71D", "Applications"), new("\uE916", "Horloge"), new("\uEA8F", "Alertes"), new("\uE8A5", "Page"), new("\uE7F4", "Écran"), new("\uE964", "Mémoire"),
        new("\uEDA2", "Disque"), new("\uE968", "Réseau"), new("\uE701", "Wi-Fi"), new("\uE702", "Bluetooth"), new("\uE962", "Souris"), new("\uE765", "Clavier"),
        new("\uE7F6", "Casque"), new("\uE720", "Micro"), new("\uE722", "Photo"), new("\uE714", "Vidéo"), new("\uE715", "Courrier"), new("\uE8BD", "Messages"),
        new("\uE77B", "Profil"), new("\uE716", "Contacts"), new("\uE774", "Internet"), new("\uE8B7", "Dossier"), new("\uE706", "Lumière"), new("\uE708", "Nuit"),
        new("\uE945", "Énergie"), new("\uE7E8", "Marche"), new("\uE72E", "Sécurité"), new("\uEB51", "Cœur"), new("\uE707", "Lieu"), new("\uE7BF", "Achats"),
        new("\uE7BE", "Études"), new("\uE821", "Travail"), new("\uE8F1", "Livres"), new("\uE943", "Code"), new("\uE804", "Voiture"), new("\uE709", "Voyage")
    };

    /// <summary>Modules impossibles à placer dans l'île : la barre de raccourcis et la recherche y ont leur propre version.</summary>
    public static bool AcceptsWidget(string id) => id is not ("shortcuts" or "searchbar");

    public static IReadOnlyList<IslandItem> Widgets { get; } = WidgetManager.AllWidgets
        .Where(w => AcceptsWidget(w.Id)).Select(w => new IslandItem("widget:" + w.Id, w.Label, "\uE71D")).ToList();

    public static IEnumerable<IslandItem> Elements => Tiles.Concat(Tools).Concat(Widgets);

    public static IslandItem? Element(string? id) => Elements.FirstOrDefault(e => e.Id == id);

    public static bool IsElement(string? id) => Element(id) is not null;

    public static bool IsIndicator(string? id)
        => id is not null && (Indicators.Any(i => i.Id == id) || id.StartsWith(SensorPrefix, StringComparison.Ordinal) && id.Length > SensorPrefix.Length);

    /// <summary>Capteur lu par un indicateur (null s'il n'en lit aucun).</summary>
    public static string? SensorOf(string indicator) => indicator switch
    {
        "cpu" => SensorCatalog.CpuLoad,
        "cputemp" => SensorCatalog.CpuTemp,
        "gpu" => SensorCatalog.GpuLoad,
        "gputemp" => SensorCatalog.GpuTemp,
        "ram" => SensorCatalog.RamLoad,
        "netdown" => BuilderSources.NetDown,
        "netup" => BuilderSources.NetUp,
        _ => indicator.StartsWith(SensorPrefix, StringComparison.Ordinal) ? indicator[SensorPrefix.Length..] : null
    };
}
