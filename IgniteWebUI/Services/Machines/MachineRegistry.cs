using System.Collections.Concurrent;
using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using Microsoft.AspNetCore.SignalR;

namespace IgniteWebUI.Services.Machines
{
    /// <summary>The machines that are connected right now, and the way to ask them to do something.</summary>
    public class MachineRegistry(IHubContext<MachineHub> hub)
    {
        // A little longer than the manager's own limit, so its explanation arrives first.
        private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(75);

        private readonly ConcurrentDictionary<string, ConnectedMachine> _machines = new();
        private readonly ConcurrentDictionary<string, GameDescriptor> _games = new();
        private const string NotConnected = "The machine isn't connected. Check that it is on, and that the Ignite Manager runs on it.";

        private readonly ConcurrentDictionary<string, PendingOperation> _pending = new();

        /// <summary>Raised when a machine connects or disconnects, or something about it changes.</summary>
        public event Action? Changed;

        public ICollection<ConnectedMachine> Machines => _machines.Values;

        public ConnectedMachine? Find(string? machineId) => machineId != null && _machines.TryGetValue(machineId, out var machine) ? machine : null;

        /// <summary>The game of a server. Stays known after its machine disconnects, until the site restarts.</summary>
        public GameDescriptor? FindGame(string? machineId, string? gameId) =>
            _games.TryGetValue($"{machineId}/{gameId}", out var game) ? game : null;

        public async Task<OperationResult> ExecuteAsync(string? machineId, string operation, string serverId = "", object? payload = null)
        {
            if (Find(machineId) is not { } machine)
                return OperationResult.Fail(NotConnected);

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
                if (Find(machineId)?.ConnectionId != machine.ConnectionId)
                    return OperationResult.Fail(NotConnected);

                await hub.Clients.Client(machine.ConnectionId).SendAsync(MachineProtocol.Execute, request);
                return await pending.Result.Task.WaitAsync(OperationTimeout);
            }
            catch (TimeoutException)
            {
                return OperationResult.Fail("The machine didn't answer in time. It may still be working on it, so look again in a moment.");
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
                pending.Result.TrySetResult(OperationResult.Fail("The connection to the machine was lost."));
        }

        private sealed record PendingOperation(string ConnectionId)
        {
            public TaskCompletionSource<OperationResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public sealed record ConnectedMachine(string Id, string ConnectionId, MachineInfo Info, string Address, Action Abort);
}
