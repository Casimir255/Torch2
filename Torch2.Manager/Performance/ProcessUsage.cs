using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Torch2.Manager.Performance;

/// <summary>Measures a server's process, together with the processes it started itself.</summary>
public sealed class ProcessUsage
{
    private Dictionary<int, (DateTime Started, TimeSpan Cpu)> _before = [];
    private int _rootBefore;
    private long _measuredAt;
    private DateTime _measuredUtc;

    /// <param name="children">From <see cref="Children"/>.</param>
    /// <returns>The percent of all cores since the last measurement, which the first one doesn't have, and the memory.</returns>
    public (double? Cpu, long? Memory) Measure(int processId, ILookup<int, int> children, int cores)
    {
        var now = new Dictionary<int, (DateTime Started, TimeSpan Cpu)>();
        long memory = 0;
        Collect(processId, DateTime.MinValue);
        var isFirst = _rootBefore != processId || !_before.ContainsKey(processId);
        var elapsed = Stopwatch.GetElapsedTime(_measuredAt);

        // A process that is new since the last time did all its work since then.
        var used = now.Sum(p =>
            _before.TryGetValue(p.Key, out var before) && before.Started == p.Value.Started ? (p.Value.Cpu - before.Cpu).TotalSeconds
            : p.Value.Started >= _measuredUtc ? p.Value.Cpu.TotalSeconds
            : 0);

        (_before, _rootBefore, _measuredAt, _measuredUtc) = (now, processId, Stopwatch.GetTimestamp(), DateTime.UtcNow);
        if (!now.ContainsKey(processId))
            return (null, null);
        return (isFirst ? null : Math.Clamp(100 * used / (elapsed.TotalSeconds * cores), 0, 100), memory);

        void Collect(int id, DateTime parentStarted)
        {
            if (now.ContainsKey(id))
                return;

            try
            {
                using var process = Process.GetProcessById(id);
                var started = process.StartTime.ToUniversalTime();

                // Ids are reused, so an older process only looks like a child.
                if (started + TimeSpan.FromSeconds(1) < parentStarted)
                    return;

                now[id] = (started, process.TotalProcessorTime);
                memory += process.WorkingSet64;
                foreach (var child in children[id])
                    Collect(child, started);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // It ended just now, or it runs as another user.
            }
        }
    }

    /// <summary>The processes that each process started.</summary>
    public static ILookup<int, int> Children() =>
        (OperatingSystem.IsWindows() ? ReadWindows() : OperatingSystem.IsLinux() ? ReadLinux() : []).ToLookup(p => p.Parent, p => p.Id);

    private static List<(int Id, int Parent)> ReadLinux()
    {
        var all = new List<(int, int)>();
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(folder), out var id))
                continue;

            try
            {
                all.Add((id, ParseParent(File.ReadAllText(Path.Combine(folder, "stat")))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It ended just now.
            }
        }

        return all;
    }

    /// <summary>The program's name is in brackets, and can have spaces and brackets itself.</summary>
    internal static int ParseParent(string stat) => int.Parse(stat[(stat.LastIndexOf(')') + 2)..].Split(' ')[1]);

    private static List<(int Id, int Parent)> ReadWindows()
    {
        const uint processes = 2;
        var all = new List<(int, int)>();
        var snapshot = CreateToolhelp32Snapshot(processes, 0);
        if (snapshot == -1)
            return all;

        try
        {
            var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                all.Add(((int)entry.Id, (int)entry.Parent));
        }
        finally
        {
            CloseHandle(snapshot);
        }

        return all;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(nint snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(nint snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint Id;
        public nuint DefaultHeap;
        public uint Module;
        public uint Threads;
        public uint Parent;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }
}
