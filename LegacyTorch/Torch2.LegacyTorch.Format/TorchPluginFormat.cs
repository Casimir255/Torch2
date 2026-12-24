using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Torch2.API.Games;
using Torch2.API.Plugins;

namespace Torch2.LegacyTorch
{
    /// <summary>Reads the manifest.xml of plugins that were made for the old Torch.</summary>
    public sealed class TorchPluginFormat : IPluginFormat
    {
        private const string ManifestFile = "manifest.xml";

        public string Id => "torch";

        public PluginManifest? Read(IReadOnlyCollection<string> files, Func<string, Stream> open)
        {
            // Torch takes it from any folder in the zip.
            var file = files.Where(f => Path.GetFileName(f).Equals(ManifestFile, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Length).FirstOrDefault();
            if (file == null)
                return null;

            XElement root;
            try
            {
                using var stream = open(file);
                using var reader = XmlReader.Create(stream);
                root = XElement.Load(reader);
            }
            catch (XmlException ex)
            {
                throw new GameOperationException($"The plugin's {ManifestFile} can't be read: {ex.Message}");
            }

            if (root.Name.LocalName != "PluginManifest")
                return null;
            if (!Guid.TryParse(Text(root, "Guid"), out var guid) || guid == Guid.Empty)
                throw new GameOperationException($"The plugin's {ManifestFile} has no valid Guid.");

            return new PluginManifest
            {
                Id = ToId(guid),
                Name = Text(root, "Name"),
                Version = ToVersion(Text(root, "Version")) ?? "0.0",
                Description = "Made for the old Torch.",
                Dependencies = root.Elements("Dependencies").Elements()
                    .Select(d => (IsValid: Guid.TryParse(Text(d, "Plugin"), out var id), Id: id, MinVersion: ToVersion(Text(d, "MinVersion")) ?? ""))
                    .Where(d => d.IsValid)
                    .Select(d => new PluginDependency { Id = ToId(d.Id), MinVersion = d.MinVersion })
                    .ToList()
            };
        }

        private static string ToId(Guid guid) => $"torch-{guid:D}";

        private static string Text(XElement parent, string name) => parent.Element(name)?.Value.Trim() ?? "";

        // Torch also finds the numbers in texts such as "v1.7.5-4-g1a2b3c4".
        private static string? ToVersion(string text)
        {
            var match = Regex.Match(text, @"\d{1,9}(\.\d{1,9}){0,3}");
            return !match.Success ? null : match.Value.Contains(".") ? match.Value : match.Value + ".0";
        }
    }
}
