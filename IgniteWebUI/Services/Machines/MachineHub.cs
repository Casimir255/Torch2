using IgniteAPI.Machines;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Plugins;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace IgniteWebUI.Services.Machines
{
    /// <summary>
    /// Where managers connect. The method names are in <see cref="MachineProtocol"/>. Everything a machine sends is
    /// checked against its own id, so one machine can't speak for another's servers.
    /// </summary>
    [Authorize(AuthenticationSchemes = MachineKeyAuthentication.SchemeName)]
    public class MachineHub(
        MachineRegistry registry, MachineKeys keys, InstanceManager instances, ServerPluginService plugins, ServerEventDispatcher events, ILogger<MachineHub> logger) : Hub
    {
        private string MachineId => Context.UserIdentifier ?? throw new HubException("Not signed in.");

        [HubMethodName(MachineProtocol.Hello)]
        public async Task HelloAsync(MachineInfo info)
        {
            if (info.ProtocolVersion != MachineProtocol.Version)
                throw new HubException("The manager and the website are different versions. Update the older one.");

            // The machine may have been removed between signing in and now.
            var machine = (await keys.ListAsync()).FirstOrDefault(m => m.Id == MachineId) ?? throw new HubException("This machine was removed.");
            info.MachineName = string.IsNullOrWhiteSpace(info.MachineName) ? machine.Name : info.MachineName[..Math.Min(info.MachineName.Length, 100)];

            var address = Context.GetHttpContext()?.Connection.RemoteIpAddress;
            var text = (address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address)?.ToString() ?? "";
            registry.Connect(new ConnectedMachine(MachineId, Context.ConnectionId, info, text, Context.Abort));
            await keys.SeenAsync(MachineId, info.MachineName);
            await instances.SyncServersAsync(MachineId, info.MachineName, text, info.Servers);

            // Not waited for, because the machine only takes requests once this is done.
            _ = plugins.UpdateAutomaticallyAsync(MachineId);
            logger.LogInformation("{Machine} connected with {Count} server(s)", info.MachineName, info.Servers.Count);
        }

        [HubMethodName(MachineProtocol.ReportServers)]
        public Task ReportServersAsync(List<ServerSnapshot> servers) =>
            registry.IsCurrent(MachineId, Context.ConnectionId) && registry.Find(MachineId) is { } machine
                ? instances.SyncServersAsync(MachineId, machine.Info.MachineName, machine.Address, servers)
                : Task.CompletedTask;

        [HubMethodName(MachineProtocol.ReportMachine)]
        public async Task ReportMachineAsync(MachineReport report)
        {
            if (!registry.IsCurrent(MachineId, Context.ConnectionId) || string.IsNullOrWhiteSpace(report.MachineName))
                return;

            report.MachineName = report.MachineName[..Math.Min(report.MachineName.Length, 100)];
            await keys.SeenAsync(MachineId, report.MachineName);
            registry.Update(MachineId, report);
        }

        [HubMethodName(MachineProtocol.ReportEvents)]
        public void ReportEvents(List<ServerEvent> batch)
        {
            if (!registry.IsCurrent(MachineId, Context.ConnectionId))
                return;

            foreach (var item in batch)
            {
                if (instances.ActiveInstances.TryGetValue(item.ServerId, out var instance) && instance.MachineId == MachineId)
                    events.Dispatch(item);
            }
        }

        [HubMethodName(MachineProtocol.CompleteOperation)]
        public void CompleteOperation(OperationResult result) => registry.Complete(Context.ConnectionId, result);

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            if (registry.Disconnect(MachineId, Context.ConnectionId))
            {
                instances.SetMachineOffline(MachineId);
                await keys.SeenAsync(MachineId);
                logger.LogInformation("Machine {MachineId} disconnected", MachineId);
            }
        }
    }
}
