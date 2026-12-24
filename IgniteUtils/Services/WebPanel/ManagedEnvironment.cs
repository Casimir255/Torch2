#nullable enable
using System;
using System.Collections.Generic;
using IgniteAPI.Links;

namespace InstanceUtils.Services.WebPanel
{
    /// <summary>What the Ignite Manager decided for this process. Empty when it was started by hand.</summary>
    public static class ManagedEnvironment
    {
        public static bool IsManaged => LinkClient.IsManaged;

        public static Guid? ServerId => IsManaged && Guid.TryParse(Get(LinkEnvironment.ServerId), out var id) ? id : null;

        public static string? ServerName => IsManaged ? Get(LinkEnvironment.ServerName) : null;

        /// <summary>The folder for everything that belongs to this server. Several servers share one program folder.</summary>
        public static string DataDirectory => (IsManaged ? Get(LinkEnvironment.DataDirectory) : null) ?? AppContext.BaseDirectory;

        /// <summary>The game's folder, which the manager installs and updates.</summary>
        public static string? GameDirectory => IsManaged ? Get(LinkEnvironment.GameDirectory) : null;

        public static int? Port => IsManaged && int.TryParse(Get(LinkEnvironment.Port), out var port) ? port : null;

        /// <summary>The world to start with.</summary>
        public static string? World => IsManaged ? Get(LinkEnvironment.World) : null;

        /// <summary>What the first world is made from.</summary>
        public static string? WorldTemplate => IsManaged ? Get(LinkEnvironment.WorldTemplate) : null;

        /// <summary>
        /// Takes over settings that changed since this process started. The game's folder stays, because its files
        /// are loaded already.
        /// </summary>
        public static void Update(IReadOnlyDictionary<string, string> environment)
        {
            foreach (var name in new[] { LinkEnvironment.Port, LinkEnvironment.World, LinkEnvironment.WorldTemplate })
            {
                if (environment.TryGetValue(name, out var value))
                    Environment.SetEnvironmentVariable(name, value);
            }
        }

        /// <summary>False when the server is only opened to change its worlds.</summary>
        public static bool StartGame => IsManaged && Get(LinkEnvironment.StartGame) == "1";

        private static string? Get(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }
}
