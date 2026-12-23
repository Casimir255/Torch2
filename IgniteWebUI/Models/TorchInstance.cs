using System.Collections.Concurrent;
using IgniteAPI.DTOs.Instances;
using IgniteAPI.Models.Configs;
using IgniteAPI.Models.Schema;
using IgniteAPI.Models.SE1;

namespace IgniteWebUI.Models
{
    public class TorchInstance : TorchInstanceBase
    {
        /// <summary>What the server is busy with, or why it failed.</summary>
        public string? StateMessage { get; set; }

        //Profiles that are saved and recognized by the instance. This is used to display the available profiles in the UI
        public List<ProfileCfg> Profiles { get; set; } = new();

        //Worlds that are saved and recognized by the instance. This is used to display the available worlds in the UI
        public List<WorldInfo> WorldInfos { get; set; } = new();

        //Game custom worlds (Premade) that are saved and recognized by the instance. This is used to display the available custom worlds in the UI
        public List<WorldInfo> CustomWorlds { get; set; } = new();


        // The dedicated config of each profile, as last sent by the instance
        public ConcurrentDictionary<string, ConfigDedicatedSE1> DedicatedConfigs { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
