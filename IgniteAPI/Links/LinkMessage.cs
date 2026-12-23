using System.Text.Json;
using IgniteAPI.Machines;

namespace IgniteAPI.Links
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

        /// <summary>A request to shut down cleanly and exit.</summary>
        public const string Stop = "stop";

        /// <summary>A request to start the game on a server that was opened for setup.</summary>
        public const string Start = "start";

        /// <summary>A request to run one of the game's own commands. Its payload is a <see cref="LinkCommand"/>.</summary>
        public const string Command = "command";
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
    }

    /// <summary>Environment variables the manager sets on a server process it starts.</summary>
    public static class LinkEnvironment
    {
        public const string Pipe = "IGNITE_LINK_PIPE";
        public const string Token = "IGNITE_LINK_TOKEN";
        public const string ServerId = "IGNITE_SERVER_ID";
        public const string ServerName = "IGNITE_SERVER_NAME";
        public const string DataDirectory = "IGNITE_DATA_DIR";
        public const string GameDirectory = "IGNITE_GAME_DIR";
        public const string Port = "IGNITE_PORT";
        public const string StartGame = "IGNITE_START_GAME";
    }
}
