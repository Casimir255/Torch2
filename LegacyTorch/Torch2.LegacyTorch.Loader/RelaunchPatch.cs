using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Torch2.API.Plugins;
using NLog;

namespace Torch2.LegacyTorch
{
    /// <summary>
    /// Some plugins restart Torch by starting its program again and then ending this one. A second program would run the
    /// same server outside of the manager, so the manager is asked for a restart instead.
    /// </summary>
    internal static class RelaunchPatch
    {
        private static readonly Logger Log = LogManager.GetLogger("Torch");
        private static IPluginLoaderHost _host;

        [ThreadStatic]
        private static bool _isRelaunching;

        public static void Apply(IPluginLoaderHost host)
        {
            _host = host;
            var harmony = new Harmony("Torch2.LegacyTorch");
            var start = new HarmonyMethod(typeof(RelaunchPatch), nameof(Start_Prefix));
            foreach (var parameters in new[] { new[] { typeof(string) }, new[] { typeof(string), typeof(string) }, new[] { typeof(ProcessStartInfo) } })
                harmony.Patch(typeof(Process).GetMethod(nameof(Process.Start), BindingFlags.Public | BindingFlags.Static, null, parameters, null), start);
            harmony.Patch(typeof(Environment).GetMethod(nameof(Environment.Exit)), new HarmonyMethod(typeof(RelaunchPatch), nameof(Exit_Prefix)));
        }

        private static bool Start_Prefix(object[] __args, ref Process __result)
        {
            var file = __args[0] is ProcessStartInfo info ? info.FileName : __args[0] as string;
            if (string.IsNullOrEmpty(file) || !IsOwnProgram(file))
                return true;

            _isRelaunching = true;
            __result = Process.GetCurrentProcess();
            return false;
        }

        private static bool Exit_Prefix()
        {
            if (!_isRelaunching)
                return true;

            Log.Warn("A plugin asked for a restart");
            try
            {
                _host.RestartAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                // The manager starts a server again that ends by itself.
                Log.Error(ex, "The manager couldn't restart the server, so it ends now");
                return true;
            }

            // The plugin expects that nothing runs after this. The manager ends the server.
            Thread.Sleep(Timeout.Infinite);
            return false;
        }

        private static bool IsOwnProgram(string file)
        {
            try
            {
                return Path.GetFullPath(file.Trim('"')).Equals(Path.GetFullPath(Assembly.GetEntryAssembly().Location), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                return false;
            }
        }
    }
}
