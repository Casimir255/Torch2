namespace Torch2.API.Machines
{
    /// <summary>
    /// What the website can change about a machine. Its folders and its link to the website are left out, because a
    /// wrong value there would cut the machine off or hide its servers.
    /// </summary>
    public class MachineSettings
    {
        /// <summary>Empty uses the computer's name.</summary>
        public string Name { get; set; } = "";

        /// <summary>The name an empty <see cref="Name"/> stands for. Only sent to the website.</summary>
        public string ComputerName { get; set; } = "";

        /// <summary>True when an environment variable sets the name, so it can't be changed here. Only sent to the website.</summary>
        public bool IsNameFixed { get; set; }

        public bool KeepServersRunning { get; set; }

        /// <summary>How long a server may take to save and stop before it is ended. Zero waits as long as it takes.</summary>
        public int StopTimeoutSeconds { get; set; } = 120;

        /// <summary>Warn when less than this is free on the drive with the servers. Zero never warns.</summary>
        public int LowDiskGigabytes { get; set; } = 10;
    }

    /// <summary>Sent by the manager when something about the machine itself changed.</summary>
    public class MachineReport
    {
        public string MachineName { get; set; } = "";

        /// <summary>Free bytes on the drive with the servers when that is too little, otherwise null.</summary>
        public long? LowDiskFree { get; set; }
    }
}
