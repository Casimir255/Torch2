// Added for Torch2. Not part of Torch.
using System;

namespace Torch.API
{
    /// <summary>
    /// What Torch needs from the server it runs in. Torch no longer starts, stops or updates the server itself. All of
    /// it is set before the first use of Torch.
    /// </summary>
    public static class Torch2Host
    {
        /// <summary>The folder with the zips of the plugins to load.</summary>
        public static string PluginFolder { get; set; }

        /// <summary>True for a library in a plugin's zip that the server, the game or Torch already has in the same or a newer version.</summary>
        public static Func<byte[], bool> IsProvided { get; set; } = library => false;

        /// <summary>Gets each library of a plugin before it loads, and returns the one to load instead.</summary>
        public static Func<byte[], byte[]> Prepare { get; set; } = library => library;

        /// <summary>Shows what the server is waiting for.</summary>
        public static Action<string> ShowProgress { get; set; } = message => { };

        /// <summary>Gets the sender, the text and the channel of a chat message first. Returns true when nobody else should get it.</summary>
        public static Func<ulong, string, string, bool> ChatReceived { get; set; } = (sender, text, channel) => false;

        /// <summary>Asks for a clean stop and a new start.</summary>
        public static Action Restart { get; set; } = () => { };

        /// <summary>Asks for a clean stop.</summary>
        public static Action Stop { get; set; } = () => { };
    }
}
