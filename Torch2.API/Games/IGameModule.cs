using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Torch2.API.Games
{
    /// <summary>
    /// Adds a game to the manager. The members here are what every game must do. Anything only some games can do
    /// belongs in an <see cref="IGameFeature"/>, so adding a game never means changing this interface.
    /// </summary>
    public interface IGameModule
    {
        GameDescriptor Descriptor { get; }

        IReadOnlyList<IGameFeature> Features { get; }

        /// <summary>Makes sure the game's files are present, and updates them when <paramref name="update"/> is true.</summary>
        Task InstallAsync(ServerContext server, bool update, IProgress<string> progress, CancellationToken ct);

        /// <summary>Describes the process to start for a server.</summary>
        LaunchSpec CreateLaunch(ServerContext server, LaunchMode mode);

        /// <summary>
        /// Asks a running server to shut down. The manager waits for the process to exit, and ends it if it takes
        /// too long. Return false when the game has no way to be asked.
        /// </summary>
        Task<bool> RequestStopAsync(ServerContext server, CancellationToken ct);
    }

    /// <summary>An optional ability of a game. See <see cref="FeatureDescriptor"/>.</summary>
    public interface IGameFeature
    {
        FeatureDescriptor Descriptor { get; }

        /// <summary>
        /// Runs one of the actions from the descriptor and returns text for the user, or null. Throw
        /// <see cref="GameOperationException"/> with a message for the user when it can't be done.
        /// </summary>
        Task<string?> InvokeAsync(ServerContext server, string action, JsonElement args, CancellationToken ct);
    }

    public enum LaunchMode
    {
        Normal,

        /// <summary>Opens the server without starting the game.</summary>
        Setup
    }

    /// <summary>What a module can see and use of one server.</summary>
    public class ServerContext
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";

        /// <summary>A folder that belongs to this server alone.</summary>
        public string DataDirectory { get; set; } = "";

        public IReadOnlyDictionary<string, JsonElement> Settings { get; set; } = new Dictionary<string, JsonElement>();

        /// <summary>The live connection to the server's process, or null when it has none.</summary>
        public IServerLink? Link { get; set; }

        /// <summary>Writes a line to the process's standard input. Only set while a captured process runs.</summary>
        public Func<string, Task>? WriteInput { get; set; }

        /// <summary>The user of the website whose action this is for. Null when the manager does it by itself.</summary>
        public string? User { get; set; }

        /// <summary>Adds a line to the server's log on the website, for work done outside its process, such as an install.</summary>
        public Action<string>? WriteLog { get; set; }
    }

    public interface IServerLink
    {
        /// <summary>Sends a request to the server's process and waits for its answer.</summary>
        Task<JsonElement> RequestAsync(string name, object? payload, CancellationToken ct);
    }

    public class LaunchSpec
    {
        public string FileName { get; set; } = "";
        public List<string> Arguments { get; set; } = new();
        public string WorkingDirectory { get; set; } = "";
        public Dictionary<string, string> Environment { get; set; } = new();

        /// <summary>The game files this server uses. They aren't updated while another server runs from them.</summary>
        public string? InstallDirectory { get; set; }

        /// <summary>
        /// True when the process connects back to the manager using <see cref="Links.LinkEnvironment"/> and reports
        /// its own state. Otherwise the server counts as running as soon as its process starts, and its console
        /// output becomes its log.
        /// </summary>
        public bool UsesLink { get; set; }
    }

    /// <summary>A failure whose message is written for the user.</summary>
    public class GameOperationException : Exception
    {
        public GameOperationException(string message) : base(message) { }
        public GameOperationException(string message, Exception inner) : base(message, inner) { }
    }
}
