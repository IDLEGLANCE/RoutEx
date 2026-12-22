using System.Runtime.InteropServices;

namespace RoutEx;

/// <summary>Reads the running processes with their parent process (for the process tree of an app).</summary>
internal static class ProcessTree
{
    public readonly record struct Entry(int Pid, int ParentPid, string Name);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public UIntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    public static List<Entry> Snapshot()
    {
        var list = new List<Entry>();
        var snap = CreateToolhelp32Snapshot(0x2 /* TH32CS_SNAPPROCESS */, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return list;
        try
        {
            var e = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                list.Add(new Entry((int)e.th32ProcessID, (int)e.th32ParentProcessID, Path.GetFileNameWithoutExtension(e.szExeFile)));
        }
        finally { CloseHandle(snap); }
        return list;
    }

    /// <summary>
    /// The top-level processes of an app: processes with this name whose parent process is not named the same.
    /// For browsers this is the main process; the sound comes from a child process of it.
    /// </summary>
    public static List<int> Roots(string name, List<Entry> all)
    {
        var same = all.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        var pids = same.Select(e => e.Pid).ToHashSet();
        return same.Where(e => !pids.Contains(e.ParentPid)).Select(e => e.Pid).ToList();
    }

    /// <summary>
    /// Top-level processes of all given apps except the excluded ones. A process whose tree contains an excluded
    /// app or RoutEx itself is skipped, and nested roots are dropped so that no sound is captured twice.
    /// </summary>
    public static List<int> RootsExcept(IEnumerable<string> names, string[] excluded, List<Entry> all)
    {
        var parent = new Dictionary<int, int>();
        foreach (var e in all) parent[e.Pid] = e.ParentPid;

        IEnumerable<int> Ancestors(int pid)
        {
            var seen = new HashSet<int> { pid };
            while (parent.TryGetValue(pid, out var up) && up > 0 && seen.Add(up)) yield return pid = up;
        }

        var blocked = new HashSet<int>();
        var mustNotContain = all.Where(e => excluded.Contains(e.Name, StringComparer.OrdinalIgnoreCase))
                                .Select(e => e.Pid).Append(Environment.ProcessId);
        foreach (var pid in mustNotContain)
        {
            blocked.Add(pid);
            blocked.UnionWith(Ancestors(pid));
        }

        var roots = names.Where(n => !excluded.Contains(n, StringComparer.OrdinalIgnoreCase))
                         .SelectMany(n => Roots(n, all))
                         .Where(pid => !blocked.Contains(pid))
                         .ToHashSet();
        return roots.Where(pid => !Ancestors(pid).Any(roots.Contains)).ToList();
    }
}
