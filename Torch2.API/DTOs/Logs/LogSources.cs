using System;

namespace Torch2.API.DTOs.Logs
{
    /// <summary>Which program a log line comes from, going by the name of its logger.</summary>
    public static class LogSources
    {
        public const string Torch2 = "Torch2";
        public const string Keen = "Keen";
        public const string Torch = "Torch";
        public const string Plugins = "Plugins";
        public const string Website = "Website";

        /// <summary>What a program without its own logging writes to its console.</summary>
        public const string Console = "Console";

        /// <summary>Every source, in the order to show them.</summary>
        public static readonly string[] All = { Torch2, Keen, Torch, Plugins, Console, Website };

        public static string Of(LogLine line)
        {
            // Servers from before LoggerName was sent put the logger's name in the other one.
            var logger = string.IsNullOrEmpty(line.LoggerName) ? line.InstanceName ?? "" : line.LoggerName;
            var dot = logger.IndexOf('.');
            switch (dot < 0 ? logger : logger.Substring(0, dot))
            {
                case "Keen":
                    return Keen;

                // "Manager" and "Install" are lines the manager adds to a server's log itself.
                case "" or "Manager" or "Install":
                    return Torch2;

                // Old plugins see the support for them as Torch itself.
                case "Torch2":
                    return IsPartOf(logger, "Torch2.Web") ? Website : IsPartOf(logger, "Torch2.LegacyTorch") ? Torch : Torch2;

                // Servers that kept running while the manager was updated from a version with these names.
                case "IgniteSE1" or "InstanceUtils" or "IgniteAPI":
                    return Torch2;

                // The names without "Torch" are loggers of Torch 1.
                case "Torch" or "InstanceManager" or "Chat" or "Config" or "GameAnalytics" or "Generator" or "SteamWorkshopService":
                    return Torch;

                case "Console":
                    return Console;

                case "Microsoft" or "System":
                    return Website;

                default:
                    return Plugins;
            }
        }

        private static bool IsPartOf(string logger, string name) =>
            logger.StartsWith(name, StringComparison.Ordinal) && (logger.Length == name.Length || logger[name.Length] == '.');

        /// <summary>True for lines that only help to find a problem. The game writes thousands of them.</summary>
        public static bool IsDebug(LogLine line) =>
            "Debug".Equals(line.Level, StringComparison.OrdinalIgnoreCase) || "Trace".Equals(line.Level, StringComparison.OrdinalIgnoreCase);
    }
}
