using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Oxyn.Infrastructure;

namespace Oxyn.Services;

/// <summary>
/// Rapport de plantage à copier ou joindre à un signalement : version d'OXYN, Windows, pile d'appels complète et les 200 dernières
/// lignes du journal. Le dossier personnel est remplacé par %USERPROFILE% (le nom de l'utilisateur n'apparaît pas). Les rapports sont
/// aussi écrits dans <see cref="AppPaths.CrashDir"/> (les 10 plus récents sont gardés).
/// </summary>
public static class CrashReport
{
    public const int LogLines = 200;
    private const int KeptReports = 10;

    /// <summary>Texte du rapport ; <paramref name="context"/> dit où l'erreur s'est produite (« interface », « démarrage »…).</summary>
    public static string Build(Exception? exception, string context)
    {
        Log.Flush();   // les dernières lignes encore en mémoire doivent figurer dans le rapport
        return Build(exception, context, Path.Combine(AppPaths.LogDir, "oxyn.log"));
    }

    internal static string Build(Exception? exception, string context, string logPath)
    {
        var text = new StringBuilder();
        text.AppendLine($"OXYN {typeof(CrashReport).Assembly.GetName().Version} — rapport d'erreur du {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine($"Contexte : {context}");
        text.AppendLine($"Windows : {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}) ; .NET : {RuntimeInformation.FrameworkDescription}");
        text.AppendLine();
        text.AppendLine("--- Erreur ---");
        text.AppendLine(exception?.ToString() ?? "(aucune exception)");
        text.AppendLine();
        text.AppendLine($"--- {LogLines} dernières lignes du journal ---");
        text.AppendLine(LastLines(logPath, LogLines));
        return Anonymize(text.ToString());
    }

    /// <summary>Les <paramref name="count"/> dernières lignes d'un fichier (vide s'il est absent ou verrouillé).</summary>
    internal static string LastLines(string path, int count)
    {
        try
        {
            if (!File.Exists(path)) return "(journal absent)";
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var lines = new Queue<string>(count + 1);
            while (reader.ReadLine() is { } line)
            {
                lines.Enqueue(line);
                if (lines.Count > count) lines.Dequeue();
            }
            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "(journal illisible)";
        }
    }

    /// <summary>Remplace le dossier personnel (et le nom de l'utilisateur dans les chemins) par des valeurs neutres.</summary>
    internal static string Anonymize(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(profile) ? text : text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Écrit le rapport dans le dossier des rapports ; renvoie son chemin (null si le disque refuse).</summary>
    public static string? Save(string report)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.CrashDir);
            var path = Path.Combine(AppPaths.CrashDir, $"rapport-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt");
            File.WriteAllText(path, report, Encoding.UTF8);
            foreach (var old in Directory.GetFiles(AppPaths.CrashDir, "rapport-*.txt").OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeptReports))
            {
                try { File.Delete(old); } catch { /* best effort */ }
            }
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
