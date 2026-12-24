using System.Threading;
using System.Threading.Tasks;
using Torch2.API.Machines;

namespace Torch2.API.Games
{
    /// <summary>
    /// The feature <see cref="WellKnownFeatures.Players"/>: who plays on a server, and what can be done about them. Its
    /// actions are the game's own choice. Each one gets the id of a player as <see cref="PlayerInput"/>.
    /// </summary>
    public interface IPlayerFeature : IGameFeature
    {
        /// <summary>Throws <see cref="GameOperationException"/> when the game can't say it right now.</summary>
        Task<PlayerList> GetPlayersAsync(ServerContext server, CancellationToken ct);
    }

    /// <summary>Keys of inputs that the website fills in when somebody chooses an action for a player.</summary>
    public static class PlayerInput
    {
        /// <summary>The <see cref="ServerPlayer.Id"/>. Not shown to the user.</summary>
        public const string Player = "player";

        /// <summary>Starts as the player's current <see cref="ServerPlayer.Rank"/>.</summary>
        public const string Rank = "rank";
    }
}
