using System.Text.Json;
using IgniteAPI.Machines;

namespace IgniteWebUI.Services.Machines
{
    /// <summary>Passes each server event to the handlers that asked for it. Unknown events are ignored.</summary>
    public class ServerEventDispatcher(IEnumerable<IServerEventHandler> handlers, ILogger<ServerEventDispatcher> logger)
    {
        private readonly ILookup<string, IServerEventHandler> _handlers = handlers
            .SelectMany(handler => handler.HandledEvents.Select(name => (name, handler)))
            .ToLookup(x => x.name, x => x.handler);

        public void Dispatch(ServerEvent serverEvent)
        {
            foreach (var handler in _handlers[serverEvent.Name])
            {
                try
                {
                    handler.Handle(serverEvent.ServerId, serverEvent);
                }
                catch (JsonException ex)
                {
                    logger.LogWarning("Ignored a '{Event}' event that couldn't be read: {Reason}", serverEvent.Name, ex.Message);
                }
            }
        }
    }
}
