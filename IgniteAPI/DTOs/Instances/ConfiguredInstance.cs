using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace IgniteAPI.DTOs.Instances
{
    public class ConfiguredInstance
    {
        public string InstanceID { get; set; }

        public string Name { get; set; }

        public string MachineName { get; set; }

        public string IPAddress { get; set; }

        public int GamePort { get; set; }

        /// <summary>The world the server is set to run. While it runs, it can still be on another one.</summary>
        public string TargetWorld { get; set; }

        public string TorchVersion { get; set; }

        /// <summary>The machine whose manager runs this server.</summary>
        public string? MachineId { get; set; }

        /// <summary>The game's id, as in <see cref="Games.GameDescriptor.Id"/>.</summary>
        public string? GameId { get; set; }


        [JsonIgnore]
        public DateTime LastUpdate { get; set; }



        public string GetShortId()
        {
            if (string.IsNullOrEmpty(InstanceID))
                return string.Empty;

            if (InstanceID.Length > 6)
            {
                return InstanceID.Substring(InstanceID.Length - 6, 6)
                                 .ToUpperInvariant();
            }

            return InstanceID;
        }
    }
}
