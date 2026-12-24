using System;
using System.Collections.Generic;

namespace Torch2.API.Machines
{
    /// <summary>A place people often look for, such as the settings of the mods.</summary>
    public class FileShortcut
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
    }

    /// <summary>A file or folder in a server's data folder. An empty path is the data folder itself.</summary>
    public class FileRequest
    {
        public string Path { get; set; } = "";

        /// <summary>For <see cref="MachineOperations.ReadFile"/>.</summary>
        public long Offset { get; set; }
    }

    public class FolderListing
    {
        public string Path { get; set; } = "";
        public List<FileEntry> Entries { get; set; } = new();

        /// <summary>Only the ones that exist.</summary>
        public List<FileShortcut> Shortcuts { get; set; } = new();

        /// <summary>True while the server is on, so its programs may use the files.</summary>
        public bool IsServerOn { get; set; }

        /// <summary>Why nothing can be added here, or null.</summary>
        public string? Locked { get; set; }
    }

    public class FileEntry
    {
        public string Name { get; set; } = "";
        public bool IsFolder { get; set; }
        public long Size { get; set; }
        public DateTime ModifiedUtc { get; set; }

        /// <summary>The mod or plugin it belongs to, when that is known.</summary>
        public string? Label { get; set; }

        /// <summary>Why it can't be changed now, or null.</summary>
        public string? Locked { get; set; }

        /// <summary>Renaming or deleting it would break something.</summary>
        public bool IsFixed { get; set; }

        /// <summary>A new version of it waits for the server's next start.</summary>
        public bool IsWaiting { get; set; }
    }

    public class FileText
    {
        /// <summary>Bigger files can only be downloaded.</summary>
        public const int MaxBytes = 1024 * 1024;

        public string Path { get; set; } = "";
        public string Text { get; set; } = "";

        /// <summary>Stands for this exact content, so saving notices when someone else changed it.</summary>
        public string Stamp { get; set; } = "";

        public string? Label { get; set; }

        /// <summary>Why the text can't be shown, or null.</summary>
        public string? Problem { get; set; }

        /// <summary>Why it can't be changed now, or null.</summary>
        public string? Locked { get; set; }

        /// <summary>This is the version that waits for the next start, and not the one in use.</summary>
        public bool IsWaiting { get; set; }

        public bool IsServerOn { get; set; }
    }

    /// <summary>A change to a server's files, with who made it. The website fills in the user.</summary>
    public class FileChangeRequest
    {
        public string Path { get; set; } = "";
        public string? User { get; set; }

        /// <summary>Keeps the change until the server starts again, when nothing overwrites it.</summary>
        public bool AtNextStart { get; set; }
    }

    public class SaveFileRequest : FileChangeRequest
    {
        public string Text { get; set; } = "";

        /// <summary>From <see cref="FileText.Stamp"/>, or null to save whatever the file has now.</summary>
        public string? Stamp { get; set; }
    }

    public class SaveFileResult
    {
        /// <summary>Nothing was saved, because the file changed after it was opened.</summary>
        public bool IsConflict { get; set; }

        public string Stamp { get; set; } = "";
        public bool IsWaiting { get; set; }
    }

    /// <summary>A piece of a file that is sent to the machine. It isn't used until <see cref="PlaceFileRequest"/>.</summary>
    public class UploadPart
    {
        /// <summary>Empty for the first piece. The answer has the id for the next ones.</summary>
        public string UploadId { get; set; } = "";

        /// <summary>Where the file will go, so a place that isn't allowed is refused before everything is sent.</summary>
        public string Path { get; set; } = "";

        public byte[] Data { get; set; } = Array.Empty<byte>();
    }

    public class PlaceFileRequest : FileChangeRequest
    {
        public const long MaxBytes = 500L * 1024 * 1024;

        public string UploadId { get; set; } = "";

        /// <summary>The size of the whole file, to notice a missing piece.</summary>
        public long Size { get; set; }

        /// <summary>Replaces a file that is already there.</summary>
        public bool Replace { get; set; }
    }

    public class RenameFileRequest : FileChangeRequest
    {
        public string NewName { get; set; } = "";
    }

    public enum FileChangeKind
    {
        Changed,
        Added,
        Renamed,
        Deleted
    }

    /// <summary>A change that can be undone.</summary>
    public class FileChange
    {
        public string Id { get; set; } = "";
        public string Path { get; set; } = "";
        public FileChangeKind Kind { get; set; }
        public bool IsFolder { get; set; }

        /// <summary>The name it had, for a renamed file.</summary>
        public string? OldName { get; set; }

        public DateTime AtUtc { get; set; }
        public string? User { get; set; }

        /// <summary>The size of what was kept.</summary>
        public long Size { get; set; }
    }

    public class UndoFileRequest
    {
        public string Id { get; set; } = "";
        public string? User { get; set; }
    }
}
