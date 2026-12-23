#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torch2.PluginsAPI;

namespace InstanceUtils.Plugins
{
    /// <summary>What plugins need from the game and its host. The other direction are the methods of <see cref="PluginHost"/>.</summary>
    public interface IPluginGame
    {
        string ServerId { get; }
        string ServerName { get; }
        string DataFolder { get; }
        string World { get; }
        IReadOnlyList<Player> OnlinePlayers { get; }

        /// <summary>Has to be called on the game's thread.</summary>
        Player GetPlayer(ulong steamId);

        void SendChat(string message, string author, Player? to);

        /// <summary>Runs at once when this already is the game's thread.</summary>
        Task<T> RunOnGameThreadAsync<T>(Func<T> function);

        Task RestartAsync();

        /// <summary>Asks for a clean stop.</summary>
        void Stop();

        /// <summary>Sends an event to the website.</summary>
        void Send(string name, object payload);
    }
}
