using System.IO;

namespace Oxyn.Infrastructure;

/// <summary>
/// Emplacements des données d'OXYN, tous sous %AppData%\Oxyn (ancien %AppData%\SysDeck déplacé au premier lancement).
/// La variable d'environnement OXYN_DATA_DIR (ou l'ancienne SYSDECK_DATA_DIR) permet de pointer ailleurs (tests, profil portable) sans toucher aux vraies données.
/// </summary>
public static class AppPaths
{
    public static string DataDir { get; } = ResolveDataDir();

    public static string ConfigFile => Path.Combine(DataDir, "config.json");
    public static string ShortcutsFile => Path.Combine(DataDir, "shortcuts.json");
    public static string PowerUsageFile => Path.Combine(DataDir, "power-usage.json");

    /// <summary>Événements et rendez-vous du module Calendrier (voir AgendaService).</summary>
    public static string AgendaFile => Path.Combine(DataDir, "agenda.json");
    public static string LogDir => Path.Combine(DataDir, "logs");

    /// <summary>Rapports de plantage exportables (voir CrashReport).</summary>
    public static string CrashDir => Path.Combine(LogDir, "rapports");

    /// <summary>
    /// Résultat de la reprise des réglages de SysDeck lue par App au démarrage (journal et bulle) : le journal n'est pas utilisable
    /// pendant la résolution du dossier de données (il en dépend). Null : rien n'a été repris.
    /// </summary>
    public static LegacyMigrationResult? LegacyMigration { get; private set; }

    /// <summary>Dossier de l'ancien nom touché par la reprise (pour le message).</summary>
    public static string? LegacyMigrationDetail { get; private set; }

    /// <summary>Sous-dossier géré par OXYN (copies d'icônes, d'images de fond, de polices).</summary>
    public static string Folder(string name) => Path.Combine(DataDir, name);

    private static string ResolveDataDir()
    {
        var overridden = Environment.GetEnvironmentVariable("OXYN_DATA_DIR");
        if (string.IsNullOrWhiteSpace(overridden)) overridden = Environment.GetEnvironmentVariable(LegacySysDeck.DataDirEnvVar);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            var custom = Path.GetFullPath(overridden);
            Directory.CreateDirectory(custom);
            return custom;
        }
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "Oxyn");
        var legacy = Path.Combine(appData, LegacySysDeck.DataFolderName);
        var result = MigrateLegacy(legacy, dir, out var detail);
        if (result != LegacyMigrationResult.None)
        {
            LegacyMigration = result;
            LegacyMigrationDetail = detail ?? legacy;
        }
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Premier lancement après le changement de nom (SysDeck -> OXYN) : l'ancien dossier de données devient le nouveau,
    /// avec tout dedans (réglages, jeux, thèmes, triches, journaux). Déplacé d'un bloc ; s'il est verrouillé, copié.
    /// Rien n'est fait si le nouveau dossier existe déjà.
    /// </summary>
    internal static void MigrateLegacy(string oldDir, string newDir) => MigrateLegacy(oldDir, newDir, out _);

    /// <summary>
    /// Idem, en disant ce qui s'est passé : déplacé, copié (dossier verrouillé : l'ancien est gardé) ou échec (ancien dossier intact).
    /// <paramref name="detail"/> : message d'erreur en cas d'échec.
    /// </summary>
    internal static LegacyMigrationResult MigrateLegacy(string oldDir, string newDir, out string? detail)
    {
        detail = null;
        if (Directory.Exists(newDir) || !Directory.Exists(oldDir)) return LegacyMigrationResult.None;
        try
        {
            Directory.Move(oldDir, newDir);
            return LegacyMigrationResult.Moved;
        }
        catch (Exception moveError)
        {
            try
            {
                CopyDirectory(oldDir, newDir);
                return LegacyMigrationResult.Copied;
            }
            catch (Exception copyError)
            {
                // Copie partielle : retirée (le dossier n'existait pas avant), pour que la reprise soit retentée au prochain lancement.
                // Le journal dépend de ce dossier (pas encore utilisable) : un échec du nettoyage est joint au détail affiché par App.
                var cleanup = "";
                try { Directory.Delete(newDir, recursive: true); } catch (Exception cleanupError) { cleanup = $" / nettoyage : {cleanupError.Message}"; }
                detail = $"{moveError.Message} / {copyError.Message}{cleanup}";
                return LegacyMigrationResult.Failed;
            }
        }
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: false);
        foreach (var sub in Directory.GetDirectories(from))
            CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)));
    }
}

/// <summary>Issue de la reprise des réglages de l'ancien dossier SysDeck.</summary>
public enum LegacyMigrationResult { None, Moved, Copied, Failed }
