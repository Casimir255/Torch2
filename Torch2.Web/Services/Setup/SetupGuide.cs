using Torch2.API.Models;
using Torch2.API.Utils;
using Torch2.Web.Services.InstanceServices;

namespace Torch2.Web.Services.Setup;

/// <summary>
/// Remembers whether the owner of a new website still needs the setup guide. It only begins together with the first
/// user, so websites from before the guide never show it. It ends by itself when a server runs.
/// </summary>
public sealed class SetupGuide
{
    private const string Open = "open";
    private const string Skipped = "skipped";

    private readonly string _file;
    private readonly InstanceManager _servers;
    private readonly ILogger<SetupGuide> _logger;
    private readonly Lock _gate = new();
    private volatile string? _state;

    public SetupGuide(string directory, InstanceManager servers, ILogger<SetupGuide> logger)
    {
        _file = Path.Combine(directory, "setup-guide.txt");
        _servers = servers;
        _logger = logger;
        _state = Read();
        servers.OnChange += OnServerChanged;
    }

    /// <summary>Raised when the guide begins, is skipped or ends.</summary>
    public event Action? Changed;

    /// <summary>True until a server has run. The menu links to the guide for that long, also after skipping it.</summary>
    public bool IsUnfinished => _state != null;

    /// <summary>True when the home page should point to the guide.</summary>
    public bool IsSuggested => _state == Open;

    /// <summary>Called when the first user was created.</summary>
    public void Begin()
    {
        if (_servers.ActiveInstances.IsEmpty)
            Set(Open);
    }

    public void Skip()
    {
        if (IsUnfinished)
            Set(Skipped);
    }

    private void OnServerChanged(string id)
    {
        if (IsUnfinished && _servers.ActiveInstances.TryGetValue(id, out var server) && server.ServerStatus == ServerStatusEnum.Running)
            Set(null);
    }

    private void Set(string? state)
    {
        lock (_gate)
        {
            if (_state == state)
                return;

            _state = state;
            try
            {
                if (state == null)
                    File.Delete(_file);
                else
                    FileTools.WriteInOneStep(_file, state);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Only means that the guide can show up again after a restart.
                _logger.LogWarning("Couldn't save the state of the setup guide: {Reason}", ex.Message);
            }
        }

        Changed?.Invoke();
    }

    private string? Read()
    {
        try
        {
            return !File.Exists(_file) ? null : File.ReadAllText(_file).Trim() == Skipped ? Skipped : Open;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Couldn't read the state of the setup guide: {Reason}", ex.Message);
            return null;
        }
    }
}
