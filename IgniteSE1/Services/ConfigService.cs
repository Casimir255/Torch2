#nullable enable
using IgniteAPI.Models.SE1;
using IgniteSE1.Configs;
using InstanceUtils.Models.Server;
using InstanceUtils.Services;
using InstanceUtils.Services.WebPanel;
using InstanceUtils.Utils.Identification;
using NLog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace IgniteSE1.Services
{
    //This can be cleaned up
    public class ConfigService : ServiceBase, IConfigService
    {
        private const string _cfgName = "cfg.yml";


        /// <summary>Null until <see cref="LoadConfig"/>, the same as <see cref="Identification"/>.</summary>
        public IgniteSE1Cfg Config { get; private set; } = null!;

        
        public InstanceIdentification Identification { get; private set; } = null!;

        public string InstanceName => ManagedEnvironment.ServerName ?? Config.IgniteCMDName;

        /// <summary>The name that players see in the game. One that was set by hand in the game's own settings is kept.</summary>
        public string GetGameServerName(string? inGameSettings)
        {
            var given = File.Exists(Folder.GivenServerName) ? File.ReadAllText(Folder.GivenServerName) : null;
            if (!string.IsNullOrWhiteSpace(inGameSettings) && inGameSettings != given)
                return inGameSettings!;

            Directory.CreateDirectory(Folder.Config);
            File.WriteAllText(Folder.GivenServerName, InstanceName);
            return InstanceName;
        }

        // Full paths, because the game changes the working directory when it starts.
        public string SteamCMDPath => ManagedEnvironment.IsManaged ? string.Empty : FullPath(Config.Directories.SteamCMDFolder);

        public string GamePath => ManagedEnvironment.GameDirectory ?? FullPath(Config.Directories.Game);

        public string ModsPath => FullPath(Config.Directories.ModStorage);

        /// <summary>Where this server's worlds, game settings and backups are.</summary>
        public SE1ServerFolder Folder { get; } = new SE1ServerFolder(ManagedEnvironment.DataDirectory);

        /// <summary>The world the server starts with.</summary>
        public string? ActiveWorld => ManagedEnvironment.IsManaged ? ManagedEnvironment.World : Config.ActiveWorld;

        private static string FullPath(string path) => Path.GetFullPath(Path.Combine(ManagedEnvironment.DataDirectory, path));


        public ConfigService() { }


        public void LoadConfig()
        {
            //Load the identification file
            Directory.CreateDirectory(ManagedEnvironment.DataDirectory);
            Identification = ManagedEnvironment.ServerId is Guid id
                ? new InstanceIdentification(id)
                : new InstanceIdentification(AppContext.BaseDirectory);
            Identification.Initialize();

            string fileName = Path.Combine(ManagedEnvironment.DataDirectory, _cfgName);
            Config = IgniteSE1Cfg.LoadYaml(fileName);
            if (!ManagedEnvironment.IsManaged && string.IsNullOrWhiteSpace(Config.ActiveWorld))
                ConvertProfiles();


            //Ensure directories exist
            Directory.CreateDirectory(ModsPath);
            Directory.CreateDirectory(Folder.Config);
            Directory.CreateDirectory(Folder.Worlds);
            if (!ManagedEnvironment.IsManaged)
            {
                Directory.CreateDirectory(GamePath);
                Directory.CreateDirectory(SteamCMDPath);
            }
        }

        /// <summary>
        /// Turns the profile that was in use into this server's settings. The manager does the same for its servers,
        /// and makes servers of the other profiles. Those stay in the backup here.
        /// </summary>
        private void ConvertProfiles()
        {
            var profiles = new ProfileConversion(ManagedEnvironment.DataDirectory);
            if (profiles.Active != null)
                ProfileConversion.CopySettings(profiles.Active, Folder);

            Config.ActiveWorld = profiles.Active?.TargetWorld ?? "My World";
            profiles.BackUpSettings();
            Config.Save();
            profiles.MoveToBackups();
            if (profiles.Others.Count > 0)
                LogManager.GetCurrentClassLogger().Warn($"Profiles are gone. These weren't in use, and are in {Folder.Backups} now: {string.Join(", ", profiles.Others.Select(p => p.Name))}");
        }

    }
}
