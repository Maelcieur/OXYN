using System.Text.Json.Serialization;
using Oxyn.Services.Styling;

namespace Oxyn.Services;

/// <summary>Erreur de profil dont le message, en français, est affichable tel quel à l'utilisateur.</summary>
public sealed class ProfileException : Exception
{
    public ProfileException(string message) : base(message) { }
    public ProfileException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Ligne de la liste des profils enregistrés.</summary>
public sealed record ProfileInfo(string Name, DateTime SavedAtUtc);

/// <summary>
/// Ce que ProfileService attend de l'application : lire la personnalisation courante et l'appliquer.
/// WidgetManager l'implémente ; les tests utilisent un faux hôte, sans interface.
/// </summary>
public interface IProfileHost
{
    Profile CaptureProfile();
    void ApplyProfile(Profile profile, bool includeLayout, ProfileParts parts = ProfileParts.All);
}

/// <summary>Réglages de la barre de raccourcis qui font partie d'un profil.</summary>
public sealed class ProfileDock
{
    public double PanelOpacity { get; set; } = 0.88;
    public double BorderOpacity { get; set; } = 0.25;
    public string Orientation { get; set; } = "Horizontal";
    public string AnimationDirection { get; set; } = "Up";
    public double IconSize { get; set; } = 50;
    public double IconSpacing { get; set; } = 6;
}

/// <summary>Style de l'écran de la Switch (fond et horloge) qui fait partie d'un profil ; l'image est une référence comme celles des modules.</summary>
public sealed class ProfileDeckScreen
{
    public string BackgroundColor { get; set; } = "#0B0C10";
    public string? BackgroundImage { get; set; }
    public double BackgroundDim { get; set; } = 0.35;
    public double ClockOpacity { get; set; } = 1;
    public double AppsOpacity { get; set; } = 1;
    /// <summary>Apparence des tuiles ; absentes des anciens profils (null = inchangées).</summary>
    public Deck.DeckTileStyle? TileStyle { get; set; }
    public double? TileIconScale { get; set; }
    public bool? ShowTileNames { get; set; }
}

/// <summary>Accès à une image de fond référencée par un profil (module du bureau, de la Switch ou fond de l'écran Switch).</summary>
internal sealed class ImageSlot
{
    private readonly Func<string?> _get;
    private readonly Action<string?> _set;
    public ImageSlot(Func<string?> get, Action<string?> set) { _get = get; _set = set; }
    public string? Value { get => _get(); set => _set(value); }
}


/// <summary>
/// Valeurs propres des écrans qui suivent le thème (alertes, barre de raccourcis, Switch, couleurs de la console) : clairsemées, une clé
/// absente suit le thème. Le style de la barre de recherche est celui de son module (<see cref="Profile.Modules"/>).
/// </summary>
public sealed class ProfileSurfaces
{
    public StyleValues Alerts { get; set; } = new();
    public StyleValues Dock { get; set; } = new();
    public StyleValues Deck { get; set; } = new();
    public StyleValues Console { get; set; } = new();
}
/// <summary>
/// Instantané nommé de l'apparence et de la disposition de tout OXYN : thème global, apparences des modules (bureau et Switch),
/// barre de raccourcis, styles propres des écrans, pages de la Switch, console, alertes et réglages d'affichage des modules
/// (<see cref="Extras"/>). Ne contient jamais de compte ni de donnée personnelle : mots de passe et jetons (OBS, Twitch, Voicemod,
/// SteamGridDB, CheatSlips, Google TV), agenda, ville de la météo, prix de l'électricité, tuiles, jeux, triches, raccourcis clavier.
/// </summary>
public sealed class Profile
{
    public const int CurrentFormat = 1;

    public int FormatVersion { get; set; } = CurrentFormat;
    public string Name { get; set; } = "";
    public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;

    private StyleValues _style = StyleAdapters.CreateDefault();
    private StyleAdapters.ThemeBridge? _themeBridge;

    /// <summary>Style global du profil (toutes les clés du thème).</summary>
    public StyleValues Style
    {
        get => _style;
        set
        {
            _style = value ?? new StyleValues();
            _themeBridge = null;
        }
    }

    /// <summary>Le style global sous la forme d'un thème, lié à <see cref="Style"/> dans les deux sens (affecter un thème en reprend les valeurs).</summary>
    [JsonIgnore]
    public ThemeSettings Theme
    {
        get => (_themeBridge ??= new StyleAdapters.ThemeBridge(_style)).Theme;
        set
        {
            if (_themeBridge is null) _themeBridge = new StyleAdapters.ThemeBridge(_style, null, value);
            else _themeBridge.Adopt(value);
        }
    }

    /// <summary>ANCIEN format : « Theme » du fichier, repris dans <see cref="Style"/> à la lecture (jamais réécrit).</summary>
    [JsonPropertyName("Theme"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSettings? LegacyTheme
    {
        get => null;
        set
        {
            if (value is null) return;
            LegacyFormat = true;
            StyleAdapters.WriteTo(value, _style);
        }
    }

    /// <summary>Vrai si le profil lu est dans l'ancien format (thème, textes, boutons et éléments d'avant la cascade).</summary>
    [JsonIgnore]
    internal bool LegacyFormat { get; private set; }

    /// <summary>Apparences des modules du bureau, par identifiant.</summary>
    public Dictionary<string, ModuleAppearance> Modules { get; set; } = new();

    /// <summary>Apparences propres à la Switch (Deck.Modules), par identifiant.</summary>
    public Dictionary<string, ModuleAppearance> DeckModules { get; set; } = new();

    /// <summary>Fond et horloge de l'écran de la Switch ; null dans un profil ancien : l'écran n'est alors pas modifié à l'application.</summary>
    public ProfileDeckScreen? DeckScreen { get; set; } = new();

    public ProfileDock Dock { get; set; } = new();

    /// <summary>Apparence propre des alertes, du dock, de la Switch et de la console ; null dans un profil ancien (ces écrans ne sont alors pas modifiés, sauf le dock qui garde ses couleurs d'avant).</summary>
    public ProfileSurfaces? Surfaces { get; set; }

    /// <summary>Réglages d'affichage des modules, alertes, console et pages de la Switch ; null dans un profil d'avant les profils complets (rien n'est alors modifié).</summary>
    public ProfileExtras? Extras { get; set; }

    /// <summary>Modules affichés et positions ; toujours enregistrée, appliquée seulement à la demande.</summary>
    public List<WidgetPosition> Layout { get; set; } = new();

    /// <summary>Photographie la configuration courante (copie profonde : le profil ne partage aucune instance).</summary>
    public static Profile Capture(AppConfig config) => new()
    {
        SavedAtUtc = DateTime.UtcNow,
        Style = config.Style.Clone(),
        Modules = SettingsCopier.Clone(config.Modules),
        DeckModules = SettingsCopier.Clone(config.Deck.Modules),
        Extras = ProfileExtras.Capture(config),
        DeckScreen = new ProfileDeckScreen
        {
            BackgroundColor = config.Deck.BackgroundColor,
            // Avec des pages, le fond de chacune est dans Extras.Deck.Pages (une seule copie de l'image).
            BackgroundImage = config.Deck.Pages.Count > 0 ? null : config.Deck.BackgroundImage,
            BackgroundDim = config.Deck.BackgroundDim,
            ClockOpacity = config.Deck.ClockOpacity,
            AppsOpacity = config.Deck.AppsOpacity,
            TileStyle = config.Deck.TileStyle,
            TileIconScale = config.Deck.TileIconScale,
            ShowTileNames = config.Deck.ShowTileNames
        },
        Dock = new ProfileDock
        {
            PanelOpacity = config.DockPanelOpacity,
            BorderOpacity = config.DockBorderOpacity,
            Orientation = config.DockOrientation,
            AnimationDirection = config.DockAnimationDirection,
            IconSize = config.DockIconSize,
            IconSpacing = config.DockIconSpacing
        },
        Surfaces = new ProfileSurfaces
        {
            Alerts = config.Alerts.Look.Style.Clone(),
            Dock = config.DockLook.Style.Clone(),
            Deck = config.Deck.Look.Style.Clone(),
            Console = config.Console.Colors.Clone()
        },
        Layout = SettingsCopier.Clone(config.Layout)
    };

    /// <summary>
    /// Remplace les valeurs de <paramref name="config"/> par celles du profil, SUR PLACE : les instances
    /// de ThemeSettings / ModuleAppearance existantes sont conservées (leurs
    /// abonnés, fenêtres et Paramètres, sont ainsi prévenus). N'affiche rien : c'est WidgetManager qui réapplique.
    /// </summary>
    public void ApplyTo(AppConfig config, bool includeLayout, ProfileParts parts = ProfileParts.All)
    {
        Normalize();

        if (parts.HasFlag(ProfileParts.Widgets))
        {
            config.Style.CopyFrom(Style);

            // Bureau : un module absent du profil n'avait pas de réglage propre, il revient aux valeurs par défaut
            // (sur l'instance existante : la supprimer couperait ses abonnés).
            foreach (var (id, existing) in config.Modules)
                if (!Modules.ContainsKey(id))
                    SettingsCopier.CopyInto(new ModuleAppearance(), existing);
            MergeModules(Modules, config.Modules);
            Extras?.ApplyWidgets(config);

            if (includeLayout)
            {
                config.Layout.Clear();
                config.Layout.AddRange(SettingsCopier.Clone(Layout));
            }
        }

        if (parts.HasFlag(ProfileParts.Switch)) ApplySwitch(config);
        if (parts.HasFlag(ProfileParts.Alerts)) ApplyBars(config);
        if (parts.HasFlag(ProfileParts.Console))
        {
            Extras?.ApplyConsole(config);
            if (Surfaces is { } surfaces) config.Console.Colors.CopyFrom(surfaces.Console);
        }
    }

    private void ApplySwitch(AppConfig config)
    {
        // Switch : une apparence absente est recréée à la demande à partir de celle du bureau, on la retire.
        foreach (var id in config.Deck.Modules.Keys.Where(k => !DeckModules.ContainsKey(k)).ToList())
            config.Deck.Modules.Remove(id);
        MergeModules(DeckModules, config.Deck.Modules);

        // Profil complet : chaque page a sa propre apparence ; sinon (profil plus ancien), le résumé de l'écran vaut pour toutes les pages.
        if (Extras?.Deck is { Pages.Count: > 0 })
        {
            Extras.ApplyDeck(config);
        }
        else if (DeckScreen is { } screen)
        {
            var deck = config.Deck;
            deck.BackgroundColor = string.IsNullOrWhiteSpace(screen.BackgroundColor) ? "#0B0C10" : screen.BackgroundColor;
            deck.BackgroundImage = screen.BackgroundImage;
            deck.BackgroundDim = double.IsNaN(screen.BackgroundDim) ? 0.35 : Math.Clamp(screen.BackgroundDim, 0, 0.9);   // même borne que DeckPage.ClampLook
            deck.ClockOpacity = double.IsNaN(screen.ClockOpacity) ? 1 : Math.Clamp(screen.ClockOpacity, 0, 1);
            deck.AppsOpacity = double.IsNaN(screen.AppsOpacity) ? 1 : Math.Clamp(screen.AppsOpacity, 0, 1);
            if (screen.TileStyle is { } style && Enum.IsDefined(style)) deck.TileStyle = style;
            if (Deck.DeckSettings.ClampIconScale(screen.TileIconScale) is { } scale) deck.TileIconScale = scale;
            if (screen.ShowTileNames is { } names) deck.ShowTileNames = names;
            // Un profil est un style complet : appliqué à la page affichée, puis à toutes les autres (chacune reste retouchable).
            foreach (var page in deck.Pages)
            {
                page.BackgroundColor = deck.BackgroundColor;
                page.BackgroundImage = deck.BackgroundImage;
                page.BackgroundDim = deck.BackgroundDim;
                page.ClockOpacity = deck.ClockOpacity;
                page.AppsOpacity = deck.AppsOpacity;
                page.TileStyle = deck.TileStyle;
                page.TileIconScale = deck.TileIconScale;
                page.ShowTileNames = deck.ShowTileNames;
            }
        }

        if (Surfaces is { } surfaces) config.Deck.Look.Style.CopyFrom(surfaces.Deck);
    }

    /// <summary>Alertes, barre de raccourcis et barre de recherche.</summary>
    private void ApplyBars(AppConfig config)
    {
        // Valeurs bornées : un profil importé peut avoir été modifié à la main.
        config.DockPanelOpacity = Math.Clamp(Dock.PanelOpacity, 0, 1);
        config.DockBorderOpacity = Math.Clamp(Dock.BorderOpacity, 0, 1);
        config.DockOrientation = Dock.Orientation is "Vertical" ? "Vertical" : "Horizontal";
        config.DockAnimationDirection = Dock.AnimationDirection is "Up" or "Down" or "Left" or "Right" ? Dock.AnimationDirection : "Up";
        config.DockIconSize = Math.Clamp(Dock.IconSize, 16, 160);
        config.DockIconSpacing = Math.Clamp(Dock.IconSpacing, 0, 60);

        if (Surfaces is { } surfaces)
        {
            config.Alerts.Look.Style.CopyFrom(surfaces.Alerts);
            config.DockLook.Style.CopyFrom(surfaces.Dock);
        }
        else
        {
            // Profil d'avant la refonte : la carte et le contour du dock étaient en dur ; ils le restent par rapport au thème du profil.
            config.DockLook.Style.ClearWhere(key => key is "dock.color" or "dock.border.color");
            SurfaceStyles.PinOldDock(config.DockLook, config.Style);
        }
        Extras?.ApplyAlerts(config);
    }

    private static void MergeModules(Dictionary<string, ModuleAppearance> source, Dictionary<string, ModuleAppearance> target)
    {
        foreach (var (id, appearance) in source)
        {
            if (target.TryGetValue(id, out var existing))
                SettingsCopier.CopyInto(appearance, existing);
            else
                target[id] = SettingsCopier.Clone(appearance);
        }
    }

    /// <summary>Remplace les valeurs absentes d'un fichier édité à la main ou d'une version plus ancienne.</summary>
    public void Normalize()
    {
        Style ??= StyleAdapters.CreateDefault();
        StyleAdapters.EnsureComplete(Style);
        Modules ??= new();
        DeckModules ??= new();
        Dock ??= new ProfileDock();
        Layout ??= new();
        Name ??= "";
        foreach (var key in Modules.Where(m => m.Value is null).Select(m => m.Key).ToList()) Modules.Remove(key);
        foreach (var key in DeckModules.Where(m => m.Value is null).Select(m => m.Key).ToList()) DeckModules.Remove(key);
        Layout.RemoveAll(w => w is null || ConfigMigration.RetiredModules.Contains(w.Id));
        foreach (var id in ConfigMigration.RetiredModules)
        {
            Modules.Remove(id);
            DeckModules.Remove(id);
        }
        ConfigMigration.RemoveRetiredElements(Extras?.Deck?.Pages);
        foreach (var look in AllModuleAppearances()) ConfigMigration.RemoveRetiredBlocks(look?.Design);
        ClockMigration.MigrateProfile(this);
        Extras?.Normalize();
        // Les pages portent leur propre fond : l'image du résumé n'est plus utilisée (et ne doit pas rester en chemin local).
        if (Extras?.Deck is { Pages.Count: > 0 } && DeckScreen is not null) DeckScreen.BackgroundImage = null;
        if (Surfaces is { } surfaces)
        {
            surfaces.Alerts ??= new(); surfaces.Dock ??= new(); surfaces.Deck ??= new(); surfaces.Console ??= new();
            SurfaceStyles.Normalize(surfaces.Alerts, SurfaceStyles.Alerts);
            SurfaceStyles.Normalize(surfaces.Dock, SurfaceStyles.Dock);
            SurfaceStyles.Normalize(surfaces.Deck, SurfaceStyles.Deck);
            SurfaceStyles.Normalize(surfaces.Console, SurfaceStyles.Console);
        }
        // Ancien format : les thèmes propres, textes, boutons et éléments passent dans la cascade (par rapport au style global du profil).
        var global = StyleAdapters.ToTheme(Style);
        foreach (var appearance in AllModuleAppearances())
        {
            appearance.Texts ??= new();
            appearance.Elements ??= new();
            appearance.Buttons ??= new();
            appearance.ElementStyles ??= new();
            appearance.Style ??= new StyleValues();
            appearance.MigrateLegacy(global);
        }
        // Un module de la Switch d'un ancien profil garde son apparence propre (elle ne suit pas le bureau).
        if (LegacyFormat)
            foreach (var appearance in DeckModules.Values) appearance.FollowDesktop = false;
    }

    /// <summary>Toutes les apparences de module (bureau et Switch) du profil.</summary>
    internal IEnumerable<ModuleAppearance> AllModuleAppearances() => Modules.Values.Concat(DeckModules.Values);

    /// <summary>Toutes les images de fond du profil : modules (bureau et Switch) et fond de l'écran de la Switch.</summary>
    internal IEnumerable<ImageSlot> AllImageSlots()
    {
        foreach (var appearance in AllModuleAppearances())
        {
            var a = appearance;
            yield return new ImageSlot(() => a.BackgroundImage, v => a.BackgroundImage = v);
        }
        if (DeckScreen is { } screen)
            yield return new ImageSlot(() => screen.BackgroundImage, v => screen.BackgroundImage = v);
        if (Extras?.Deck is { } deck)
            foreach (var page in deck.Pages)
            {
                var p = page;
                yield return new ImageSlot(() => p.BackgroundImage, v => p.BackgroundImage = v);
            }
    }
}
