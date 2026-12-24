using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using NLog;
using Torch.API.Plugins;

namespace Torch2.LegacyTorch
{
    /// <summary>
    /// Torch's window asked each plugin for its settings page when it started. Nobody sees these pages here, but some
    /// plugins use theirs later and crash the server without it. They need a thread that handles windows.
    /// </summary>
    internal static class PluginControls
    {
        private static readonly Logger Log = LogManager.GetLogger("Torch");
        private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

        public static void Create(IEnumerable<ITorchPlugin> plugins)
        {
            var pages = plugins.OfType<IWpfPlugin>().ToList();
            if (pages.Count == 0)
                return;

            var created = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
                {
                    Log.Debug(e.Exception, "A plugin's settings page had an error");
                    e.Handled = true;
                };
                foreach (var page in pages)
                    Create(page);
                created.Set();

                // Goes on until the server is gone. Some plugins still use their page while it stops.
                Dispatcher.Run();
            }) { IsBackground = true, Name = "Torch plugin pages" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            if (!created.Wait(LongestWait))
                Log.Warn("The plugins' settings pages take long to prepare, so the server goes on without waiting for them");
        }

        private static void Create(IWpfPlugin plugin)
        {
            try
            {
                plugin.GetControl();
            }
            catch (Exception ex)
            {
                // It only matters to the few plugins that use their page themselves.
                Log.Debug(ex, $"{plugin.Name} couldn't prepare its settings page");
            }
        }
    }
}
