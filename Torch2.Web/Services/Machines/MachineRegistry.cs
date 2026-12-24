using System.Collections.Concurrent;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Web.Services.Accounts;
using Microsoft.AspNetCore.SignalR;

namespace Torch2.Web.Services.Machines
{
    /// <summary>The machines that are connected right now, and the way to ask them to do something.</summary>
    public class MachineRegistry(IHubContext<MachineHub> hub, AccessService access, HistoryService history)
    {
        // A little longer than the manager's own limit, so its explanation arrives first.
        internal TimeSpan OperationTimeout { get; set; } = TimeSpan.FromSeconds(75);

        private readonly ConcurrentDictionary<string, ConnectedMachine> _machines = new();
        private readonly ConcurrentDictionary<string, GameDescriptor> _games = new();
        private const string NotConnected = "The machine isn't connected. Check that it is on, and that the Torch2 Manager runs on it.";
        private const string ConnectionLost = "The connection to the machine was lost.";

        private readonly ConcurrentDictionary<string, PendingOperation> _pending = new();

        /// <summary>Raised when a machine connects or disconnects, or something about it changes.</summary>
        public event Action? Changed;

        public ICollection<ConnectedMachine> Machines => _machines.Values;

        public ConnectedMachine? Find(string? machineId) => machineId != null && _machines.TryGetValue(machineId, out var machine) ? machine : null;

        /// <summary>The game of a server. Stays known after its machine disconnects, until the site restarts.</summary>
        public GameDescriptor? FindGame(string? machineId, string? gameId) =>
            _games.TryGetValue($"{machineId}/{gameId}", out var game) ? game : null;

        /// <summary>Asks a machine to do something, when the caller may do that. What people change goes into the history.</summary>
        public async Task<OperationResult> ExecuteAsync(Caller caller, string? machineId, string operation, string serverId = "", object? payload = null)
        {
            var game = payload is CreateServerRequest creating ? FindGame(machineId, creating.GameId)
                : access.FindServer(serverId) is { } server ? FindGame(server.MachineId, server.GameId) : null;
            var rule = OperationRules.Of(operation, serverId, payload, game);
            if (Refuse(caller, rule, serverId) is { } refused)
                return OperationResult.Fail(refused);
            if (payload is PluginUserRequest plugin)
            {
                plugin.User = access.DescribeForPlugin(caller, plugin.PluginId, serverId);
                if (plugin.User is { MayDoEverything: false, MayUsePages: false, Permissions.Count: 0 })
                    return OperationResult.Fail(AccessService.Refused);
            }

            if (Find(machineId) is not { } machine)
                return OperationResult.Fail(NotConnected);

            // The machine shows this name, so it has to be the real one.
            if (caller.UserId != null)
                SetUser(payload, caller.Name);

            var serverName = access.FindServer(serverId)?.Name;
            var (result, answered) = await SendAsync(machine, operation, serverId, payload);
            if (!answered)
                rule = rule with { Done = rule.Done == null ? null : rule.Done + ", but the machine didn't say if it worked" };
            if ((result.Success || !answered) && rule.ChangesSomething && rule.Done != null)
                await RememberAsync(caller, rule, machine, operation, serverId, serverName, payload, result);
            return result;
        }

        private string? Refuse(Caller caller, OperationRule rule, string serverId)
        {
            if (rule.ChangesSomething && caller.Preview != null)
                return AccessService.OnlyLooking;
            return rule.Permissions.All(p => access.Can(caller, p, Permissions.IsOnServers(p) ? serverId : null)) ? null : AccessService.Refused;
        }

        private static void SetUser(object? payload, string name)
        {
            if (payload is FeatureRequest feature)
                feature.User = name;
            else if (payload is FileChangeRequest change)
                change.User = name;
            else if (payload is UndoFileRequest undo)
                undo.User = name;
        }

        private Task RememberAsync(
            Caller caller, OperationRule rule, ConnectedMachine machine, string operation, string serverId, string? serverName, object? payload, OperationResult result)
        {
            if (operation == MachineOperations.CreateServer && result.Data?.Deserialize<ServerSnapshot>(MachineProtocol.JsonOptions) is { } created)
                return history.AddAsync(caller, rule.Done!, created.Id, created.Name);
            if (serverId.Length == 0)
                return history.AddAsync(caller, $"{rule.Done} on {machine.Info.MachineName}");

            var player = payload is FeatureRequest { Feature: WellKnownFeatures.Players, Args.ValueKind: JsonValueKind.Object } request
                && request.Args.TryGetProperty(PlayerInput.Player, out var id) ? id.ToString() : null;
            return history.AddAsync(caller, rule.Done!, serverId, serverName, player);
        }

        /// <summary>Answered is false when the machine got the request but nobody knows what came of it.</summary>
        private async Task<(OperationResult Result, bool Answered)> SendAsync(ConnectedMachine machine, string operation, string serverId, object? payload)
        {
            var request = new OperationRequest
            {
                Id = Guid.NewGuid().ToString("N"),
                Operation = operation,
                ServerId = serverId,
                Payload = JsonSerializer.SerializeToElement(payload, MachineProtocol.JsonOptions)
            };
            var pending = new PendingOperation(machine.ConnectionId);
            _pending[request.Id] = pending;
            try
            {
                // It may have disconnected before the operation was added, and then nothing would end the wait.
                if (Find(machine.Id)?.ConnectionId != machine.ConnectionId)
                    return (OperationResult.Fail(NotConnected), true);

                await hub.Clients.Client(machine.ConnectionId).SendAsync(MachineProtocol.Execute, request);
                var result = await pending.Result.Task.WaitAsync(OperationTimeout);
                return (result, result.Message != ConnectionLost);
            }
            catch (TimeoutException)
            {
                return (OperationResult.Fail("The machine didn't answer in time. It may still be working on it, so look again in a moment."), false);
            }
            finally
            {
                _pending.TryRemove(request.Id, out _);
            }
        }

        internal void Connect(ConnectedMachine machine)
        {
            foreach (var game in machine.Info.Games)
                _games[$"{machine.Id}/{game.Id}"] = game;

            _machines.TryGetValue(machine.Id, out var previous);
            _machines[machine.Id] = machine;
            if (previous != null && previous.ConnectionId != machine.ConnectionId)
            {
                FailPending(previous.ConnectionId);
                previous.Abort();
            }

            Changed?.Invoke();
        }

        internal void Update(string machineId, MachineReport report)
        {
            if (Find(machineId) is not { } machine)
                return;

            machine.Info.MachineName = report.MachineName;
            machine.Info.LowDiskFree = report.LowDiskFree;
            Changed?.Invoke();
        }

        /// <summary>Ends the machine's connection. Remove its key first, or it connects again.</summary>
        internal void Drop(string machineId)
        {
            if (Find(machineId) is { } machine && Disconnect(machineId, machine.ConnectionId))
                machine.Abort();
        }

        /// <summary>Returns false when the machine already has a newer connection.</summary>
        internal bool Disconnect(string machineId, string connectionId)
        {
            FailPending(connectionId);
            if (Find(machineId) is not { } machine || machine.ConnectionId != connectionId)
                return false;

            _machines.TryRemove(new(machineId, machine));
            Changed?.Invoke();
            return true;
        }

        internal bool IsCurrent(string machineId, string connectionId) => Find(machineId)?.ConnectionId == connectionId;

        internal void Complete(string connectionId, OperationResult result)
        {
            if (_pending.TryGetValue(result.Id, out var pending) && pending.ConnectionId == connectionId)
                pending.Result.TrySetResult(result);
        }

        private void FailPending(string connectionId)
        {
            foreach (var pending in _pending.Values.Where(p => p.ConnectionId == connectionId))
                pending.Result.TrySetResult(OperationResult.Fail(ConnectionLost));
        }

        private sealed record PendingOperation(string ConnectionId)
        {
            public TaskCompletionSource<OperationResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public sealed record ConnectedMachine(string Id, string ConnectionId, MachineInfo Info, string Address, Action Abort);
}
