using Torch2.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Torch2.API.Attributes;
using Torch2.API.Utils;
using YamlDotNet.Serialization;

namespace Torch2.SE1.Configs
{
    public class SE1Config : ConfigBase<SE1Config>
    {

        private const string DefaultWindowName = "Torch2 SE1";

        #region Yaml Groups
        public class DirectoriesConfig
        {

            [YamlMember(Description = "Target Instance to Load")]
            public string SteamCMDFolder { get; set; } = "SteamCMD";

            [YamlMember(Description = "Path to Installed Game")]
            public string Game { get; set; } = "Game";

            [YamlMember(Description = "Path to Mod Storage")]
            public string ModStorage { get; set; } = "Mods";

            [YamlMember(Description = "Path to Saved Worlds")]
            public string WorldsDir { get; set; } = "Worlds";
        }

        #endregion


        [EnvVar("TORCH2_CMD_NAME")]
        [YamlMember(Description = "Changes the name of the CMD Window")]
        public string WindowName { get; set; } = DefaultWindowName;

        /// <summary>What the setting was called when Torch2 was Ignite. Only read, so a saved file has the new name.</summary>
        [YamlMember(Alias = "igniteCMDName")]
        public string OldWindowName
        {
            set => WindowName = value == "Ignite SE1" ? DefaultWindowName : value;
        }


        [YamlMember(Description = "Auto Starts the Server")]
        public bool AutoStartServer { get; set; } = true;


        [YamlMember(Description = "Directories Configuration")]
        public DirectoriesConfig Directories { get; set; } = new DirectoriesConfig();

        [YamlMember(Description = "World to load. The manager decides this for the servers it runs")]
        public string ActiveWorld { get; set; } = "";

    }
}
