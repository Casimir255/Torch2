using System;
using System.IO;

namespace Torch2.API.Utils
{
    /// <summary>Torch2 was called Ignite until version 1.0.1-beta1. This takes over what setups from then still have.</summary>
    public static class OldNames
    {
        /// <summary>What the log source "Torch2" was called. Dashboards have it in their settings.</summary>
        public const string LogSource = "Ignite";

        private const string Prefix = "TORCH2_";
        private const string OldPrefix = "IGNITE_";

        /// <summary>Reads an environment variable, also when it still has its old name.</summary>
        public static string? GetVariable(string name, EnvironmentVariableTarget target = EnvironmentVariableTarget.Process) =>
            Environment.GetEnvironmentVariable(name, target)
            ?? (name.StartsWith(Prefix, StringComparison.Ordinal) ? Environment.GetEnvironmentVariable(OldPrefix + name.Substring(Prefix.Length), target) : null);

        /// <summary>Settings from then have the old program's path. An update leaves that program in place, so it would still start.</summary>
        public static string ServerProgram(string path)
        {
            const string old = "IgniteSE1.exe";
            return path.EndsWith(old, StringComparison.OrdinalIgnoreCase) ? path.Substring(0, path.Length - old.Length) + "Torch2.SE1.exe" : path;
        }

        /// <summary>
        /// Gives the website's settings file its new name. When both are there, somebody has put a backup from then into
        /// the folder, so that one counts and the other is kept beside it.
        /// </summary>
        public static void TakeOverWebsiteSettings(string folder)
        {
            var old = Path.Combine(folder, "IgniteWebUI.yml");
            if (!File.Exists(old))
                return;

            var file = Path.Combine(folder, "website.yml");
            if (File.Exists(file))
            {
                File.Copy(file, file + ".old", overwrite: true);
                File.Delete(file);
            }

            File.Move(old, file);
        }
    }
}
