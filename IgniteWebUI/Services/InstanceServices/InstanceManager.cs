using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using IgniteAPI.DTOs.Instances;
using IgniteAPI.Machines;
using IgniteAPI.Models;
using IgniteAPI.Models.Configs;
using IgniteAPI.Models.Schema;
using IgniteAPI.Models.SE1;
using IgniteWebUI.Models;
using IgniteWebUI.Services.SQL;

namespace IgniteWebUI.Services.InstanceServices
{
    /// <summary>
    /// Every server the website knows. Machines decide which servers exist, and this keeps the last known list so
    /// servers still show, as offline, while their machine isn't connected.
    /// </summary>
    public class InstanceManager
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<InstanceManager> _logger;
        private readonly SemaphoreSlim _syncGate = new(1, 1);
        private readonly HashSet<string> _removedMachines = [];
        private InstanceMetricsService? _metricsService;

        public ConcurrentDictionary<string, TorchInstance> ActiveInstances { get; private set; } = new();

        public event Action<string>? OnChange;
        private void NotifyStateChanged(string instanceid) => OnChange?.Invoke(instanceid);

        public InstanceManager(IServiceScopeFactory scopeFactory, ILogger<InstanceManager> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        public void SetMetricsService(InstanceMetricsService metricsService)
        {
            _metricsService = metricsService;
        }

        /// <summary>Loads the servers from last time. Runs once, before any machine can connect.</summary>
        public async Task LoadAsync()
        {
            using var scope = _scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var saved = await database.ConfiguredInstances.AsNoTracking().Where(i => i.MachineId != null).ToListAsync();
            foreach (var configured in saved)
            {
                ActiveInstances[configured.InstanceID] = new TorchInstance
                {
                    InstanceID = configured.InstanceID,
                    MachineId = configured.MachineId,
                    GameId = configured.GameId,
                    Name = configured.Name,
                    MachineName = configured.MachineName,
                    IPAddress = configured.IPAddress,
                    GamePort = configured.GamePort,
                    ProfileName = configured.ProfileName,
                    TargetWorld = configured.TargetWorld,
                    TorchVersion = configured.TorchVersion,
                    IsOnline = false,
                    ServerStatus = ServerStatusEnum.Offline
                };
            }
        }

        /// <summary>Applies a machine's complete list of servers: adds new ones, updates the rest, drops deleted ones.</summary>
        public async Task SyncServersAsync(string machineId, string machineName, string address, IReadOnlyCollection<ServerSnapshot> servers)
        {
            await _syncGate.WaitAsync();
            try
            {
                // A last report can still be on its way when a machine is removed.
                if (servers.Count > 0 && _removedMachines.Contains(machineId))
                    return;

                var saveNeeded = false;
                var changed = new List<string>();

                foreach (var server in servers)
                {
                    if (!Guid.TryParse(server.Id, out _))
                        continue;

                    var instance = ActiveInstances.GetOrAdd(server.Id, id => new TorchInstance { InstanceID = id, MachineId = machineId });
                    if (instance.MachineId != machineId)
                    {
                        _logger.LogWarning("{Machine} reported a server that belongs to another machine", machineName);
                        continue;
                    }

                    saveNeeded |= instance.GameId != server.GameId || instance.Name != server.Name
                        || instance.MachineName != machineName || instance.IPAddress != address
                        || instance.GamePort != (server.Port ?? 0);

                    instance.GameId = server.GameId;
                    instance.Name = server.Name;
                    instance.MachineName = machineName;
                    instance.IPAddress = address;
                    instance.GamePort = server.Port ?? 0;
                    instance.ServerStatus = ToStatus(server.State);
                    instance.StateMessage = server.Message;
                    instance.IsOnline = true;
                    instance.LastUpdate = DateTime.UtcNow;
                    instance.StateTime = Since(server.StateSince);
                    instance.GameUpTime = server.State == ServerState.Running ? instance.StateTime : TimeSpan.Zero;
                    if (server.State is not (ServerState.Running or ServerState.Stopping))
                        ClearLiveValues(instance);
                    changed.Add(server.Id);
                }

                var current = servers.Select(s => s.Id).ToHashSet();
                foreach (var gone in ActiveInstances.Values.Where(i => i.MachineId == machineId && !current.Contains(i.InstanceID)).ToList())
                {
                    Forget(gone.InstanceID);
                    changed.Add(gone.InstanceID);
                    saveNeeded = true;
                }

                if (saveNeeded)
                    await SaveAsync(machineId);
                changed.ForEach(NotifyStateChanged);
            }
            finally
            {
                _syncGate.Release();
            }
        }

        public void SetMachineOffline(string machineId)
        {
            foreach (var instance in ActiveInstances.Values.Where(i => i.MachineId == machineId))
            {
                instance.IsOnline = false;
                instance.ServerStatus = ServerStatusEnum.Offline;
                instance.StateMessage = null;
                instance.GameUpTime = TimeSpan.Zero;
                ClearLiveValues(instance);
                NotifyStateChanged(instance.InstanceID);
            }
        }

        /// <summary>Forgets a machine's servers. They stay on the machine itself.</summary>
        public async Task RemoveMachineAsync(string machineId)
        {
            await _syncGate.WaitAsync();
            _removedMachines.Add(machineId);
            _syncGate.Release();
            await SyncServersAsync(machineId, "", "", []);
        }

        /// <summary>
        /// Applies what a running game reports about itself. The name, machine, port and state come from the manager
        /// instead, because it also knows them while the game isn't running.
        /// </summary>
        public void UpdateStatus(string instanceId, TorchInstanceBase status)
        {
            if (!ActiveInstances.TryGetValue(instanceId, out var instance))
                return;

            instance.ProfileName = status.ProfileName;
            instance.TargetWorld = status.TargetWorld;
            instance.TorchVersion = status.TorchVersion;
            instance.CurrentStateCmd = status.CurrentStateCmd;
            instance.SimSpeed = status.SimSpeed;
            instance.PlayersOnline = status.PlayersOnline;
            instance.TotalGrids = status.TotalGrids;
            instance.LastUpdate = DateTime.UtcNow;
            if (status.GameUpTime > TimeSpan.Zero)
                instance.GameUpTime = status.GameUpTime;

            _metricsService?.RecordMetrics(instanceId, instance);
            NotifyStateChanged(instanceId);
        }

        public bool UpdateProfiles(string? instanceid, List<ProfileCfg> profileCfgs)
        {
            if (string.IsNullOrWhiteSpace(instanceid) || !ActiveInstances.TryGetValue(instanceid, out var instance))
                return false;

            instance.Profiles = profileCfgs;
            NotifyStateChanged(instance.InstanceID);
            return true;
        }

        public bool UpdateWorlds(string? instanceid, List<WorldInfo> worlds, bool isCustomWorlds = false)
        {
            if (string.IsNullOrWhiteSpace(instanceid) || !ActiveInstances.TryGetValue(instanceid, out var instance))
                return false;

            if (isCustomWorlds)
                instance.CustomWorlds = worlds;
            else
                instance.WorldInfos = worlds;

            NotifyStateChanged(instance.InstanceID);
            return true;
        }

        public bool UpdateDedicatedConfig(string? instanceid, string profileName, ConfigDedicatedSE1 config)
        {
            if (string.IsNullOrWhiteSpace(instanceid) || config == null || !ActiveInstances.TryGetValue(instanceid, out var instance))
                return false;

            instance.DedicatedConfigs[profileName] = config;
            NotifyStateChanged(instance.InstanceID);
            return true;
        }

        public TorchInstance? GetInstanceByID(string instanceID)
        {
            if (string.IsNullOrWhiteSpace(instanceID))
                return null;

            if (ActiveInstances.TryGetValue(instanceID, out var exact))
                return exact;

            // Links use the last 6 characters. Only return an instance when exactly one matches.
            if (instanceID.Length != 6)
                return null;

            var matches = ActiveInstances.Values
                .Where(i => i.InstanceID.EndsWith(instanceID, StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        public string GetInstanceName(string instanceId)
        {
            //Should we be using getinstancebyid here and return instance.Name?
            if (ActiveInstances.TryGetValue(instanceId, out var instance))
                return instance.Name ?? instanceId;
            return instanceId;
        }

        private async Task SaveAsync(string machineId)
        {
            using var scope = _scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var saved = await database.ConfiguredInstances.Where(i => i.MachineId == machineId).ToDictionaryAsync(i => i.InstanceID);

            foreach (var instance in ActiveInstances.Values.Where(i => i.MachineId == machineId))
            {
                if (!saved.Remove(instance.InstanceID, out var row))
                {
                    row = new ConfiguredInstance { InstanceID = instance.InstanceID, MachineId = machineId };
                    database.ConfiguredInstances.Add(row);
                }

                row.GameId = instance.GameId;
                row.Name = instance.Name;
                row.MachineName = instance.MachineName;
                row.IPAddress = instance.IPAddress;
                row.GamePort = instance.GamePort;
                row.ProfileName = instance.ProfileName ?? string.Empty;
                row.TargetWorld = instance.TargetWorld ?? string.Empty;
                row.TorchVersion = instance.TorchVersion ?? string.Empty;
                row.LastUpdate = DateTime.UtcNow;
            }

            database.ConfiguredInstances.RemoveRange(saved.Values);
            await database.SaveChangesAsync();
        }

        private void Forget(string instanceId)
        {
            ActiveInstances.TryRemove(instanceId, out _);
            _metricsService?.ClearMetricsHistory(instanceId);
        }

        private static void ClearLiveValues(TorchInstance instance)
        {
            instance.SimSpeed = 0;
            instance.PlayersOnline = 0;
            instance.TotalGrids = 0;
        }

        // The machine's clock can be a little ahead of this one.
        private static TimeSpan Since(DateTime utc)
        {
            var elapsed = DateTime.UtcNow - utc;
            return elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
        }

        private static ServerStatusEnum ToStatus(ServerState state) => state switch
        {
            ServerState.Stopped => ServerStatusEnum.Stopped,
            ServerState.Installing => ServerStatusEnum.Initializing,
            ServerState.Starting => ServerStatusEnum.Starting,
            ServerState.Ready => ServerStatusEnum.Idle,
            ServerState.Running => ServerStatusEnum.Running,
            ServerState.Stopping => ServerStatusEnum.Stopping,
            _ => ServerStatusEnum.Error
        };
    }
}
