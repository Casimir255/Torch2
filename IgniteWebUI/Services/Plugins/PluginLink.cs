using System.Text.Json;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.Plugins
{
    /// <summary>Connects a plugin's website part with its part on each server.</summary>
    public class PluginLink(MachineRegistry machines, ILogger<PluginLink> logger) : IServerEventHandler
    {
        public IReadOnlyList<string> HandledEvents { get; } = [ServerEvents.PluginMessage];

        /// <summary>A server's id and what one of its plugins sent.</summary>
        public event Action<string, PluginMessage>? Received;

        public async Task<JsonElement?> CallAsync(Caller caller, TorchInstance server, string pluginId, string name, object? payload)
        {
            var result = await machines.ExecuteAsync(caller, server.MachineId, MachineOperations.CallPlugin, server.InstanceID, new PluginCall
            {
                PluginId = pluginId, Name = name, Payload = JsonSerializer.SerializeToElement(payload, MachineProtocol.JsonOptions)
            });
            return result.Success ? result.Data : throw new PluginCallException(result.Message ?? "The plugin didn't answer.");
        }

        public void Handle(string instanceId, ServerEvent serverEvent)
        {
            if (serverEvent.Payload.Deserialize<PluginMessage>(MachineProtocol.JsonOptions) is not { } message)
                return;

            foreach (var handler in Received?.GetInvocationList() ?? [])
            {
                try
                {
                    ((Action<string, PluginMessage>)handler)(instanceId, message);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "A page of the plugin {Plugin} couldn't handle '{Message}'", message.PluginId, message.Name);
                }
            }
        }
    }

    /// <summary>A plugin couldn't answer. The message is for the user.</summary>
    public class PluginCallException(string message) : Exception(message);
}
