using System.IO;
using System.Runtime.CompilerServices;

namespace Oxyn.Tests;

internal static class TestEnvironment
{
    /// <summary>Dossier de données propre à cette exécution des tests (unique, supprimé à la fin du processus).</summary>
    internal static string DataDir { get; } = Path.Combine(Path.GetTempPath(), "oxyn-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Avant tout test : les données d'OXYN (journal, icônes, fonds, config.json…) vont dans un dossier temporaire
    /// unique à l'exécution, jamais dans le vrai %AppData%\Oxyn de l'utilisateur. Doit précéder le premier accès à AppPaths.
    /// Deux exécutions simultanées ne se marchent plus dessus ; le dossier est nettoyé à la sortie.
    /// </summary>
#pragma warning disable CA2255 // initialiseur de module voulu : xUnit 2 n'a pas de fixture d'assemblage
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void IsolateDataDir()
    {
        Environment.SetEnvironmentVariable("OXYN_DATA_DIR", DataDir);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { if (Directory.Exists(DataDir)) Directory.Delete(DataDir, recursive: true); }
            catch { /* nettoyage au mieux : un fichier encore ouvert (journal) ne doit pas faire échouer la sortie */ }
        };
    }
}
