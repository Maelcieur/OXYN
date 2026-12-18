using System.IO;
using System.Security.Cryptography;
using System.Text;
using Oxyn.Services;
using Oxyn.Infrastructure;

namespace Oxyn.Plugins;

/// <summary>Ce qu'on demande à l'utilisateur de confirmer pour installer ou mettre à jour un plugin.</summary>
/// <param name="Manifest">Manifest de la version à installer.</param>
/// <param name="Previous">Approbation actuelle du même plugin (null : jamais approuvé).</param>
public sealed record PluginInstallRequest(PluginManifest Manifest, PluginApproval? Previous)
{
    /// <summary>Mise à jour d'un plugin déjà approuvé.</summary>
    public bool IsUpdate => Previous is not null;

    /// <summary>L'auteur a changé depuis l'approbation précédente.</summary>
    public bool AuthorChanged => Previous is not null && !string.Equals(Previous.Author ?? "", Manifest.Author ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>Les permissions déclarées ne sont plus les mêmes.</summary>
    public bool PermissionsChanged => Previous is not null
        && !Previous.Permissions.OrderBy(p => p, StringComparer.Ordinal).SequenceEqual(Manifest.Permissions.OrderBy(p => p, StringComparer.Ordinal));

    /// <summary>Confirmation demandée : plugin nouveau, ou mise à jour qui change l'auteur ou les permissions.</summary>
    public bool NeedsConfirmation => Previous is null || AuthorChanged || PermissionsChanged;
}

/// <summary>Libellés des permissions que les plugins peuvent déclarer.</summary>
public static class PluginPermissions
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["network"] = "Accéder à Internet et au réseau local",
        ["files"] = "Lire et écrire des fichiers de ton PC",
        ["processes"] = "Lancer d'autres programmes",
        ["clipboard"] = "Lire ou modifier le presse-papiers",
        ["input"] = "Simuler des touches du clavier ou la souris",
        ["system"] = "Lire des informations sur ton PC (matériel, applications ouvertes)",
        ["audio"] = "Contrôler le son de ton PC"
    };

    /// <summary>Une ligne par permission, en français ; une permission inconnue est affichée telle quelle.</summary>
    public static IReadOnlyList<string> Describe(IEnumerable<string> permissions)
        => permissions.Select(p => Labels.TryGetValue(p, out var label) ? label : $"Autre : {p}").ToList();

    /// <summary>Texte de confirmation : auteur, permissions déclarées (ou leur absence) et rappel que rien n'est isolé.</summary>
    public static string ConfirmationText(PluginInstallRequest request)
    {
        var m = request.Manifest;
        var text = new StringBuilder();
        text.Append($"« {m.Name} » {m.Version} — auteur : {m.Author ?? "inconnu"}\n\n");
        if (request.IsUpdate)
        {
            if (request.AuthorChanged) text.Append($"ATTENTION : l'auteur a changé (avant : {request.Previous!.Author ?? "inconnu"}).\n");
            if (request.PermissionsChanged) text.Append("ATTENTION : les permissions ont changé depuis la version approuvée.\n");
            text.Append('\n');
        }
        if (!m.PermissionsDeclared)
            text.Append("Cet auteur ne déclare aucune permission : le plugin peut tout faire que ton compte Windows peut faire.\n");
        else if (m.Permissions.Count == 0)
            text.Append("Cet auteur déclare que le plugin n'a besoin d'aucune permission particulière.\n");
        else
        {
            text.Append("Ce plugin déclare avoir besoin de :\n");
            foreach (var line in Describe(m.Permissions)) text.Append("  • ").Append(line).Append('\n');
        }
        text.Append("\nOXYN n'isole pas les plugins : ce sont des programmes qui s'exécutent avec tes droits, et ces permissions sont ")
            .Append("seulement ce que l'auteur annonce. N'autorise que si tu fais confiance à l'auteur.");
        return text.ToString();
    }
}

/// <summary>
/// Empreinte d'un dossier de plugin : SHA-256 de la liste (chemin relatif, taille, contenu) de ses fichiers EXÉCUTABLES (programmes,
/// scripts, bibliothèques, pages web) et de manifest.json. Sert à reconnaître un plugin approuvé tel qu'il était, et à refuser de le
/// lancer s'il a changé depuis (programme ajouté, remplacé ou modifié à la main). Les données que le plugin écrit lui-même (images,
/// textes, bases) ne comptent pas : sinon il faudrait le ré-approuver à chaque lancement.
/// </summary>
public static class PluginFingerprint
{
    // Le contenu des gros fichiers et au-delà d'un budget global n'est pas lu (taille et date seulement) : un plugin livré avec
    // ses node_modules reste rapide à contrôler au démarrage.
    private const long MaxHashedFile = 1L * 1024 * 1024;
    private const long HashBudget = 64L * 1024 * 1024;
    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".node", ".js", ".mjs", ".cjs", ".py", ".pyw", ".ps1", ".psm1", ".bat", ".cmd", ".vbs", ".wsf", ".jar",
        ".com", ".scr", ".msi", ".lnk", ".html", ".htm"
    };

    public static string Compute(string folder)
    {
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var root = Path.GetFullPath(folder);
        long budget = HashBudget;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .Select(f => (Full: f, Relative: Path.GetRelativePath(root, f).Replace('\\', '/')))
                     .Where(f => IsCode(f.Relative))
                     .OrderBy(f => f.Relative, StringComparer.Ordinal))
        {
            var info = new FileInfo(file.Full);
            var line = $"{file.Relative}|{info.Length}|";
            all.AppendData(Encoding.UTF8.GetBytes(line));
            if (info.Length <= MaxHashedFile && budget >= info.Length)
            {
                budget -= info.Length;
                using var stream = new FileStream(file.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                all.AppendData(SHA256.HashData(stream));
            }
            else all.AppendData(Encoding.UTF8.GetBytes("t" + info.LastWriteTimeUtc.Ticks));
        }
        return Convert.ToHexString(all.GetHashAndReset());
    }

    private static bool IsCode(string relative)
        => relative.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) || CodeExtensions.Contains(Path.GetExtension(relative));
}

/// <summary>Environnement des programmes de plugins : rien de ce qui ressemble à un secret n'est transmis.</summary>
public static class PluginEnvironment
{
    private static readonly string[] SecretWords = { "TOKEN", "SECRET", "PASSWORD", "PASSWD", "APIKEY", "API_KEY", "CREDENTIAL", "PRIVATE_KEY" };

    /// <summary>Retire les variables héritées d'OXYN (OXYN_*, SYSDECK_*) et celles dont le nom évoque un secret.</summary>
    public static void Scrub(IDictionary<string, string?> environment)
    {
        foreach (var name in environment.Keys.ToList())
        {
            var upper = name.ToUpperInvariant();
            if (upper.StartsWith("OXYN_", StringComparison.Ordinal) || upper.StartsWith(LegacySysDeck.EnvPrefix, StringComparison.Ordinal)
                || SecretWords.Any(word => upper.Contains(word)))
                environment.Remove(name);
        }
    }
}
