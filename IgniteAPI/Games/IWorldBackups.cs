using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IgniteAPI.Games
{
    /// <summary>
    /// Implemented by a game module whose worlds can be backed up. The manager does the scheduling, storing, checking
    /// and restoring. The game only says where its worlds are and how to get a clean copy of one.
    /// </summary>
    public interface IWorldBackups
    {
        IReadOnlyList<string> GetWorlds(ServerContext server);

        /// <summary>The folder a world is in, or would be in. Everything in it is replaced by a restore.</summary>
        string GetWorldFolder(ServerContext server, string world);

        /// <summary>
        /// Files outside the world's folder that belong to it, by the name they get in a backup. Includes files that
        /// don't exist, because a restore removes those that the backup doesn't have.
        /// </summary>
        IReadOnlyDictionary<string, string> GetCompanionFiles(ServerContext server, string world);

        /// <summary>True when the next start changes the mods of this world.</summary>
        bool HasPendingMods(ServerContext server, string world);

        /// <summary>True when the folder holds a world that the game can load.</summary>
        bool IsWorld(string folder);

        /// <summary>Copies a world that no process is using. Leaves out what isn't worth keeping, such as old saves.</summary>
        void CopyWorld(string worldFolder, string destination);

        /// <summary>
        /// Saves the world that the server is running, and copies it to the destination. No other save may change the
        /// files during the copy.
        /// </summary>
        Task CaptureRunningAsync(ServerContext server, string world, string destination, CancellationToken ct);

        /// <summary>Shows a message to everyone in the game and returns how many players there are.</summary>
        Task<int> AnnounceAsync(ServerContext server, string message, CancellationToken ct);

        /// <summary>Identifies the installed version of the game, or null when it isn't installed.</summary>
        string? GetInstalledVersion(ServerContext server);

        /// <summary>True when starting the server may update the game.</summary>
        bool UpdatesOnStart(ServerContext server);
    }
}
