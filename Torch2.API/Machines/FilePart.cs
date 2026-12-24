using System;
using System.IO;

namespace Torch2.API.Machines
{
    /// <summary>One piece of a file. Files can be far bigger than a message may be.</summary>
    public class FilePart
    {
        public const int MaxSize = 1024 * 1024;

        public byte[] Data { get; set; } = Array.Empty<byte>();

        /// <summary>The size of the whole file right now.</summary>
        public long Size { get; set; }

        /// <summary>Reads the piece that starts at the offset, or returns null when the file is gone.</summary>
        public static FilePart? Read(FileInfo source, long offset)
        {
            if (offset < 0)
                return null;

            try
            {
                using var file = Open(source);
                var data = new byte[Math.Max(0, Math.Min(MaxSize, file.Length - offset))];
                file.Position = offset;
                var read = 0;
                for (int count; read < data.Length && (count = file.Read(data, read, data.Length - read)) > 0;)
                    read += count;
                Array.Resize(ref data, read);
                return new FilePart { Data = data, Size = file.Length };
            }
            catch (FileNotFoundException)
            {
                return null; // Old files are deleted at any time.
            }
        }

        /// <summary>Lets others write to the file and delete it meanwhile.</summary>
        internal static FileStream Open(FileInfo file) =>
            new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
}
