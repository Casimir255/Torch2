using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using IgniteAPI.Games;

namespace IgniteAPI.Models.SE1
{
    /// <summary>
    /// The mods chosen for a server's worlds. The manager writes the choice and IgniteSE1 puts it into the world
    /// before the game loads it. It isn't kept in the world's folder, because the game deletes files it doesn't know
    /// from there whenever it saves.
    /// </summary>
    public class SE1WorldMods
    {
        private const string LegacyFile = ".modlist";

        private readonly SE1ServerFolder _server;

        public SE1WorldMods(SE1ServerFolder server) => _server = server;

        private string ChoiceFile(string world) => Path.Combine(_server.Root, "WorldMods", world + ".json");

        /// <summary>Holds the revision that is already in the world. Only IgniteSE1 writes it, so neither side undoes the other.</summary>
        private string AppliedFile(string world) => Path.Combine(_server.Root, "WorldMods", world + ".applied");

        private string WorldFolder(string world) => Path.Combine(_server.Worlds, world);

        public WorldMods Read(string world)
        {
            var choice = ReadChoice(world);
            return new WorldMods
            {
                World = world,
                Exists = SE1ServerFolder.IsWorld(WorldFolder(world)),
                ModListId = choice?.ModListId,
                ModListName = choice?.ModListName ?? ReadLegacyLink(world),
                Chosen = choice?.Mods,
                IsPending = choice != null && !IsApplied(world, choice),
                Installed = ReadInstalled(world)
            };
        }

        public void Choose(ModSelection selection)
        {
            if (selection.Mods == null)
            {
                Forget(selection.World);
                return;
            }

            foreach (var mod in selection.Mods)
            {
                if (ServiceName(mod.Source) == null || !ulong.TryParse(mod.Id, out var id) || id == 0)
                    throw new GameOperationException($"Space Engineers can't load the mod '{(mod.Name.Length > 0 ? mod.Name : mod.Id)}'. Its ID has to be a number from the Steam Workshop or mod.io.");
            }

            var choice = new Choice
            {
                ModListId = selection.ModListId,
                ModListName = selection.ModListName,
                Mods = selection.Mods,
                Revision = Guid.NewGuid().ToString("N")
            };
            Write(ChoiceFile(selection.World), JsonSerializer.Serialize(choice, new JsonSerializerOptions { WriteIndented = true }));
        }

        /// <summary>Forgets what was chosen for a world. The mods in the world stay.</summary>
        public void Forget(string world)
        {
            foreach (var file in new[] { LegacyPath(world), ChoiceFile(world), AppliedFile(world) }.Where(File.Exists))
                File.Delete(file);
        }

        /// <summary>
        /// Puts the chosen mods into the world, once for every choice. Mods that change in the world afterwards, for
        /// example because a backup was restored, are left alone. The game must not have the world open.
        /// </summary>
        /// <returns>The number of mods the world now has, or null when nothing was waiting.</returns>
        public int? Apply(string world)
        {
            var choice = ReadChoice(world);
            if (choice == null || IsApplied(world, choice))
                return null;

            var file = SettingsFile(world);
            var document = Load(file);
            var mods = new XElement("Mods", choice.Mods.Select(ToXml));
            var existing = document.Root!.Element("Mods");
            if (existing != null)
                existing.ReplaceWith(mods);
            else
                document.Root.Add(mods);

            var temporary = file + ".tmp";
            document.Save(temporary);
            File.Replace(temporary, file, null);
            Write(AppliedFile(world), choice.Revision);
            return choice.Mods.Count;
        }

        private Choice? ReadChoice(string world)
        {
            var file = ChoiceFile(world);
            return File.Exists(file) ? JsonSerializer.Deserialize<Choice>(File.ReadAllText(file)) : null;
        }

        private bool IsApplied(string world, Choice choice)
        {
            var file = AppliedFile(world);
            return File.Exists(file) && File.ReadAllText(file) == choice.Revision;
        }

        private string LegacyPath(string world) => Path.Combine(WorldFolder(world), LegacyFile);

        /// <summary>Older versions only wrote down the name of a list, and never gave its mods to the game.</summary>
        private string ReadLegacyLink(string world)
        {
            try
            {
                var file = LegacyPath(world);
                return File.Exists(file) ? JsonSerializer.Deserialize<LegacyLink>(File.ReadAllText(file))?.ModListName ?? "" : "";
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                return "";
            }
        }

        private List<ModReference>? ReadInstalled(string world)
        {
            if (!SE1ServerFolder.IsWorld(WorldFolder(world)))
                return new List<ModReference>();

            try
            {
                return (Load(SettingsFile(world)).Root!.Element("Mods")?.Elements("ModItem") ?? Enumerable.Empty<XElement>())
                    .Where(m => (string?)m.Element("IsDependency") != "true")
                    .Select(FromXml)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                return null; // The game may be saving at this moment.
            }
        }

        /// <summary>What the game reads the mods from. The configuration wins from the checkpoint when a world has both.</summary>
        private string SettingsFile(string world)
        {
            var configuration = Path.Combine(WorldFolder(world), "Sandbox_config.sbc");
            return File.Exists(configuration) ? configuration : Path.Combine(WorldFolder(world), "Sandbox.sbc");
        }

        private static XDocument Load(string file)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var isCompressed = stream.ReadByte() == 0x1f && stream.ReadByte() == 0x8b;
            stream.Position = 0;
            if (!isCompressed)
                return XDocument.Load(stream);

            using var unpacked = new GZipStream(stream, CompressionMode.Decompress);
            return XDocument.Load(unpacked);
        }

        private static XElement ToXml(ModReference mod) => new XElement("ModItem",
            new XAttribute("FriendlyName", Clean(mod.Name)),
            new XElement("Name", mod.Id + ".sbm"),
            new XElement("PublishedFileId", mod.Id),
            new XElement("PublishedServiceName", ServiceName(mod.Source)),
            new XElement("IsDependency", false));

        private static ModReference FromXml(XElement mod)
        {
            var id = (string?)mod.Element("PublishedFileId") ?? "0";
            return new ModReference
            {
                Id = id != "0" ? id : (string?)mod.Element("Name") ?? "",
                Source = (string?)mod.Element("PublishedServiceName") == "mod.io" ? ModSources.ModIO : ModSources.SteamWorkshop,
                Name = (string?)mod.Attribute("FriendlyName") ?? ""
            };
        }

        // Titles come from the workshop and can hold characters that XML doesn't allow.
        private static string Clean(string text) => new string(text.Where(c => XmlConvert.IsXmlChar(c)).ToArray());

        private static string? ServiceName(string source) => source switch
        {
            ModSources.SteamWorkshop => "Steam",
            ModSources.ModIO => "mod.io",
            _ => null
        };

        private static void Write(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temporary = file + ".tmp";
            File.WriteAllText(temporary, text);
            if (File.Exists(file))
                File.Replace(temporary, file, null);
            else
                File.Move(temporary, file);
        }

        private class Choice
        {
            public int? ModListId { get; set; }
            public string ModListName { get; set; } = "";
            public List<ModReference> Mods { get; set; } = new List<ModReference>();
            public string Revision { get; set; } = "";
        }

        private class LegacyLink
        {
            public string? ModListName { get; set; }
        }
    }
}
