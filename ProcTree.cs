using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RAWGame;

/// <summary>Met en pause / reprend un processus et tous ses enfants (téléchargements Legendary, Nile, gogdl…).</summary>
static class ProcTree
{
    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32First(IntPtr snap, ref PE32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32Next(IntPtr snap, ref PE32 e);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PE32
    {
        public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    static List<int> Tree(int root)
    {
        var all = new List<(int Pid, int Parent)>();
        var snap = CreateToolhelp32Snapshot(2, 0);
        if (snap != IntPtr.Zero && snap != new IntPtr(-1))
        {
            var e = new PE32 { dwSize = (uint)Marshal.SizeOf<PE32>() };
            if (Process32First(snap, ref e)) do all.Add(((int)e.th32ProcessID, (int)e.th32ParentProcessID)); while (Process32Next(snap, ref e));
            CloseHandle(snap);
        }
        var res = new List<int> { root };
        for (int i = 0; i < res.Count; i++) foreach (var c in all.Where(a => a.Parent == res[i] && !res.Contains(a.Pid))) res.Add(c.Pid);
        return res;
    }

    static void Each(Process p, Func<IntPtr, int> act)
    {
        if (p == null) return;
        foreach (var pid in Tree(p.Id))
        {
            var h = OpenProcess(0x0800, false, pid);          // PROCESS_SUSPEND_RESUME
            if (h == IntPtr.Zero) continue;
            try { act(h); } finally { CloseHandle(h); }
        }
    }

    static void One(Process p, Func<IntPtr, int> act)
    {
        if (p == null) return;
        var h = OpenProcess(0x0800, false, p.Id);
        if (h == IntPtr.Zero) return;
        try { act(h); } finally { CloseHandle(h); }
    }
    /// <summary>Gèle / relance ce seul processus (sans ses enfants).</summary>
    public static void SuspendOne(Process p) => One(p, NtSuspendProcess);
    public static void ResumeOne(Process p) => One(p, NtResumeProcess);
    public static void Suspend(Process p) => Each(p, NtSuspendProcess);
    public static void Resume(Process p) => Each(p, NtResumeProcess);
}
