using System.Collections.Generic;

namespace Torch2.API.Games
{
    /// <summary>
    /// Everything the website needs to know about a game. A game describes itself here, so the website never
    /// needs game-specific code to create, configure or run one of its servers.
    /// </summary>
    public class GameDescriptor
    {
        /// <summary>Stable identifier, for example "se1". Stored with every server.</summary>
        public string Id { get; set; } = "";

        public string Name { get; set; } = "";

        public string Description { get; set; } = "";

        /// <summary>False when this machine can't run the game. <see cref="UnavailableReason"/> says why.</summary>
        public bool IsAvailable { get; set; } = true;

        public string? UnavailableReason { get; set; }

        /// <summary>True when the server can be opened without starting the game, to manage its worlds.</summary>
        public bool SupportsSetupMode { get; set; }

        /// <summary>True when the manager can download and update the game's files.</summary>
        public bool SupportsInstall { get; set; }

        /// <summary>True when the server's worlds can use the website's mod lists. See <see cref="IGameMods"/>.</summary>
        public bool SupportsMods { get; set; }

        /// <summary>True when each world has settings of its own. See <see cref="IWorldSettings"/>.</summary>
        public bool SupportsWorldSettings { get; set; }

        /// <summary>True when the game's servers load plugins made for Torch2.</summary>
        public bool SupportsPlugins { get; set; }

        /// <summary>True when the website can show and change the server's files. See <see cref="IServerFiles"/>.</summary>
        public bool SupportsFiles { get; set; }

        /// <summary>True when add-ons can be installed for the game. See <see cref="IGameAddOns"/>.</summary>
        public bool SupportsAddOns { get; set; }

        /// <summary>The settings each server of this game has. The website builds its form from these.</summary>
        public List<SettingField> Settings { get; set; } = new();

        /// <summary>Optional abilities. Games may have completely different features.</summary>
        public List<FeatureDescriptor> Features { get; set; } = new();

        /// <summary>The kinds of servers from other programs that can become servers of this game. See <see cref="Imports.IServerImporter"/>.</summary>
        public List<Imports.ImporterInfo> Imports { get; set; } = new();
    }

    /// <summary>An optional ability of a game, such as worlds or mods, and the actions it offers.</summary>
    public class FeatureDescriptor
    {
        /// <summary>
        /// Identifier within the game. Games that offer the same thing should use the same id from
        /// <see cref="WellKnownFeatures"/>, so the website can show its dedicated page for it.
        /// </summary>
        public string Id { get; set; } = "";

        public string Name { get; set; } = "";

        public string Description { get; set; } = "";

        public List<ActionDescriptor> Actions { get; set; } = new();
    }

    public class ActionDescriptor
    {
        public string Id { get; set; } = "";

        public string Name { get; set; } = "";

        public string Description { get; set; } = "";

        /// <summary>The website asks for confirmation before it runs a destructive action.</summary>
        public bool IsDestructive { get; set; }

        /// <summary>
        /// The website's permission a person needs for it, such as "server.settings". Without one, only administrators can use it.
        /// The actions that every game shares already have theirs.
        /// </summary>
        public string? Permission { get; set; }

        /// <summary>What the action needs from the user. Uses the same fields as settings.</summary>
        public List<SettingField> Inputs { get; set; } = new();
    }

    public static class WellKnownFeatures
    {
        public const string Worlds = "worlds";
        public const string Chat = "chat";

        /// <summary>Offered by features that implement <see cref="IPlayerFeature"/>.</summary>
        public const string Players = "players";

        /// <summary>Has the action "send" with the input "text", for a line that somebody typed.</summary>
        public const string Console = "console";

        /// <summary>Offered by modules that implement <see cref="IWorldBackups"/>.</summary>
        public const string Backups = "backups";
    }
}
