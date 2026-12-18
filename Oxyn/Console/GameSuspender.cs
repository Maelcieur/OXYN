using System.Diagnostics;
using System.Runtime.InteropServices;
using Oxyn.Infrastructure;
using static Oxyn.Interop.NativeMethods;

namespace Oxyn.ConsoleMode;

/// <summary>Processus mis en pause, noté dans console-state.json : <paramref name="StartTicks"/> (début du processus, UTC) évite de reprendre un autre processus qui aurait repris le même numéro ; 0 = inconnu.</summary>
public sealed record SuspendedProcess(int Pid, long StartTicks);

/// <summary>
/// Met le jeu en pause (processus suspendu) pendant que le menu de la console ou le menu Guide est ouvert :
/// les jeux lisent la manette directement (XInput), même sans le focus ; suspendu, le jeu ne voit plus aucune touche.
/// Tout processus suspendu est relâché à la fermeture d'OXYN (même en cas de plantage géré).
/// Processus protégé (anti-triche) : l'ouverture échoue, le jeu n'est simplement pas mis en pause.
/// </summary>
public static class GameSuspender
{
    private const uint ProcessSuspendResume = 0x0800;
    private static readonly HashSet<int> Suspended = new();
    private static readonly object Gate = new();

    static GameSuspender()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ResumeAll();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => ResumeAll();
    }

    /// <summary>La liste des processus en pause a changé (enregistrée dans le fichier d'état pour une reprise après plantage).</summary>
    public static event Action? Changed;

    public static bool IsSuspended(int pid) { lock (Gate) return Suspended.Contains(pid); }

    /// <summary>Processus actuellement en pause par nous.</summary>
    public static List<SuspendedProcess> Snapshot()
    {
        int[] pids;
        lock (Gate) pids = Suspended.ToArray();
        return pids.Select(p => new SuspendedProcess(p, StartTicksOf(p))).ToList();
    }

    private static long StartTicksOf(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.StartTime.ToUniversalTime().Ticks; }
        catch { return 0; }
    }

    private static void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { Log.WarnOnce("suspend-changed", "Mode console : enregistrement des jeux en pause", ex); }
    }

    /// <summary>
    /// Reprend des processus restés en pause après un plantage d'OXYN (noms notés dans le fichier d'état). Un processus
    /// dont le début ne correspond plus (numéro réutilisé) est laissé tranquille. Renvoie le nombre de reprises.
    /// </summary>
    public static int ResumeRecorded(IEnumerable<SuspendedProcess>? recorded)
    {
        var count = 0;
        foreach (var r in recorded ?? Enumerable.Empty<SuspendedProcess>())
        {
            try
            {
                if (r.Pid <= 0 || r.Pid == Environment.ProcessId) continue;
                if (r.StartTicks != 0 && StartTicksOf(r.Pid) is var now && now != 0 && now != r.StartTicks) continue;
                if (Call(r.Pid, suspend: false)) { count++; Log.Info($"Mode console : jeu resté en pause repris (processus {r.Pid})."); }
            }
            catch (Exception ex) { Log.Warn($"Mode console : reprise du processus {r.Pid}", ex); }
        }
        return count;
    }

    /// <summary>Suspend le processus (une seule fois). Renvoie faux si impossible.</summary>
    public static bool Suspend(int pid)
    {
        if (pid <= 0 || pid == Environment.ProcessId) return false;
        lock (Gate)
        {
            if (Suspended.Contains(pid)) return true;
            if (!Call(pid, suspend: true)) return false;
            Suspended.Add(pid);
        }
        Log.Info($"Mode console : jeu mis en pause (processus {pid}).");
        RaiseChanged();
        return true;
    }

    /// <summary>Relâche le processus s'il a été suspendu par nous.</summary>
    public static void Resume(int pid)
    {
        lock (Gate)
        {
            if (!Suspended.Remove(pid)) return;
            Call(pid, suspend: false);
        }
        Log.Info($"Mode console : jeu repris (processus {pid}).");
        RaiseChanged();
    }

    public static void ResumeAll()
    {
        int[] pids;
        lock (Gate) pids = Suspended.ToArray();
        foreach (var pid in pids) Resume(pid);
    }

    private static bool Call(int pid, bool suspend)
    {
        var h = OpenProcess(ProcessSuspendResume, false, (uint)pid);
        if (h == IntPtr.Zero)
        {
            Log.WarnOnce("suspend-open-" + pid, $"Mode console : pause du jeu impossible (processus {pid} protégé ?).");
            return false;
        }
        try
        {
            var rc = suspend ? NtSuspendProcess(h) : NtResumeProcess(h);
            if (rc != 0) Log.WarnOnce("suspend-rc-" + pid, $"Mode console : {(suspend ? "pause" : "reprise")} du processus {pid} refusée (0x{rc:X8}).");
            return rc == 0;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr process);

    [DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr process);
}
