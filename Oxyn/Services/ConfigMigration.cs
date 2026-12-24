using Oxyn.Deck;
using Oxyn.Services.Styling;

namespace Oxyn.Services;

/// <summary>
/// Migration et normalisation d'une <see cref="AppConfig"/> juste après sa lecture : anciens réglages repris dans le thème,
/// listes absentes (« null » dans un fichier modifié à la main) remplacées par des vides, valeurs hors plage ramenées dans leurs bornes.
/// Le format du fichier JSON n'est pas modifié.
/// </summary>
public static class ConfigMigration
{
    // Bornes communes avec ThemeService.ApplyTheme : un thème hors plage est corrigé dès le chargement, et à l'application.
    public const double MaxCornerRadius = 36;
    public const double MinGaugeThickness = 0.3;
    public const double MaxGaugeThickness = 3;
    public const double MinFontScale = 0.5;
    public const double MaxFontScale = 2;
    public const double MinAnimationSpeed = 0.3;
    public const double MaxAnimationSpeed = 3;
    public const double MaxBorderThickness = 12;

    public const double MinDockIconSize = 16;
    public const double MaxDockIconSize = 160;
    public const double MaxDockIconSpacing = 60;

    /// <summary>Migre et normalise <paramref name="config"/> sur place. Renvoie vrai si le fichier doit être réécrit.</summary>
    public static bool Run(AppConfig config)
    {
        var changed = FillMissing(config);
        changed |= MigrateTheme(config);
        changed |= MigrateSurfaces(config);
        changed |= ClockMigration.Run(config);
        changed |= ClampTheme(config.Theme);
        foreach (var style in config.CustomStyles.Where(s => s is not null))
        {
            var theme = style.Theme;
            if (ClampTheme(theme)) { style.Theme = theme; changed = true; }
        }
        changed |= ClampDock(config);
        return changed;
    }

    /// <summary>Version du format de style qui range les écrans (alertes, barres, Switch, console) dans la cascade.</summary>
    public const int SurfaceStyleVersion = 2;

    /// <summary>
    /// Alertes, barre de recherche et barre de raccourcis suivent le thème (REFONTE-PARAMETRES.md §6). Les anciens réglages séparés passent
    /// dans leur style propre ; ce qui suit désormais le thème est figé quand il donnerait un autre aspect : une configuration existante
    /// garde exactement son apparence. Idempotent.
    /// </summary>
    private static bool MigrateSurfaces(AppConfig c)
    {
        var changed = false;
        if (c.DockLook is null) { c.DockLook = new(); changed = true; }
        changed |= c.Alerts.MigrateLook();
        changed |= c.SearchBar.MigrateLook();
        if (c.StyleVersion < SurfaceStyleVersion)
        {
            changed |= SurfaceStyles.PinOldDock(c.DockLook, c.Style);
            c.StyleVersion = SurfaceStyleVersion;
            changed = true;
        }
        changed |= SurfaceStyles.Normalize(c.Alerts.Look.Style, SurfaceStyles.Alerts);
        changed |= SurfaceStyles.Normalize(c.SearchBar.Look.Style, SurfaceStyles.Search);
        changed |= SurfaceStyles.Normalize(c.DockLook.Style, SurfaceStyles.Dock);
        changed |= SurfaceStyles.Normalize(c.Deck.Look.Style, SurfaceStyles.Deck);
        changed |= SurfaceStyles.Normalize(c.Console.Colors, SurfaceStyles.Console);
        return changed;
    }

    /// <summary>Modules retirés de l'application : leurs réglages, positions et blocs sont effacés des configurations et des profils d'avant.</summary>
    public static readonly string[] RetiredModules = { "island", "screencorners" };

    /// <summary>Efface les entrées des modules retirés (apparence, position, blocs). Renvoie vrai si quelque chose a été retiré.</summary>
    public static bool RemoveRetiredModules(AppConfig c)
    {
        var changed = false;
        foreach (var id in RetiredModules)
        {
            if (c.Modules.Remove(id)) changed = true;
            if (c.FamilyParts is { } parts && parts.Remove(id)) changed = true;
        }
        if (c.Layout.RemoveAll(p => p is null || RetiredModules.Contains(p.Id)) > 0) changed = true;
        if (c.Deck is { } deck)
        {
            foreach (var id in RetiredModules)
                if (deck.Modules?.Remove(id) == true) changed = true;
            changed |= RemoveRetiredElements(deck.Pages);
            if (deck.LegacyElements?.RemoveAll(e => e is null || RetiredModules.Contains(e.Id)) > 0) changed = true;
        }
        foreach (var look in c.Modules.Values.Concat(c.Deck?.Modules?.Values ?? Enumerable.Empty<ModuleAppearance>()))
            changed |= RemoveRetiredBlocks(look?.Design);
        return changed;
    }

    /// <summary>Retire des pages de la Switch les éléments des modules retirés.</summary>
    public static bool RemoveRetiredElements(IEnumerable<DeckPage>? pages)
    {
        var changed = false;
        foreach (var page in pages ?? Enumerable.Empty<DeckPage>())
            if (page?.Elements?.RemoveAll(e => e is null || RetiredModules.Contains(e.Id)) > 0) changed = true;
        return changed;
    }

    /// <summary>Retire d'une disposition les blocs d'un type disparu (widget, action, notifications) et la page de l'ancienne Île.</summary>
    public static bool RemoveRetiredBlocks(ModuleDesign? design)
        => design?.Blocks is { } blocks && blocks.RemoveAll(b => b is null || BuilderBlock.IsRetired(b.Type)) > 0;

    /// <summary>Listes et sous-objets absents remplacés par des valeurs vides ; réglages de modules (OBS, console, deck...) réparés.</summary>
    private static bool FillMissing(AppConfig c)
    {
        var changed = false;
        c.Layout ??= new();
        c.Weather ??= new();
        c.WidgetExtras ??= new();
        c.SensorBars ??= new() { Items = SensorBarsSettings.DefaultItems() };
        c.SensorBars.Items ??= new();
        c.DynamicIsland ??= new();
        c.ScreenCorners ??= new();
        changed |= c.DynamicIsland.Repair();
        c.SearchBar ??= new();
        // Le style propre de la barre de recherche (fond, contour) est celui de son module : une seule source pour l'éditeur et le rendu.
        // Le module n'est créé que s'il existe déjà ou s'il faut y ranger d'anciennes couleurs ; sinon WidgetManager.GetAppearance le lie à sa création.
        c.Modules ??= new();
        changed |= RemoveRetiredModules(c);
        if (c.Modules.TryGetValue("searchbar", out var searchLook) && searchLook is not null) c.SearchBar.Look = searchLook;
        else if (c.SearchBar.LegacyBarColor is not null || c.SearchBar.LegacyBorderColor is not null)
            c.Modules["searchbar"] = c.SearchBar.Look = new ModuleAppearance();
        c.SearchBar.Commands ??= new();
        c.SearchBar.CustomEngines ??= new();
        c.SearchBar.Favorites ??= new();
        if (SearchBar.IsOldDefaultList(c.SearchBar.Commands))
        {
            c.SearchBar.Commands.Clear();
            changed = true;
        }
        c.HiddenAudioDeviceIds ??= new();
        c.HiddenVolumeMixerApps ??= new();
        c.Modules ??= new();
        c.AudioDevices ??= new();
        c.AppIcons ??= new();
        c.CustomStyles ??= new();
        foreach (var module in c.Modules.Values.Concat(c.Deck?.Modules?.Values ?? Enumerable.Empty<ModuleAppearance>()).Concat(c.DynamicIsland.Appearances).Where(m => m is not null))
        {
            module.Buttons ??= new();
            module.Texts ??= new();
            module.Elements ??= new();
            module.ElementStyles ??= new();
            module.Style ??= new StyleValues();
        }
        c.Power ??= new();
        c.Alerts ??= new();
        c.Deck ??= new();
        c.Obs ??= new();
        c.Twitch ??= new();
        c.Voicemod ??= new();
        c.Console ??= new();
        c.Console.TvTargetId ??= "";
        c.Console.TvAudioDeviceId ??= "";
        if (string.IsNullOrWhiteSpace(c.Console.EmergencyHotkey)) c.Console.EmergencyHotkey = ConsoleSettings.DefaultEmergencyHotkey;
        c.Plugins ??= new();
        c.Plugins.Disabled ??= new();
        c.Plugins.Global ??= new();
        c.Plugins.Sources ??= new();
        c.Plugins.Approved ??= new();
        c.Privacy ??= new();
        if (string.IsNullOrWhiteSpace(c.Obs.Host)) c.Obs.Host = "127.0.0.1";
        if (c.Obs.Port is < 1 or > 65535) c.Obs.Port = ObsSettings.DefaultPort;
        c.AgendaSubscriptions = (c.AgendaSubscriptions ?? new()).Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Id)).ToList();
        if (c.ConnectedApps is null)
        {
            c.ConnectedApps = ConnectedApps.FromSettings(c.Obs, c.Twitch, c.Voicemod);
            changed = true;
        }
        if (c.Deck.Migrate()) changed = true;
        return changed;
    }

    /// <summary>
    /// Passage au style en cascade (REFONTE-PARAMETRES.md §7.4), à sens unique et idempotent :
    /// l'ancien thème global (ou les tout premiers réglages au premier niveau du fichier) devient <see cref="AppConfig.Style"/> complet ;
    /// le thème propre de chaque module (bureau et Switch) ne garde que les valeurs qui diffèrent du global, pour les groupes cochés ;
    /// les textes, boutons et éléments passent dans <c>ElementStyles</c> ; les anciens champs sont ensuite vidés.
    /// Les modules de la Switch déjà présents gardent leur apparence propre (<see cref="ModuleAppearance.FollowDesktop"/> faux).
    /// </summary>
    private static bool MigrateTheme(AppConfig c)
    {
        var changed = false;

        // Tout premiers réglages (avant le thème) : repris seulement quand le fichier n'a ni thème ni style.
        if (!c.LegacyThemeSeen && !c.StyleSeen && c.StyleVersion < 1)
        {
            var theme = c.Theme;
            if (c.LegacyPanelOpacity is { } panel) theme.PanelOpacity = panel;
            if (c.LegacyBorderOpacity is { } border) theme.BorderOpacity = border;
            if (!string.IsNullOrWhiteSpace(c.LegacyGaugeStartColorHex)) theme.GaugeStartColor = c.LegacyGaugeStartColorHex;
            if (!string.IsNullOrWhiteSpace(c.LegacyGaugeEndColorHex)) theme.GaugeEndColor = c.LegacyGaugeEndColorHex;
        }
        c.LegacyPanelOpacity = c.LegacyBorderOpacity = null;
        c.LegacyGaugeStartColorHex = c.LegacyGaugeEndColorHex = null;

        // Un style absent ou incomplet (fichier modifié à la main) est complété par les valeurs par défaut.
        changed |= StyleAdapters.EnsureComplete(c.Style);

        var global = StyleAdapters.ToTheme(c.Style);
        foreach (var module in c.Modules.Values.Concat(c.Deck.Modules.Values).Concat(c.DynamicIsland.Appearances).Where(m => m is not null))
            changed |= module.MigrateLegacy(global);

        foreach (var custom in c.CustomStyles.Where(s => s is not null))
        {
            custom.Style ??= StyleAdapters.CreateDefault();
            changed |= StyleAdapters.EnsureComplete(custom.Style);
        }

        if (c.StyleVersion < 1)
        {
            foreach (var module in c.Deck.Modules.Values.Where(m => m is not null)) module.FollowDesktop = false;
            c.StyleVersion = 1;
            changed = true;
        }
        return changed;
    }

    /// <summary>Ramène les valeurs numériques du thème dans leurs bornes (NaN : valeur par défaut). Vrai si quelque chose a changé.</summary>
    public static bool ClampTheme(ThemeSettings? theme)
    {
        if (theme is null) return false;
        var defaults = new ThemeSettings();
        var changed = false;

        double Fix(double value, double min, double max, double fallback, Action<double> set)
        {
            var fixedValue = double.IsNaN(value) ? fallback : Math.Clamp(value, min, max);
            if (fixedValue != value) { set(fixedValue); changed = true; }
            return fixedValue;
        }

        Fix(theme.PanelOpacity, 0, 1, defaults.PanelOpacity, v => theme.PanelOpacity = v);
        Fix(theme.BorderOpacity, 0, 1, defaults.BorderOpacity, v => theme.BorderOpacity = v);
        Fix(theme.TileOpacity, 0, 1, defaults.TileOpacity, v => theme.TileOpacity = v);
        Fix(theme.CornerRadius, 0, MaxCornerRadius, defaults.CornerRadius, v => theme.CornerRadius = v);
        Fix(theme.BorderThickness, 0, MaxBorderThickness, defaults.BorderThickness, v => theme.BorderThickness = v);
        Fix(theme.GaugeThickness, MinGaugeThickness, MaxGaugeThickness, defaults.GaugeThickness, v => theme.GaugeThickness = v);
        Fix(theme.FontScale, MinFontScale, MaxFontScale, defaults.FontScale, v => theme.FontScale = v);
        Fix(theme.AnimationSpeed, MinAnimationSpeed, MaxAnimationSpeed, defaults.AnimationSpeed, v => theme.AnimationSpeed = v);
        return changed;
    }

    /// <summary>Borne les réglages de la barre de raccourcis (mêmes bornes qu'à l'import d'un profil). Vrai si quelque chose a changé.</summary>
    public static bool ClampDock(AppConfig c)
    {
        var changed = false;
        var panel = double.IsNaN(c.DockPanelOpacity) ? 0.88 : Math.Clamp(c.DockPanelOpacity, 0, 1);
        var border = double.IsNaN(c.DockBorderOpacity) ? 0.25 : Math.Clamp(c.DockBorderOpacity, 0, 1);
        var orientation = c.DockOrientation is "Vertical" ? "Vertical" : "Horizontal";
        var direction = c.DockAnimationDirection is "Up" or "Down" or "Left" or "Right" ? c.DockAnimationDirection : "Up";
        var size = double.IsNaN(c.DockIconSize) ? 50 : Math.Clamp(c.DockIconSize, MinDockIconSize, MaxDockIconSize);
        var spacing = double.IsNaN(c.DockIconSpacing) ? 6 : Math.Clamp(c.DockIconSpacing, 0, MaxDockIconSpacing);

        changed |= panel != c.DockPanelOpacity || border != c.DockBorderOpacity || orientation != c.DockOrientation
                   || direction != c.DockAnimationDirection || size != c.DockIconSize || spacing != c.DockIconSpacing;
        c.DockPanelOpacity = panel;
        c.DockBorderOpacity = border;
        c.DockOrientation = orientation;
        c.DockAnimationDirection = direction;
        c.DockIconSize = size;
        c.DockIconSpacing = spacing;
        return changed;
    }
}
