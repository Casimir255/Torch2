using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;

namespace Torch2.Manager.Servers;

/// <summary>A server as it is stored on disk.</summary>
public class ServerDefinition
{
    public string Id { get; set; } = "";
    public string GameId { get; set; } = "";
    public string Name { get; set; } = "";
    public bool AutoStart { get; set; }
    public bool RestartOnCrash { get; set; } = true;
    public string Notes { get; set; } = "";

    /// <summary>Replaced as a whole when it changes, because others may be reading it.</summary>
    public RestartSchedule Restarts { get; set; } = new();

    /// <summary>False for servers from before <see cref="IGameDataUpgrade"/>, whose files may need converting.</summary>
    public bool IsUpgraded { get; set; }

    public Dictionary<string, JsonElement> Settings { get; set; } = [];

    /// <summary>Replaced as a whole when it changes, because others may be reading it.</summary>
    public List<PluginChoice> Plugins { get; set; } = [];
}

/// <summary>What is needed to find a server's process again after the manager restarts.</summary>
public class RunningProcess
{
    public int ProcessId { get; set; }
    public DateTime StartedUtc { get; set; }
    public string Pipe { get; set; } = "";
    public string Token { get; set; } = "";
    public LaunchMode Mode { get; set; }

    /// <summary>The world it was started with. The server's setting may have changed since.</summary>
    public string? World { get; set; }
}
