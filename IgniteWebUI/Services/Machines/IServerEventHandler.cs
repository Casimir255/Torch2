using IgniteAPI.Machines;

namespace IgniteWebUI.Services.Machines
{
    /// <summary>
    /// Handles events that game servers send, such as log lines or status updates. Every implementation is found and
    /// registered automatically, so a new game can bring its own events without changes to the hub.
    /// </summary>
    public interface IServerEventHandler
    {
        /// <summary>The event names this handler responds to (e.g. <see cref="ServerEvents.Log"/>).</summary>
        IReadOnlyList<string> HandledEvents { get; }

        void Handle(string instanceId, ServerEvent serverEvent);
    }
}
