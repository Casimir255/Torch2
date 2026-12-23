using System;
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

        /// <summary>False when the server is only opened to change its worlds and profiles.</summary>
        public static bool StartGame => IsManaged && Get(LinkEnvironment.StartGame) == "1";

        private static string? Get(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }
}
