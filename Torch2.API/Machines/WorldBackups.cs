using System;
using System.Collections.Generic;
using System.Linq;

namespace Torch2.API.Machines
{
    public enum BackupReason
    {
        Scheduled,
        Manual,
        BeforeUpdate,
        BeforeModChange,
        BeforeRestore,
        BeforeDelete
    }

    /// <summary>How far back the scheduled backups go.</summary>
    public enum BackupHistory
    {
        Light,
        Normal,
        Long
    }

    public class WorldBackup
    {
        public string Id { get; set; } = "";
        public string World { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public BackupReason Reason { get; set; }
        public long SizeBytes { get; set; }

        /// <summary>Never removed automatically.</summary>
        public bool Kept { get; set; }

        public string? GameVersion { get; set; }

        /// <summary>It also has files that belong to the whole server, such as the settings of its plugins.</summary>
        public bool HasServerFiles { get; set; }

        /// <summary>The backup it was made for, when it was made before a restore.</summary>
        public DateTime? RestoringUtc { get; set; }
    }

    public class BackupOptions
    {
        public BackupHistory History { get; set; } = BackupHistory.Normal;

        /// <summary>Minutes between backups while the server runs. Zero makes none by itself.</summary>
        public int IntervalMinutes { get; set; } = 60;

        public int MaxGigabytes { get; set; } = 10;
        public bool BeforeUpdates { get; set; } = true;
        public bool BeforeModChanges { get; set; } = true;

        /// <summary>A folder on the server's machine that gets a copy of every backup, or empty for none.</summary>
        public string SecondFolder { get; set; } = "";

        /// <summary>Set when somebody changes only the other options. The second folder then stays what it is, whatever is sent for it.</summary>
        public bool KeepSecondFolder { get; set; }

        public static int UsualInterval(BackupHistory history) => history == BackupHistory.Light ? 180 : 60;
    }

    /// <summary>Everything the website shows about a server's backups.</summary>
    public class BackupStatus
    {
        /// <summary>The world the server runs, or will run when it starts.</summary>
        public string World { get; set; } = "";

        public BackupOptions Options { get; set; } = new();

        /// <summary>Newest first.</summary>
        public List<WorldBackup> Backups { get; set; } = new();

        public DateTime? NextUtc { get; set; }

        /// <summary>What is happening right now, or null.</summary>
        public string? Activity { get; set; }

        /// <summary>Why the last backup or restore didn't work, until one does.</summary>
        public string? Problem { get; set; }

        public DateTime? ProblemUtc { get; set; }

        /// <summary>Why the backups couldn't be copied to the second folder, until that works.</summary>
        public string? CopyProblem { get; set; }

        /// <summary>The last restore, until it is dismissed or can't be undone any more.</summary>
        public RestoreRecord? LastRestore { get; set; }

        /// <summary>Where the backups are on the machine.</summary>
        public string Folder { get; set; } = "";

        public long TotalBytes => Backups.Sum(b => b.SizeBytes);
    }

    public class RestoreRecord
    {
        public string World { get; set; } = "";

        /// <summary>The moment the world went back to.</summary>
        public DateTime ToUtc { get; set; }

        /// <summary>The backup of how the world was just before, or empty when the world didn't exist then.</summary>
        public string UndoId { get; set; } = "";

        /// <summary>True when the server's settings went back too, so undoing it brings those back as well.</summary>
        public bool WithSettings { get; set; }

        /// <summary>True when the files of the whole server went back too.</summary>
        public bool WithServerFiles { get; set; }
    }

    public class BackupRequest
    {
        public string BackupId { get; set; } = "";

        /// <summary>For a restore: also bring back the server's settings.</summary>
        public bool WithSettings { get; set; }

        /// <summary>For a restore: also bring back the files that belong to the whole server.</summary>
        public bool WithServerFiles { get; set; }

        /// <summary>For <see cref="MachineOperations.KeepBackup"/>.</summary>
        public bool Keep { get; set; }
    }

    /// <summary>For <see cref="MachineOperations.ReadBackup"/>.</summary>
    public class BackupPartRequest
    {
        public string BackupId { get; set; } = "";
        public long Offset { get; set; }
    }

    public class DeleteServerRequest
    {
        public bool DeleteBackups { get; set; }
    }
}
