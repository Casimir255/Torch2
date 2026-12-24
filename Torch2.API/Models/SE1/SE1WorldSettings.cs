using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Torch2.API.Games;
using Torch2.API.Utils;

namespace Torch2.API.Models.SE1
{
    /// <summary>One of the game's world settings, as Torch2.SE1 found it in the game's own code.</summary>
    public class SE1WorldSetting
    {
        /// <summary>The key is the name the setting has in the world's file.</summary>
        public SettingField Field { get; set; } = new();

        /// <summary>For <see cref="SettingType.Flags"/>: the number behind each option. The file only holds their sum.</summary>
        public Dictionary<string, long> Flags { get; set; } = new();
    }

    /// <summary>
    /// The settings in the files of a server's worlds. The manager reads them and writes down what should change.
    /// Torch2.SE1 puts that into the world before the game loads it, because a running game writes its own settings
    /// back every time it saves. Settings that nobody changed are never touched, so nothing gets lost between versions
    /// of the game.
    /// </summary>
    public class SE1WorldSettings
    {
        /// <summary>Torch2.SE1 describes the settings of the game in a folder, and writes them to a file.</summary>
        public const string DescribeArgument = "--describe-world-settings";

        private readonly SE1ServerFolder _server;

        public SE1WorldSettings(SE1ServerFolder server) => _server = server;

        /// <summary>The changes that wait, as the XML of each setting.</summary>
        public string PendingFile(string world) => Path.Combine(_server.Root, "WorldSettings", world + ".json");

        /// <summary>The changes while they are put into the world. Still here means that was interrupted.</summary>
        public string ApplyingFile(string world) => PendingFile(world) + ".applying";

        public WorldSettings Read(string world, IReadOnlyList<SE1WorldSetting> settings)
        {
            var pending = ReadPending(world);
            var result = ToSettings(settings, ReadWithPending(world));
            result.World = world;
            result.Pending = settings.Select(s => s.Field.Key).Where(pending.ContainsKey).ToList();
            return result;
        }

        /// <summary>
        /// The settings in the game's own format, with the changes that still wait. It also has the settings that the
        /// installed version of the game doesn't know.
        /// </summary>
        public byte[] Export(string world)
        {
            using var stream = new MemoryStream();
            new XDocument(new XElement("MyObjectBuilder_WorldConfiguration", new XElement("Settings", ReadWithPending(world).Values))).Save(stream);
            return stream.ToArray();
        }

        /// <summary>Reads an exported file, or a Sandbox_config.sbc, Sandbox.sbc or SpaceEngineers-Dedicated.cfg.</summary>
        public static WorldSettings ReadFile(byte[] data, IReadOnlyList<SE1WorldSetting> settings)
        {
            XElement? found;
            try
            {
                using var stream = new MemoryStream(data);
                var root = SE1WorldFile.Load(stream).Root!;
                found = root.Element("Settings") ?? root.Element("SessionSettings");
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException)
            {
                found = null;
            }

            var result = ToSettings(settings, ByName(found?.Elements()));
            return result.Values.Count > 0 ? result : throw new GameOperationException(
                "There are no world settings in that file. Choose an exported file, or the game's Sandbox_config.sbc, Sandbox.sbc or SpaceEngineers-Dedicated.cfg.");
        }

        private static WorldSettings ToSettings(IReadOnlyList<SE1WorldSetting> settings, Dictionary<string, XElement> elements)
        {
            var result = new WorldSettings { Fields = settings.Select(s => s.Field).ToList() };
            foreach (var setting in settings)
            {
                if (elements.TryGetValue(setting.Field.Key, out var element) && FromXml(setting, element) is { } value)
                    result.Values[setting.Field.Key] = value;
            }

            return result;
        }

        /// <summary>Writes down what should change. The changes must have been checked.</summary>
        public void Change(string world, IReadOnlyList<SE1WorldSetting> settings, IReadOnlyDictionary<string, JsonElement> changes)
        {
            var elements = ReadWithPending(world);

            // Only what Torch2.SE1 hasn't taken over yet.
            var waiting = ReadChanges(PendingFile(world));
            foreach (var setting in settings.Where(s => changes.ContainsKey(s.Field.Key)))
            {
                elements.TryGetValue(setting.Field.Key, out var current);
                waiting[setting.Field.Key] = ToXml(setting, changes[setting.Field.Key], current);
            }

            WriteChanges(PendingFile(world), waiting);
        }

        /// <summary>Puts the changes that wait into the world. The game must not have the world open.</summary>
        /// <returns>The number of settings that changed.</returns>
        public int Apply(string world)
        {
            var changes = ReadPending(world);
            if (changes.Count == 0)
                return 0;

            // Moved aside first, so changes that arrive meanwhile aren't lost.
            var (pending, applying) = (PendingFile(world), ApplyingFile(world));
            if (!File.Exists(applying))
            {
                File.Move(pending, applying);
            }
            else if (File.Exists(pending))
            {
                WriteChanges(applying, changes);
                File.Delete(pending);
            }

            var file = SE1WorldFile.Find(WorldFolder(world));
            var document = SE1WorldFile.Load(file);
            var settings = document.Root!.Element("Settings");
            if (settings == null)
                document.Root.Add(settings = new XElement("Settings"));
            foreach (var change in changes)
            {
                if (settings.Element(change.Key) is { } existing)
                    existing.ReplaceWith(change.Value);
                else
                    settings.Add(change.Value);
            }

            SE1WorldFile.Save(document, file);
            File.Delete(applying);
            return changes.Count;
        }

        /// <summary>Forgets the changes that wait for a world.</summary>
        public void Forget(string world)
        {
            foreach (var file in new[] { PendingFile(world), ApplyingFile(world) }.Where(File.Exists))
                File.Delete(file);
        }

        private string WorldFolder(string world) => Path.Combine(_server.Worlds, world);

        private Dictionary<string, XElement> ReadWithPending(string world)
        {
            var elements = ReadElements(world);
            foreach (var change in ReadPending(world))
                elements[change.Key] = change.Value;
            return elements;
        }

        private static Dictionary<string, XElement> ByName(IEnumerable<XElement>? settings)
        {
            var elements = new Dictionary<string, XElement>();
            foreach (var element in settings ?? Enumerable.Empty<XElement>())
                elements[element.Name.LocalName] = element;
            return elements;
        }

        private Dictionary<string, XElement> ReadElements(string world)
        {
            try
            {
                return ByName(SE1WorldFile.Load(SE1WorldFile.Find(WorldFolder(world))).Root!.Element("Settings")?.Elements());
            }
            catch (Exception ex) when (ex is IOException or XmlException or UnauthorizedAccessException)
            {
                throw new GameOperationException($"The settings of '{world}' can't be read right now. The game may be saving, so try again in a moment. ({ex.Message})", ex);
            }
        }

        private Dictionary<string, XElement> ReadPending(string world)
        {
            var changes = ReadChanges(ApplyingFile(world));
            foreach (var change in ReadChanges(PendingFile(world)))
                changes[change.Key] = change.Value;
            return changes;
        }

        private static Dictionary<string, XElement> ReadChanges(string file) => File.Exists(file)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!.ToDictionary(c => c.Key, c => XElement.Parse(c.Value))
            : new Dictionary<string, XElement>();

        private static void WriteChanges(string file, Dictionary<string, XElement> changes) =>
            FileTools.WriteInOneStep(file, JsonSerializer.Serialize(
                changes.ToDictionary(c => c.Key, c => c.Value.ToString(SaveOptions.DisableFormatting)),
                new JsonSerializerOptions { WriteIndented = true }));

        private static JsonElement? FromXml(SE1WorldSetting setting, XElement element)
        {
            var text = element.Value.Trim();
            switch (setting.Field.Type)
            {
                case SettingType.Boolean:
                    return bool.TryParse(text, out var on) ? SettingValues.ToElement(on) : null;

                case SettingType.Integer or SettingType.Decimal:
                    return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? SettingValues.ToElement(number) : null;

                case SettingType.Flags:
                    return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var sum)
                        ? SettingValues.ToElement(setting.Field.Options.Where(o => (sum & setting.Flags[o]) != 0))
                        : null;

                case SettingType.NumberMap:
                    var map = new Dictionary<string, long>();
                    foreach (var item in element.Element("dictionary")?.Elements("item") ?? Enumerable.Empty<XElement>())
                    {
                        if ((string?)item.Element("Key") is { } key && long.TryParse((string?)item.Element("Value"), out var value))
                            map[key] = value;
                    }

                    return SettingValues.ToElement(map);

                default:
                    return SettingValues.ToElement(element.Value);
            }
        }

        private static XElement ToXml(SE1WorldSetting setting, JsonElement value, XElement? current)
        {
            object content = value.ValueKind switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => value.GetDecimal().ToString(CultureInfo.InvariantCulture),
                JsonValueKind.Array => Sum(setting, value, current).ToString(CultureInfo.InvariantCulture),
                JsonValueKind.Object => new XElement("dictionary", value.EnumerateObject().Select(item => new XElement("item",
                    new XElement("Key", item.Name), new XElement("Value", item.Value.GetInt64())))),
                _ => value.GetString() ?? ""
            };
            return new XElement(setting.Field.Key, content);
        }

        /// <summary>Flags that the game doesn't name stay the way they are.</summary>
        private static long Sum(SE1WorldSetting setting, JsonElement chosen, XElement? current)
        {
            long.TryParse(current?.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var before);
            var known = setting.Flags.Values.Aggregate(0L, (sum, flag) => sum | flag);
            return chosen.EnumerateArray().Aggregate(before & ~known, (sum, flag) => sum | setting.Flags[flag.GetString()!]);
        }
    }
}
