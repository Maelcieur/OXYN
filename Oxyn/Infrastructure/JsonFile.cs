using System.IO;
using System.Text.Json;

namespace Oxyn.Infrastructure;

/// <summary>
/// Lecture et écriture des fichiers de données JSON, conçues pour ne jamais perdre ni bloquer :
/// <list type="bullet">
/// <item>écriture atomique (fichier temporaire puis remplacement) : un arrêt brutal pendant
/// l'écriture laisse l'ancienne version intacte au lieu d'un fichier tronqué ;</item>
/// <item>fichier illisible : il est mis de côté (*.corrupt-date.json, les 3 plus récentes sont gardées) puis on repart des
/// valeurs par défaut, au lieu de planter au démarrage ou d'écraser définitivement les données ;</item>
/// <item>dernière copie valide : à chaque lecture réussie, une copie (*.bak) est faite ; si le fichier est illisible plus tard,
/// elle est mise de côté (*.restore.json) pour que l'application propose de la restaurer (<see cref="PendingRestore"/>).</item>
/// </list>
/// </summary>
public static class JsonFile
{
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    // Fichiers existants mais illisibles (verrouillés...) : on refuse de les réécrire pour la session,
    // sinon le Save suivant écraserait la vraie configuration par les valeurs par défaut.
    private static readonly HashSet<string> UnreliablePaths = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object UnreliableLock = new();

    /// <summary>Copies *.corrupt-*.json gardées par fichier ; les plus anciennes sont supprimées.</summary>
    public const int KeptCorruptCopies = 3;

    private const long MaxBackupBytes = 8L * 1024 * 1024;
    private static readonly HashSet<string> BackedUp = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<(string Path, string CorruptCopy)> Corrupted = new();

    /// <summary>Fichiers trouvés illisibles pendant cette session (fichier et copie gardée) : l'application prévient l'utilisateur au démarrage.</summary>
    public static IReadOnlyList<(string Path, string CorruptCopy)> CorruptedThisSession
    {
        get { lock (UnreliableLock) return Corrupted.ToList(); }
    }

    private static bool IsUnreliable(string path)
    {
        lock (UnreliableLock) return UnreliablePaths.Contains(path);
    }

    public static T Load<T>(string path, Func<T> createDefault)
    {
        if (!File.Exists(path)) return createDefault();

        try
        {
            var value = JsonSerializer.Deserialize<T>(ReadAllTextWithRetry(path)) ?? createDefault();
            RefreshBackup(path);
            return value;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            var backup = KeepCorruptCopy(path);
            var restore = PrepareRestore(path);
            lock (UnreliableLock) Corrupted.Add((path, backup));
            Log.Error($"{Path.GetFileName(path)} illisible : copie conservée dans {Path.GetFileName(backup)}, valeurs par défaut utilisées"
                      + (restore is null ? "." : $" ; dernière copie valide gardée dans {Path.GetFileName(restore)} (restaurable)."), ex);
            return createDefault();
        }
        catch (Exception ex)
        {
            // Fichier verrouillé ou accès refusé : on ne le met pas de côté, il n'est pas forcément abîmé.
            lock (UnreliableLock) UnreliablePaths.Add(path);
            Log.Error($"Lecture impossible de {path} : valeurs par défaut utilisées et écriture désactivée pour cette session (le fichier n'est pas écrasé).", ex);
            return createDefault();
        }
    }

    /// <summary>Met de côté un fichier illisible (*.corrupt-date.json) avant qu'il soit remplacé par des valeurs par défaut.</summary>
    public static string KeepCorruptCopy(string path)
    {
        var backup = Path.Combine(Path.GetDirectoryName(path)!,
            $"{Path.GetFileNameWithoutExtension(path)}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        try { if (File.Exists(path)) File.Copy(path, backup, overwrite: true); } catch (Exception ex) { Log.WarnOnce("corrupt-copy:" + path, "Copie du fichier illisible impossible", ex); }
        PruneCorruptCopies(path);
        return backup;
    }

    /// <summary>Garde les <see cref="KeptCorruptCopies"/> copies *.corrupt-*.json les plus récentes d'un fichier, supprime les autres.</summary>
    public static void PruneCorruptCopies(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            var old = Directory.GetFiles(folder, $"{Path.GetFileNameWithoutExtension(path)}.corrupt-*.json")
                .OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal) // la date est dans le nom : yyyyMMdd-HHmmss
                .Skip(KeptCorruptCopies);
            foreach (var file in old)
            {
                try { File.Delete(file); } catch (Exception ex) { Log.WarnOnce("prune:" + file, "Ancienne copie non supprimée", ex); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.WarnOnce("prune-dir:" + path, "Nettoyage des copies illisibles impossible", ex); }
    }

    // ---------- Dernière copie valide ----------

    private static string BackupPath(string path) => path + ".bak";

    private static string RestorePath(string path)
        => Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + ".restore.json");

    /// <summary>Après une lecture réussie (une fois par session et par fichier) : copie du fichier valide, pour pouvoir le restaurer.</summary>
    private static void RefreshBackup(string path)
    {
        lock (UnreliableLock)
        {
            if (!BackedUp.Add(path)) return;
        }
        try
        {
            if (new FileInfo(path).Length <= MaxBackupBytes) File.Copy(path, BackupPath(path), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.WarnOnce("backup:" + path, "Copie de sauvegarde impossible", ex); }
    }

    /// <summary>
    /// Fichier illisible : la dernière copie valide (*.bak) est mise de côté dans *.restore.json, sauf si une restauration est déjà en
    /// attente (la première est la plus fiable : la copie suivante pourrait venir des valeurs par défaut). Renvoie son chemin, ou null.
    /// </summary>
    private static string? PrepareRestore(string path)
    {
        try
        {
            var restore = RestorePath(path);
            if (File.Exists(restore)) return restore;
            if (!File.Exists(BackupPath(path))) return null;
            File.Copy(BackupPath(path), restore, overwrite: false);
            return restore;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.WarnOnce("restore-prepare:" + path, "Préparation de la restauration impossible", ex);
            return null;
        }
    }

    /// <summary>Copie valide en attente de restauration pour ce fichier (date de la copie), ou null.</summary>
    public static (string CopyPath, DateTime Date)? PendingRestore(string path)
    {
        var restore = RestorePath(path);
        return File.Exists(restore) ? (restore, File.GetLastWriteTime(restore)) : null;
    }

    /// <summary>
    /// Remplace le fichier par la dernière copie valide. Le fichier est ensuite protégé pour cette session (plus aucune écriture :
    /// l'arrêt de l'application ne doit pas le recouvrir avec les valeurs par défaut) : l'appelant redémarre l'application.
    /// </summary>
    public static bool Restore(string path)
    {
        var restore = RestorePath(path);
        if (!File.Exists(restore)) return false;
        try
        {
            var temp = path + ".restoring";
            File.Copy(restore, temp, overwrite: true);
            File.Move(temp, path, overwrite: true);
            File.Delete(restore);
            lock (UnreliableLock) UnreliablePaths.Add(path);
            Log.Info($"{Path.GetFileName(path)} restauré depuis la dernière copie valide.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Restauration de {Path.GetFileName(path)} impossible", ex);
            return false;
        }
    }

    /// <summary>L'utilisateur garde les valeurs par défaut : la copie en attente est supprimée (la suivante repartira de l'état actuel).</summary>
    public static void DiscardRestore(string path)
    {
        try { File.Delete(RestorePath(path)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.WarnOnce("restore-discard:" + path, "Copie à restaurer non supprimée", ex); }
    }

    /// <summary>Relit quelques fois : un antivirus ou une sauvegarde verrouille souvent le fichier très brièvement.</summary>
    private static string ReadAllTextWithRetry(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100 * attempt); }
            catch (UnauthorizedAccessException) when (attempt < 5) { Thread.Sleep(100 * attempt); }
        }
    }

    /// <summary>Écrit <paramref name="value"/> ; renvoie false (et journalise) en cas d'échec, sans lever d'exception.</summary>
    public static bool Save<T>(string path, T value)
    {
        if (IsUnreliable(path))
        {
            Log.WarnOnce("save-blocked:" + path, $"Écriture de {Path.GetFileName(path)} refusée : le fichier n'a pas pu être lu au démarrage.");
            return false;
        }

        try
        {
            AtomicFile.Write(path, stream => JsonSerializer.Serialize(stream, value, WriteOptions));
            return true;
        }
        catch (Exception ex)
        {
            Log.WarnOnce("save:" + path, $"Écriture impossible de {Path.GetFileName(path)}", ex);
            return false;
        }
    }
}
