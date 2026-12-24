using System;
using System.Collections.Generic;
using System.Text;
using Torch2.API.Models;

namespace Torch2.API.DTOs.Instances
{
    public class TorchInstanceBase : ConfiguredInstance
    {
        public bool IsOnline { get; set; } = true;
        public ServerStatusEnum ServerStatus { get; set; } = ServerStatusEnum.Initializing;
        public ServerStateCommand CurrentStateCmd { get; set; } = ServerStateCommand.Idle;
        public TimeSpan GameUpTime { get; set; }
        public TimeSpan StateTime { get; set; }

        public float SimSpeed { get; set; }

        public ushort PlayersOnline { get; set; }

        /// <summary>How many players fit, or 0 when that isn't known.</summary>
        public ushort MaxPlayers { get; set; }

        public uint TotalGrids { get; set; }

        /// <summary>Bytes that the game's C# code uses, with its mods and plugins, or 0 when that isn't known.</summary>
        public long ManagedMemory { get; set; }


        public string GetFormattedGameUptime()
        {
            var uptime = GameUpTime;

            if (uptime < TimeSpan.Zero)
                uptime = TimeSpan.Zero;

            return $"{uptime.Days:00}:{uptime.Hours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}";
        }


    }
}
