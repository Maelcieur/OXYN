using System.IO;
using System.Text;

namespace Oxyn.Infrastructure;

/// <summary>
/// Écriture atomique d'un fichier : contenu écrit dans un fichier temporaire voisin, vidé jusqu'au disque, puis
/// substitué à l'original. Un arrêt brutal ou une coupure de courant laisse l'ancienne version intacte au lieu d'un
/// fichier tronqué ou vide. Outil unique pour toutes les données d'OXYN.
/// </summary>
public static class AtomicFile
{
    /// <summary>Écrit via <paramref name="write"/> dans un flux temporaire, puis remplace <paramref name="path"/>. Lève l'exception d'E/S en cas d'échec (le temporaire est supprimé).</summary>
    public static void Write(string path, Action<Stream> write)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

        var temp = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);   // sur le disque AVANT le remplacement
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) { Log.WarnOnce("atomic-clean:" + temp, "Fichier temporaire non supprimé : " + temp, ex); }
            throw;
        }
    }

    /// <summary>Écrit un texte (UTF-8 sans BOM par défaut).</summary>
    public static void WriteAllText(string path, string text, Encoding? encoding = null)
        => WriteAllBytes(path, (encoding ?? new UTF8Encoding(false)).GetBytes(text));

    public static void WriteAllBytes(string path, byte[] data)
        => Write(path, stream => stream.Write(data, 0, data.Length));
}
