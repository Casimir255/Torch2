using System;
using System.Collections.Generic;
using System.IO;

namespace InstanceUtils.Services.Networking
{
    /// <summary>The named pipe on which each running server takes commands from the console client.</summary>
    public static class CommandPipe
    {
        private const string Prefix = "ignite-cli-pipe-";
        private const string PipeFolder = @"\\.\pipe\";

        public static string NameFor(Guid instanceId) => Prefix + instanceId.ToString("N");

        /// <summary>The IDs of every server running on this machine, no matter who started it.</summary>
        public static List<Guid> FindServers()
        {
            var ids = new List<Guid>();
            foreach (var path in Directory.GetFiles(PipeFolder, Prefix + "*"))
            {
                var name = path.Substring(PipeFolder.Length);
                if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
                    && Guid.TryParseExact(name.Substring(Prefix.Length), "N", out var id))
                    ids.Add(id);
            }

            return ids;
        }
    }
}
