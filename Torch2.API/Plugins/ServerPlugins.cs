using System.Collections.Generic;
using System.Text.Json;
using Torch2.API.Games;

namespace Torch2.API.Plugins
{
    /// <summary>A plugin that a server was told to use. Kept with the server's definition.</summary>
    public class PluginChoice
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";

        /// <summary>The SHA-256 of the package, so a machine only runs what the website offered.</summary>
        public string Hash { get; set; } = "";

        /// <summary>
        /// Set when the plugin comes from this folder on the server's machine instead of from the website. It is read
        /// again at each start, so the version can change.
        /// </summary>
        public string Folder { get; set; } = "";

        /// <summary>The server doesn't start without it.</summary>
        public bool Required { get; set; }

        /// <summary>The website gives the server every new version. It is used from the next start.</summary>
        public bool AutoUpdate { get; set; }
    }

    public enum PluginState
    {
        /// <summary>The server is off, or was started before it got the plugin.</summary>
        NotLoaded,
        Loaded,
        Failed
    }

    /// <summary>How one plugin is doing on one server.</summary>
    public class PluginStatus
    {
        public PluginChoice Choice { get; set; } = new();
        public PluginState State { get; set; }

        /// <summary>The version that is running, which can be older than the chosen one until the next start.</summary>
        public string? LoadedVersion { get; set; }

        /// <summary>Why it failed.</summary>
        public string? Problem { get; set; }

        /// <summary>What may not work, although it loaded.</summary>
        public List<string> Warnings { get; set; } = new();

        /// <summary>False until the plugin has loaded once, because only then its settings are known.</summary>
        public bool IsKnown { get; set; }

        public bool HasSettings { get; set; }

        /// <summary>A setting was changed that only counts after a restart.</summary>
        public bool NeedsRestart { get; set; }

        public List<PluginPageInfo> Pages { get; set; } = new();
        public List<PluginPermission> Permissions { get; set; } = new();
    }

    public class PluginPageInfo
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";

        /// <summary>The plugin's own permission that somebody needs for the page, or nothing.</summary>
        public string Permission { get; set; } = "";
    }

    /// <summary>What the manager tells a server to load, in <see cref="FileName"/> in the server's data folder.</summary>
    public class PluginLoadList
    {
        public const string FileName = "plugins.json";

        /// <summary>In the order in which they have to load.</summary>
        public List<PluginToLoad> Plugins { get; set; } = new();
    }

    public class PluginToLoad
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Hash { get; set; } = "";
        public bool Required { get; set; }

        /// <summary>The <see cref="IPluginFormat"/> it came in, or nothing.</summary>
        public string Format { get; set; } = "";

        /// <summary>The plugin's DLL, or its zip when it has a <see cref="Format"/>. Nothing when <see cref="Problem"/> says why it can't be loaded.</summary>
        public string Assembly { get; set; } = "";

        public string? Problem { get; set; }

        /// <summary>What may not work, although it loaded.</summary>
        public List<string> Warnings { get; set; } = new();
        public List<string> Dependencies { get; set; } = new();
        public List<PluginPermission> Permissions { get; set; } = new();
    }

    /// <summary>
    /// What a server found out about a plugin when it loaded. It is kept in the plugin's folder, so its settings can
    /// be changed while the server is off.
    /// </summary>
    public class PluginDescription
    {
        public const string FileName = "description.json";
        public const string SettingsFile = "settings.json";

        /// <summary>The folder in a server's data folder that has a folder for each plugin.</summary>
        public const string Root = "PluginData";

        public string Version { get; set; } = "";
        public List<SettingField> Settings { get; set; } = new();
        public List<PluginPageInfo> Pages { get; set; } = new();
        public List<PluginPermission> Permissions { get; set; } = new();
    }

    /// <summary>Sent by a server about every plugin, after loading and when something changes.</summary>
    public class PluginReport
    {
        public string Id { get; set; } = "";
        public string Version { get; set; } = "";
        public string? Problem { get; set; }
        public List<string> Warnings { get; set; } = new();
        public bool NeedsRestart { get; set; }
    }

    public class PluginRequest
    {
        public string PluginId { get; set; } = "";
    }

    /// <summary>A request that a plugin answers itself, so it has to know who asks.</summary>
    public class PluginUserRequest : PluginRequest
    {
        /// <summary>Filled in by the website. Without it somebody may do everything, as on websites from before there were roles.</summary>
        public PluginUser? User { get; set; }
    }

    /// <summary>Somebody on the website, and what they may do in one plugin on one server.</summary>
    public class PluginUser
    {
        public string Name { get; set; } = "";
        public bool MayDoEverything { get; set; }

        /// <summary>May use pages that need no permission of the plugin's own.</summary>
        public bool MayUsePages { get; set; }

        /// <summary>The ids of the plugin's own permissions.</summary>
        public List<string> Permissions { get; set; } = new();

        public bool Can(string permission) => MayDoEverything || (permission.Length == 0 ? MayUsePages : Permissions.Contains(permission));
    }

    public class PluginSettings
    {
        public List<SettingField> Fields { get; set; } = new();
        public Dictionary<string, JsonElement> Values { get; set; } = new();

        /// <summary>Secrets that have a value. Their values are never sent to the website.</summary>
        public List<string> SavedSecrets { get; set; } = new();
    }

    public class SavePluginSettings : PluginRequest
    {
        public Dictionary<string, JsonElement> Values { get; set; } = new();
    }

    /// <summary>Requests the manager sends to a server.</summary>
    public static class PluginRequests
    {
        public const string SaveSettings = "plugins.settings.save";
        public const string OpenPage = "plugins.page.open";
        public const string RunPageAction = "plugins.page.run";
        public const string Call = "plugins.call";
    }
}
