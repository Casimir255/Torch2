using IgniteSE1.Configs;
using InstanceUtils.Models.Server;
using InstanceUtils.Services;
using InstanceUtils.Services.WebPanel;
using InstanceUtils.Utils.Identification;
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


        public IgniteSE1Cfg Config { get; private set; }

        
        public InstanceIdentification Identification { get; private set; }

        public string InstanceName => ManagedEnvironment.ServerName ?? Config.IgniteCMDName;

        // Full paths, because the game changes the working directory when it starts.
        public string SteamCMDPath => ManagedEnvironment.IsManaged ? string.Empty : FullPath(Config.Directories.SteamCMDFolder);

        public string GamePath => ManagedEnvironment.GameDirectory ?? FullPath(Config.Directories.Game);

        public string ModsPath => FullPath(Config.Directories.ModStorage);

        public string ProfilesPath => FullPath(Config.Directories.ProfileDir);

        public string WorldsPath => FullPath(Config.Directories.WorldsDir);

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


            //Ensure directories exist
            Directory.CreateDirectory(ModsPath);
            Directory.CreateDirectory(ProfilesPath);
            Directory.CreateDirectory(WorldsPath);
            if (!ManagedEnvironment.IsManaged)
            {
                Directory.CreateDirectory(GamePath);
                Directory.CreateDirectory(SteamCMDPath);
            }
        }

        public override async Task<bool> Init()
        {
            //Test timeout
            await Task.Delay(2000);
            return true;
        }

    }
}
