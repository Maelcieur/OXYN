using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Oxyn.Infrastructure;

namespace Oxyn.Services;

/// <summary>Réglages des mises à jour (dernière release publiée sur GitHub).</summary>
public sealed class UpdateSettings
{
    /// <summary>Cherche une mise à jour au démarrage d'OXYN et prévient par une bulle.</summary>
    public bool AutoCheck { get; set; } = true;
}

/// <summary>
/// Dernière release publiée : version, fichier à télécharger (OXYN.zip ou OxynSetup.exe), empreinte SHA-256 si GitHub la donne,
/// et adresse de OxynSetup.exe.sig quand la signature est publiée à part (sinon elle est dans OXYN.zip).
/// </summary>
public sealed record UpdateInfo(Version Version, string Tag, string AssetName, string DownloadUrl, long Size, string? Sha256, DateTime PublishedUtc,
    string? SignatureUrl = null);

/// <summary>La mise à jour n'a pas de signature valide : elle n'est jamais installée en silence (<see cref="Status"/> dit pourquoi).</summary>
public sealed class UpdateSignatureException : Exception
{
    public UpdateSignatureException(SignatureStatus status)
        : base(status == SignatureStatus.Missing
            ? "Cette version n'est pas signée (fichier OxynSetup.exe.sig absent de la release) : OXYN ne l'installe pas automatiquement."
            : "La signature de cette version est fausse : le fichier a été modifié ou n'a pas été publié par OXYN. Il n'est pas installé.")
        => Status = status;

    public SignatureStatus Status { get; }
}

/// <summary>
/// Mises à jour depuis les releases GitHub d'OXYN : lit la dernière release, télécharge son installateur (dans OXYN.zip),
/// vérifie taille, empreinte, SIGNATURE (ECDSA, voir <see cref="UpdateSignature"/>) et nom du produit, puis l'installe
/// PAR-DESSUS l'application (même identifiant Inno Setup : réglages et données gardés), en silence ; l'installateur relance OXYN.
/// Sans signature valide, rien n'est installé : l'appelant propose d'ouvrir la page de la release.
/// </summary>
public static class UpdateService
{
    public const string Repository = "Maelcieur/OXYN";
    public const string SetupName = "OxynSetup.exe";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases/latest";
    private const string LatestUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private const long MaxDownload = 300L * 1024 * 1024;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OXYN-Updater");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>Version d'OXYN en cours (Major.Minor.Build).</summary>
    public static Version CurrentVersion
    {
        get
        {
            var v = typeof(UpdateService).Assembly.GetName().Version ?? new Version(1, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>Vrai si la release est d'une version plus haute que celle installée.</summary>
    public static bool IsNewer(UpdateInfo u, Version current) => Normalize(u.Version) > Normalize(current);

    /// <summary>Dernière release publiée sur GitHub (null si elle n'a pas d'installateur). Lève HttpRequestException hors ligne.</summary>
    public static async Task<UpdateInfo?> LatestAsync(CancellationToken token = default)
    {
        using var response = await Http.GetAsync(LatestUrl, token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // aucune release publiée
        response.EnsureSuccessStatusCode();
        return ParseRelease(await response.Content.ReadAsStringAsync(token));
    }

    /// <summary>Mise à jour disponible (release plus récente), sinon null ; null aussi hors ligne.</summary>
    public static async Task<UpdateInfo?> AvailableAsync(CancellationToken token = default)
    {
        try
        {
            var latest = await LatestAsync(token);
            return latest != null && IsNewer(latest, CurrentVersion) ? latest : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.WarnOnce("update-check", "Mise à jour : GitHub injoignable", ex);
            return null;
        }
    }

    /// <summary>
    /// Lit la réponse de l'API GitHub : version d'après le tag (« V2.5.0 »), fichier OXYN.zip (sinon OxynSetup.exe, sinon un
    /// autre .zip). Les brouillons et préversions sont ignorés. Null si rien d'installable.
    /// </summary>
    public static UpdateInfo? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (Bool(root, "draft") || Bool(root, "prerelease")) return null;
        var tag = Str(root, "tag_name") ?? "";
        if (!TryParse(tag, out var version)) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        var candidates = assets.EnumerateArray()
            .Select(a => (Name: Str(a, "name") ?? "", Url: Str(a, "browser_download_url") ?? "",
                          Size: a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0, Digest: Str(a, "digest")))
            .Where(a => IsTrustedUrl(a.Url))
            .ToList();
        var asset = candidates.FirstOrDefault(a => a.Name.Equals("OXYN.zip", StringComparison.OrdinalIgnoreCase));
        if (asset.Name is null or "") asset = candidates.FirstOrDefault(a => a.Name.Equals(SetupName, StringComparison.OrdinalIgnoreCase));
        if (asset.Name is null or "") asset = candidates.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (asset.Name is null or "") return null;

        var signature = candidates.FirstOrDefault(a => a.Name.Equals(SetupName + UpdateSignature.FileSuffix, StringComparison.OrdinalIgnoreCase));
        var sha = asset.Digest is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? d[7..] : null;
        var published = root.TryGetProperty("published_at", out var p) && p.TryGetDateTime(out var date) ? date.ToUniversalTime() : DateTime.MinValue;
        return new UpdateInfo(version, tag, asset.Name, asset.Url, asset.Size, sha, published, signature.Name is null or "" ? null : signature.Url);
    }

    /// <summary>Téléchargement permis seulement en HTTPS depuis GitHub (adresse de la release, avant ses redirections).</summary>
    public static bool IsTrustedUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
           && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
           && uri.AbsolutePath.StartsWith("/" + Repository + "/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Hôtes où GitHub sert les fichiers d'une release (adresse d'origine, puis redirections).</summary>
    public static bool IsTrustedDownloadHost(Uri? uri)
        => uri is { Scheme: "https" } && uri.Host.ToLowerInvariant() is "github.com" or "objects.githubusercontent.com" or "release-assets.githubusercontent.com";

    /// <summary>
    /// Télécharge la release dans %TEMP%\OxynUpdate, vérifie taille et empreinte, en sort OxynSetup.exe, contrôle sa SIGNATURE
    /// (<see cref="UpdateSignatureException"/> si absente ou fausse) puis qu'il s'agit bien de l'installateur d'OXYN de cette
    /// version. Renvoie le chemin de l'installateur.
    /// </summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, IProgress<double>? progress = null, CancellationToken token = default)
    {
        if (!IsTrustedUrl(u.DownloadUrl)) throw new InvalidDataException("Adresse de téléchargement refusée.");
        if (u.Size > MaxDownload) throw new InvalidDataException("Fichier de mise à jour trop volumineux.");

        var dir = Path.Combine(Path.GetTempPath(), "OxynUpdate");
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, Path.GetFileName(u.AssetName));

        using (var response = await Http.GetAsync(u.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token))
        {
            response.EnsureSuccessStatusCode();
            if (!IsTrustedDownloadHost(response.RequestMessage?.RequestUri))
                throw new InvalidDataException("Le téléchargement a été redirigé hors de GitHub : refusé.");
            var total = response.Content.Headers.ContentLength ?? u.Size;
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using var output = File.Create(file);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, token)) > 0)
            {
                done += read;
                if (done > MaxDownload) throw new InvalidDataException("Fichier de mise à jour trop volumineux.");
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        if (u.Size > 0 && new FileInfo(file).Length != u.Size)
            throw new InvalidDataException("Téléchargement incomplet.");
        if (u.Sha256 is { } expected)
        {
            await using var check = File.OpenRead(file);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(check, token));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Téléchargement corrompu (empreinte SHA-256 différente de celle publiée sur GitHub).");
        }

        string? remoteSignature = null;
        if (u.SignatureUrl is { } signatureUrl && IsTrustedUrl(signatureUrl))
            remoteSignature = await DownloadSignatureAsync(signatureUrl, token);

        var setup = PrepareSetup(file, dir, remoteSignature);
        CheckInstaller(setup, u.Version);
        return setup;
    }

    /// <summary>
    /// Sort OxynSetup.exe du zip (ou prend le fichier tel quel), récupère sa signature (dans le zip, sinon celle publiée à part)
    /// et la vérifie. Écrit la signature à côté de l'installateur (revérifiée juste avant le lancement).
    /// Lève <see cref="UpdateSignatureException"/> si elle manque ou ne correspond pas.
    /// </summary>
    internal static string PrepareSetup(string file, string dir, string? remoteSignature, string? publicKey = null)
    {
        var setup = file;
        var signature = remoteSignature;
        if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            setup = Path.Combine(dir, SetupName);
            using var zip = ZipFile.OpenRead(file);
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(SetupName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException($"{SetupName} est absent de l'archive de la release.");
            if (entry.Length > MaxDownload) throw new InvalidDataException("Installateur trop volumineux.");
            entry.ExtractToFile(setup, overwrite: true); // nom fixe : aucun chemin de l'archive n'est utilisé

            var sigEntry = zip.Entries.FirstOrDefault(e => e.Name.Equals(SetupName + UpdateSignature.FileSuffix, StringComparison.OrdinalIgnoreCase));
            if (sigEntry is { Length: > 0 and <= 4096 })
            {
                using var reader = new StreamReader(sigEntry.Open());
                signature = reader.ReadToEnd();
            }
        }
        else signature ??= UpdateSignature.ReadSibling(setup);

        var status = UpdateSignature.Verify(setup, signature, publicKey);
        if (status != SignatureStatus.Valid) throw new UpdateSignatureException(status);
        File.WriteAllText(setup + UpdateSignature.FileSuffix, signature!.Trim());
        return setup;
    }

    /// <summary>Petit fichier de signature publié à part (4 Ko au plus), depuis GitHub seulement.</summary>
    private static async Task<string?> DownloadSignatureAsync(string url, CancellationToken token)
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode || !IsTrustedDownloadHost(response.RequestMessage?.RequestUri)) return null;
            if (response.Content.Headers.ContentLength is > 4096) return null;
            return await response.Content.ReadAsStringAsync(token);
        }
        catch (HttpRequestException ex)
        {
            Log.Warn("Mise à jour : signature publiée à part introuvable", ex);
            return null;
        }
    }

    /// <summary>Installateur d'OXYN (nom du produit) et de la version annoncée par la release, sinon exception.</summary>
    private static void CheckInstaller(string path, Version expected)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        if (!string.Equals(info.ProductName?.Trim(), "OXYN", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Le fichier téléchargé n'est pas l'installateur d'OXYN.");
        if (!TryParse(info.ProductVersion, out var version) && !TryParse(info.FileVersion, out version))
            throw new InvalidDataException("Version de l'installateur illisible.");
        if (Normalize(version) != Normalize(expected))
            throw new InvalidDataException($"L'installateur est en version {version}, la release annonce {expected}.");
    }

    /// <summary>
    /// Lance l'installateur en silence. Vrai si le lancement a réussi : l'appelant doit alors quitter.
    /// La signature est revérifiée juste avant (le fichier est dans %TEMP% : il a pu être remplacé depuis le téléchargement).
    /// </summary>
    public static bool StartInstall(string setupPath, Version version)
    {
        try
        {
            if (UpdateSignature.Verify(setupPath, UpdateSignature.ReadSibling(setupPath)) != SignatureStatus.Valid)
            {
                Log.Warn("Mise à jour : signature de l'installateur invalide au lancement, installation refusée.");
                return false;
            }
            Log.Info($"Mise à jour : installation de la version {version}.");
            Process.Start(new ProcessStartInfo(setupPath, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Mise à jour : lancement de l'installateur impossible", ex);
            return false;
        }
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    private static string? Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>« V2.5.0 », « v2.5 », « 2.5.0.0 » -> 2.5.0.</summary>
    internal static bool TryParse(string? s, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(s)) return false;
        var clean = new string(s.Trim().TrimStart('v', 'V').TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        if (!Version.TryParse(clean.Contains('.') ? clean : clean + ".0", out var v)) return false;
        version = Normalize(v);
        return true;
    }
}
