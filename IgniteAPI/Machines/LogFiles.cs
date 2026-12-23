using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IgniteAPI.Machines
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

    /// <summary>One piece of a log file. Files can be far bigger than a message may be.</summary>
    public class LogFilePart
    {
        public byte[] Data { get; set; } = Array.Empty<byte>();

        /// <summary>The size of the whole file right now.</summary>
        public long Size { get; set; }
    }

    /// <summary>Reads the log files in one folder, and nothing else.</summary>
    public static class LogFolder
    {
        public const int PartSize = 1024 * 1024;

        /// <summary>The log files, newest first.</summary>
        public static List<LogFileInfo> List(string folder) =>
            Files(folder)
                .Select(file => new LogFileInfo { Name = file.Name, Size = SizeOf(file), ChangedUtc = file.LastWriteTimeUtc })
                .OrderByDescending(file => file.ChangedUtc)
                .ToList();

        /// <summary>Reads the next piece of a file, or returns null when the folder has no log file with that name.</summary>
        public static LogFilePart? Read(string folder, string name, long offset)
        {
            // Looked up in the folder instead of made into a path, so no name can lead outside of it.
            if (Files(folder).FirstOrDefault(f => f.Name == name) is not { } found || offset < 0)
                return null;

            try
            {
                // The server still writes to its newest files.
                using var file = Open(found);
                var data = new byte[Math.Max(0, Math.Min(PartSize, file.Length - offset))];
                file.Position = offset;
                var read = 0;
                for (int count; read < data.Length && (count = file.Read(data, read, data.Length - read)) > 0;)
                    read += count;
                Array.Resize(ref data, read);
                return new LogFilePart { Data = data, Size = file.Length };
            }
            catch (FileNotFoundException)
            {
                return null; // Old files are deleted at any time.
            }
        }

        private static FileStream Open(FileInfo file) =>
            new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        /// <summary>Windows lists an old size for a file that a program still writes to, so this asks the file itself.</summary>
        private static long SizeOf(FileInfo file)
        {
            try
            {
                using var open = Open(file);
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
