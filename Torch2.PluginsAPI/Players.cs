using System;
using System.Collections.Generic;

namespace Torch2.PluginsAPI
{
    /// <summary>What a player may do. The same steps as in the game.</summary>
    public enum PlayerRank
    {
        Player,
        Scripter,
        Moderator,
        SpaceMaster,
        Admin,
        Owner
    }

    public sealed class Player
    {
        public Player(ulong steamId, string name, PlayerRank rank)
        {
            SteamId = steamId;
            Name = name;
            Rank = rank;
        }

        public ulong SteamId { get; }
        public string Name { get; }

        /// <summary>The player's rank at the moment this was made.</summary>
        public PlayerRank Rank { get; }

        public override string ToString() => Name;
    }

    public interface IPlayers
    {
        /// <summary>Everyone who is on the server now.</summary>
        IReadOnlyList<Player> Online { get; }

        event Action<Player> Joined;
        event Action<Player> Left;
    }

    public interface IChat
    {
        /// <summary>Shows a message to everyone, or only to <paramref name="to"/>.</summary>
        void Send(string message, string author = "Server", Player? to = null);

        /// <summary>
        /// A player sent a message that isn't a command. Runs on the game's thread before others see the message.
        /// </summary>
        event Action<ChatMessage> Received;
    }

    public sealed class ChatMessage
    {
        public ChatMessage(Player player, string text, string channel)
        {
            Player = player;
            Text = text;
            Channel = channel;
        }

        public Player Player { get; }
        public string Text { get; }

        /// <summary>Global, Faction or Private.</summary>
        public string Channel { get; }

        /// <summary>Set this to true, and nobody else gets the message.</summary>
        public bool Block { get; set; }
    }
}
