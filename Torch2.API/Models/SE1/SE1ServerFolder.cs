using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Torch2.API.Utils;

namespace Torch2.API.Models.SE1
{
    /// <summary>Where one Space Engineers server keeps its files. Torch2.SE1 and the manager both use this.</summary>
    public class SE1ServerFolder
    {
        public const string SettingsFile = "cfg.yml";
        public const string DedicatedFile = "SpaceEngineers-Dedicated.cfg";

        private const string PendingFile = "pending-settings.json";

        public string Root { get; }

        public SE1ServerFolder(string root) => Root = Path.GetFullPath(root);

        /// <summary>The game's own settings and logs. Keen calls this the user data folder.</summary>
        public string Config => Path.Combine(Root, "Config");

        public string DedicatedConfig => Path.Combine(Config, DedicatedFile);

        /// <summary>The name the game got from Torch2. The game saves it, so this tells it from one that was set by hand.</summary>
        public string GivenServerName => Path.Combine(Config, "given-server-name.txt");

        public string Backups => Path.Combine(Root, "Backups");

        public string Worlds => Resolve(ReadPaths().Directories.WorldsDir);

        internal string Profiles => Resolve(ReadPaths().Directories.ProfileDir);

        internal string? ActiveProfile => ReadPaths().TargetInstance;

        /// <summary>Game settings that were changed on the website and that the game takes over when it starts.</summary>
        public string PendingSettings => Path.Combine(Root, PendingFile);

        /// <summary>The pending settings while the game is taking them over. Still here means that was interrupted.</summary>
        public string ApplyingSettings => PendingSettings + ".applying";

        public List<string> GetWorldNames() => Directory.Exists(Worlds)
            ? Directory.GetDirectories(Worlds).Where(IsWorld).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()!
            : new List<string>();

        public static bool IsWorld(string folder) => File.Exists(Path.Combine(folder, "Sandbox.sbc"));

        public Dictionary<string, JsonElement> ReadPending()
        {
            var values = new Dictionary<string, JsonElement>();
            foreach (var file in new[] { ApplyingSettings, PendingSettings }.Where(File.Exists))
            {
                foreach (var value in JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(file))!)
                    values[value.Key] = value.Value;
            }

            return values;
        }

        private string Resolve(string path) => Path.GetFullPath(Path.Combine(Root, path));

        private Paths ReadPaths()
        {
            var file = Path.Combine(Root, SettingsFile);
            return File.Exists(file) ? Paths.LoadYaml(file) : new Paths();
        }

        /// <summary>The parts of Torch2.SE1's settings file that say where things are, including from before profiles went.</summary>
        internal class Paths : ConfigBase<Paths>
        {
            public class DirectoriesConfig
            {
                public string ProfileDir { get; set; } = "Profiles";
                public string WorldsDir { get; set; } = "Worlds";
            }

            public DirectoriesConfig Directories { get; set; } = new();
            public string? TargetInstance { get; set; }
        }
    }
}
