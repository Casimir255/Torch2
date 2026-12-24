using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Torch2.API.Machines
{
    public class LogFileInfo
    {
        public string Name { get; set; } = "";
        public long Size { get; set; }
        public DateTime ChangedUtc { get; set; }
    }

    /// <summary>For <see cref="MachineOperations.ReadLogFile"/>.</summary>
    public class LogFileRequest
    {
        public string Name { get; set; } = "";
        public long Offset { get; set; }
    }

    /// <summary>Reads the log files in one folder, and nothing else.</summary>
    public static class LogFolder
    {
        /// <summary>The log files, newest first.</summary>
        public static List<LogFileInfo> List(string folder) =>
            Files(folder)
                .Select(file => new LogFileInfo { Name = file.Name, Size = SizeOf(file), ChangedUtc = file.LastWriteTimeUtc })
                .OrderByDescending(file => file.ChangedUtc)
                .ToList();

        /// <summary>Reads the next piece of a file, or returns null when the folder has no log file with that name.</summary>
        public static FilePart? Read(string folder, string name, long offset) =>
            // Looked up in the folder instead of made into a path, so no name can lead outside of it.
            Files(folder).FirstOrDefault(f => f.Name == name) is { } found ? FilePart.Read(found, offset) : null;

        /// <summary>Windows lists an old size for a file that a program still writes to, so this asks the file itself.</summary>
        private static long SizeOf(FileInfo file)
        {
            try
            {
                using var open = FilePart.Open(file);
                return open.Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return file.Exists ? file.Length : 0;
            }
        }

        private static IEnumerable<FileInfo> Files(string folder)
        {
            var directory = new DirectoryInfo(folder);

            // A link could point at any file of the machine.
            return directory.Exists
                ? directory.GetFiles("*.log").Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0)
                : Enumerable.Empty<FileInfo>();
        }
    }
}
