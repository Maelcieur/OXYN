using System.Diagnostics;
using System.IO;
using Oxyn.Infrastructure;
using static Oxyn.Interop.NativeMethods;

namespace Oxyn.ConsoleMode;

/// <summary>Ferme un jeu lancé depuis le mode console (bouton « Quitter »).</summary>
public static class GameCloser
{
    /// <summary>
    /// <paramref name="force"/> (émulateurs) : fin de tâche immédiate du processus et de tout ce qu'il a lancé.
    /// Sinon : fermeture normale (WM_CLOSE, comme la croix), puis fin de tâche s'il tourne encore 10 s après.
    /// Bloquant (à appeler hors du fil de l'interface) : ne rend la main qu'une fois le processus réellement terminé
    /// (5 s de plus au plus après la fin de tâche), pour que la sauvegarde du jeu soit finie avant d'éteindre la TV.
    /// Renvoie vrai si plus aucun processus du jeu ne tourne (ou s'il n'y en avait pas).
    /// </summary>
    public static bool Close(int pid, IntPtr hwnd, string? exePath, bool force, string? installDir = null)
    {
        try
        {
            var targets = new List<Process>();
            if (pid != 0) TryAdd(targets, pid);
            // Émulateur dont on ne connaît pas le processus : on le retrouve par son exécutable.
            if (targets.Count == 0 && !string.IsNullOrWhiteSpace(exePath))
            {
                var name = Path.GetFileNameWithoutExtension(exePath);
                foreach (var p in Process.GetProcessesByName(name))
                {
                    var path = GameLauncher.ImagePath(p.Id);
                    if (path != null && path.Equals(Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase)) targets.Add(p);
                    else p.Dispose();
                }
            }
            // Jeu encore en chargement (processus et fenêtre pas encore connus) : on retrouve ses processus par leur dossier.
            if (targets.Count == 0 && !string.IsNullOrWhiteSpace(installDir))
            {
                var prefix = Path.GetFullPath(installDir).TrimEnd('\\') + "\\";
                var self = Environment.ProcessId;
                foreach (var p in Process.GetProcesses())
                {
                    var path = p.Id == self ? null : GameLauncher.ImagePath(p.Id);
                    if (path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) targets.Add(p);
                    else p.Dispose();
                }
            }
            if (targets.Count == 0) { Log.Warn("Mode console : jeu à fermer introuvable."); return true; }

            if (!force)
            {
                if (hwnd != IntPtr.Zero) PostMessage(hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                foreach (var p in targets) { try { p.CloseMainWindow(); } catch { /* attendu : ressource déjà libérée ou fermée */ } }
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed < TimeSpan.FromSeconds(10) && targets.Any(Alive)) Thread.Sleep(250);
                if (!targets.Any(Alive)) { Log.Info("Mode console : jeu fermé normalement."); return true; }
                Log.Info("Mode console : le jeu ne s'est pas fermé en 10 s, fin de tâche.");
            }

            foreach (var p in targets.Where(Alive))
            {
                try { p.Kill(entireProcessTree: true); }
                catch (Exception ex) { Log.Warn($"Mode console : fin de tâche impossible ({p.Id})", ex); }
            }
            Log.Info("Mode console : fin de tâche du jeu.");
            // La fin de tâche est asynchrone : on attend que Windows ait vraiment terminé le processus.
            foreach (var p in targets) { try { p.WaitForExit(5000); } catch { /* attendu : processus déjà terminé */ } }
            var left = targets.Count(Alive);
            if (left > 0) Log.Warn($"Mode console : {left} processus du jeu tourne(nt) encore après la fin de tâche.");
            return left == 0;
        }
        catch (Exception ex)
        {
            Log.Warn("Mode console : fermeture du jeu", ex);
            return false;
        }
    }

    private static void TryAdd(List<Process> list, int pid)
    {
        try { list.Add(Process.GetProcessById(pid)); } catch { /* attendu : processus déjà terminé */ }
    }

    private static bool Alive(Process p)
    {
        try { return !p.HasExited; } catch { return false; }
    }

}
