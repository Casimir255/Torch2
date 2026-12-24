using Torch2.API.DTOs.Instances;
using Torch2.API.Models.Configs;
using Torch2.API.Plugins;

namespace Torch2.Web.Models
{
    public class TorchInstance : TorchInstanceBase
    {
        /// <summary>What the server is busy with, or why it failed.</summary>
        public string? StateMessage { get; set; }

        /// <summary>When the server got into its state, or null when that isn't known.</summary>
        public DateTime? StateSince { get; set; }

        /// <summary>The world the game has loaded. It differs from the chosen one until the server restarts.</summary>
        public string LoadedWorld { get; set; } = "";

        /// <summary>The plugins the server was told to use.</summary>
        public List<PluginChoice> Plugins { get; set; } = [];

        //Worlds that are saved and recognized by the instance. This is used to display the available worlds in the UI
        public List<WorldInfo> WorldInfos { get; set; } = new();

        //Game custom worlds (Premade) that are saved and recognized by the instance. This is used to display the available custom worlds in the UI
        public List<WorldInfo> CustomWorlds { get; set; } = new();
    }
}
