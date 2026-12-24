using System.Threading;
using System.Threading.Tasks;

namespace Torch2.API.Games
{
    /// <summary>Implemented by a game module that can show messages to the players of a running server.</summary>
    public interface IPlayerMessages
    {
        /// <summary>Shows a message to everyone in the game and returns how many players there are.</summary>
        Task<int> AnnounceAsync(ServerContext server, string message, CancellationToken ct);
    }
}
