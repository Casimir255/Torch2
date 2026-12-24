using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.API.Plugins
{
    /// <summary>What a plugin says about itself, in the file plugin.json of its package.</summary>
    public class PluginManifest
    {
        /// <summary>Never changes between versions. Names the plugin's folders.</summary>
        public string Id { get; set; } = "";

        public string Name { get; set; } = "";

        /// <summary>Two to four numbers, such as 1.2.0.</summary>
        public string Version { get; set; } = "";

        public string Description { get; set; } = "";
        public string Author { get; set; } = "";

        /// <summary>The game it is for. Doesn't matter for a plugin that only has a website part.</summary>
        public string Game { get; set; } = "se1";

        /// <summary>The DLL in the folder server that game servers load, or nothing.</summary>
        public string Server { get; set; } = "";

        /// <summary>The DLL in the folder web that the website loads, or nothing.</summary>
        public string Web { get; set; } = "";

        /// <summary>The oldest <see cref="PluginPackage.ApiVersion"/> it works with.</summary>
        public int ApiVersion { get; set; } = 1;

        public List<PluginDependency> Dependencies { get; set; } = new();

        /// <summary>What roles on the website can allow in this plugin. New ones start off, except for administrators.</summary>
        public List<PluginPermission> Permissions { get; set; } = new();

        /// <summary>The <see cref="IPluginFormat"/> it came in. Empty for packages with a plugin.json.</summary>
        public string Format { get; set; } = "";
    }

    /// <summary>Something in a plugin that a role can allow, on each server.</summary>
    public class PluginPermission
    {
        /// <summary>Never changes between versions, such as "reset".</summary>
        public string Id { get; set; } = "";

        public string Name { get; set; } = "";
        public string Description { get; set; } = "";

        /// <summary>Why somebody should think twice before they allow it, or nothing.</summary>
        public string Careful { get; set; } = "";
    }

    /// <summary>Another plugin that has to load first.</summary>
    public class PluginDependency
    {
        public string Id { get; set; } = "";

        /// <summary>The oldest version that works. Empty accepts every version.</summary>
        public string MinVersion { get; set; } = "";
    }

    /// <summary>Reads and checks plugin packages. The website and the managers use the same rules.</summary>
    public static class PluginPackage
    {
        /// <summary>Goes up when plugins get something new to build on.</summary>
        public const int ApiVersion = 2;

        public const string ManifestFile = "plugin.json";
        public const string ServerFolder = "server";
        public const string WebFolder = "web";

        /// <summary>The zip of a plugin in another <see cref="IPluginFormat"/>, in the folder server.</summary>
        public const string OriginalFile = "package.zip";
        public const long MaxBytes = 100 * 1024 * 1024;

        public const long MaxUnpackedBytes = 500 * 1024 * 1024;

        public const int MaxPermissions = 50;

        private static readonly JsonSerializerOptions ManifestOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        public static bool IsId(string? id) => id != null && Regex.IsMatch(id, @"\A[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z0-9_-]+)*\z") && id.Length <= 64;

        public static bool TryParseVersion(string? text, out Version version)
        {
            version = new Version(0, 0);
            if (text == null || !Regex.IsMatch(text, @"\A\d{1,9}(\.\d{1,9}){1,3}\z") || !Version.TryParse(text, out var parsed))
                return false;

            // Without this, 1.2 would be older than 1.2.0.
            version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
            return true;
        }

        public static int CompareVersions(string left, string right) =>
            TryParseVersion(left, out var a) && TryParseVersion(right, out var b) ? a.CompareTo(b) : string.CompareOrdinal(left, right);

        /// <summary>Reads the manifest of a package and checks that the package can be used.</summary>
        /// <exception cref="GameOperationException">The package can't be used. The message says why.</exception>
        public static PluginManifest Read(Stream package)
        {
            try
            {
                using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
                CheckFiles(archive);

                var entry = archive.GetEntry(ManifestFile);
                if (entry == null)
                    return ReadOtherFormat(archive) ?? throw new GameOperationException($"This isn't a plugin package, because it has no {ManifestFile} at the top.");

                using var stream = entry.Open();
                var manifest = JsonSerializer.Deserialize<PluginManifest>(stream, ManifestOptions)
                    ?? throw new GameOperationException($"The package's {ManifestFile} is empty.");
                manifest.Format = "";
                Check(manifest);
                CheckAssembly(archive, ServerFolder, manifest.Server);
                CheckAssembly(archive, WebFolder, manifest.Web);
                return manifest;
            }
            catch (InvalidDataException)
            {
                throw new GameOperationException("This file isn't a zip, or it is damaged.");
            }
            catch (JsonException ex)
            {
                throw new GameOperationException($"The package's {ManifestFile} can't be read: {ex.Message}");
            }
        }

        /// <summary>Reads the manifest from a folder that <see cref="Unpack"/> made.</summary>
        public static PluginManifest ReadUnpacked(string folder) =>
            JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(folder, ManifestFile)), ManifestOptions)
            ?? throw new GameOperationException($"The package's {ManifestFile} is empty.");

        /// <summary>Unpacks a package that <see cref="Read"/> accepted into a new folder.</summary>
        public static void Unpack(string file, string folder)
        {
            using var archive = ZipFile.OpenRead(file);
            CheckFiles(archive);
            if (archive.GetEntry(ManifestFile) == null)
            {
                var manifest = ReadOtherFormat(archive) ?? throw new GameOperationException("This machine can't use plugins of this kind, because its manager doesn't know them.");
                WriteOtherFormat(manifest, folder);
                File.Copy(file, Path.Combine(folder, ServerFolder, OriginalFile));
                return;
            }

            foreach (var entry in archive.Entries.Where(e => e.Name.Length > 0))
            {
                var target = Path.Combine(folder, entry.FullName.Replace('\\', '/'));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
        }

        public static string Hash(string file)
        {
            using var stream = File.OpenRead(file);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        /// <summary>Finds the format that knows these files. Returns null when none does.</summary>
        /// <exception cref="GameOperationException">The plugin can't be used. The message says why.</exception>
        public static PluginManifest? ReadOtherFormat(IReadOnlyCollection<string> files, Func<string, Stream> open)
        {
            foreach (var format in PluginFormats.All)
            {
                if (format.Read(files, open) is not { } manifest)
                    continue;
                manifest.Format = format.Id;
                manifest.Server = OriginalFile;
                Check(manifest);
                return manifest;
            }

            return null;
        }

        /// <summary>Makes the folder that <see cref="Unpack"/> makes for a plugin in another format, without its zip.</summary>
        public static void WriteOtherFormat(PluginManifest manifest, string folder)
        {
            Directory.CreateDirectory(Path.Combine(folder, ServerFolder));
            File.WriteAllText(Path.Combine(folder, ManifestFile), JsonSerializer.Serialize(manifest));
        }

        private static PluginManifest? ReadOtherFormat(ZipArchive archive)
        {
            var files = archive.Entries.Where(e => e.Name.Length > 0).GroupBy(e => e.FullName.Replace('\\', '/')).ToDictionary(e => e.Key, e => e.First());
            return ReadOtherFormat(files.Keys, name => files[name].Open());
        }

        private static void CheckFiles(ZipArchive archive)
        {
            long size = 0;
            foreach (var entry in archive.Entries)
            {
                size += entry.Length;
                var parts = entry.FullName.Replace('\\', '/').TrimEnd('/').Split('/');
                if (!parts.All(SettingValues.IsFolderName))
                    throw new GameOperationException($"The package has a file with a name that can't be used: {entry.FullName}");
            }

            if (size > MaxUnpackedBytes)
                throw new GameOperationException("The package is too large.");
        }

        /// <summary>Checks what a manifest says, but not whether its DLLs are there. Uses the id when it has no name.</summary>
        /// <exception cref="GameOperationException">The plugin can't be used. The message says why.</exception>
        public static void Check(PluginManifest manifest)
        {
            if (!IsId(manifest.Id))
                throw new GameOperationException("The plugin's id has to start with a letter, and can only have letters, numbers, dashes, underscores and dots.");
            if (!TryParseVersion(manifest.Version, out _))
                throw new GameOperationException("The plugin's version has to look like 1.2.0.");
            if (string.IsNullOrWhiteSpace(manifest.Name))
                manifest.Name = manifest.Id;
            if (manifest.ApiVersion > ApiVersion)
                throw new GameOperationException($"{manifest.Name} {manifest.Version} needs a newer Torch2.");
            if (manifest.Server.Length == 0 && manifest.Web.Length == 0)
                throw new GameOperationException($"The {ManifestFile} names neither a server nor a web DLL, so there is nothing to load.");

            foreach (var name in new[] { manifest.Format.Length > 0 ? "" : manifest.Server, manifest.Web }.Where(n => n.Length > 0))
            {
                if (!SettingValues.IsFolderName(name) || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    throw new GameOperationException($"'{name}' isn't the name of a DLL.");
            }

            foreach (var dependency in manifest.Dependencies)
            {
                if (!IsId(dependency.Id) || (dependency.MinVersion.Length > 0 && !TryParseVersion(dependency.MinVersion, out _)))
                    throw new GameOperationException($"The dependency '{dependency.Id}' isn't valid.");
            }

            if (manifest.Permissions.Count > MaxPermissions)
                throw new GameOperationException($"A plugin can have at most {MaxPermissions} permissions.");
            foreach (var permission in manifest.Permissions)
            {
                if (!IsId(permission.Id))
                    throw new GameOperationException($"The permission '{permission.Id}' isn't valid. Its id has to start with a letter, and can only have letters, numbers, dashes, underscores and dots.");
                if (string.IsNullOrWhiteSpace(permission.Name))
                    throw new GameOperationException($"The permission '{permission.Id}' needs a name.");
                if (manifest.Permissions.Count(p => p.Id == permission.Id) > 1)
                    throw new GameOperationException($"The plugin has the permission '{permission.Id}' twice.");
            }
        }

        private static void CheckAssembly(ZipArchive archive, string folder, string name)
        {
            if (name.Length > 0 && !archive.Entries.Any(e => e.FullName.Replace('\\', '/').Equals($"{folder}/{name}", StringComparison.OrdinalIgnoreCase)))
                throw new GameOperationException($"The package has no {folder}/{name}, which its {ManifestFile} names.");
        }
    }
}
