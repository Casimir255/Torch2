using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Torch2.API.Games
{
    /// <summary>
    /// Implemented by a game module whose servers can ask the manager for something, using
    /// <see cref="Links.LinkClient.RequestAsync"/>.
    /// </summary>
    public interface IServerRequests
    {
        /// <param name="progress">Shown as the server's state while it starts.</param>
        /// <param name="ct">Cancelled when the server's process ends.</param>
        /// <returns>The answer. Exceptions become an error in the server.</returns>
        Task<object?> AnswerAsync(ServerContext server, string name, JsonElement payload, IProgress<string> progress, CancellationToken ct);
    }
}
