using System.Collections.Generic;

namespace Torch2.API.Games
{
    /// <summary>
    /// A game whose servers can load add-ons: folders with a loader for plugins of another format, see
    /// <see cref="Plugins.IPluginLoader"/>. The add-ons that can be installed come with the manager, in its folder
    /// <see cref="AddOnManifest.Folder"/>, and stay off until somebody installs them.
    /// </summary>
    public interface IGameAddOns
    {
        /// <summary>Where the game's servers look for add-ons. All servers of the game on this machine share it.</summary>
        string AddOnFolder { get; }
    }

    /// <summary>
    /// The file addon.json in an add-on's folder. The folder's name is the add-on's id, which is also the format of
    /// the plugins it loads. Its version is that of its loader.
    /// </summary>
    public class AddOnManifest
    {
        public const string Folder = "AddOns";
        public const string FileName = "addon.json";

        /// <summary>The <see cref="GameDescriptor.Id"/> of the game it is for.</summary>
        public string Game { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
    }

    public class AddOnRequest
    {
        public string GameId { get; set; } = "";
        public string Id { get; set; } = "";
    }

    public class AddOnStatus
    {
        public string GameId { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";

        /// <summary>Null when it isn't installed.</summary>
        public string? InstalledVersion { get; set; }

        /// <summary>The version that came with the manager, or null when the manager doesn't have it.</summary>
        public string? AvailableVersion { get; set; }

        /// <summary>True when the installed files aren't the ones that came with the manager.</summary>
        public bool HasUpdate { get; set; }

        /// <summary>Names of the servers with plugins that need it, as of their last start.</summary>
        public List<string> UsedBy { get; set; } = new();

        /// <summary>Names of the servers that have to stop before it can be updated or uninstalled.</summary>
        public List<string> InUseBy { get; set; } = new();
    }
}
