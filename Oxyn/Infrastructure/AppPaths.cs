using System.IO;

namespace Oxyn.Infrastructure;

/// <summary>
/// Emplacements des données d'OXYN, tous sous %AppData%\Oxyn.
/// La variable d'environnement OXYN_DATA_DIR permet de pointer ailleurs (profil portable) sans toucher aux vraies données.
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

    /// <summary>Sous-dossier géré par OXYN (copies d'icônes, d'images de fond, de polices).</summary>
    public static string Folder(string name) => Path.Combine(DataDir, name);

    private static string ResolveDataDir()
    {
        var overridden = Environment.GetEnvironmentVariable("OXYN_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            var custom = Path.GetFullPath(overridden);
            Directory.CreateDirectory(custom);
            return custom;
        }
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Oxyn");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
