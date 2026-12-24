using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Manager.Configs;
using Torch2.Manager.Files;
using Torch2.Manager.Plugins;

namespace Torch2.Manager.Servers;

/// <summary>Owns every server on this machine, whatever game it runs.</summary>
public sealed class ServerSupervisor(
    IEnumerable<IGameModule> games,
    ServerStore store,
    InstallUsage installs,
    ServerPlugins plugins,
    ServerFiles files,
    ServerOptions options,
    ManagerConfig config,
    ILogger<ServerSupervisor> logger) : IHostedService
{
    private readonly Dictionary<string, IGameModule> _games = games.ToDictionary(g => g.Descriptor.Id);
    private readonly ConcurrentDictionary<string, ManagedServer> _servers = new();

    // Creating, changing and deleting servers check the other servers first, so they run one at a time.
    private readonly SemaphoreSlim _changes = new(1, 1);

    private readonly object _upgrades = new();

    public event Action? ServersChanged;
    public event Action<ServerEvent>? EventRaised;

    /// <summary>Set by the backups, which need the servers themselves.</summary>
    public IServerHooks? Hooks { get; set; }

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
            if (server.TryReattach())
                continue;

            try
            {
                Upgrade(server);
            }
            catch (Exception ex)
            {
                // Starting the server tries again, and shows the reason when it still doesn't work.
                logger.LogError(ex, "Couldn't convert the files of {Server}", definition.Name);
            }

            if (definition.AutoStart)
                _ = server.StartAsync(LaunchMode.Normal, keepTrying: true);
        }

        logger.LogInformation("Managing {Count} server(s)", _servers.Count);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        if (config.StopServersOnExit)
        {
            logger.LogInformation("Stopping all servers");
            await StopAllAsync();
            return;
        }

        foreach (var server in _servers.Values)
            server.Detach();
    }

    /// <summary>Stops every server safely, and cancels starts that are still waiting after a crash.</summary>
    public Task StopAllAsync() => ForAllAsync(server => server.StopAsync());

    /// <summary>Ends every server at once, without saving, even while it is stopping.</summary>
    public Task KillAllAsync() => ForAllAsync(async server =>
    {
        server.Kill();

        // One that was just being launched gets its process a moment later.
        for (var i = 0; i < 20 && server.IsActive; i++)
        {
            await Task.Delay(500);
            if (server.IsActive)
                server.Kill();
        }

        // Its state still says that it starts again soon.
        if (server.State == ServerState.Crashed)
            await server.StopAsync();
    });

    private Task ForAllAsync(Func<ManagedServer, Task> action) => Task.WhenAll(_servers.Values.Select(async server =>
    {
        try
        {
            await action(server);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't stop {Server}", server.Definition.Name);
        }
    }));

    public ManagedServer Get(string serverId) =>
        _servers.TryGetValue(serverId, out var server)
            ? server
            : throw new GameOperationException("That server no longer exists.");

    /// <param name="fill">Puts files in the new server's data folder, which doesn't exist yet. When it or the settings fail, nothing stays.</param>
    public async Task<ManagedServer> CreateAsync(CreateServerRequest request, Action<string>? fill = null)
    {
        if (!_games.TryGetValue(request.GameId, out var game))
            throw new GameOperationException("This machine doesn't have that game.");
        if (!game.Descriptor.IsAvailable)
            throw new GameOperationException(game.Descriptor.UnavailableReason ?? "This machine can't run that game.");

        await _changes.WaitAsync();
        try
        {
            var definition = new ServerDefinition { Id = Guid.NewGuid().ToString("D"), GameId = request.GameId, IsUpgraded = true };
            try
            {
                if (fill != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(store.DataDirectory(definition.Id))!);
                    fill(store.DataDirectory(definition.Id));
                }

                Apply(definition, game, request.Configuration)();
                store.Save(definition);
            }
            catch when (fill != null)
            {
                store.Delete(definition.Id);
                throw;
            }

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
        var server = GetUpgraded(serverId);
        var fields = server.Game.Descriptor.Settings;
        var context = server.CreateContext();
        var settings = AllSettings(server.Definition, server.Game, context);
        return new ServerConfiguration
        {
            Name = server.Definition.Name,
            AutoStart = server.Definition.AutoStart,
            RestartOnCrash = server.Definition.RestartOnCrash,
            Restarts = server.Definition.Restarts,
            Notes = server.Definition.Notes,
            Settings = SettingValues.WithoutSecrets(fields, settings),
            SavedSecrets = fields
                .Where(f => f.Type == SettingType.Secret && settings.ContainsKey(f.Key))
                .Select(f => f.Key)
                .ToList(),
            Options = fields
                .Select(f => (f.Key, Options: (server.Game as IGameSettings)?.GetOptions(context, f)))
                .Where(f => f.Options != null)
                .ToDictionary(f => f.Key, f => f.Options!.ToList())
        };
    }

    public List<string> GetWorlds(string serverId) =>
        Get(serverId).Game.Descriptor.Settings.FirstOrDefault(f => f.Type == SettingType.World) is { } field
            ? GetConfiguration(serverId).Options.GetValueOrDefault(field.Key) ?? []
            : [];

    /// <summary>Sets the world that loads when the server starts, and leaves its other settings alone.</summary>
    public Task ChooseWorldAsync(string serverId, string world)
    {
        var field = Get(serverId).Game.Descriptor.Settings.FirstOrDefault(f => f.Type == SettingType.World)
            ?? throw new GameOperationException("This game has no worlds to choose from.");
        var configuration = GetConfiguration(serverId);
        configuration.Settings = new() { [field.Key] = SettingValues.ToElement(world) };
        return SaveConfigurationAsync(serverId, configuration);
    }

    public async Task SaveConfigurationAsync(string serverId, ServerConfiguration configuration)
    {
        await _changes.WaitAsync();
        try
        {
            var server = GetUpgraded(serverId);
            var saveGameSettings = Apply(server.Definition, server.Game, configuration);
            store.Save(server.Definition);
            saveGameSettings();
            _ = server.OnSettingsSavedAsync();
        }
        finally
        {
            _changes.Release();
        }
    }

    public List<WorldMods> GetMods(string serverId)
    {
        var server = GetUpgraded(serverId);
        return Mods(server).GetMods(server.CreateContext());
    }

    public async Task SetModsAsync(string serverId, ModSelection selection)
    {
        await _changes.WaitAsync();
        try
        {
            var server = GetUpgraded(serverId);
            Mods(server).SetMods(server.CreateContext(), selection);
        }
        finally
        {
            _changes.Release();
        }
    }

    public Task<WorldSettings> GetWorldSettingsAsync(string serverId, string world, CancellationToken ct)
    {
        var server = GetUpgraded(serverId);
        return WorldSettings(server).GetWorldSettingsAsync(server.CreateContext(), world, ct);
    }

    public Task<WorldSettingsFile> ExportWorldSettingsAsync(string serverId, string world, CancellationToken ct)
    {
        var server = GetUpgraded(serverId);
        return WorldSettings(server).ExportWorldSettingsAsync(server.CreateContext(), world, ct);
    }

    public Task<WorldSettings> ReadWorldSettingsFileAsync(string serverId, WorldSettingsFile file, CancellationToken ct)
    {
        var server = GetUpgraded(serverId);
        return WorldSettings(server).ReadWorldSettingsFileAsync(server.CreateContext(), file, ct);
    }

    public async Task SaveWorldSettingsAsync(string serverId, WorldSettingsChange change, CancellationToken ct)
    {
        await _changes.WaitAsync(ct);
        try
        {
            var server = GetUpgraded(serverId);
            await WorldSettings(server).SaveWorldSettingsAsync(server.CreateContext(), change, ct);
        }
        finally
        {
            _changes.Release();
        }
    }

    public List<PluginStatus> GetPlugins(string serverId)
    {
        var server = Get(serverId);
        return ServerPlugins.GetStatus(server.Definition, store.DataDirectory(serverId), server.PluginReports);
    }

    /// <summary>Adds a plugin to a server, or changes how the server uses it. Counts from the server's next start.</summary>
    public async Task SetPluginAsync(string serverId, PluginChoice plugin, CancellationToken ct)
    {
        var server = Get(serverId);
        if (!server.Game.Descriptor.SupportsPlugins)
            throw new GameOperationException($"{server.Game.Descriptor.Name} doesn't support plugins.");

        // Fetched right away, so a problem shows to whoever chose it instead of at the next start. A folder that is
        // already in use may be in the middle of a build, and that doesn't matter until then.
        var isNew = plugin.Folder.Length == 0 || !server.Definition.Plugins.Any(p => p.Id == plugin.Id && p.Folder == plugin.Folder);
        if (isNew)
            plugin = await plugins.FetchAsync(plugin, server.Definition, server.Game, ct);
        await ChangePluginsAsync(server, all =>
        {
            var index = all.FindIndex(p => p.Id == plugin.Id);
            if (index >= 0)
                all[index] = plugin;
            else
                all.Add(plugin);
        });
    }

    public Task RemovePluginAsync(string serverId, string pluginId) =>
        ChangePluginsAsync(Get(serverId), all => all.RemoveAll(p => p.Id == pluginId));

    public PluginSettings GetPluginSettings(string serverId, string pluginId) =>
        ServerPlugins.GetSettings(store.DataDirectory(Get(serverId).Definition.Id), pluginId);

    public async Task SavePluginSettingsAsync(string serverId, SavePluginSettings request, CancellationToken ct)
    {
        // A running plugin applies its settings at once, and checks them itself.
        var server = Get(serverId);
        if (server.PluginReports.Any(r => r.Id == request.PluginId && r.Problem == null) && server.CreateContext().Link is { } link)
            await link.RequestAsync(PluginRequests.SaveSettings, request, ct);
        else
            ServerPlugins.SaveSettings(store.DataDirectory(serverId), request);
    }

    /// <summary>Passes a request on to a plugin on a running server, and returns its answer.</summary>
    public async Task<JsonElement> AskPluginAsync(string serverId, string request, JsonElement? payload, CancellationToken ct)
    {
        var link = Get(serverId).CreateContext().Link ?? throw new GameOperationException("The server is off. Start it to use its plugins.");
        return await link.RequestAsync(request, payload, ct);
    }

    private async Task ChangePluginsAsync(ManagedServer server, Action<List<PluginChoice>> change)
    {
        await _changes.WaitAsync();
        try
        {
            var changed = server.Definition.Plugins.ToList();
            change(changed);
            server.Definition.Plugins = changed;
            store.Save(server.Definition);
        }
        finally
        {
            _changes.Release();
        }

        server.NotifyChanged();
        _ = plugins.CleanUpAsync();
    }

    private static IGameMods Mods(ManagedServer server) =>
        server.Game as IGameMods ?? throw new GameOperationException($"{server.Game.Descriptor.Name} doesn't support mod lists.");

    private static IWorldSettings WorldSettings(ManagedServer server) =>
        server.Game as IWorldSettings ?? throw new GameOperationException($"The worlds of {server.Game.Descriptor.Name} have no settings.");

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
            files.Forget(serverId);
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

        if (Hooks != null)
            await Hooks.BeforeActionAsync(server, feature.Descriptor.Id, action.Id, args, ct);
        var context = server.CreateContext();
        context.User = request.User;
        return await feature.InvokeAsync(context, action.Id, args, ct);
    }

    public Task<PlayerList> GetPlayersAsync(string serverId, CancellationToken ct)
    {
        var server = Get(serverId);
        var feature = server.Game.Features.OfType<IPlayerFeature>().FirstOrDefault()
            ?? throw new GameOperationException($"{server.Game.Descriptor.Name} can't show its players.");
        return feature.GetPlayersAsync(server.CreateContext(), ct);
    }

    internal void RaiseEvent(ServerEvent serverEvent) => EventRaised?.Invoke(serverEvent);

    private ManagedServer GetUpgraded(string serverId)
    {
        var server = Get(serverId);
        if (server is { IsActive: true, Definition.IsUpgraded: false } && server.Game is IGameDataUpgrade)
            throw new GameOperationException("Stop the server first. Its settings from an older version still have to be converted.");
        Upgrade(server);
        return server;
    }

    /// <summary>Converts the files of a server from an older version, once.</summary>
    private void Upgrade(ManagedServer server)
    {
        lock (_upgrades)
        {
            var definition = server.Definition;
            if (definition.IsUpgraded)
                return;

            if (server.Game is IGameDataUpgrade game)
            {
                logger.LogInformation("Converting the files of {Server}", definition.Name);
                var upgrade = game.Upgrade(server.CreateContext());

                // The new servers come first. When anything fails, the next try finds everything still in place.
                foreach (var split in upgrade.NewServers)
                    AddSplit(definition, server.Game, split);

                store.Backup(definition.Id);
                definition.Settings = Combine(definition.Settings, upgrade.Settings);
                if (definition.Notes.Length == 0)
                    definition.Notes = upgrade.Notes;
                definition.IsUpgraded = true;
                store.Save(definition);
                upgrade.Finish?.Invoke();
            }
            else
            {
                definition.IsUpgraded = true;
                store.Save(definition);
            }
        }

        ServersChanged?.Invoke();
    }

    private void AddSplit(ServerDefinition original, IGameModule game, SplitServer split)
    {
        // The same setup always gets the same id, so a second try doesn't add it twice.
        var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{original.Id}/{split.Key}")).AsSpan(0, 16)).ToString("D");
        if (_servers.ContainsKey(id))
            return;

        var definition = new ServerDefinition
        {
            Id = id,
            GameId = original.GameId,
            Name = split.Name.Length > 100 ? split.Name[..100] : split.Name,
            Notes = split.Notes,
            RestartOnCrash = original.RestartOnCrash,
            Settings = Combine(original.Settings, split.Settings),
            IsUpgraded = true
        };
        foreach (var field in game.Descriptor.Settings.Where(f => f.Type == SettingType.Port))
            definition.Settings[field.Key] = SettingValues.ToElement(FreePort(definition.Settings.GetInt(field.Key) ?? 27016));

        split.Prepare(new ServerContext { Id = id, Name = definition.Name, DataDirectory = store.DataDirectory(id), Settings = definition.Settings });
        store.Save(definition);
        Add(definition, game);
        logger.LogInformation("Added {Server}, which was a second setup of {Original}", definition.Name, original.Name);
    }

    internal int FreePort(int wanted)
    {
        // Definitions on disk count too, because not every server is loaded while the manager starts.
        var taken = store.LoadAll()
            .SelectMany(s => _games.TryGetValue(s.GameId, out var game)
                ? game.Descriptor.Settings.Where(f => f.Type == SettingType.Port).Select(f => s.Settings.GetInt(f.Key))
                : [])
            .ToHashSet();
        while (taken.Contains(wanted))
            wanted = wanted < 65535 ? wanted + 1 : 1024;
        return wanted;
    }

    private static Dictionary<string, JsonElement> Combine(Dictionary<string, JsonElement> settings, Dictionary<string, JsonElement> changes)
    {
        var combined = new Dictionary<string, JsonElement>(settings);
        foreach (var (key, value) in changes)
            combined[key] = value;
        return combined;
    }

    private static Dictionary<string, JsonElement> AllSettings(ServerDefinition definition, IGameModule game, ServerContext context) =>
        game is IGameSettings own ? Combine(definition.Settings, own.Read(context)) : definition.Settings;

    private ManagedServer Add(ServerDefinition definition, IGameModule game)
    {
        var server = new ManagedServer(definition, game, store, installs, plugins, files, options, Upgrade, () => Hooks, logger);
        server.Changed += _ => ServersChanged?.Invoke();
        server.EventRaised += e => EventRaised?.Invoke(e);
        _servers[definition.Id] = server;
        return server;
    }

    /// <summary>
    /// Checks a configuration and applies it to the definition. The game's own settings are only written by the
    /// returned action, so nothing is saved when something isn't right.
    /// </summary>
    private Action Apply(ServerDefinition definition, IGameModule game, ServerConfiguration configuration)
    {
        var name = configuration.Name.Trim();
        if (name.Length is 0 or > 100)
            throw new GameOperationException("Enter a name of up to 100 characters.");

        var fields = game.Descriptor.Settings;
        var context = new ServerContext { Id = definition.Id, Name = name, DataDirectory = store.DataDirectory(definition.Id), Settings = definition.Settings };
        var current = AllSettings(definition, game, context);
        if (!SettingValues.TryMerge(fields, current, configuration.Settings, out var settings, out var error))
            throw new GameOperationException(error);

        foreach (var field in fields.Where(f => f.Type == SettingType.World))
        {
            var world = settings.GetString(field.Key);
            var worlds = (game as IGameSettings)?.GetOptions(context, field);
            if (world != null && world != current.GetString(field.Key) && worlds is { Count: > 0 } && !worlds.Contains(world))
                throw new GameOperationException($"This server has no world called '{world}'.");
        }

        foreach (var field in game.Descriptor.Settings.Where(f => f.Type == SettingType.Port))
        {
            var port = settings.GetInt(field.Key);
            var other = _servers.Values.FirstOrDefault(s => s.Definition.Id != definition.Id && s.Ports().Any(p => p == port));
            if (port != null && other != null)
                throw new GameOperationException($"{other.Definition.Name} already uses port {port}. Choose another one.");
        }

        var restarts = RestartTimes.Check(configuration.Restarts);
        var save = PrepareGameSettings(game, context, current, settings);
        definition.Name = name;
        definition.AutoStart = configuration.AutoStart;
        definition.RestartOnCrash = configuration.RestartOnCrash;
        definition.Restarts = restarts;
        definition.Notes = configuration.Notes.Trim();

        var stored = fields.Where(f => f.StoredByGame).Select(f => f.Key).ToHashSet();
        definition.Settings = settings.Where(s => !stored.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value);
        return save;
    }

    private static Action PrepareGameSettings(
        IGameModule game, ServerContext context, Dictionary<string, JsonElement> current, Dictionary<string, JsonElement> settings)
    {
        if (game is not IGameSettings own)
            return () => { };

        var changes = new Dictionary<string, JsonElement>();
        foreach (var field in game.Descriptor.Settings.Where(f => f.StoredByGame))
        {
            var before = current.TryGetValue(field.Key, out var old) ? old : field.Default;
            JsonElement? after = settings.TryGetValue(field.Key, out var value) ? value : null;
            if (before is { } a && after is { } b ? !JsonElement.DeepEquals(a, b) : before != null || after != null)
                changes[field.Key] = after ?? SettingValues.ToElement<object?>(null);
        }

        if (changes.Count == 0)
            return () => { };

        own.Check(changes);
        return () => own.Save(context, changes);
    }
}
