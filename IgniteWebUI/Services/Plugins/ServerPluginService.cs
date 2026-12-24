using System.Text.Json;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.Plugins
{
    /// <summary>Chooses which plugins servers use, and keeps them up to date where that was asked for.</summary>
    public class ServerPluginService : IServerEventHandler
    {
        private readonly PluginLibrary _library;
        private readonly InstanceManager _instances;
        private readonly MachineRegistry _machines;
        private readonly PermissionCatalog _permissions;
        private readonly ILogger<ServerPluginService> _logger;
        private readonly SemaphoreSlim _updates = new(1, 1);

        public ServerPluginService(PluginLibrary library, InstanceManager instances, MachineRegistry machines, PermissionCatalog permissions, ILogger<ServerPluginService> logger)
        {
            _library = library;
            _instances = instances;
            _machines = machines;
            _permissions = permissions;
            _logger = logger;
            library.Changed += () => _ = Task.Run(() => UpdateAutomaticallyAsync());
        }

        public IReadOnlyList<string> HandledEvents { get; } = [ServerEvents.Plugins];

        /// <summary>The id of a server whose plugins loaded, failed or changed.</summary>
        public event Action<string>? Changed;

        public void Handle(string instanceId, ServerEvent serverEvent) => Changed?.Invoke(instanceId);

        public async Task<(List<PluginStatus>? Plugins, string? Error)> LoadAsync(Caller caller, TorchInstance server)
        {
            var result = await _machines.ExecuteAsync(caller, server.MachineId, MachineOperations.GetPlugins, server.InstanceID);
            if (!result.Success)
                return (null, result.Message ?? "The server's plugins couldn't be read.");

            var plugins = result.Data!.Value.Deserialize<List<PluginStatus>>(MachineProtocol.JsonOptions);
            plugins?.ForEach(_permissions.Learn);
            return (plugins, null);
        }

        /// <summary>Finds the permissions of plugins that only servers know, because they come from a folder there.</summary>
        public Task LearnPermissionsAsync() => Task.WhenAll(_instances.ActiveInstances.Values
            .Where(s => s.IsOnline && s.Plugins.Any(p => p.Folder.Length > 0))
            .Select(s => LoadAsync(Caller.Website, s)));

        /// <summary>The newest version when the server uses an older one. A plugin from a folder isn't updated from here.</summary>
        public StoredPlugin? FindUpdate(PluginChoice choice) =>
            choice.Folder.Length == 0 && _library.Newest(choice.Id) is { } newest && PluginPackage.CompareVersions(newest.Version, choice.Version) > 0 ? newest : null;

        /// <summary>The plugins that the server has to get as well, or a newer version of. The first ones load first.</summary>
        public (List<StoredPlugin> Plugins, string? Problem) FindDependencies(TorchInstance server, StoredPlugin plugin)
        {
            var needed = new List<StoredPlugin>();
            var seen = new HashSet<string> { plugin.Id };
            return (needed, Add(plugin));

            string? Add(StoredPlugin wanted)
            {
                foreach (var dependency in wanted.Manifest.Dependencies)
                {
                    if (!seen.Add(dependency.Id) || server.Plugins.Any(p => p.Id == dependency.Id && IsEnough(p.Version, dependency)))
                        continue;
                    if (_library.Newest(dependency.Id) is not { } found || !IsEnough(found.Version, dependency))
                        return $"{wanted.Name} needs the plugin {dependency.Id}{(dependency.MinVersion.Length > 0 ? $" {dependency.MinVersion} or newer" : "")}. Add that to the website first.";
                    if (Add(found) is { } problem)
                        return problem;
                    needed.Add(found);
                }

                return null;
            }
        }

        /// <summary>Gives a server this version of a plugin and what it depends on. It counts from the server's next start.</summary>
        public async Task<OperationResult> UseAsync(Caller caller, TorchInstance server, StoredPlugin plugin, bool required, bool autoUpdate)
        {
            if (!PluginLibrary.IsFor(plugin, server.GameId))
                return OperationResult.Fail($"{plugin.Name} isn't made for this server's game.");

            var (dependencies, problem) = FindDependencies(server, plugin);
            if (problem != null)
                return OperationResult.Fail(problem);

            foreach (var dependency in dependencies)
            {
                var current = server.Plugins.FirstOrDefault(p => p.Id == dependency.Id);
                var result = await SetAsync(caller, server, dependency, current?.Required ?? required, current?.AutoUpdate ?? autoUpdate);
                if (!result.Success)
                    return result;
            }

            return await SetAsync(caller, server, plugin, required, autoUpdate);
        }

        /// <summary>Lets a server load a plugin from a folder on its own machine. The machine finds out which plugin it is.</summary>
        public Task<OperationResult> UseFolderAsync(Caller caller, TorchInstance server, string folder) =>
            _machines.ExecuteAsync(caller, server.MachineId, MachineOperations.SetPlugin, server.InstanceID, new PluginChoice { Folder = folder });

        public Task<OperationResult> UpdateAsync(Caller caller, TorchInstance server, PluginChoice choice, StoredPlugin version) =>
            UseAsync(caller, server, version, choice.Required, choice.AutoUpdate);

        /// <summary>Changes how a server uses a plugin, and leaves its version alone.</summary>
        public Task<OperationResult> ChangeAsync(Caller caller, TorchInstance server, PluginChoice choice) =>
            _machines.ExecuteAsync(caller, server.MachineId, MachineOperations.SetPlugin, server.InstanceID, choice);

        public Task<OperationResult> RemoveAsync(Caller caller, TorchInstance server, string pluginId) =>
            _machines.ExecuteAsync(caller, server.MachineId, MachineOperations.RemovePlugin, server.InstanceID, new PluginRequest { PluginId = pluginId });

        /// <summary>The server's plugins that stop working without this one.</summary>
        public List<string> FindDependents(TorchInstance server, string pluginId) => server.Plugins
            .Where(p => _library.Find(p.Id, p.Version)?.Manifest.Dependencies.Any(d => d.Id == pluginId) == true)
            .Select(p => p.Name)
            .ToList();

        /// <summary>Updates the plugins that are set to update by themselves. Runs when a version is added and when a machine connects.</summary>
        public async Task UpdateAutomaticallyAsync(string? machineId = null)
        {
            await _updates.WaitAsync();
            try
            {
                foreach (var server in _instances.ActiveInstances.Values.Where(s => s.IsOnline && (machineId == null || s.MachineId == machineId)))
                {
                    foreach (var choice in server.Plugins.Where(p => p.AutoUpdate))
                    {
                        if (FindUpdate(choice) is not { } update)
                            continue;
                        var result = await UpdateAsync(Caller.Website, server, choice, update);
                        if (result.Success)
                            _logger.LogInformation("{Server} uses {Plugin} {Version} from its next start", server.Name, update.Name, update.Version);
                        else
                            _logger.LogWarning("Couldn't update {Plugin} on {Server}: {Reason}", update.Name, server.Name, result.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Couldn't update plugins");
            }
            finally
            {
                _updates.Release();
            }
        }

        private Task<OperationResult> SetAsync(Caller caller, TorchInstance server, StoredPlugin plugin, bool required, bool autoUpdate) =>
            _machines.ExecuteAsync(caller, server.MachineId, MachineOperations.SetPlugin, server.InstanceID, new PluginChoice
            {
                Id = plugin.Id,
                Name = plugin.Name,
                Version = plugin.Version,
                Hash = plugin.Hash,
                Required = required,
                AutoUpdate = autoUpdate
            });

        private static bool IsEnough(string version, PluginDependency dependency) =>
            dependency.MinVersion.Length == 0 || PluginPackage.CompareVersions(version, dependency.MinVersion) >= 0;
    }
}
