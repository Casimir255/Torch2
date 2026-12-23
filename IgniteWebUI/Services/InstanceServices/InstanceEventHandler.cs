using System.Text.Json;
using IgniteAPI.DTOs.Chat;
using IgniteAPI.DTOs.Instances;
using IgniteAPI.Machines;
using IgniteAPI.Models.Configs;
using IgniteAPI.Models.Schema;
using IgniteAPI.Models.SE1;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.InstanceServices
{
    /// <summary>Stores what servers report about themselves, so the instance pages can show it.</summary>
    public class InstanceEventHandler(InstanceManager instances, InstanceChatService chat) : IServerEventHandler
    {
        public IReadOnlyList<string> HandledEvents { get; } =
        [
            ServerEvents.Status, ServerEvents.Profiles, ServerEvents.Worlds,
            ServerEvents.WorldTemplates, ServerEvents.DedicatedConfig, ServerEvents.Chat
        ];

        public void Handle(string instanceId, ServerEvent serverEvent)
        {
            switch (serverEvent.Name)
            {
                case ServerEvents.Status when Read<TorchInstanceBase>(serverEvent) is { } status:
                    instances.UpdateStatus(instanceId, status);
                    break;
                case ServerEvents.Profiles when Read<List<ProfileCfg>>(serverEvent) is { } profiles:
                    instances.UpdateProfiles(instanceId, profiles);
                    break;
                case ServerEvents.Worlds when Read<List<WorldInfo>>(serverEvent) is { } worlds:
                    instances.UpdateWorlds(instanceId, worlds);
                    break;
                case ServerEvents.WorldTemplates when Read<List<WorldInfo>>(serverEvent) is { } templates:
                    instances.UpdateWorlds(instanceId, templates, isCustomWorlds: true);
                    break;
                case ServerEvents.DedicatedConfig when Read<DedicatedConfigReport>(serverEvent) is { Config: { } config } report:
                    instances.UpdateDedicatedConfig(instanceId, report.ProfileName, config);
                    break;
                case ServerEvents.Chat when Read<ChatMessage>(serverEvent) is { } message:
                    chat.Append(instanceId, message, instances.GetInstanceName(instanceId));
                    break;
            }
        }

        private static T? Read<T>(ServerEvent serverEvent) => serverEvent.Payload.Deserialize<T>(MachineProtocol.JsonOptions);
    }
}
