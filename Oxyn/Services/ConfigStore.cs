using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Oxyn.Deck;
using Oxyn.Infrastructure;
using Oxyn.Services.Styling;

namespace Oxyn.Services;

public sealed class WidgetPosition
{
    public string Id { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public bool Visible { get; set; } = true;
}

/// <summary>Nom court et icône choisis pour une sortie audio (clé : identifiant MMDevice, stable).</summary>
public sealed class AudioDeviceCustom
{
    /// <summary>Nom affiché à la place du nom complet ; vide = nom d'origine.</summary>
    public string? Name { get; set; }

    /// <summary>Symbole Segoe, émoji ou chemin d'une image, affiché à gauche du nom ; vide = aucune icône.</summary>
    public string? Icon { get; set; }

    /// <summary>Couleur du symbole (hexadécimal) ; null = couleur du texte du thème.</summary>
    public string? IconColor { get; set; }

    /// <summary>Dernier nom d'origine connu, pour afficher la ligne d'un périphérique débranché dans les Paramètres.</summary>
    public string? OriginalName { get; set; }

    /// <summary>Vrai si rien n'est personnalisé (l'entrée peut être supprimée).</summary>
    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name) && string.IsNullOrEmpty(Icon);

    /// <summary>Nom à afficher : le nom court s'il y en a un, sinon le nom d'origine.</summary>
    public static string ResolveName(string originalName, AudioDeviceCustom? custom)
        => string.IsNullOrWhiteSpace(custom?.Name) ? originalName : custom!.Name!.Trim();
}

/// <summary>Icône choisie à la main pour une application du mixeur de volume (clé : nom d'exe en minuscules).</summary>
public sealed class AppIconCustom
{
    /// <summary>Symbole Segoe, émoji ou chemin d'une image, à la place du logo trouvé automatiquement.</summary>
    public string? Icon { get; set; }

    public string? IconColor { get; set; }

    /// <summary>Nom affiché de l'application, pour la liste des Paramètres.</summary>
    public string? DisplayName { get; set; }
}

/// <summary>
/// Réglages de l'intégration OBS Studio (obs-websocket v5). Le mot de passe est chiffré pour le compte Windows
/// courant (DPAPI) et jamais écrit en clair ; il ne fait pas partie des profils exportés.
/// </summary>
public sealed class ObsSettings
{
    public const int DefaultPort = 4455;

    /// <summary>Vrai : OXYN se connecte à OBS (et se reconnecte tout seul).</summary>
    public bool Enabled { get; set; }

    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = DefaultPort;

    /// <summary>Mot de passe du serveur WebSocket d'OBS ; vide = aucun.</summary>
    [JsonIgnore]
    public string? Password
    {
        get => Unprotect(PasswordProtected);
        set => PasswordProtected = Protect(value);
    }

    /// <summary>Mot de passe chiffré (DPAPI, portée utilisateur) puis encodé en base64.</summary>
    public string? PasswordProtected { get; set; }

    public static string? Protect(string? secret) => Secrets.Protect(secret);

    public static string? Unprotect(string? protectedValue)
        => Secrets.Unprotect(protectedValue, "obs-password", "Mot de passe OBS illisible (copié depuis un autre compte ou PC ?) : à ressaisir.");
}

/// <summary>Chiffrement DPAPI (portée utilisateur) des secrets de la configuration, encodés en base64.</summary>
public static class Secrets
{
    public static string? Protect(string? secret)
        => string.IsNullOrEmpty(secret)
            ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));

    /// <summary>Déchiffre un secret ; null s'il est absent ou illisible (copié depuis un autre compte ou PC), signalé une fois dans le journal.</summary>
    public static string? Unprotect(string? protectedValue, string logKey, string unreadableMessage)
    {
        if (string.IsNullOrEmpty(protectedValue)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            Log.WarnOnce(logKey, unreadableMessage, ex);
            return null;
        }
    }
}

/// <summary>
/// Intégration Voicemod. La clé de la Control API intégrée à OXYN n'est PAS un secret (elle est simplement brouillée dans
/// l'exe et peut être retrouvée par n'importe qui) : elle peut être révoquée par Voicemod à tout moment. Une clé personnelle
/// (facultative, chiffrée DPAPI) est utilisée en priorité quand elle est renseignée.
/// </summary>
public sealed class VoicemodSettings
{
    public bool Enabled { get; set; }

    /// <summary>Clé Control API fournie par l'utilisateur (prioritaire sur celle d'OXYN), chiffrée DPAPI.</summary>
    public string? CustomKeyProtected { get; set; }

    [JsonIgnore]
    public string CustomKey
    {
        get => Secrets.Unprotect(CustomKeyProtected, "voicemod-key", "Clé Voicemod illisible (copiée depuis un autre compte ou PC ?) : à ressaisir.") ?? "";
        set => CustomKeyProtected = Secrets.Protect(value?.Trim());
    }
}

/// <summary>
/// Confidentialité : choix faits à la fenêtre de premier lancement (connexions externes). Les autres choix de cette fenêtre
/// vivent avec leur réglage (mises à jour : <see cref="UpdateSettings.AutoCheck"/>, suggestions : <see cref="SearchBarSettings.Suggestions"/>,
/// démarrage avec Windows : clé « Run » du registre, voir StartupService).
/// </summary>
public sealed class PrivacySettings
{
    /// <summary>Vrai une fois la fenêtre de premier lancement validée : elle n'est plus affichée seule.</summary>
    public bool FirstRunDone { get; set; }

    /// <summary>
    /// OXYN peut lire le jeton de Claude Code (~/.claude/.credentials.json) pour interroger le quota. Faux tant que
    /// l'utilisateur ne l'a pas accepté explicitement : le fichier n'est alors jamais ouvert.
    /// </summary>
    public bool AllowClaudeToken { get; set; }
}

/// <summary>Mode console : écran de la TV, sortie audio, clé SteamGridDB (chiffrée) et raccourci de secours.</summary>
public sealed class ConsoleSettings
{
    public const string DefaultEmergencyHotkey = "Ctrl+Alt+End";

    /// <summary>Identifiant stable de l'écran de la TV (vide = non configuré).</summary>
    public string TvTargetId { get; set; } = "";

    /// <summary>Sortie audio de la TV (vide = ne pas toucher à l'audio).</summary>
    public string TvAudioDeviceId { get; set; } = "";

    /// <summary>
    /// Remet la sortie de la TV par défaut toutes les 1,5 s pendant le mode console (Windows la reprend parfois après la
    /// bascule d'écrans). Désactivé : la sortie TV n'est posée qu'une fois à l'entrée, et on peut passer sur un casque.
    /// </summary>
    public bool KeepTvAudioForced { get; set; }

    /// <summary>Désactive la TV dans Windows quand le mode console n'est pas actif.</summary>
    public bool DisableTvWhenIdle { get; set; }

    /// <summary>Clé API SteamGridDB (facultative), chiffrée DPAPI.</summary>
    public string? SteamGridDbKeyProtected { get; set; }

    [JsonIgnore]
    public string SteamGridDbKey
    {
        get => Secrets.Unprotect(SteamGridDbKeyProtected, "steamgriddb-key", "Clé SteamGridDB illisible (copiée depuis un autre compte ou PC ?) : à ressaisir.") ?? "";
        set => SteamGridDbKeyProtected = Secrets.Protect(value?.Trim());
    }

    /// <summary>Compteur d'images par seconde affiché par-dessus le jeu (haut à droite de la TV).</summary>
    public bool ShowFps { get; set; }

    /// <summary>Jaquettes en boîtiers 3D rangés comme une étagère (sinon jaquettes plates), pour tous les thèmes.</summary>
    public bool Covers3D { get; set; } = true;

    /// <summary>Jeton API CheatSlips (facultatif, compte gratuit) : contenu des codes de triche, chiffré DPAPI.</summary>
    public string? CheatSlipsTokenProtected { get; set; }

    [JsonIgnore]
    public string CheatSlipsToken
    {
        get => Secrets.Unprotect(CheatSlipsTokenProtected, "cheatslips-token", "Jeton CheatSlips illisible (copié depuis un autre compte ou PC ?) : à ressaisir.") ?? "";
        set => CheatSlipsTokenProtected = Secrets.Protect(value?.Trim());
    }

    /// <summary>Raccourci global qui quitte le mode console (secours).</summary>
    public string EmergencyHotkey { get; set; } = DefaultEmergencyHotkey;

    /// <summary>Adresse IP de la TV Google TV appairée (vide = pas de commande réseau).</summary>
    public string TvRemoteHost { get; set; } = "";

    /// <summary>Adresse MAC de la TV (réveil Wake-on-LAN / WoWLAN quand son réseau dort).</summary>
    public string TvRemoteMac { get; set; } = "";

    /// <summary>Certificat d'appairage avec la TV (PFX en base64), chiffré DPAPI.</summary>
    public string? TvRemoteCertificateProtected { get; set; }

    [JsonIgnore]
    public string TvRemoteCertificate
    {
        get => Secrets.Unprotect(TvRemoteCertificateProtected, "tv-remote-cert", "Appairage de la TV illisible (copié depuis un autre compte ou PC ?) : à refaire.") ?? "";
        set => TvRemoteCertificateProtected = Secrets.Protect(value);
    }

    /// <summary>Entrée HDMI de la TV où est branché le PC (1 à 4) ; 0 = ne pas changer d'entrée.</summary>
    public int TvHdmiInput { get; set; }

    /// <summary>Méthode qui passe la TV sur l'entrée du PC, trouvée par l'assistant (« key:243 » ou « link:content://... ») ; vide = méthode par défaut.</summary>
    public string TvInputCommand { get; set; } = "";

    /// <summary>Allumer la TV en entrant en mode console (TV appairée).</summary>
    public bool TvAutoPower { get; set; } = true;

    /// <summary>Mettre la TV en veille en revenant au PC (TV appairée).</summary>
    public bool TvAutoOff { get; set; } = true;

    /// <summary>Combinaison de la manette qui lance le mode console depuis le PC : ViewMenu, LbRbMenu, LbRbView, ou Off.</summary>
    public string StartCombo { get; set; } = "ViewMenu";

    /// <summary>Thème de l'interface TV (identifiant de ConsoleThemes).</summary>
    public string ThemeId { get; set; } = "nuit";

    /// <summary>Bruitages du menu de la console.</summary>
    public bool UiSounds { get; set; } = true;

    /// <summary>Vibrations de la manette dans le menu de la console.</summary>
    public bool Vibration { get; set; } = true;

    /// <summary>Jeu en pause (processus suspendu) quand le menu de la console ou le menu Guide est ouvert : il ne reçoit pas les touches du menu.</summary>
    public bool PauseGameInMenus { get; set; } = true;

    /// <summary>Animation de lancement (« Orbite », ~6 s puis « Appuyez sur A ») à l'entrée en mode console.</summary>
    public bool IntroEnabled { get; set; } = true;

    private StyleValues _colors = new();

    /// <summary>
    /// Couleurs qui surchargent le thème console choisi (accent, fond, texte ; clés <c>console.accent</c>, <c>console.background</c> et
    /// <c>console.text</c>). Clairsemé : une clé absente garde la couleur du thème. Les 21 thèmes eux-mêmes ne changent pas.
    /// </summary>
    public StyleValues Colors
    {
        get => _colors;
        set => _colors = value ?? new StyleValues();
    }
}

/// <summary>Réglages des plugins : ceux que l'utilisateur a désactivés, et les réglages globaux que chacun enregistre (<c>setGlobalSettings</c>).</summary>
public sealed class PluginsConfig
{
    public List<string> Disabled { get; set; } = new();
    public Dictionary<string, System.Text.Json.Nodes.JsonObject> Global { get; set; } = new();

    /// <summary>Plugins installés depuis le catalogue : dépôt GitHub et version, pour proposer les mises à jour.</summary>
    public Dictionary<string, PluginSource> Sources { get; set; } = new();

    /// <summary>
    /// Plugins approuvés par l'utilisateur (par identifiant) : auteur, permissions et empreinte du dossier au moment de
    /// l'approbation. Un plugin absent d'ici, ou dont le dossier a changé depuis, n'est PAS lancé.
    /// </summary>
    public Dictionary<string, PluginApproval> Approved { get; set; } = new();
}

/// <summary>Ce que l'utilisateur a accepté pour un plugin : qui l'écrit, ce qu'il demande, et l'état exact de son dossier.</summary>
public sealed class PluginApproval
{
    public string? Author { get; set; }
    public List<string> Permissions { get; set; } = new();
    public string Version { get; set; } = "";

    /// <summary>SHA-256 du contenu du dossier du plugin (voir PluginFingerprint).</summary>
    public string Fingerprint { get; set; } = "";

    public DateTime ApprovedAt { get; set; } = DateTime.Now;
}

/// <summary>Origine d'un plugin installé depuis GitHub.</summary>
public sealed class PluginSource
{
    public string Repo { get; set; } = "";
    public string Tag { get; set; } = "";
}

/// <summary>
/// Compte Twitch connecté (Device Code Flow, client public). Les jetons sont chiffrés pour le compte Windows
/// courant (DPAPI), jamais écrits en clair ni dans le journal, et ne font pas partie des profils exportés.
/// </summary>
public sealed class TwitchSettings
{
    /// <summary>Vrai tant qu'un compte est connecté (mis à faux par la déconnexion ou un jeton révoqué).</summary>
    public bool Enabled { get; set; }

    public string? Login { get; set; }

    public string? UserId { get; set; }

    [JsonIgnore]
    public string? AccessToken
    {
        get => Secrets.Unprotect(AccessTokenProtected, "twitch-access", "Jeton Twitch illisible (copié depuis un autre compte ou PC ?) : à reconnecter.");
        set => AccessTokenProtected = Secrets.Protect(value);
    }

    [JsonIgnore]
    public string? RefreshToken
    {
        get => Secrets.Unprotect(RefreshTokenProtected, "twitch-refresh", "Jeton Twitch illisible (copié depuis un autre compte ou PC ?) : à reconnecter.");
        set => RefreshTokenProtected = Secrets.Protect(value);
    }

    public string? AccessTokenProtected { get; set; }

    public string? RefreshTokenProtected { get; set; }

    /// <summary>Fin de validité du jeton d'accès.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Efface le compte et les jetons.</summary>
    public void Clear()
    {
        Enabled = false;
        Login = UserId = AccessTokenProtected = RefreshTokenProtected = null;
        ExpiresAt = null;
    }
}

public sealed class AppConfig
{
    public AppConfig()
    {
        _searchBar.ThemeSource = _style;
        _alerts.ThemeSource = _style;
        _deck.ThemeSource = _style;
    }

    public List<WidgetPosition> Layout { get; set; } = new();
    public List<string> HiddenAudioDeviceIds { get; set; } = new();

    /// <summary>Applications masquées dans le mixeur de volume par application (par nom de processus).</summary>
    public List<string> HiddenVolumeMixerApps { get; set; } = new();

    /// <summary>Nom court et icône de chaque sortie audio, par identifiant de périphérique (global : bureau et Switch).</summary>
    public Dictionary<string, AudioDeviceCustom> AudioDevices { get; set; } = new();

    /// <summary>Icône choisie pour chaque application du mixeur de volume, par nom d'exe en minuscules (global).</summary>
    public Dictionary<string, AppIconCustom> AppIcons { get; set; } = new();

    private StyleValues _style = StyleAdapters.CreateDefault();
    private StyleAdapters.ThemeBridge? _themeBridge;

    /// <summary>
    /// Thème global : couleurs (dont l'accent), polices, carte, jauges, animations. COMPLET (toutes les clés du thème présentes) :
    /// c'est le niveau de base de la cascade thème, module, élément (<see cref="StyleResolver"/>).
    /// </summary>
    public StyleValues Style
    {
        get => _style;
        set
        {
            _style = value ?? new StyleValues();
            _searchBar.ThemeSource = _style;
            _alerts.ThemeSource = _style;
            _deck.ThemeSource = _style;
            _themeBridge = null;
            StyleSeen = true;
        }
    }

    /// <summary>
    /// Thème global sous la forme que lisent les Paramètres actuels et ThemeService : un <see cref="ThemeSettings"/> lié à <see cref="Style"/>
    /// dans les deux sens (modifier l'un met l'autre à jour). Affecter un thème reprend toutes ses valeurs dans le style.
    /// </summary>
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
            LegacyThemeSeen = true;
            StyleAdapters.WriteTo(value, _style);
        }
    }

    internal bool LegacyThemeSeen { get; private set; }

    /// <summary>Vrai si le fichier lu contenait déjà un style (nouveau format).</summary>
    internal bool StyleSeen { get; private set; }

    /// <summary>Version du format de style : 0 = ancien (thème, textes, boutons et éléments d'avant la cascade), 1 = cascade (voir <see cref="ConfigMigration"/>).</summary>
    public int StyleVersion { get; set; }

    /// <summary>Prix de l'électricité et estimation de la consommation (module Consommation).</summary>
    public PowerSettings Power { get; set; } = new();

    /// <summary>Ville du module Météo.</summary>
    public WeatherSettings Weather { get; set; } = new();

    /// <summary>Couleurs de l'horloge à cases et des courbes de températures.</summary>
    public ExtraWidgetSettings WidgetExtras { get; set; } = new();

    /// <summary>Module Barres de capteurs : données choisies et style des barres.</summary>
    public SensorBarsSettings SensorBars { get; set; } = new() { Items = SensorBarsSettings.DefaultItems() };

    /// <summary>Île en haut de l'écran : forme, comportement, indicateurs et pages.</summary>
    public IslandSettings DynamicIsland { get; set; } = new();

    /// <summary>Coins arrondis de l'écran.</summary>
    public ScreenCornerSettings ScreenCorners { get; set; } = new();

    private SearchBarSettings _searchBar = new();
    private AlertSettings _alerts = new();

    /// <summary>Module Barre de recherche : moteur, suggestions, favoris et commandes /xxx.</summary>
    public SearchBarSettings SearchBar
    {
        get => _searchBar;
        set
        {
            _searchBar = value ?? new SearchBarSettings();
            _searchBar.ThemeSource = _style;
        }
    }

    /// <summary>Apparence propre à chaque module, par identifiant de widget.</summary>
    public Dictionary<string, ModuleAppearance> Modules { get; set; } = new();

    // Anciens réglages : lus une seule fois pour migrer, jamais réécrits.
    [JsonPropertyName("PanelOpacity"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LegacyPanelOpacity { get; set; }

    [JsonPropertyName("BorderOpacity"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LegacyBorderOpacity { get; set; }

    [JsonPropertyName("GaugeStartColorHex"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyGaugeStartColorHex { get; set; }

    [JsonPropertyName("GaugeEndColorHex"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyGaugeEndColorHex { get; set; }

    /// <summary>Opacité du fond de la barre de raccourcis (indépendante des autres widgets).</summary>
    public double DockPanelOpacity { get; set; } = 0.88;

    /// <summary>Opacité du contour de la barre de raccourcis (indépendante des autres widgets).</summary>
    public double DockBorderOpacity { get; set; } = 0.25;

    /// <summary>"Horizontal" ou "Vertical".</summary>
    public string DockOrientation { get; set; } = "Horizontal";

    /// <summary>Direction dans laquelle les icônes s'animent au survol : "Up", "Down", "Left" ou "Right".</summary>
    public string DockAnimationDirection { get; set; } = "Up";

    /// <summary>Taille au repos des icônes du dock, en pixels.</summary>
    public double DockIconSize { get; set; } = 50;

    /// <summary>Espacement entre les icônes du dock, en pixels.</summary>
    public double DockIconSpacing { get; set; } = 6;

    /// <summary>Alertes (températures, batterie de la souris, quota Claude) : activation, seuils et apparence.</summary>
    public AlertSettings Alerts
    {
        get => _alerts;
        set
        {
            _alerts = value ?? new AlertSettings();
            _alerts.ThemeSource = _style;
        }
    }

    /// <summary>
    /// Apparence propre de la barre de raccourcis (couleur, contour, arrondi), en cascade : une valeur absente suit la carte du thème.
    /// Les opacités, l'orientation, les icônes et l'animation restent des champs <c>Dock…</c> ci-dessus.
    /// </summary>
    public ModuleAppearance DockLook { get; set; } = new();

    /// <summary>Empêche le déplacement des widgets (et de la barre de raccourcis) à la souris.</summary>
    public bool WidgetsLocked { get; set; }

    /// <summary>Dernier pourcentage lu sur la souris (0 = jamais lu) : affiché tant qu'elle dort, même après un redémarrage d'OXYN.</summary>
    public int LastMousePercent { get; set; }

    /// <summary>Pas de la grille de l'aperçu de Personnaliser (pixels de la carte ; 0 = sans grille).</summary>
    public int ElementGridSize { get; set; } = 8;
    /// <summary>Les éléments d'un module se collent aux bords et centres des autres éléments et de la carte.</summary>
    public bool ElementGuides { get; set; } = true;

    /// <summary>Menu de gauche des Paramètres masqué (bouton ☰ ou Ctrl+B).</summary>
    public bool SettingsNavCollapsed { get; set; }

    /// <summary>ANCIEN réglage (modules regroupés) : lu seulement par les migrations (horloge unique, modules retirés), plus utilisé ensuite.</summary>
    public Dictionary<string, List<string>> FamilyParts { get; set; } = new();

    /// <summary>Styles créés par l'utilisateur, affichés après les profils prêts à l'emploi.</summary>
    public List<CustomStyle> CustomStyles { get; set; } = new();

    /// <summary>Sections ouvertes des pages de réglages (« page:titre ») ; null = par défaut (la première de chaque page).</summary>
    public List<string>? SettingsOpenSections { get; set; }

    private DeckSettings _deck = new();

    /// <summary>Écran de la Switch (payload SwitchDeck) : disposition des éléments, fond, luminosité.</summary>
    public DeckSettings Deck
    {
        get => _deck;
        set
        {
            _deck = value ?? new DeckSettings();
            _deck.ThemeSource = _style;
        }
    }

    /// <summary>Intégration OBS Studio (désactivée par défaut).</summary>
    public ObsSettings Obs { get; set; } = new();

    /// <summary>Compte Twitch connecté (aucun par défaut).</summary>
    public TwitchSettings Twitch { get; set; } = new();

    /// <summary>Intégration Voicemod (désactivée par défaut).</summary>
    public VoicemodSettings Voicemod { get; set; } = new();

    /// <summary>Mode console (TV, audio, SteamGridDB, raccourci de secours).</summary>
    public ConsoleSettings Console { get; set; } = new();

    /// <summary>Mises à jour depuis les releases GitHub : recherche automatique au démarrage.</summary>
    public UpdateSettings Updates { get; set; } = new();

    /// <summary>Plugins désactivés et réglages globaux de chaque plugin.</summary>
    public PluginsConfig Plugins { get; set; } = new();

    /// <summary>Choix de confidentialité (fenêtre de premier lancement, accord pour le jeton de Claude Code).</summary>
    public PrivacySettings Privacy { get; set; } = new();

    /// <summary>
    /// Applications affichées dans la page « Applications connectées », dans l'ordre d'ajout (voir <see cref="ConnectedApps"/>).
    /// Absente des anciens fichiers : déduite des réglages OBS et Twitch par <see cref="MigrateLegacySettings"/>.
    /// </summary>
    public List<string>? ConnectedApps { get; set; }

    /// <summary>
    /// Agendas en ligne auxquels OXYN est abonné (adresse ICS chiffrée DPAPI : un secret). Jamais dans un profil exporté.
    /// Gérés dans Paramètres › Comptes › Agendas.
    /// </summary>
    public List<AgendaSubscription> AgendaSubscriptions { get; set; } = new();

    /// <summary>
    /// Migre les anciens réglages, remplace les listes absentes par des vides et borne le thème global et le dock
    /// (voir <see cref="ConfigMigration"/>). Renvoie vrai si le fichier doit être réécrit.
    /// </summary>
    public bool MigrateLegacySettings() => ConfigMigration.Run(this);
}

/// <summary>
/// Chargement et sauvegarde de <c>config.json</c>. Un seul planificateur d'écriture pour toute l'application :
/// <see cref="RequestSave"/> (différé, regroupe les rafales) et <see cref="SaveNow"/> (immédiat). La sérialisation et
/// l'écriture sont protégées par un verrou : plusieurs threads peuvent demander une sauvegarde sans se marcher dessus.
/// Un échec d'écriture est signalé (<see cref="SaveFailed"/>, <see cref="AnySaveFailed"/>) et retenté automatiquement.
/// </summary>
public sealed class ConfigStore
{
    /// <summary>Délai de regroupement des demandes de <see cref="RequestSave"/>.</summary>
    public static TimeSpan SaveDelay { get; internal set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Délai avant un nouvel essai après un échec d'écriture, et nombre d'essais automatiques.</summary>
    public static TimeSpan RetryDelay { get; internal set; } = TimeSpan.FromSeconds(5);
    public const int MaxRetries = 3;

    // Verrou commun à toutes les instances : elles écrivent toutes le même fichier.
    private static readonly object WriteGate = new();

    private readonly object _timerGate = new();
    private AppConfig? _config;
    private System.Threading.Timer? _timer;
    private int _retries;

    /// <summary>Levé (sur le thread qui écrit) à la première erreur d'écriture d'une série : les réglages ne sont pas enregistrés.</summary>
    public event Action? SaveFailed;

    /// <summary>Même signal, pour toutes les instances : l'application s'y abonne une fois (notification « Réglages non enregistrés »).</summary>
    public static event Action? AnySaveFailed;

    /// <summary>Vrai si la dernière écriture a échoué (repasse à faux dès qu'une écriture réussit).</summary>
    public bool LastSaveFailed { get; private set; }

    /// <summary>Vrai si une sauvegarde différée attend son échéance.</summary>
    public bool HasPendingSave
    {
        get { lock (_timerGate) return _timer is not null && _retries == 0; }
    }

    /// <summary>Dernier magasin ayant chargé la configuration : donne aux fenêtres (Paramètres) accès à <see cref="RequestSave"/> sans passer par le gestionnaire de modules.</summary>
    public static ConfigStore? Current { get; private set; }

    public AppConfig Load()
    {
        var config = JsonFile.Load(AppPaths.ConfigFile, () => new AppConfig());
        _config = config;
        Current = this;
        if (config.MigrateLegacySettings())
            Save(config);
        return config;
    }

    /// <summary>Écrit tout de suite la configuration donnée (elle devient celle que gère ce magasin).</summary>
    public void Save(AppConfig config)
    {
        _config = config;
        SaveNow();
    }

    /// <summary>
    /// Demande une sauvegarde différée (~500 ms) de la configuration chargée : les demandes qui se suivent (curseur déplacé,
    /// plusieurs réglages à la file) ne produisent qu'une écriture. L'écriture se fait sur le fil de l'interface.
    /// </summary>
    public void RequestSave()
    {
        lock (_timerGate)
        {
            _retries = 0;
            Arm(SaveDelay);
        }
    }

    /// <summary>Écrit immédiatement (annule la sauvegarde différée). Renvoie vrai si le fichier a été écrit.</summary>
    public bool SaveNow()
    {
        lock (_timerGate)
        {
            _timer?.Dispose();
            _timer = null;
        }

        var config = _config;
        if (config is null) return true;   // rien n'a encore été chargé : rien à écrire

        bool ok;
        lock (WriteGate) ok = JsonFile.Save(AppPaths.ConfigFile, config);

        if (ok)
        {
            LastSaveFailed = false;
            lock (_timerGate) _retries = 0;
            return true;
        }

        var first = !LastSaveFailed;
        LastSaveFailed = true;
        if (first)
        {
            try { SaveFailed?.Invoke(); } catch (Exception ex) { Log.Warn("Abonné de SaveFailed en échec", ex); }
            try { AnySaveFailed?.Invoke(); } catch (Exception ex) { Log.Warn("Abonné de AnySaveFailed en échec", ex); }
        }
        lock (_timerGate)
        {
            if (_retries < MaxRetries)
            {
                _retries++;
                Arm(RetryDelay);
            }
        }
        return false;
    }

    /// <summary>Écrit la sauvegarde différée en attente, s'il y en a une (fermeture de l'application).</summary>
    public void FlushPending()
    {
        if (HasPendingSave) SaveNow();
    }

    /// <summary>Programme le minuteur (sous <see cref="_timerGate"/>) ; le déclenchement repasse par le fil de l'interface.</summary>
    private void Arm(TimeSpan delay)
    {
        if (_timer is null) _timer = new System.Threading.Timer(_ => OnTimer(), null, delay, Timeout.InfiniteTimeSpan);
        else _timer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void OnTimer()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) { SaveNow(); return; }
        try { dispatcher.BeginInvoke(new Action(() => SaveNow())); }
        catch (Exception ex) { Log.WarnOnce("config-save-dispatch", "Sauvegarde différée impossible via l'interface", ex); SaveNow(); }
    }
}

/// <summary>Style personnel : un nom et une copie complète du style global (couleurs, polices, carte, jauges, animations).</summary>
public sealed class CustomStyle
{
    public string Name { get; set; } = "";

    /// <summary>Valeurs du style (toutes les clés du thème).</summary>
    public StyleValues Style { get; set; } = StyleAdapters.CreateDefault();

    /// <summary>Le style sous la forme d'un thème (copie : le modifier ne change pas le style enregistré). Affecter un thème en reprend les valeurs.</summary>
    [JsonIgnore]
    public ThemeSettings Theme
    {
        get => StyleAdapters.ToTheme(Style);
        set => Style = StyleAdapters.ToStyle(value);
    }

    /// <summary>ANCIEN format : « Theme » du fichier, repris dans <see cref="Style"/> à la lecture (jamais réécrit).</summary>
    [JsonPropertyName("Theme"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ThemeSettings? LegacyTheme
    {
        get => null;
        set { if (value is not null) Style = StyleAdapters.ToStyle(value); }
    }
}
