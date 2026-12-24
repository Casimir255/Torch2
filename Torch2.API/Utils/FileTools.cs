using System;
using System.IO;

namespace Torch2.API.Utils
{
    public static class FileTools
    {
        /// <summary>Writes a file in one step, so a crash or a full disk never leaves half of it.</summary>
        public static void WriteInOneStep(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            var temporary = file + ".tmp";
            File.WriteAllText(temporary, text);
            MoveOver(temporary, file);
        }

        /// <summary>Puts a finished file in the place of another one, which keeps the rights that the old one had.</summary>
        public static void MoveOver(string temporary, string file)
        {
            if (File.Exists(file))
                File.Replace(temporary, file, null);
            else
                File.Move(temporary, file);
        }

        /// <param name="skip">The name of a folder directly in the source that is left out.</param>
        public static void CopyFolder(string source, string destination, string? skip = null)
        {
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
            foreach (var folder in Directory.GetDirectories(source))
            {
                if (!string.Equals(Path.GetFileName(folder), skip, StringComparison.OrdinalIgnoreCase))
                    CopyFolder(folder, Path.Combine(destination, Path.GetFileName(folder)));
            }
        }
    }
}
