using System.Text.Json;
using Torch2.API.DTOs.Chat;
using Torch2.API.DTOs.Instances;
using Torch2.API.Machines;
using Torch2.API.Models.Configs;
using Torch2.Web.Services.Machines;

namespace Torch2.Web.Services.InstanceServices
{
    /// <summary>Stores what servers report about themselves, so the instance pages can show it.</summary>
    public class InstanceEventHandler(InstanceManager instances, InstanceChatService chat) : IServerEventHandler
    {
        public IReadOnlyList<string> HandledEvents { get; } =
        [
            ServerEvents.Status, ServerEvents.Worlds, ServerEvents.WorldTemplates, ServerEvents.Chat
        ];

        public void Handle(string instanceId, ServerEvent serverEvent)
        {
            switch (serverEvent.Name)
            {
                case ServerEvents.Status when Read<TorchInstanceBase>(serverEvent) is { } status:
                    instances.UpdateStatus(instanceId, status);
                    break;
                case ServerEvents.Worlds when Read<List<WorldInfo>>(serverEvent) is { } worlds:
                    instances.UpdateWorlds(instanceId, worlds);
                    break;
                case ServerEvents.WorldTemplates when Read<List<WorldInfo>>(serverEvent) is { } templates:
                    instances.UpdateWorlds(instanceId, templates, isCustomWorlds: true);
                    break;
                case ServerEvents.Chat when Read<ChatMessage>(serverEvent) is { } message:
                    chat.Append(instanceId, message, instances.GetInstanceName(instanceId));
                    break;
            }
        }

        private static T? Read<T>(ServerEvent serverEvent) => serverEvent.Payload.Deserialize<T>(MachineProtocol.JsonOptions);
    }
}
