using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using Torch2.API.Utils;

namespace Torch2.API.Models.SE1
{
    /// <summary>The file from which the game reads a world's mods and settings.</summary>
    internal static class SE1WorldFile
    {
        /// <summary>The configuration wins from the checkpoint when a world has both.</summary>
        public static string Find(string worldFolder)
        {
            var configuration = Path.Combine(worldFolder, "Sandbox_config.sbc");
            return File.Exists(configuration) ? configuration : Path.Combine(worldFolder, "Sandbox.sbc");
        }

        public static XDocument Load(string file)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Load(stream);
        }

        /// <summary>The stream must be able to go back to its start.</summary>
        public static XDocument Load(Stream stream)
        {
            var isCompressed = stream.ReadByte() == 0x1f && stream.ReadByte() == 0x8b;
            stream.Position = 0;
            if (!isCompressed)
                return XDocument.Load(stream);

            using var unpacked = new GZipStream(stream, CompressionMode.Decompress);
            return XDocument.Load(unpacked);
        }

        public static void Save(XDocument document, string file)
        {
            var temporary = file + ".tmp";
            document.Save(temporary);
            FileTools.MoveOver(temporary, file);
        }
    }
}
