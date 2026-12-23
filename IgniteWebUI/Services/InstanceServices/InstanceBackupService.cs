using System.Text.Json;
using IgniteAPI.Machines;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.InstanceServices
{
    /// <summary>Passes on what machines report about their backups. The machines keep it, so nothing is stored here.</summary>
    public class InstanceBackupService : IServerEventHandler
    {
        public IReadOnlyList<string> HandledEvents { get; } = [ServerEvents.Backups];

        /// <summary>The id of the server and its new status.</summary>
        public event Action<string, BackupStatus>? OnChange;

        public void Handle(string instanceId, ServerEvent serverEvent)
        {
            if (serverEvent.Payload.Deserialize<BackupStatus>(MachineProtocol.JsonOptions) is { } status)
                OnChange?.Invoke(instanceId, status);
        }
    }
}
