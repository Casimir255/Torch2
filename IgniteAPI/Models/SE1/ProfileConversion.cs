using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IgniteAPI.Utils;

namespace IgniteAPI.Models.SE1
{
    /// <summary>
    /// Reads the profiles that servers used to have, and moves their files to where a server keeps its one set of
    /// settings now. Worlds stay where they are.
    /// </summary>
    public class ProfileConversion
    {
        private const string ProfileFile = "instancecfg.yaml";

        private readonly SE1ServerFolder _server;
        private readonly string _profilesFolder;
        private readonly string _backupName = $"Profiles {DateTime.Now:yyyy-MM-dd HH-mm-ss}";

        /// <summary>The profile the server was using, or null when it had none.</summary>
        public OldProfile? Active { get; }

        public List<OldProfile> Others { get; } = new();

        public ProfileConversion(string serverFolder)
        {
            _server = new SE1ServerFolder(serverFolder);
            _profilesFolder = _server.Profiles;
            if (!Directory.Exists(_profilesFolder))
                return;

            // A profile that can't be read stops the conversion, because going on would drop it.
            var profiles = Directory.GetDirectories(_profilesFolder)
                .Where(folder => File.Exists(Path.Combine(folder, ProfileFile)))
                .OrderBy(folder => folder, StringComparer.OrdinalIgnoreCase)
                .Select(OldProfile.Load)
                .ToList();
            Active = profiles.FirstOrDefault(p => string.Equals(p.Name, _server.ActiveProfile, StringComparison.OrdinalIgnoreCase))
                ?? profiles.FirstOrDefault();
            Others = profiles.Where(p => p != Active).ToList();
        }

        /// <summary>Copies a profile's game settings to a server, which may be another one than it came from.</summary>
        public static void CopySettings(OldProfile profile, SE1ServerFolder target)
        {
            Directory.CreateDirectory(target.Config);
            foreach (var file in Directory.GetFiles(profile.Folder, "*.cfg"))
                File.Copy(file, Path.Combine(target.Config, Path.GetFileName(file)), overwrite: true);
        }

        /// <summary>Copies the world a profile used, without the game's older backups of it.</summary>
        public void CopyWorld(OldProfile profile, SE1ServerFolder target)
        {
            var source = Path.Combine(_server.Worlds, profile.TargetWorld);
            if (!IsInside(_server.Worlds, source) || !SE1ServerFolder.IsWorld(source))
                return;

            var destination = Path.Combine(target.Worlds, profile.TargetWorld);
            CopyFolder(source, destination, skip: "Backup");
        }

        /// <summary>Copies the server's settings file, which says which profile was in use, to its backups.</summary>
        public void BackUpSettings()
        {
            var settings = Path.Combine(_server.Root, SE1ServerFolder.SettingsFile);
            if (!Directory.Exists(_profilesFolder) || !File.Exists(settings))
                return;

            Directory.CreateDirectory(_server.Backups);
            File.Copy(settings, Path.Combine(_server.Backups, $"{_backupName} {SE1ServerFolder.SettingsFile}"), overwrite: true);
        }

        /// <summary>Moves the old profiles, with their logs, to the server's backups.</summary>
        public void MoveToBackups()
        {
            if (!Directory.Exists(_profilesFolder))
                return;

            Directory.CreateDirectory(_server.Backups);
            Directory.Move(_profilesFolder, Path.Combine(_server.Backups, _backupName));
        }

        private static bool IsInside(string folder, string path) =>
            Path.GetFullPath(path).StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        private static void CopyFolder(string source, string destination, string? skip = null)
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

        /// <summary>
        /// The parts of a profile that did something. Its auto start, restart, update and branch values were never
        /// used: the manager has its own.
        /// </summary>
        public class OldProfile : ConfigBase<OldProfile>
        {
            [YamlDotNet.Serialization.YamlIgnore] public string Name { get; private set; } = "";
            [YamlDotNet.Serialization.YamlIgnore] public string Folder { get; private set; } = "";

            public string TargetWorld { get; set; } = "NewWorld";
            public string? Description { get; set; }
            public ushort InstancePort { get; set; } = 27016;

            internal static OldProfile Load(string folder)
            {
                var profile = LoadYaml(Path.Combine(folder, ProfileFile));
                profile.Name = Path.GetFileName(folder);
                profile.Folder = folder;
                return profile;
            }
        }
    }
}
