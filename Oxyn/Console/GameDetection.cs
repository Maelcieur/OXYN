using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Win32;
using Oxyn.Infrastructure;

namespace Oxyn.ConsoleMode;

/// <summary>Jeu installé trouvé sur le PC (Steam, Epic, GOG, Game Pass), proposé à l'import dans la bibliothèque du mode console.</summary>
/// <param name="Source">« Steam », « Epic », « GOG » ou « Xbox » (Game Pass).</param>
/// <param name="Id">Identifiant propre à la plateforme (appid Steam, AppName Epic, gameID GOG, nom de paquet Xbox).</param>
public sealed record DetectedGame(string Source, string Id, string Title, string LaunchUri = "", string ExePath = "",
    string Arguments = "", string WorkingDir = "", string InstallDir = "", string? SteamAppId = null)
{
    /// <summary>Clé unique (plateforme + identifiant).</summary>
    public string Key => Source + ":" + Id;
}

/// <summary>
/// Détection des jeux installés. Les fonctions « Parse... » sont pures (testées) ; <see cref="ScanAsync"/> lit le disque et le
/// registre sur le pool de threads. Aucune méthode ne lève d'exception (échec = plateforme ignorée, journalisé).
/// - Steam : steamapps\libraryfolders.vdf + appmanifest_*.acf de chaque bibliothèque ;
/// - Epic : manifestes .item de ProgramData\Epic\EpicGamesLauncher\Data\Manifests ;
/// - GOG : registre HKLM\SOFTWARE\WOW6432Node\GOG.com\Games ;
/// - Game Pass (application Xbox) : XboxGames\&lt;jeu&gt;\Content\MicrosoftGame.config sur chaque disque.
/// </summary>
public static class GameDetector
{
    // ---------- Orchestration ----------

    /// <summary>Cherche les jeux de toutes les plateformes (tâche de fond). Triés par titre, sans doublon.</summary>
    public static Task<List<DetectedGame>> ScanAsync() => Task.Run(() =>
    {
        var all = new List<DetectedGame>();
        foreach (var (name, scan) in new (string, Func<IEnumerable<DetectedGame>>)[]
                 { ("Steam", ScanSteam), ("Epic", ScanEpic), ("GOG", ScanGog), ("Xbox", ScanXbox) })
        {
            try { all.AddRange(scan()); }
            catch (Exception ex) { Log.Warn($"Détection des jeux {name} impossible", ex); }
        }
        return all.GroupBy(g => g.Key).Select(g => g.First())
            .OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    });

    /// <summary>Jeux détectés qui ne sont pas déjà dans la bibliothèque (même adresse, même exécutable ou même appid Steam).</summary>
    public static List<DetectedGame> NewOnly(IEnumerable<DetectedGame> detected, IEnumerable<ConsoleGame> library)
    {
        var games = library.ToList();
        var uris = new HashSet<string>(games.Where(g => g.UsesUri).Select(g => g.LaunchUri), StringComparer.OrdinalIgnoreCase);
        var exes = new HashSet<string>(games.Where(g => !string.IsNullOrWhiteSpace(g.ExePath)).Select(g => g.ExePath), StringComparer.OrdinalIgnoreCase);
        var steam = new HashSet<string>(games.Select(g => g.EffectiveSteamAppId).Where(id => id != null)!);
        return detected.Where(d =>
            !(d.LaunchUri.Length > 0 && uris.Contains(d.LaunchUri))
            && !(d.ExePath.Length > 0 && exes.Contains(d.ExePath))
            && !(d.SteamAppId != null && steam.Contains(d.SteamAppId))).ToList();
    }

    /// <summary>Jeu de bibliothèque correspondant à un jeu détecté.</summary>
    public static ConsoleGame ToConsoleGame(DetectedGame d) => new()
    {
        Title = d.Title,
        LaunchUri = d.LaunchUri,
        ExePath = d.ExePath,
        Arguments = d.Arguments,
        WorkingDir = d.WorkingDir,
        InstallDir = d.InstallDir,
        SteamAppId = d.SteamAppId,
        ImportedFrom = d.Source,
    };

    // ---------- Steam ----------

    /// <summary>Applications Steam qui ne sont pas des jeux (moteurs, outils, Proton...).</summary>
    public static bool IsSteamTool(string appId, string name) =>
        appId is "228980" or "1070560" or "1391110" or "1493710" or "1628350" or "1826330" or "2180100" or "250820"
        || name.StartsWith("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Steam Client", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SteamVR", StringComparison.OrdinalIgnoreCase);

    /// <summary>Un manifeste appmanifest_*.acf : jeu complètement installé (StateFlags contient 4), hors outils Steam.</summary>
    public static DetectedGame? ParseSteamManifest(string acf, string libraryPath)
    {
        var root = PlayTimeSources.Vdf.Parse(acf);
        if (PlayTimeSources.Vdf.Find(root, "AppState") is not { } state) return null;
        string Get(string key) => state.TryGetValue(key, out var v) && v is string s ? s.Trim() : "";
        var appId = Get("appid");
        var name = Get("name");
        if (appId.Length == 0 || name.Length == 0 || !appId.All(char.IsDigit)) return null;
        if (!long.TryParse(Get("StateFlags"), out var flags) || (flags & 4) == 0) return null;
        if (IsSteamTool(appId, name)) return null;
        var dir = Get("installdir");
        var install = dir.Length > 0 ? Path.Combine(libraryPath, "steamapps", "common", dir) : "";
        return new DetectedGame("Steam", appId, name, LaunchUri: $"steam://rungameid/{appId}", InstallDir: install, SteamAppId: appId);
    }

    /// <summary>Dossiers de bibliothèques Steam : celui de Steam lui-même + ceux de libraryfolders.vdf (sans doublon).</summary>
    public static List<string> SteamLibraries(string steamRoot, string? libraryFoldersVdf)
    {
        var libs = new List<string> { steamRoot };
        if (libraryFoldersVdf != null)
            foreach (var p in SteamLocator.ParseLibraryPaths(libraryFoldersVdf))
                if (!libs.Contains(p, StringComparer.OrdinalIgnoreCase)) libs.Add(p);
        return libs;
    }

    private static IEnumerable<DetectedGame> ScanSteam()
    {
        var steam = SteamLocator.SteamRoot();
        if (steam == null || !Directory.Exists(steam)) yield break;
        var vdfFile = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        var vdf = File.Exists(vdfFile) ? File.ReadAllText(vdfFile) : null;
        foreach (var lib in SteamLibraries(steam, vdf))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                DetectedGame? game = null;
                try { game = ParseSteamManifest(File.ReadAllText(file), lib); }
                catch (Exception ex) { Log.WarnOnce("detect-steam-" + file, "Manifeste Steam illisible", ex); }
                if (game != null) yield return game;
            }
        }
    }

    // ---------- Epic Games ----------

    /// <summary>
    /// Un manifeste .item d'Epic : jeu installé en entier, pas une extension (DLC), pas un outil (catégorie « games » requise
    /// quand les catégories sont indiquées). Lancé par l'adresse du lanceur Epic (compte, mises à jour et protections gérés).
    /// </summary>
    public static DetectedGame? ParseEpicManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return null;
        string Str(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var appName = Str("AppName");
        var title = Str("DisplayName");
        if (appName.Length == 0 || title.Length == 0) return null;
        if (r.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.ValueKind == JsonValueKind.True) return null;
        var main = Str("MainGameAppName");
        if (main.Length > 0 && !main.Equals(appName, StringComparison.OrdinalIgnoreCase)) return null;   // extension d'un autre jeu
        if (r.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array && cats.GetArrayLength() > 0
            && !cats.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && string.Equals(c.GetString(), "games", StringComparison.OrdinalIgnoreCase)))
            return null;
        var ns = Str("CatalogNamespace");
        var item = Str("CatalogItemId");
        var install = Str("InstallLocation");
        var exe = Str("LaunchExecutable");
        var uri = ns.Length > 0 && item.Length > 0
            ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(appName)}?action=launch&silent=true"
            : "";
        // Sans les identifiants du catalogue, on lance directement le programme du jeu.
        var exePath = uri.Length == 0 && install.Length > 0 && exe.Length > 0 ? Path.Combine(install, exe) : "";
        if (uri.Length == 0 && exePath.Length == 0) return null;
        return new DetectedGame("Epic", appName, title, LaunchUri: uri, ExePath: exePath, InstallDir: install);
    }

    private static IEnumerable<DetectedGame> ScanEpic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) yield break;
        foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
        {
            DetectedGame? game = null;
            try { game = ParseEpicManifest(File.ReadAllText(file)); }
            catch (Exception ex) { Log.WarnOnce("detect-epic-" + file, "Manifeste Epic illisible", ex); }
            if (game != null) yield return game;
        }
    }

    // ---------- GOG ----------

    /// <summary>
    /// Une entrée du registre GOG Galaxy (valeurs gameID, gameName, path, exe, launchParam, workingDir, dependsOn).
    /// Une entrée « dependsOn » est une extension d'un autre jeu : ignorée.
    /// </summary>
    public static DetectedGame? ParseGogEntry(IReadOnlyDictionary<string, string> values)
    {
        string Get(string key) => values.TryGetValue(key, out var v) ? (v ?? "").Trim() : "";
        var id = Get("gameID");
        var name = Get("gameName");
        var exe = Get("exe");
        if (id.Length == 0 || name.Length == 0 || exe.Length == 0) return null;
        if (Get("dependsOn").Length > 0) return null;
        var path = Get("path");
        var work = Get("workingDir");
        return new DetectedGame("GOG", id, name, ExePath: exe, Arguments: Get("launchParam"),
            WorkingDir: work.Length > 0 ? work : path, InstallDir: path);
    }

    private static IEnumerable<DetectedGame> ScanGog()
    {
        using var games = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (games == null) yield break;
        foreach (var name in games.GetSubKeyNames())
        {
            DetectedGame? game = null;
            try
            {
                using var key = games.OpenSubKey(name);
                if (key == null) continue;
                var values = key.GetValueNames().ToDictionary(n => n, n => key.GetValue(n)?.ToString() ?? "", StringComparer.OrdinalIgnoreCase);
                game = ParseGogEntry(values);
            }
            catch (Exception ex) { Log.WarnOnce("detect-gog-" + name, "Entrée GOG illisible", ex); }
            if (game != null && File.Exists(game.ExePath)) yield return game;
        }
    }

    // ---------- Game Pass (application Xbox) ----------

    /// <summary>
    /// Jeu installé par l'application Xbox : MicrosoftGame.config donne le nom du paquet (Identity), son éditeur et
    /// l'identifiant d'application ; le lancement passe par <c>shell:AppsFolder\NomDeFamille!Application</c> (même méthode
    /// que le menu Démarrer). Titre : nom affiché, sinon le nom du dossier d'installation.
    /// </summary>
    public static DetectedGame? ParseMicrosoftGameConfig(string xml, string folderName, string installDir)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root;
        if (root == null) return null;
        XElement? First(string local) => root.Descendants().FirstOrDefault(e => e.Name.LocalName == local);
        var identity = First("Identity");
        var name = identity?.Attribute("Name")?.Value;
        var publisher = identity?.Attribute("Publisher")?.Value;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(publisher)) return null;
        var appId = root.Descendants().Where(e => e.Name.LocalName == "Application").Select(e => e.Attribute("Id")?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "Game";
        var title = First("ShellVisuals")?.Attribute("DefaultDisplayName")?.Value;
        if (string.IsNullOrWhiteSpace(title) || title.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) title = folderName;
        var family = $"{name}_{PublisherId(publisher)}";
        return new DetectedGame("Xbox", family, title.Trim(), LaunchUri: $@"shell:AppsFolder\{family}!{appId}", InstallDir: installDir);
    }

    /// <summary>
    /// Identifiant d'éditeur d'un paquet Windows (les 13 derniers caractères d'un nom de famille de paquet) : 8 premiers
    /// octets du SHA-256 de l'éditeur en UTF-16, écrits en base 32 (alphabet 0-9 a-z sans a i l o u).
    /// </summary>
    public static string PublisherId(string publisher)
    {
        const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        var hash = SHA256.HashData(Encoding.Unicode.GetBytes(publisher));
        var sb = new StringBuilder();
        int acc = 0, bits = 0;
        for (var i = 0; i < 8; i++)
        {
            acc = (acc << 8) | hash[i];
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(alphabet[(acc >> (bits - 5)) & 31]);
                bits -= 5;
            }
            acc &= (1 << bits) - 1;
        }
        if (bits > 0) sb.Append(alphabet[(acc << (5 - bits)) & 31]);
        return sb.ToString();
    }

    private static IEnumerable<DetectedGame> ScanXbox()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            string? root = null;
            try { if (drive.DriveType == DriveType.Fixed && drive.IsReady) root = Path.Combine(drive.RootDirectory.FullName, "XboxGames"); }
            catch { /* attendu : échec sans conséquence */ }
            if (root == null || !Directory.Exists(root)) continue;
            foreach (var game in Directory.EnumerateDirectories(root))
            {
                var config = Path.Combine(game, "Content", "MicrosoftGame.config");
                if (!File.Exists(config)) continue;
                DetectedGame? found = null;
                try { found = ParseMicrosoftGameConfig(File.ReadAllText(config), Path.GetFileName(game), game); }
                catch (Exception ex) { Log.WarnOnce("detect-xbox-" + config, "MicrosoftGame.config illisible", ex); }
                if (found != null) yield return found;
            }
        }
    }
}

/// <summary>Import de jeux détectés dans la bibliothèque, avec leurs visuels (téléchargés ensuite, en tâche de fond).</summary>
public static class GameImporter
{
    /// <summary>
    /// Ajoute les jeux à la bibliothèque (relue juste avant, enregistrée juste après) et renvoie ceux qui ont été ajoutés.
    /// Un jeu déjà présent n'est pas ajouté une seconde fois.
    /// </summary>
    public static List<ConsoleGame> Import(ConsoleLibrary library, IEnumerable<DetectedGame> chosen)
    {
        library.Load();
        var fresh = GameDetector.NewOnly(chosen, library.Games);
        var added = fresh.Select(GameDetector.ToConsoleGame).ToList();
        foreach (var g in added) library.Add(g);
        if (added.Count > 0) library.Save();
        return added;
    }

    /// <summary>
    /// Jaquette, fond, logo et description de chaque jeu ajouté (Steam directement par l'appid ; les autres par recherche du
    /// titre dans le magasin Steam). Ne touche pas à la bibliothèque (le thread d'interface applique le résultat avec
    /// <see cref="ApplyArtwork"/>) ; ne lève jamais d'exception ; <paramref name="progress"/> est appelé après chaque jeu.
    /// </summary>
    public static async Task<List<(string GameId, ArtworkResult Art)>> FetchArtworkAsync(IReadOnlyList<ConsoleGame> games,
        string steamGridDbKey, Action<int, int>? progress = null, CancellationToken ct = default)
    {
        var art = new ArtworkService(steamGridDbKey);
        var results = new List<(string, ArtworkResult)>();
        var done = 0;
        foreach (var added in games.ToList())
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                ArtworkCandidate? candidate = added.SteamAppId != null && added.ImportedFrom == "Steam"
                    ? new ArtworkCandidate(added.Title, ArtworkSource.Steam, added.SteamAppId)
                    : (await art.SearchAsync(added.Title, ct: ct).ConfigureAwait(false)).FirstOrDefault(c => c.Source == ArtworkSource.Steam);
                if (candidate != null) results.Add((added.Id, await art.DownloadAsync(candidate, added.Id, ct).ConfigureAwait(false)));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log.WarnOnce("import-art-" + added.Id, $"Visuels de « {added.Title} » indisponibles", ex); }
            progress?.Invoke(++done, games.Count);
        }
        return results;
    }

    /// <summary>Copie les visuels téléchargés dans les jeux de la bibliothèque (relue avant) puis enregistre.</summary>
    public static void ApplyArtwork(ConsoleLibrary library, IEnumerable<(string GameId, ArtworkResult Art)> results)
    {
        library.Load();
        foreach (var (id, res) in results)
        {
            var game = library.Games.FirstOrDefault(g => g.Id == id);
            if (game == null) continue;
            if (res.CoverPath.Length > 0) game.CoverPath = res.CoverPath;
            if (res.HeroPath.Length > 0) game.HeroPath = res.HeroPath;
            if (res.LogoPath.Length > 0) game.LogoPath = res.LogoPath;
            if (res.Description.Length > 0 && game.Description.Length == 0) game.Description = res.Description;
        }
        library.Save();
    }
}
