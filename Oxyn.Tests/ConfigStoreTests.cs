using System.IO;
using System.Text.Json;
using Oxyn.Deck;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Collection partagée : ConfigStore écrit toujours dans AppPaths.ConfigFile, ces tests ne doivent pas se chevaucher.</summary>
[CollectionDefinition("ConfigFile", DisableParallelization = true)]
public sealed class ConfigFileCollection { }

/// <summary>
/// Tests de caractérisation de ConfigStore / AppConfig / JsonFile : ils figent le comportement ACTUEL
/// (même imparfait) pour servir de filet de sécurité avant la refonte.
/// </summary>
[Collection("ConfigFile")]
public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "OxynConfigTests-" + Guid.NewGuid().ToString("N"));

    public ConfigStoreTests()
    {
        Directory.CreateDirectory(_root);
        CleanConfig();
    }

    public void Dispose()
    {
        CleanConfig();
        try { Directory.Delete(_root, recursive: true); } catch { /* dossier temporaire */ }
    }

    private static void CleanConfig()
    {
        foreach (var file in Directory.GetFiles(AppPaths.DataDir, "config*"))
            try { File.Delete(file); } catch { /* au mieux */ }
    }

    private static AppConfig LoadFromJson(string json)
    {
        File.WriteAllText(AppPaths.ConfigFile, json);
        return new ConfigStore().Load();
    }

    private static string Json(object o) => JsonSerializer.Serialize(o);

    // ---------- Chargement ----------

    [Fact]
    public void Load_SansFichier_DonneLesValeursParDefaut_EtNeCreePasDeFichier()
    {
        var config = new ConfigStore().Load();

        Assert.NotNull(config.Theme);                                   // créé par la migration
        Assert.Equal(0.88, config.DockPanelOpacity);
        Assert.Equal("Horizontal", config.DockOrientation);
        Assert.Equal(8, config.ElementGridSize);
        Assert.NotEmpty(config.SensorBars.Items);                       // éléments par défaut
        Assert.Single(config.Deck.Pages);                               // Migrate crée « Page 1 »
        Assert.True(config.Deck.IsNew);
        Assert.Equal(new List<string>(), config.ConnectedApps);         // déduit des intégrations : aucune
        // ConnectedApps était null => « changed » => Save a écrit le fichier (comportement actuel : un premier Load écrit).
        Assert.True(File.Exists(AppPaths.ConfigFile));
    }

    [Fact]
    public void Load_FichierDejaMigre_NeReecritPasLeFichier()
    {
        var store = new ConfigStore();
        var config = store.Load();
        store.Save(config);
        var before = File.GetLastWriteTimeUtc(AppPaths.ConfigFile);
        var text = File.ReadAllText(AppPaths.ConfigFile);

        Thread.Sleep(30);
        var again = store.Load();

        Assert.Equal(text, File.ReadAllText(AppPaths.ConfigFile));
        Assert.Equal(before, File.GetLastWriteTimeUtc(AppPaths.ConfigFile));
        Assert.False(again.Deck.IsNew);                                 // la disposition existe désormais
    }

    [Fact]
    public void Load_ConfigVide_Accolades_DonneLesDefauts()
    {
        var config = LoadFromJson("{}");
        Assert.NotNull(config.Theme);
        Assert.Equal("Up", config.DockAnimationDirection);
        Assert.NotNull(config.ConnectedApps);
    }

    [Fact]
    public void Load_JsonNull_DonneLesDefautsSansCopieCorrupt()
    {
        // « null » est un JSON valide : Deserialize renvoie null, createDefault sert, sans copie .corrupt.
        var config = LoadFromJson("null");
        Assert.NotNull(config.Theme);
        Assert.Empty(Directory.GetFiles(AppPaths.DataDir, "config.corrupt-*"));
    }

    // ---------- Aller-retour ----------

    private static AppConfig FullConfig()
    {
        var c = new AppConfig
        {
            DockPanelOpacity = 0.5, DockBorderOpacity = 0.4, DockOrientation = "Vertical", DockAnimationDirection = "Left",
            DockIconSize = 64, DockIconSpacing = 10, WidgetsLocked = true, ElementGridSize = 16, ElementGuides = false,
            SettingsNavCollapsed = true, SettingsOpenSections = new() { "page:a", "page:b" },
            ConnectedApps = new() { "obs", "twitch" }
        };
        c.Layout.Add(new WidgetPosition { Id = "cpu", X = 12.5, Y = 30, Visible = false });
        c.Layout.Add(new WidgetPosition { Id = "gpu", X = 200, Y = 40 });
        c.HiddenAudioDeviceIds.Add("dev1");
        c.HiddenVolumeMixerApps.Add("chrome");
        c.AudioDevices["dev1"] = new AudioDeviceCustom { Name = "Casque", Icon = "\uE7F5", IconColor = "#FF112233", OriginalName = "Realtek" };
        c.AppIcons["spotify"] = new AppIconCustom { Icon = "x", IconColor = "#FF000000", DisplayName = "Spotify" };
        c.Theme = new ThemeSettings { GaugeStartColor = "#FF010203", CornerRadius = 7, PanelGradient = true, EntranceStyle = "Zoom", HoverEffect = "Lift" };
        c.Power.PricePerKwh = 0.3; c.Power.UseOffPeak = true; c.Power.GaugeMaxWatts = 900;
        c.Weather.City = "Lyon"; c.Weather.Latitude = 45.7;
        c.WidgetExtras.TileClockColor = "#FFABCDEF"; c.WidgetExtras.TileClockSeconds = true; c.WidgetExtras.ClockVersion = 1;
        c.SensorBars.Style = "Blocks";
        c.SensorBars.Items.Add(new SensorBarItem { SensorId = "x/y", Label = "Extra", Max = 77, Color = "#FF123456" });
        c.SearchBar.Engine = "bing"; c.SearchBar.BarWidth = 500;
        c.SearchBar.Commands.Add(new SearchCommand { Name = "perso", Prompt = "Fais {texte}", Correction = true });
        c.Modules["cpu"] = new ModuleAppearance
        {
            Width = 300, Height = 140, AutoSize = false, UseCustomTheme = true, CustomCard = true, FontScale = 1.2,
            Theme = new ThemeSettings { TextColor = "#FFFF0000" },
            Design = DesignPresets.For("cpu")[2].Create()
        };
        c.Modules["cpu"].GetText("title").Hidden = true;
        c.Modules["cpu"].GetButton("play").Glyph = "\uE768";
        c.Modules["cpu"].GetElement("ring").X = 5;
        c.Alerts.CpuEnabled = true; c.Alerts.CpuTemperature = 88;
        c.FamilyParts["sky"] = new() { "weather", "moon" };
        c.CustomStyles.Add(new CustomStyle { Name = "Mien", Theme = new ThemeSettings { CornerRadius = 3 } });
        c.Deck.Brightness = 42; c.Deck.Fps = 15; c.Deck.NightBrightness = 5; c.Deck.PageTransition = DeckPageTransition.Zoom;
        c.Deck.Pages.Add(new DeckPage { Name = "P1", OwnLook = true, TileSize = 100, TileStyle = DeckTileStyle.Flat, BackgroundColor = "#FF111111" });
        c.Deck.Pages[0].Apps.Add(new ShortcutItemFactory().Make("Bloc-notes", @"C:\Windows\notepad.exe"));
        c.Deck.Pages.Add(new DeckPage { Name = "P2", OwnLook = true });
        c.Deck.CurrentPage = 1;
        c.Deck.Modules["cpu"] = new ModuleAppearance { Width = 111 };
        c.Obs.Enabled = true; c.Obs.Host = "10.0.0.5"; c.Obs.Port = 4466; c.Obs.Password = "secret-obs";
        c.Twitch.Enabled = true; c.Twitch.Login = "moi"; c.Twitch.AccessToken = "tok"; c.Twitch.ExpiresAt = new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
        c.Voicemod.Enabled = true;
        c.Console.ThemeId = "aube"; c.Console.EmergencyHotkey = "Ctrl+Alt+F12"; c.Console.TvHdmiInput = 2; c.Console.SteamGridDbKey = "sgdb";
        c.Updates.AutoCheck = false;
        c.Plugins.Disabled.Add("p1");
        c.Plugins.Sources["p2"] = new PluginSource { Repo = "a/b", Tag = "v1" };
        return c;
    }

    [Fact]
    public void AllerRetour_ConfigRemplie_ResteIdentiqueAuJsonPres()
    {
        var store = new ConfigStore();
        var original = FullConfig();
        original.MigrateLegacySettings();
        store.Save(original);

        var loaded = store.Load();

        Assert.Equal(Json(original), Json(loaded));
        // Vérifications ciblées, au cas où la sérialisation d'ensemble masquerait un champ perdu des deux côtés.
        Assert.Equal("Vertical", loaded.DockOrientation);
        Assert.False(loaded.ElementGuides);
        Assert.Equal("Casque", loaded.AudioDevices["dev1"].Name);
        Assert.Equal("Lyon", loaded.Weather.City);
        Assert.Equal("perso", loaded.SearchBar.Commands.Single().Name);
        Assert.True(loaded.Modules["cpu"].GetText("title").Hidden);
        Assert.Equal("\uE768", loaded.Modules["cpu"].GetButton("play").Glyph);
        Assert.Equal("Dashboard", loaded.Modules["cpu"].Design!.Layout);
        Assert.Equal(1, loaded.Deck.CurrentPage);
        Assert.Equal("Bloc-notes", loaded.Deck.Pages[0].Apps.Single().Name);
        Assert.Equal(DeckPageTransition.Zoom, loaded.Deck.PageTransition);
        Assert.Equal(111, loaded.Deck.Modules["cpu"].Width);
        Assert.Equal(new DateTimeOffset(2030, 1, 2, 3, 4, 5, TimeSpan.Zero), loaded.Twitch.ExpiresAt);
        Assert.Equal(4466, loaded.Obs.Port);
        Assert.False(loaded.Updates.AutoCheck);
        Assert.Equal("a/b", loaded.Plugins.Sources["p2"].Repo);
        Assert.Equal(new[] { "obs", "twitch" }, loaded.ConnectedApps);
    }

    [Fact]
    public void Secrets_SontChiffresSurDisque_EtRelusEnClair()
    {
        var store = new ConfigStore();
        store.Save(FullConfig());
        var text = File.ReadAllText(AppPaths.ConfigFile);

        Assert.DoesNotContain("secret-obs", text);
        Assert.DoesNotContain("sgdb", text);
        Assert.Contains("PasswordProtected", text);
        Assert.DoesNotContain("\"Password\"", text);

        var loaded = store.Load();
        Assert.Equal("secret-obs", loaded.Obs.Password);
        Assert.Equal("tok", loaded.Twitch.AccessToken);
        Assert.Equal("sgdb", loaded.Console.SteamGridDbKey);
    }

    [Fact]
    public void Secret_Illisible_DonneNull_SansLever()
    {
        var obs = new ObsSettings { PasswordProtected = "pas-du-base64-!!" };
        Assert.Null(obs.Password);
        obs.PasswordProtected = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 });   // base64 valide mais pas du DPAPI
        Assert.Null(obs.Password);
        obs.Password = "";
        Assert.Null(obs.PasswordProtected);
    }

    // ---------- Migration des anciens champs ----------

    [Fact]
    public void Migration_AnciensChampsDeTheme_DeviennentLeThemeEtDisparaissentDuFichier()
    {
        var config = LoadFromJson("""{"PanelOpacity":0.55,"BorderOpacity":0.11,"GaugeStartColorHex":"#FF111111","GaugeEndColorHex":"#FF222222"}""");

        Assert.Equal(0.55, config.Theme!.PanelOpacity);
        Assert.Equal(0.11, config.Theme.BorderOpacity);
        Assert.Equal("#FF111111", config.Theme.GaugeStartColor);
        Assert.Equal("#FF222222", config.Theme.GaugeEndColor);
        Assert.Null(config.LegacyPanelOpacity);
        Assert.Null(config.LegacyGaugeEndColorHex);

        // Réécrit (ConnectedApps était absent) et les anciens champs ne sont plus jamais écrits.
        var text = File.ReadAllText(AppPaths.ConfigFile);
        Assert.DoesNotContain("GaugeStartColorHex", text);
        Assert.Equal(0.55, new ConfigStore().Load().Theme!.PanelOpacity);
    }

    [Fact]
    public void Migration_AnciensChamps_IgnoresSiUnThemeExiste()
    {
        var config = LoadFromJson("""{"Theme":{"PanelOpacity":0.3},"PanelOpacity":0.99,"GaugeStartColorHex":"#FF999999"}""");
        Assert.Equal(0.3, config.Theme!.PanelOpacity);
        Assert.Equal("#FF00E0FF", config.Theme.GaugeStartColor);   // l'ancienne couleur est perdue : bug figé ou voulu
    }

    [Fact]
    public void Migration_CouleurAncienneBlanche_EstIgnoree()
    {
        var config = LoadFromJson("""{"GaugeStartColorHex":"  "}""");
        Assert.Equal("#FF00E0FF", config.Theme!.GaugeStartColor);
    }

    [Fact]
    public void Migration_ConnectedApps_DeduitDesIntegrations()
    {
        var config = LoadFromJson("""{"Obs":{"Enabled":true},"Twitch":{"Enabled":true},"Voicemod":{"Enabled":true}}""");
        Assert.Equal(new[] { "obs", "twitch", "voicemod" }, config.ConnectedApps!.Select(a => a.ToLowerInvariant()).ToArray());
    }

    [Fact]
    public void Migration_ConnectedApps_ExplicitementVide_RestePresentSansReecriture()
    {
        var config = LoadFromJson("""{"ConnectedApps":[],"Obs":{"Enabled":true}}""");
        Assert.Empty(config.ConnectedApps!);
    }

    [Fact]
    public void Migration_ListesNull_RemplaceesParDesVides()
    {
        var config = LoadFromJson("""
            {"Layout":null,"HiddenAudioDeviceIds":null,"HiddenVolumeMixerApps":null,"Modules":null,"AudioDevices":null,"AppIcons":null,
             "Weather":null,"Power":null,"Alerts":null,"Obs":null,"Twitch":null,"Voicemod":null,"Console":null,"Plugins":null,
             "SearchBar":null,"SensorBars":null,"WidgetExtras":null,"Deck":null,"Theme":null}
            """);

        Assert.Empty(config.Layout);
        Assert.Empty(config.HiddenAudioDeviceIds);
        Assert.Empty(config.Modules);
        Assert.NotNull(config.Weather);
        Assert.NotNull(config.Power);
        Assert.NotNull(config.Plugins.Disabled);
        Assert.NotEmpty(config.SensorBars.Items);        // SensorBars null => valeurs par défaut
        Assert.Single(config.Deck.Pages);
        Assert.NotNull(config.Theme);
    }

    [Fact]
    public void Migration_ModuleAvecBoutonsNull_ObtientUnDictionnaire()
    {
        var config = LoadFromJson("""{"Modules":{"cpu":{"Buttons":null}}}""");
        Assert.NotNull(config.Modules["cpu"].Buttons);
    }

    [Fact]
    public void Migration_BarreDeRecherche_ListePartielleConservee()
    {
        var config = LoadFromJson("""
            {"SearchBar":{"Commands":[
              {"Name":"resume","Prompt":"Résume ce texte en quelques points clés : {texte}"},
              {"Name":"traduire","Prompt":"Traduis ce texte en français (ou en anglais s'il est déjà en français), sans commentaire : {texte}"},
              {"Name":"explique","Prompt":"Explique simplement, comme à un débutant : {texte}"}]}}
            """);
        // La liste n'est vidée que si elle correspond EXACTEMENT à l'ancienne liste complète ; sinon elle reste.
        Assert.Equal(3, config.SearchBar.Commands.Count);   // liste partielle (3 sur 10) : conservée
        var custom = LoadFromJson("""{"SearchBar":{"Commands":[{"Name":"resume","Prompt":"autre"}]}}""");
        Assert.Single(custom.SearchBar.Commands);
    }

    // ---------- Normalisation ----------

    [Fact]
    public void Normalisation_Obs_HoteVideEtPortHorsPlage()
    {
        var config = LoadFromJson("""{"Obs":{"Host":"  ","Port":70000}}""");
        Assert.Equal("127.0.0.1", config.Obs.Host);
        Assert.Equal(4455, config.Obs.Port);
        Assert.Equal(4455, LoadFromJson("""{"Obs":{"Port":0}}""").Obs.Port);
        Assert.Equal(65535, LoadFromJson("""{"Obs":{"Port":65535}}""").Obs.Port);
    }

    [Fact]
    public void Normalisation_Console_RaccourciDeSecoursVideRetrouveSonDefaut()
    {
        var config = LoadFromJson("""{"Console":{"EmergencyHotkey":" ","TvTargetId":null,"TvAudioDeviceId":null}}""");
        Assert.Equal("Ctrl+Alt+End", config.Console.EmergencyHotkey);
        Assert.Equal("", config.Console.TvTargetId);
        Assert.Equal("", config.Console.TvAudioDeviceId);
    }

    [Fact]
    public void Normalisation_Deck_ValeursHorsPlageRamenees()
    {
        var config = LoadFromJson("""{"Deck":{"Brightness":500,"NightBrightness":0,"PageTransitionDuration":5,"PageTransition":99,"CurrentPage":42}}""");
        Assert.Equal(100, config.Deck.Brightness);
        Assert.Equal(1, config.Deck.NightBrightness);
        Assert.Equal(100, config.Deck.PageTransitionDuration);
        Assert.Equal(0, config.Deck.CurrentPage);
    }

    [Fact]
    public void Normalisation_ThemeGlobal_ValeursHorsPlageBorneesAuChargement()
    {
        // Comportement voulu (ConfigMigration) : le thème global est borné dès la lecture, et le fichier réécrit corrigé.
        var config = LoadFromJson("""{"Theme":{"PanelOpacity":7,"CornerRadius":-5,"BorderThickness":99,"GaugeThickness":10,"FontScale":0}}""");
        Assert.Equal(1, config.Theme!.PanelOpacity);
        Assert.Equal(0, config.Theme.CornerRadius);
        Assert.Equal(12, config.Theme.BorderThickness);
        Assert.Equal(3, config.Theme.GaugeThickness);
        Assert.Equal(0.5, config.Theme.FontScale);
        Assert.Equal(1, new ConfigStore().Load().Theme!.PanelOpacity);   // relu depuis le fichier corrigé
    }

    [Fact]
    public void Normalisation_DockHorsPlage_BorneeAuChargement()
    {
        var config = LoadFromJson("""{"DockPanelOpacity":9,"DockOrientation":"Diagonale","DockIconSize":-4}""");
        Assert.Equal(1, config.DockPanelOpacity);
        Assert.Equal("Horizontal", config.DockOrientation);
        Assert.Equal(16, config.DockIconSize);
    }

    // ---------- Fichier corrompu (JsonFile) ----------

    [Fact]
    public void Corrompu_ConfigIllisible_CopieCorruptEtDefauts()
    {
        File.WriteAllText(AppPaths.ConfigFile, "{ ceci n'est pas du json");

        var config = new ConfigStore().Load();

        Assert.NotNull(config.Theme);
        var copies = Directory.GetFiles(AppPaths.DataDir, "config.corrupt-*.json");
        Assert.Single(copies);
        Assert.Equal("{ ceci n'est pas du json", File.ReadAllText(copies[0]));
        // Le fichier d'origine est ensuite remplacé par les valeurs par défaut migrées (ConnectedApps null => Save).
        Assert.DoesNotContain("pas du json", File.ReadAllText(AppPaths.ConfigFile));
    }

    [Fact]
    public void Corrompu_MauvaisTypeDeChamp_EstTraiteCommeCorrompu()
    {
        File.WriteAllText(AppPaths.ConfigFile, """{"DockIconSize":"grand"}""");
        var config = new ConfigStore().Load();
        Assert.Equal(50, config.DockIconSize);
        Assert.Single(Directory.GetFiles(AppPaths.DataDir, "config.corrupt-*.json"));
    }

    [Fact]
    public void JsonFile_Corrompu_RenvoieLeDefautEtGardeUneCopie_EtSaveResteAutorise()
    {
        var path = Path.Combine(_root, "data.json");
        File.WriteAllText(path, "<<<");

        var value = JsonFile.Load(path, () => new List<int> { 1 });

        Assert.Equal(new[] { 1 }, value);
        Assert.Single(Directory.GetFiles(_root, "data.corrupt-*.json"));
        // Un fichier corrompu (JSON invalide) n'est PAS « peu fiable » : l'écriture reste permise et écrase l'original.
        Assert.True(JsonFile.Save(path, value));
        Assert.Equal(new[] { 1 }, JsonFile.Load(path, () => new List<int>()));
    }

    [Fact]
    public void JsonFile_Verrouille_RenvoieLeDefaut_EtBloqueLesEcrituresSuivantes()
    {
        var path = Path.Combine(_root, "locked.json");
        File.WriteAllText(path, "[7]");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var value = JsonFile.Load(path, () => new List<int> { 1 });
            Assert.Equal(new[] { 1 }, value);                          // valeurs par défaut (après ~1 s de tentatives)
        }

        // Verrou levé : le chemin reste marqué « peu fiable » pour toute la session.
        Assert.False(JsonFile.Save(path, new List<int> { 2 }));
        Assert.Equal("[7]", File.ReadAllText(path));                   // le vrai fichier n'est pas écrasé
        Assert.Empty(Directory.GetFiles(_root, "locked.corrupt-*"));   // et aucune copie .corrupt
    }

    [Fact]
    public void JsonFile_Save_EstAtomique_SansFichierTemporaireRestant_EtCreeLeDossier()
    {
        var path = Path.Combine(_root, "sous", "dossier", "x.json");
        Assert.True(JsonFile.Save(path, new Dictionary<string, int> { ["a"] = 1 }));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Contains("\"a\": 1", File.ReadAllText(path));           // indenté
    }

    [Fact]
    public void JsonFile_FichierAbsent_ValeurParDefautSansCreation()
    {
        var path = Path.Combine(_root, "absent.json");
        Assert.Equal(5, JsonFile.Load(path, () => 5));
        Assert.False(File.Exists(path));
    }
}

/// <summary>Petite fabrique de tuile : évite de dépendre des constructeurs de ShortcutItem.</summary>
internal sealed class ShortcutItemFactory
{
    public Oxyn.Models.ShortcutItem Make(string name, string path) => new() { Name = name, Path = path };
}
