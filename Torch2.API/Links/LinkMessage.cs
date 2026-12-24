using System.Text.Json;
using Torch2.API.Machines;

namespace Torch2.API.Links
{
    public enum LinkMessageKind
    {
        Event,
        Request,
        Response
    }

    public class LinkMessage
    {
        public LinkMessageKind Kind { get; set; }
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public JsonElement Payload { get; set; } = JsonSerializer.SerializeToElement<object?>(null);
        public string? Error { get; set; }
    }

    /// <summary>
    /// Link messages that every linked game understands. Other events go to the website unchanged, and other
    /// requests are up to the game's module.
    /// </summary>
    public static class LinkNames
    {
        /// <summary>The first event a server sends. Its payload is the token it was started with.</summary>
        public const string Hello = "hello";

        /// <summary>An event with a <see cref="LinkState"/>.</summary>
        public const string State = "state";

        /// <summary>
        /// An event that says the game still works, sent every few seconds from the thread that runs it. After the
        /// first one, the manager takes a long silence for a frozen game. The payload is false when silence is normal
        /// from now on, such as with a debugger attached.
        /// </summary>
        public const string Alive = "alive";

        /// <summary>A request to shut down cleanly and exit.</summary>
        public const string Stop = "stop";

        /// <summary>
        /// A request to start the game on a server that was opened for setup. Its payload holds the environment
        /// variables a new process would get, because the settings may have changed since this one started.
        /// </summary>
        public const string Start = "start";

        /// <summary>
        /// An offer of changed settings, with the same payload as <see cref="Start"/>. Games may refuse it, because
        /// they get the settings again when they start.
        /// </summary>
        public const string Settings = "settings";

        /// <summary>A request to run one of the game's own commands. Its payload is a <see cref="LinkCommand"/>.</summary>
        public const string Command = "command";

        /// <summary>A request to run a line that somebody typed. Its payload is a <see cref="LinkConsoleLine"/>, and the answer is text.</summary>
        public const string ConsoleLine = "console";

        /// <summary>A request from the server to be stopped and started again. It doesn't count as a crash.</summary>
        public const string Restart = "restart";
    }

    public class LinkState
    {
        public ServerState State { get; set; }
        public string? Message { get; set; }
    }

    public class LinkCommand
    {
        public string Path { get; set; } = "";
        public JsonElement Args { get; set; }

        /// <summary>The user of the website who asked for it.</summary>
        public string? User { get; set; }
    }

    public class LinkConsoleLine
    {
        public string Text { get; set; } = "";

        /// <summary>The user of the website who typed it.</summary>
        public string? User { get; set; }
    }

    /// <summary>Environment variables the manager sets on a server process it starts.</summary>
    public static class LinkEnvironment
    {
        public const string Pipe = "TORCH2_LINK_PIPE";
        public const string Token = "TORCH2_LINK_TOKEN";
        public const string ServerId = "TORCH2_SERVER_ID";
        public const string ServerName = "TORCH2_SERVER_NAME";
        public const string DataDirectory = "TORCH2_DATA_DIR";
        public const string GameDirectory = "TORCH2_GAME_DIR";
        public const string Port = "TORCH2_PORT";
        public const string World = "TORCH2_WORLD";
        public const string WorldTemplate = "TORCH2_WORLD_TEMPLATE";
        public const string StartGame = "TORCH2_START_GAME";
    }
}
