using System.Text.Json;
using Torch2.API.Machines;
using Torch2.Web.Services.Machines;

namespace Torch2.Web.Services.InstanceServices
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
