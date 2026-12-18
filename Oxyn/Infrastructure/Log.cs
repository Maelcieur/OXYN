using System.IO;
using System.Text;

namespace Oxyn.Infrastructure;

/// <summary>
/// Journal texte minimal (logs\oxyn.log), sûr entre threads. Quand il dépasse 1 Mo, il devient
/// oxyn.old.log (l'ancien est écrasé) : la taille sur disque reste bornée à ~2 Mo.
/// Le fichier reste ouvert (écrivain persistant) : les lignes sont vidées sur le disque toutes les secondes, tout de suite
/// pour une erreur, et à la fermeture de l'application (<see cref="Flush"/>).
/// Ne lève jamais d'exception : un journal en panne ne doit pas faire tomber l'application.
/// </summary>
public static class Log
{
    private const long MaxSize = 1024 * 1024;
    private static readonly object Gate = new();
    private static readonly HashSet<string> ReportedOnce = new();

    private static StreamWriter? _writer;
    private static string? _writerPath;
    private static long _length;
    private static bool _dirty;
    private static System.Threading.Timer? _flushTimer;
    private static bool _exitHooked;

    private static string FilePath => Path.Combine(AppPaths.LogDir, "oxyn.log");

    public static void Info(string message) => Write("INFO ", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN ", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    /// <summary>
    /// Pour les erreurs qui se répètent à chaque rafraîchissement (capteur absent, périphérique
    /// débranché) : seule la première occurrence par clé est écrite, pour ne pas noyer le journal.
    /// </summary>
    public static void WarnOnce(string key, string message, Exception? ex = null)
    {
        lock (Gate)
        {
            if (!ReportedOnce.Add(key)) return;
        }
        Write("WARN ", message + " (signalé une seule fois par session)", ex);
    }

    /// <summary>Vide les lignes en attente sur le disque (fermeture, avant de lire le journal pour un rapport).</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            try
            {
                if (_dirty) _writer?.Flush();
                _dirty = false;
            }
            catch (Exception)
            {
                CloseWriter();   // écrivain devenu invalide : rouvert à la prochaine ligne
            }
        }
    }

    /// <summary>Vide puis ferme le fichier (le journal se rouvre tout seul si une ligne arrive ensuite).</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            try { _writer?.Flush(); } catch (Exception) { /* disque indisponible : rien à sauver */ }
            CloseWriter();
        }
    }

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var line = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(' ')
                .Append(level).Append(" [").Append(Environment.CurrentManagedThreadId).Append("] ")
                .Append(message);
            if (ex is not null) line.AppendLine().Append(ex);
            line.AppendLine();
            var text = line.ToString();

            lock (Gate)
            {
                var writer = EnsureWriter();
                if (writer is null) return;
                writer.Write(text);
                _length += Encoding.UTF8.GetByteCount(text);
                _dirty = true;
                if (level == "ERROR") { writer.Flush(); _dirty = false; }   // une erreur ne doit pas se perdre dans un plantage
            }
        }
        catch
        {
            // disque plein ou dossier verrouillé : on renonce silencieusement à journaliser
            lock (Gate) CloseWriter();
        }
    }

    /// <summary>Ouvre (ou rouvre après rotation / changement de dossier) le fichier du journal. Appelé sous verrou.</summary>
    private static StreamWriter? EnsureWriter()
    {
        var path = FilePath;
        if (_writer is not null && _writerPath == path && _length <= MaxSize && File.Exists(path)) return _writer;

        var rotate = _writer is not null && _writerPath == path && _length > MaxSize;
        CloseWriter();
        Directory.CreateDirectory(AppPaths.LogDir);
        var info = new FileInfo(path);
        if ((rotate || (info.Exists && info.Length > MaxSize)) && info.Exists)
            File.Move(path, Path.Combine(AppPaths.LogDir, "oxyn.old.log"), overwrite: true);

        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _length = stream.Length;
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false };
        _writerPath = path;

        _flushTimer ??= new System.Threading.Timer(_ => Flush(), null, 1000, 1000);
        if (!_exitHooked)
        {
            _exitHooked = true;
            AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
        }
        return _writer;
    }

    private static void CloseWriter()
    {
        try { _writer?.Dispose(); } catch (Exception) { /* déjà fermé */ }
        _writer = null;
        _writerPath = null;
        _dirty = false;
    }
}
