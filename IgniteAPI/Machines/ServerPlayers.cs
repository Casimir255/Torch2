using System;
using System.Collections.Generic;

namespace IgniteAPI.Machines
{
    /// <summary>The players a server knows: those who are on it, who were on it before, and who are banned.</summary>
    public class PlayerList
    {
        public List<ServerPlayer> Players { get; set; } = new();
    }

    public class ServerPlayer
    {
        /// <summary>The game's own id, such as a Steam ID. Text, because every game has another kind.</summary>
        public string Id { get; set; } = "";

        /// <summary>Empty when the server only knows the id.</summary>
        public string Name { get; set; } = "";

        public bool IsOnline { get; set; }
        public bool IsBanned { get; set; }

        /// <summary>What the player may do, in the game's own words. Empty for games without ranks.</summary>
        public string Rank { get; set; } = "";

        /// <summary>When the player joined, or left when they aren't online. Null when that isn't known.</summary>
        public DateTime? SinceUtc { get; set; }

        /// <summary>A public page about the player, such as their Steam profile.</summary>
        public string? ProfileUrl { get; set; }

        /// <summary>Anything else the game wants to show, by its label.</summary>
        public Dictionary<string, string> Details { get; set; } = new();

        /// <summary>The ids of the actions that make sense for this player now.</summary>
        public List<string> Actions { get; set; } = new();
    }
}
