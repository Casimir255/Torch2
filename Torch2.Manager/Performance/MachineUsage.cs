using System.Runtime.InteropServices;

namespace Torch2.Manager.Performance;

/// <summary>What the whole computer uses. The times only mean something compared with an earlier measurement.</summary>
public sealed record MachineUsage(int Cores, long BusyTime, long TotalTime, long UsedMemory, long TotalMemory)
{
    /// <summary>Null on systems that the manager can't measure.</summary>
    public static MachineUsage? Read() => OperatingSystem.IsWindows() ? ReadWindows() : OperatingSystem.IsLinux() ? ReadLinux() : null;

    /// <summary>Percent of all cores together since an earlier measurement.</summary>
    public double? CpuSince(MachineUsage? earlier) =>
        earlier != null && TotalTime > earlier.TotalTime
            ? Math.Clamp(100.0 * (BusyTime - earlier.BusyTime) / (TotalTime - earlier.TotalTime), 0, 100)
            : null;

    private static MachineUsage? ReadWindows()
    {
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GetSystemTimes(out var idle, out var kernel, out var user) || !GlobalMemoryStatusEx(ref memory))
            return null;

        // The kernel's time includes the idle time.
        return new(Environment.ProcessorCount, kernel + user - idle, kernel + user,
            (long)(memory.TotalPhysical - memory.AvailablePhysical), (long)memory.TotalPhysical);
    }

    private static MachineUsage ReadLinux() => ParseLinux(File.ReadAllLines("/proc/stat"), File.ReadAllLines("/proc/meminfo"));

    internal static MachineUsage ParseLinux(string[] stat, string[] meminfo)
    {
        // user, nice, system, idle, iowait, irq, softirq, steal. The guest times after those are part of user already.
        var times = stat[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(long.Parse).ToArray();
        var cores = stat.Count(line => line.StartsWith("cpu") && char.IsDigit(line[3]));
        long Memory(string name) => 1024 * long.Parse(meminfo.First(l => l.StartsWith(name + ":")).Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);

        var total = Memory("MemTotal");
        return new(cores, times.Sum() - times[3] - times[4], times.Sum(), total - Memory("MemAvailable"), total);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
}
