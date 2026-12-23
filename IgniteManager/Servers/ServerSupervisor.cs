using System.Collections.Concurrent;
using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteManager.Configs;

namespace IgniteManager.Servers;

/// <summary>Owns every server on this machine, whatever game it runs.</summary>
public sealed class ServerSupervisor(
    IEnumerable<IGameModule> games,
    ServerStore store,
    InstallUsage installs,
    ServerOptions options,
    ManagerConfig config,
    ILogger<ServerSupervisor> logger) : IHostedService
{
    private readonly Dictionary<string, IGameModule> _games = games.ToDictionary(g => g.Descriptor.Id);
    private readonly ConcurrentDictionary<string, ManagedServer> _servers = new();

    // Creating, changing and deleting servers check the other servers first, so they run one at a time.
    private readonly SemaphoreSlim _changes = new(1, 1);

    public event Action? ServersChanged;
    public event Action<ServerEvent>? EventRaised;

    public List<GameDescriptor> Games => _games.Values.Select(g => g.Descriptor).ToList();

    public ICollection<ManagedServer> Servers => _servers.Values;

    public List<ServerSnapshot> Snapshots() => _servers.Values.Select(s => s.Snapshot()).OrderBy(s => s.Name).ToList();

    public Task StartAsync(CancellationToken ct)
    {
        foreach (var definition in store.LoadAll())
        {
            if (!_games.TryGetValue(definition.GameId, out var game))
            {
                logger.LogWarning("{Server} needs the game '{Game}', which this manager doesn't have", definition.Name, definition.GameId);
                continue;
            }

            var server = Add(definition, game);
            if (!server.TryReattach() && definition.AutoStart)
                _ = server.StartAsync(LaunchMode.Normal);
        }

        logger.LogInformation("Managing {Count} server(s)", _servers.Count);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        if (config.StopServersOnExit)
        {
            logger.LogInformation("Stopping all servers");
            await Task.WhenAll(_servers.Values.Where(s => s.IsActive).Select(s => s.StopAsync()));
            return;
        }

        foreach (var server in _servers.Values)
            server.Detach();
    }

    public ManagedServer Get(string serverId) =>
        _servers.TryGetValue(serverId, out var server)
            ? server
            : throw new GameOperationException("That server no longer exists.");

    public async Task<ManagedServer> CreateAsync(CreateServerRequest request)
    {
        if (!_games.TryGetValue(request.GameId, out var game))
            throw new GameOperationException("This machine doesn't have that game.");
        if (!game.Descriptor.IsAvailable)
            throw new GameOperationException(game.Descriptor.UnavailableReason ?? "This machine can't run that game.");

        await _changes.WaitAsync();
        try
        {
            var definition = new ServerDefinition { Id = Guid.NewGuid().ToString("D"), GameId = request.GameId };
            Apply(definition, game, request.Configuration);
            store.Save(definition);
            var server = Add(definition, game);
            ServersChanged?.Invoke();
            return server;
        }
        finally
        {
            _changes.Release();
        }
    }

    public ServerConfiguration GetConfiguration(string serverId)
    {
        var server = Get(serverId);
        var fields = server.Game.Descriptor.Settings;
        return new ServerConfiguration
        {
            Name = server.Definition.Name,
            AutoStart = server.Definition.AutoStart,
            RestartOnCrash = server.Definition.RestartOnCrash,
            Settings = SettingValues.WithoutSecrets(fields, server.Definition.Settings),
            SavedSecrets = fields
                .Where(f => f.Type == SettingType.Secret && server.Definition.Settings.ContainsKey(f.Key))
                .Select(f => f.Key)
                .ToList()
        };
    }

    public async Task SaveConfigurationAsync(string serverId, ServerConfiguration configuration)
    {
        await _changes.WaitAsync();
        try
        {
            var server = Get(serverId);
            Apply(server.Definition, server.Game, configuration);
            store.Save(server.Definition);
            server.NotifyChanged();
        }
        finally
        {
            _changes.Release();
        }
    }

    public async Task DeleteAsync(string serverId)
    {
        await _changes.WaitAsync();
        try
        {
            var server = Get(serverId);
            if (server.IsActive)
                throw new GameOperationException("Stop the server before you delete it.");

            await server.StopAsync(); // Cancels a restart that is still waiting after a crash.
            store.Delete(serverId);
            _servers.TryRemove(serverId, out _);
            ServersChanged?.Invoke();
        }
        finally
        {
            _changes.Release();
        }
    }

    public async Task<string?> InvokeFeatureAsync(string serverId, FeatureRequest request, CancellationToken ct)
    {
        var server = Get(serverId);
        var feature = server.Game.Features.FirstOrDefault(f => f.Descriptor.Id.Equals(request.Feature, StringComparison.OrdinalIgnoreCase))
            ?? throw new GameOperationException($"{server.Game.Descriptor.Name} doesn't support '{request.Feature}'.");
        var action = feature.Descriptor.Actions.FirstOrDefault(a => a.Id.Equals(request.Action, StringComparison.OrdinalIgnoreCase))
            ?? throw new GameOperationException($"{feature.Descriptor.Name} has no action called '{request.Action}'.");

        var args = request.Args.ValueKind == JsonValueKind.Object ? request.Args : JsonSerializer.SerializeToElement(new { });
        foreach (var input in action.Inputs.Where(i => i.Required))
        {
            if (!args.TryGetProperty(input.Key, out var value) || value.ValueKind == JsonValueKind.Null ||
                (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())))
                throw new GameOperationException($"{input.Label} is required.");
        }

        return await feature.InvokeAsync(server.CreateContext(), action.Id, args, ct);
    }

    private ManagedServer Add(ServerDefinition definition, IGameModule game)
    {
        var server = new ManagedServer(definition, game, store, installs, options, logger);
        server.Changed += _ => ServersChanged?.Invoke();
        server.EventRaised += e => EventRaised?.Invoke(e);
        _servers[definition.Id] = server;
        return server;
    }

    private void Apply(ServerDefinition definition, IGameModule game, ServerConfiguration configuration)
    {
        var name = configuration.Name.Trim();
        if (name.Length is 0 or > 100)
            throw new GameOperationException("Enter a name of up to 100 characters.");

        if (!SettingValues.TryMerge(game.Descriptor.Settings, definition.Settings, configuration.Settings, out var settings, out var error))
            throw new GameOperationException(error);

        foreach (var field in game.Descriptor.Settings.Where(f => f.Type == SettingType.Port))
        {
            var port = settings.GetInt(field.Key);
            var other = _servers.Values.FirstOrDefault(s => s.Definition.Id != definition.Id && s.Ports().Any(p => p == port));
            if (port != null && other != null)
                throw new GameOperationException($"{other.Definition.Name} already uses port {port}. Choose another one.");
        }

        definition.Name = name;
        definition.AutoStart = configuration.AutoStart;
        definition.RestartOnCrash = configuration.RestartOnCrash;
        definition.Settings = settings;
    }
}
