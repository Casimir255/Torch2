#nullable enable
using IgniteAPI.Links;
using IgniteAPI.Machines;

namespace InstanceUtils.Services.WebPanel
{
    /// <summary>
    /// The connection to the Ignite Manager that started this process. The manager passes events on to the website.
    /// Without a manager, everything sent here is ignored.
    /// </summary>
    public class ManagerLink
    {
        public LinkClient? Client { get; } = LinkClient.IsManaged ? LinkClient.FromEnvironment() : null;

        /// <summary>Sends an event to the website. See <see cref="ServerEvents"/> for the known names.</summary>
        public void Send(string name, object payload) => Client?.Send(name, payload);
    }
}
