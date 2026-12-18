using System.Security.Cryptography;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;
using Oxyn.Infrastructure;

namespace Oxyn.Services.ConsoleMode;

/// <summary>
/// Reprise du mode console après un plantage ou une coupure, même si OXYN ne démarre pas avec Windows :
/// - pendant le mode, une entrée HKCU\...\Run « "Oxyn.exe" --recover-console » est posée ; elle est retirée à la sortie propre ;
/// - au démarrage, <see cref="RunIfRequested"/> traite cet argument (reprise seule, puis arrêt du processus) ;
/// - <see cref="RecoverAtStartup"/> remplace la reprise bloquante du démarrage normal : l'interface reste vivante.
/// </summary>
public static class ConsoleRecovery
{
    public const string Argument = "--recover-console";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "OxynConsoleRecovery";

    /// <summary>Commande de l'entrée Run (chemin entre guillemets + argument).</summary>
    public static string BuildRunCommand(string exePath) => $"\"{exePath}\" {Argument}";

    public static bool HasArgument(IEnumerable<string>? args) =>
        args?.Any(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>Pose l'entrée Run (ne lève jamais d'exception : la reprise au démarrage d'OXYN reste le filet de base).</summary>
    public static void SetRunEntry()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            key?.SetValue(RunValueName, BuildRunCommand(exe));
        }
        catch (Exception ex) { Log.WarnOnce("console-run-set", "Mode console : entrée de reprise à l'ouverture de session impossible", ex); }
    }

    /// <summary>Retire l'entrée Run (sortie propre du mode console).</summary>
    public static void ClearRunEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(RunValueName) != null) key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) { Log.WarnOnce("console-run-clear", "Mode console : entrée de reprise non retirée", ex); }
    }

    /// <summary>
    /// À appeler tout au début du démarrage (après la création du dossier de données, AVANT l'instance unique).
    /// Si <c>--recover-console</c> est dans les arguments : reprend le mode console interrompu (sans interface), puis renvoie
    /// vrai : le processus doit s'arrêter. Si OXYN tourne déjà, il a fait sa propre reprise : rien n'est touché.
    /// </summary>
    public static bool RunIfRequested(string[]? args)
    {
        if (!HasArgument(args)) return false;
        try
        {
            if (IsOxynRunning())
            {
                Log.Info("Mode console : reprise à l'ouverture de session ignorée (OXYN est déjà lancé).");
                return true;
            }
            Log.Info("Mode console : reprise demandée à l'ouverture de session.");
            var service = new ConsoleModeService();
            if (service.RecoverIfNeeded()) Log.Info("Mode console : configuration d'avant l'interruption restaurée (ouverture de session).");
            else ClearRunEntry();   // rien à reprendre : l'entrée n'a plus de raison d'être
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : reprise à l'ouverture de session en échec", ex);
        }
        return true;
    }

    /// <summary>
    /// Reprise du démarrage normal d'OXYN : immédiate s'il n'y a rien à reprendre ; sinon un écran « Reprise… » est posé et la
    /// restauration (écrans, icônes, audio) se fait en tâche de fond pendant que l'interface continue de tourner.
    /// Renvoie vrai si une reprise a eu lieu. À appeler depuis le thread d'interface.
    /// </summary>
    public static bool RecoverAtStartup(ConsoleModeService service)
    {
        if (!service.RestorePending) return false;
        Oxyn.ConsoleMode.ConsoleSplash? splash = null;
        try { splash = Oxyn.ConsoleMode.ConsoleSplash.Show("Reprise après une interruption…"); }
        catch (Exception ex) { Log.Warn("Mode console : écran de reprise impossible", ex); }
        var result = false;
        try
        {
            var frame = new DispatcherFrame();
            var task = service.RecoverIfNeededAsync();
            _ = task.ContinueWith(t =>
            {
                result = t.Status == TaskStatus.RanToCompletion && t.Result;
                frame.Continue = false;
            }, TaskScheduler.Default);
            // Borne de sécurité : jamais plus de 60 s de reprise au démarrage ; le fichier d'état reste pour un nouvel essai.
            var guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            guard.Tick += (_, _) => { guard.Stop(); if (frame.Continue) { Log.Warn("Mode console : reprise au démarrage trop longue, on continue."); frame.Continue = false; } };
            guard.Start();
            if (!task.IsCompleted) Dispatcher.PushFrame(frame);
            guard.Stop();
        }
        catch (Exception ex) { Log.Warn("Mode console : reprise au démarrage en échec", ex); }
        try { splash?.CloseAsync(300); } catch { /* attendu : ressource déjà libérée ou fermée */ }
        return result;
    }

    // ---------- Aides ----------

    /// <summary>Nom de l'exclusion mutuelle de l'instance unique d'OXYN (même calcul que <see cref="SingleInstance"/>).</summary>
    public static string SingleInstanceName(string dataDir)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataDir.ToLowerInvariant())))[..16];
        return $@"Local\Oxyn-{id}";
    }

    /// <summary>Nom du verrou entre processus qui protège la reprise (démarrage normal et reprise à l'ouverture de session).</summary>
    public static string RecoveryLockName(string dataDir) => SingleInstanceName(dataDir) + "-console-recovery";

    private static bool IsOxynRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(SingleInstanceName(AppPaths.DataDir), out var m)) return false;
            m.Dispose();
            return true;
        }
        catch { return false; }
    }
}
