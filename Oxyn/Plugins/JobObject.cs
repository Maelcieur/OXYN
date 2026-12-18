using System.Diagnostics;
using System.Runtime.InteropServices;
using Oxyn.Infrastructure;
using static Oxyn.Interop.NativeMethods;

namespace Oxyn.Plugins;

/// <summary>
/// Job Windows des plugins : leurs programmes (et leurs enfants) y sont placés et meurent avec OXYN, même en cas de plantage ou
/// de fin de tâche. Limites : nombre de processus (bombe à fourche), mémoire par processus, pas de changement de bureau, de
/// résolution d'écran ni de fermeture de session par un plugin. Ce n'est PAS une isolation : le plugin garde les droits de
/// l'utilisateur sur ses fichiers et le réseau.
/// </summary>
internal sealed class JobObject : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const int JobObjectBasicUIRestrictions = 4;
    private const uint JOB_OBJECT_LIMIT_ACTIVE_PROCESS = 0x8;
    private const uint JOB_OBJECT_LIMIT_PROCESS_MEMORY = 0x100;
    private const uint JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION = 0x400;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
    // Interface : pas de nouveau bureau, de changement de résolution, ni d'ExitWindows (fermer la session du PC).
    private const uint JOB_OBJECT_UILIMIT_DESKTOP = 0x40, JOB_OBJECT_UILIMIT_DISPLAYSETTINGS = 0x10, JOB_OBJECT_UILIMIT_EXITWINDOWS = 0x80;

    /// <summary>Processus actifs au plus, tous plugins confondus (un plugin lance au plus quelques programmes).</summary>
    internal const uint MaxActiveProcesses = 100;

    /// <summary>Mémoire au plus par processus de plugin (3 Go : bien au-dessus d'un plugin Node ou Python normal).</summary>
    internal const long MaxProcessMemory = 3L * 1024 * 1024 * 1024;

    private IntPtr _handle;

    public JobObject()
    {
        _handle = CreateJobObject(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero)
        {
            Log.Warn("Job Windows des plugins impossible à créer : ils ne seront arrêtés qu'à la fermeture normale.");
            return;
        }
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation =
            {
                LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_ACTIVE_PROCESS | JOB_OBJECT_LIMIT_PROCESS_MEMORY
                             | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION,
                ActiveProcessLimit = MaxActiveProcesses
            },
            ProcessMemoryLimit = (UIntPtr)(ulong)MaxProcessMemory
        };
        var size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ptr, (uint)size))
                Log.Warn($"Job Windows des plugins : réglage refusé (erreur {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        var ui = new JOBOBJECT_BASIC_UI_RESTRICTIONS { UIRestrictionsClass = JOB_OBJECT_UILIMIT_DESKTOP | JOB_OBJECT_UILIMIT_DISPLAYSETTINGS | JOB_OBJECT_UILIMIT_EXITWINDOWS };
        var uiPtr = Marshal.AllocHGlobal(Marshal.SizeOf<JOBOBJECT_BASIC_UI_RESTRICTIONS>());
        try
        {
            Marshal.StructureToPtr(ui, uiPtr, false);
            if (!SetInformationJobObject(_handle, JobObjectBasicUIRestrictions, uiPtr, (uint)Marshal.SizeOf<JOBOBJECT_BASIC_UI_RESTRICTIONS>()))
                Log.Warn($"Job Windows des plugins : restrictions d'interface refusées (erreur {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Marshal.FreeHGlobal(uiPtr);
        }
    }

    public void Add(Process process)
    {
        if (_handle == IntPtr.Zero) return;
        try
        {
            if (!AssignProcessToJobObject(_handle, process.Handle))
                Log.Warn($"Plugin hors du job Windows (erreur {Marshal.GetLastWin32Error()}).");
        }
        catch (InvalidOperationException)
        {
            // processus déjà terminé
        }
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        CloseHandle(_handle);
        _handle = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_UI_RESTRICTIONS
    {
        public uint UIRestrictionsClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

}
