using System;
using System.IO;
using System.Threading;

namespace Torch2.API.Models.SE1
{
    /// <summary>Copies a world without the game's own old saves in it.</summary>
    public static class SE1WorldCopy
    {
        private const int Attempts = 5;

        // The game's own backups, and the folder it saves to before it replaces the world's files.
        private static readonly string[] LeftOut = { "Backup", ".new" };

        public static void Copy(string world, string destination)
        {
            Directory.CreateDirectory(destination);
            CopyFiles(world, destination);
            foreach (var folder in Directory.GetDirectories(world))
            {
                var name = Path.GetFileName(folder);
                if (Array.FindIndex(LeftOut, n => n.Equals(name, StringComparison.OrdinalIgnoreCase)) < 0)
                    CopyFolder(folder, Path.Combine(destination, name));
            }
        }

        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            CopyFiles(from, to);
            foreach (var folder in Directory.GetDirectories(from))
                CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
        }

        private static void CopyFiles(string from, string to)
        {
            foreach (var file in Directory.GetFiles(from))
                CopyFile(file, Path.Combine(to, Path.GetFileName(file)));
        }

        /// <summary>Mods can write their files at any moment, so a file that changed during its copy is copied again.</summary>
        public static void CopyFile(string from, string to)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var before = new FileInfo(from);
                    var (length, written) = (before.Length, before.LastWriteTimeUtc);
                    using (var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var target = new FileStream(to, FileMode.Create, FileAccess.Write))
                        source.CopyTo(target);

                    var after = new FileInfo(from);
                    if (after.Exists && after.Length == length && after.LastWriteTimeUtc == written)
                    {
                        File.SetLastWriteTimeUtc(to, written);
                        return;
                    }

                    if (attempt == Attempts)
                        throw new IOException($"{Path.GetFileName(from)} keeps changing.");
                }
                catch (FileNotFoundException) when (!File.Exists(from))
                {
                    File.Delete(to); // Deleted by a mod after the folder was listed.
                    return;
                }
                catch (IOException) when (attempt < Attempts)
                {
                }

                Thread.Sleep(200 * attempt);
            }
        }
    }
}
