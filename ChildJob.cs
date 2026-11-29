using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RAWGame;

/// <summary>Regroupe les outils lancés par Sanctuary (legendary, nile, gogdl…) dans un « job » Windows : quand Sanctuary se ferme (ou plante), Windows les arrête aussi. Plus aucun processus orphelin qui verrouille les fichiers.</summary>
static class ChildJob
{
    static IntPtr job;
    static bool failed;

    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters { public ulong a, b, c, d, e, f; }

    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimit
    {
        public BasicLimit Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attrs, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    static void Init()
    {
        if (job != IntPtr.Zero || failed) return;
        try
        {
            job = CreateJobObject(IntPtr.Zero, null);
            var info = new ExtendedLimit();
            info.Basic.LimitFlags = 0x2000;          // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            int size = Marshal.SizeOf<ExtendedLimit>();
            var ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                if (!SetInformationJobObject(job, 9, ptr, (uint)size)) failed = true;
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        catch { failed = true; }
    }

    public static void Add(Process p)
    {
        try
        {
            if (p == null) return;
            lock (typeof(ChildJob)) Init();
            if (!failed) AssignProcessToJobObject(job, p.Handle);
        }
        catch { }
    }
}
