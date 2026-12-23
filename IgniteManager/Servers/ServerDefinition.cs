using System.Text.Json;
using IgniteAPI.Games;

namespace IgniteManager.Servers;

/// <summary>A server as it is stored on disk.</summary>
public class ServerDefinition
{
    public string Id { get; set; } = "";
    public string GameId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool AutoStart { get; set; }
    public bool RestartOnCrash { get; set; } = true;
    public Dictionary<string, JsonElement> Settings { get; set; } = [];
}

/// <summary>What is needed to find a server's process again after the manager restarts.</summary>
public class RunningProcess
{
    public int ProcessId { get; set; }
    public DateTime StartedUtc { get; set; }
    public string Pipe { get; set; } = "";
    public string Token { get; set; } = "";
    public LaunchMode Mode { get; set; }
}
