using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Torch2.API.Games;
using Torch2.API.Imports;
using Torch2.API.Models.SE1;
using Torch2.API.Plugins;

namespace Torch2.LegacyTorch
{
    /// <summary>
    /// Reads the folder of a server that runs on the old Torch: Torch.cfg, the zips in Plugins, and the instance with the
    /// worlds and everybody's settings. Torch2's data folder is what Torch calls the instance, so most files keep their name.
    /// </summary>
    public sealed class TorchServerImporter : IServerImporter
    {
        private const string Program = "Torch.Server";
        private const string TorchFile = "Torch.cfg";
        private const string InstanceFolder = "Instance";

        // Torch adds this mod by itself when it is needed.
        private const string TorchMod = "3270275515";
        private const int MaxTextSize = 2 * 1024 * 1024;

        // In the instance, but not worth keeping: what is copied in another way, and what the game downloads or makes again.
        private static readonly HashSet<string> LeftOut = new(StringComparer.OrdinalIgnoreCase)
        {
            SE1ServerFolder.DedicatedFile, TorchFile, "Saves", "Storage", "Mods", "content", "downloads", "temp", "cache", "Logs", "ShaderCache", "ShaderCache2"
        };

        private static readonly string[] LeftOutTypes = { ".log", ".dmp", ".acf", ".tmp" };
        private static readonly string[] TextTypes = { ".cfg", ".config", ".ini", ".json", ".txt", ".xml", ".yaml", ".yml" };

        private readonly TorchPluginFormat _format = new();

        public ImporterInfo Info { get; } = new()
        {
            Id = "torch", Name = "Torch", FolderHint = "The one with Torch.Server.exe, or a folder with several of those"
        };

        public string GameId => "se1";

        public string AddOn => _format.Id;

        public IReadOnlyList<string> Find(string folder) =>
            IsTorch(folder) ? new[] { folder } : Directory.GetDirectories(folder).Where(IsTorch).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();

        private static bool IsTorch(string folder) =>
            File.Exists(Path.Combine(folder, TorchFile)) || File.Exists(Path.Combine(folder, Program + ".exe"));

        public ImportSource Read(string folder, CancellationToken ct)
        {
            var source = new ImportSource { Folder = folder };
            var torch = Load(Path.Combine(folder, TorchFile));
            source.DataFolder = FindInstance(folder, torch, source);
            source.DataPaths.Add(source.DataFolder);
            if (Path.IsPathRooted(Text(torch, "InstancePath")))
                source.DataPaths.Add(Text(torch, "InstancePath")); // Settings still have it after a move to another computer.
            if (!Directory.Exists(source.DataFolder))
                throw new GameOperationException($"There is no folder {source.DataFolder}, where this Torch keeps its worlds. If you copied Torch from another computer, copy its Instance folder too.");

            var game = Load(Path.Combine(source.DataFolder, SE1ServerFolder.DedicatedFile));
            source.Name = Text(game, "ServerName") is { Length: > 0 } name ? name
                : Text(torch, "InstanceName") is { Length: > 0 } instance && instance != InstanceFolder ? instance
                : Path.GetFileName(folder);
            source.Port = int.TryParse(Text(game, "ServerPort"), out var port) && port is > 0 and <= 65535 ? port : null;
            source.AutoStart = IsOn(torch, "Autostart");
            source.RestartOnCrash = IsOn(torch, "RestartOnCrash");

            ReadWorlds(source, game);
            ct.ThrowIfCancellationRequested();
            ReadFiles(source, ct);
            ReadPlugins(source, torch, ct);
            Describe(source, torch, game);
            return source;
        }

        /// <summary>The folder from Torch.cfg. After a move to another computer that path is wrong, and then it is the usual place.</summary>
        private static string FindInstance(string folder, XElement? torch, ImportSource source)
        {
            var usual = Path.Combine(folder, InstanceFolder);
            var path = Text(torch, "InstancePath");
            if (path.Length == 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || IsOnNetwork(path))
                return usual;

            var full = Path.GetFullPath(Path.Combine(folder, path));
            if (!Directory.Exists(full))
                return usual;
            if (!full.StartsWith(WithSlash(folder), StringComparison.OrdinalIgnoreCase))
                source.Notes.Add(new() { Text = $"This Torch keeps its worlds and settings somewhere else, so they come from {full}." });
            return full;
        }

        // Opening another computer's share would send it this machine's sign-in.
        private static bool IsOnNetwork(string path) => path.StartsWith(@"\\") || path.StartsWith("//") || path.StartsWith(@"\/") || path.StartsWith(@"/\");

        private static void ReadWorlds(ImportSource source, XElement? game)
        {
            var saves = Path.Combine(source.DataFolder, "Saves");
            var saved = Directory.Exists(saves) ? Directory.GetDirectories(saves).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>();
            var folders = saved.Where(SE1ServerFolder.IsWorld).ToList();
            foreach (var folder in saved.Except(folders))
            {
                if (WhyNoWorld(folder) is { } reason)
                    source.Notes.Add(new() { Text = $"The folder {Path.GetFileName(folder)} in Saves isn't in the list of worlds. {reason}" });
            }

            var active = Text(game, "LoadWorld").TrimEnd('\\', '/');
            if (active.Length > 0 && active.IndexOfAny(Path.GetInvalidPathChars()) < 0 && !IsOnNetwork(active))
            {
                // Also after a move to another computer, where only the name still fits.
                var name = active.Split('\\', '/').Last();
                var known = folders.FirstOrDefault(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (known == null && Path.IsPathRooted(active) && SE1ServerFolder.IsWorld(active))
                    folders.Add(known = active);
                if (known == null)
                    source.Notes.Add(new() { Text = $"The old server is set to load the world {name}, but that world wasn't found." });
                active = known ?? "";
            }
            else
            {
                active = "";
            }

            if (active.Length == 0)
                active = folders.OrderByDescending(f => File.GetLastWriteTimeUtc(Path.Combine(f, "Sandbox.sbc"))).FirstOrDefault() ?? "";

            source.Worlds.AddRange(folders.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Select(folder => new SourceWorld
            {
                Name = Path.GetFileName(folder),
                Path = folder,
                Target = $"Worlds/{Path.GetFileName(folder)}",
                IsActive = folder == active,
                Without = { "Backup", ".new" } // The game's own old saves, and one that it didn't finish.
            }));
        }

        /// <summary>Somebody could miss a world that is only broken or in another place. Null for an empty folder.</summary>
        private static string? WhyNoWorld(string folder)
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(folder).Any())
                    return null;
                var backup = Path.Combine(folder, "Backup");
                if (Directory.Exists(backup) && Directory.GetDirectories(backup).Any(SE1ServerFolder.IsWorld))
                    return "Its Sandbox.sbc is missing, but there are older saves in its Backup folder. To import one, copy it into Saves and look again.";
                if (Directory.GetDirectories(folder).Where(SE1ServerFolder.IsWorld).Select(Path.GetFileName).ToList() is { Count: > 0 } inside)
                    return $"It has worlds inside: {string.Join(", ", inside)}. To import them, copy them into Saves and look again.";
                return Directory.EnumerateFiles(folder, "*.sbs").Any()
                    ? "It has parts of a world, but the file Sandbox.sbc is missing."
                    : "It has no Sandbox.sbc, the file that makes it a world.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "Torch2 can't read it.";
            }
        }

        private static void ReadFiles(ImportSource source, CancellationToken ct)
        {
            var storage = Path.Combine(source.DataFolder, "Storage");
            if (Directory.Exists(storage))
                source.Files.Add(new() { Path = storage, Target = "Config/Storage" });

            foreach (var path in Directory.EnumerateFileSystemEntries(source.DataFolder).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path);
                if (LeftOut.Contains(name) || LeftOutTypes.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
                    continue;
                source.Files.Add(new() { Path = path, Target = name, NamesOldFolder = NamesFolder(path, source) });
            }
        }

        private static bool NamesFolder(string path, ImportSource source)
        {
            if (ReadText(path) is not { } file)
                return false;
            var rest = Mentions(source.DataPaths, "(?!SEP(?:Saves|Storage)\\b)").Replace(file.Text, "");
            return Mentions(source.DataPaths.Append(source.Folder)).IsMatch(rest);
        }

        /// <summary>Settings often have whole paths, and the new server would go on using the old one's files.</summary>
        private static void ReplacePaths(ImportSource source, string dataDirectory)
        {
            var old = Mentions(source.DataPaths, "(?!SEP(?:Saves|Storage)\\b)");
            foreach (var path in source.Files.Select(f => Path.Combine(dataDirectory, f.Target)))
            {
                if (ReadText(path) is not { } file || !old.IsMatch(file.Text))
                    continue;
                var text = old.Replace(file.Text, m => m.Value.Contains(@"\\") ? dataDirectory.Replace(@"\", @"\\")
                    : m.Value.Contains("/") ? dataDirectory.Replace('\\', '/') : dataDirectory);
                File.WriteAllText(path, text, file.Encoding);
            }
        }

        /// <summary>Finds these paths however they are written, also in JSON. What may follow has SEP for a separator.</summary>
        private static Regex Mentions(IEnumerable<string> paths, string notBefore = "")
        {
            const string separator = @"(?:\\{1,2}|/)";
            var names = paths.Select(p => string.Join(separator, p.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape)));
            return new Regex($@"(?:{string.Join("|", names)})(?=[\\/""'<>;,\r\n]|\z){notBefore.Replace("SEP", separator)}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>Null when it isn't a text that people change.</summary>
        private static (string Text, Encoding Encoding)? ReadText(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxTextSize || !TextTypes.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                return null;
            try
            {
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false, true));
                var text = reader.ReadToEnd();
                return (text, reader.CurrentEncoding);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        private void ReadPlugins(ImportSource source, XElement? torch, CancellationToken ct)
        {
            var used = new HashSet<string>(torch?.Element("Plugins")?.Elements()
                .Select(e => Guid.TryParse(e.Value.Trim(), out var id) ? $"torch-{id:D}" : "") ?? Array.Empty<string>());
            var usesAll = IsOn(torch, "LocalPlugins");

            var folder = Path.Combine(source.Folder, "Plugins");
            var found = new List<SourcePlugin>();
            foreach (var path in Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder) : Array.Empty<string>())
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(path) && !Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    continue;

                var plugin = new SourcePlugin { Path = path, Name = Path.GetFileNameWithoutExtension(path) };
                try
                {
                    if (ReadManifest(path) is not { } manifest)
                        continue; // Something else, such as a folder where a plugin keeps files.
                    (plugin.Id, plugin.Version) = (manifest.Id, manifest.Version);
                    if (manifest.Name.Length > 0)
                        plugin.Name = manifest.Name;
                    if (File.Exists(path) && new FileInfo(path).Length > PluginPackage.MaxBytes)
                        throw new GameOperationException("It is larger than a plugin may be.");
                }
                catch (Exception ex) when (ex is GameOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    plugin.Problem = ex is InvalidDataException ? "The file is damaged." : ex.Message;
                    plugin.CanImport = false;
                }

                plugin.IsActive = plugin.CanImport && (usesAll || used.Contains(plugin.Id));
                found.Add(plugin);
            }

            // Torch loads one of each. The newest is the one that people expect.
            source.Plugins.AddRange(found.Where(p => p.Id.Length == 0)
                .Concat(found.Where(p => p.Id.Length > 0).GroupBy(p => p.Id)
                    .Select(g => g.OrderByDescending(p => p.Version, Comparer<string>.Create(PluginPackage.CompareVersions)).First()))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase));

            var missing = used.Count(id => id.Length > 0 && found.All(p => p.Id != id));
            if (missing > 0)
                source.Notes.Add(new() { Text = $"Torch.cfg names {(missing == 1 ? "a plugin" : $"{missing} plugins")} that the Plugins folder doesn't have. Add {(missing == 1 ? "it" : "them")} on the Plugins page afterwards if you still need {(missing == 1 ? "it" : "them")}." });
        }

        private PluginManifest? ReadManifest(string path)
        {
            if (Directory.Exists(path))
                return _format.Read(Directory.GetFiles(path).Select(f => Path.GetFileName(f)).ToList(), name => File.OpenRead(Path.Combine(path, name)));

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var files = archive.Entries.Where(e => e.Name.Length > 0).GroupBy(e => e.FullName.Replace('\\', '/')).ToDictionary(e => e.Key, e => e.First());
            return _format.Read(files.Keys, name => files[name].Open());
        }

        private static void Describe(ImportSource source, XElement? torch, XElement? game)
        {
            void Add(bool condition, string text)
            {
                if (condition)
                    source.Settings.Add(text);
            }

            void AddCount(string list, string one, string many)
            {
                var count = game?.Element(list)?.Elements().Count() ?? 0;
                Add(count > 0, count == 1 ? $"1 {one}" : $"{count} {many}");
            }

            Add(source.Port != null, $"Port {source.Port}");
            Add(Text(game, "ServerPasswordHash").Length > 0, "Server password");
            AddCount("Administrators", "administrator", "administrators");
            AddCount("Banned", "banned player", "banned players");
            AddCount("Reserved", "reserved player", "reserved players");
            Add(Text(game, "GroupID") is not ("" or "0"), "Steam group");
            Add(Text(game, "MessageOfTheDay").Length > 0, "Welcome message");
            Add(source.AutoStart, "Starts with the machine");
            Add(source.RestartOnCrash, "Restarts after a crash");
            Add(IsOn(torch, "RestartOnGameUpdate"), "Restarts for game updates");
            Add(IsOn(torch, "EnableWhitelist"), "Whitelist");
            Add(Text(torch, "LoginToken").Length > 0, "Steam login token");

            if (IsOn(torch, "EnableWhitelist"))
                source.Notes.Add(new() { OnlyWithoutPlugins = true, Text = "The whitelist is on. It is a part of Torch and only works while the server has a Torch plugin. Without one, everybody can join. You can set a password or a Steam group on the Settings page instead." });
            if (Text(torch, "LoginToken").Length > 0)
                source.Notes.Add(new() { OnlyWithoutPlugins = true, Text = "The Steam login token is only used while the server has a Torch plugin." });
            if (game?.Element("Plugins")?.HasElements == true)
                source.Notes.Add(new() { Text = "The game's own settings load extra DLLs. Those aren't taken over. Add them on the Settings page, under Advanced, if you still need them." });
            if (game == null)
                source.Notes.Add(new() { Text = $"There is no {SE1ServerFolder.DedicatedFile}, so the new server starts with standard settings." });
        }

        public string? FindProblem(ImportSource source)
        {
            var folder = WithSlash(source.Folder);
            foreach (var process in Process.GetProcessesByName(Program))
            {
                using (process)
                {
                    try
                    {
                        if (process.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true)
                            return "This Torch server is running. Stop it first, so that its world is saved and can be copied safely.";
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                    {
                        // It just ended, or belongs to an administrator. The log says enough then.
                    }
                }
            }

            // The game keeps its log open for as long as it runs.
            var log = new DirectoryInfo(source.DataFolder).GetFiles("SpaceEngineersDedicated*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            try
            {
                log?.Open(FileMode.Open, FileAccess.Read, FileShare.Read).Dispose();
                return null;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (IOException)
            {
                return "This server seems to be running, because its log is in use. Stop it first, so that its world is saved and can be copied safely.";
            }
        }

        public void Finish(ImportSource source, string dataDirectory)
        {
            var target = new SE1ServerFolder(dataDirectory);
            var torch = Load(Path.Combine(source.Folder, TorchFile));
            var game = Load(Path.Combine(source.DataFolder, SE1ServerFolder.DedicatedFile));

            Directory.CreateDirectory(target.Config);
            if (game != null)
            {
                // Paths of the old folder, and DLLs that would run as programs. The server fills in its own world.
                foreach (var name in new[] { "LoadWorld", "WorldName", "PremadeCheckpointPath", "Plugins", "SessionSettings" })
                    game.Element(name)?.Remove();
                Set(game, "AutoUpdateEnabled", IsOn(torch, "RestartOnGameUpdate") ? "true" : "false");
                if (IsOn(torch, "RestartOnGameUpdate") && int.TryParse(Text(torch, "GameUpdateRestartDelayMins"), out var minutes) && minutes >= 0)
                    Set(game, "AutoUpdateRestartDelayInMin", XmlConvert.ToString(minutes));
                game.Save(target.DedicatedConfig);

                // Says that the name came from Torch2, so that players see a new name when somebody changes it on the website.
                File.WriteAllText(target.GivenServerName, game.Element("ServerName")?.Value ?? "");
            }

            if (torch != null)
            {
                torch.Element("AnalyticsToken")?.Remove();
                torch.Save(Path.Combine(dataDirectory, TorchFile));
            }

            ReplacePaths(source, dataDirectory);
            foreach (var world in target.GetWorldNames())
                RemoveTorchMod(Path.Combine(target.Worlds, world));
        }

        private static void RemoveTorchMod(string world)
        {
            foreach (var file in new[] { "Sandbox_config.sbc", "Sandbox.sbc" }.Select(name => Path.Combine(world, name)).Where(File.Exists))
            {
                XDocument document;
                try
                {
                    document = XDocument.Load(file, LoadOptions.PreserveWhitespace);
                }
                catch (XmlException)
                {
                    continue; // The game can also pack these files. The mod does no harm there.
                }

                var mods = document.Root!.Element("Mods")?.Elements("ModItem").Where(m => m.Element("PublishedFileId")?.Value.Trim() == TorchMod).ToList();
                if (mods is not { Count: > 0 })
                    continue;
                mods.ForEach(m => m.Remove());
                document.Save(file);
            }
        }

        private static XElement? Load(string file)
        {
            if (!File.Exists(file))
                return null;
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = XmlReader.Create(stream);
                return XElement.Load(reader);
            }
            catch (XmlException ex)
            {
                throw new GameOperationException($"{file} can't be read: {ex.Message}");
            }
        }

        private static void Set(XElement parent, string name, string value)
        {
            if (parent.Element(name) is { } element)
                element.Value = value;
            else
                parent.Add(new XElement(name, value));
        }

        private static string Text(XElement? parent, string name) => parent?.Element(name)?.Value.Trim() ?? "";

        private static bool IsOn(XElement? parent, string name) => Text(parent, name).Equals("true", StringComparison.OrdinalIgnoreCase);

        private static string WithSlash(string folder) => folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
    }
}
