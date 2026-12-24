using System;
using System.Collections.Generic;

namespace Torch2.API.Machines
{
    /// <summary>What a server or a whole machine used at one moment, or on average over a short time.</summary>
    public class PerformancePoint
    {
        public DateTime TimeUtc { get; set; }

        /// <summary>Percent of all the processor's cores together. Null while a server is off.</summary>
        public double? Cpu { get; set; }

        /// <summary>The highest moment in this time.</summary>
        public double? CpuPeak { get; set; }

        /// <summary>Bytes of physical memory.</summary>
        public long? Memory { get; set; }
        public long? MemoryPeak { get; set; }

        /// <summary>Bytes on the disk: a server's own files, or everything on the machine's drive.</summary>
        public long? Disk { get; set; }

        /// <summary>Only for games that report it.</summary>
        public double? SimSpeed { get; set; }
        public double? SimSpeedLow { get; set; }
    }

    public class FolderSize
    {
        public string Name { get; set; } = "";
        public long Bytes { get; set; }

        /// <summary>What is in it, largest first. Only for the folder with the worlds.</summary>
        public List<FolderSize>? Parts { get; set; }
    }

    /// <summary>The files that belong to one server only. Measured once in a while, because that takes long.</summary>
    public class ServerDiskUse
    {
        public DateTime MeasuredUtc { get; set; }

        /// <summary>The server's own folder, by what is in it. Largest first.</summary>
        public List<FolderSize> Folders { get; set; } = new();

        /// <summary>The server's backups on this machine.</summary>
        public long Backups { get; set; }

        public long Total { get; set; }
    }

    public class ServerPerformance
    {
        public string ServerId { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsOn { get; set; }
        public PerformancePoint Now { get; set; } = new();

        /// <summary>Over the time that was asked for, without the times the server was off.</summary>
        public PerformancePoint Average { get; set; } = new();

        /// <summary>The part of the memory that the game's C# code uses, with mods and plugins. Only for games that report it.</summary>
        public long? ManagedMemory { get; set; }

        /// <summary>Null until it is measured for the first time.</summary>
        public ServerDiskUse? Disk { get; set; }
    }

    public class PerformanceRequest
    {
        /// <summary>How far to look back.</summary>
        public int Minutes { get; set; } = 60;
    }

    /// <summary>The answer to <see cref="MachineOperations.GetPerformance"/>.</summary>
    public class PerformanceReport
    {
        public DateTime FromUtc { get; set; }
        public DateTime ToUtc { get; set; }

        public int Cores { get; set; }
        public long TotalMemory { get; set; }

        /// <summary>The drive that holds the manager's data.</summary>
        public long TotalDisk { get; set; }
        public long FreeDisk { get; set; }

        /// <summary>The whole machine, with the programs that aren't servers.</summary>
        public PerformancePoint Now { get; set; } = new();

        /// <summary>Of the server that was asked about, or of the machine when none was. Oldest first.</summary>
        public List<PerformancePoint> History { get; set; } = new();

        public List<ServerPerformance> Servers { get; set; } = new();

        /// <summary>Files that all servers of the machine use together. Empty until they are measured.</summary>
        public List<FolderSize> Shared { get; set; } = new();
    }
}
