using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torch2.API.Plugins;

namespace Torch2.LegacyTorch
{
    /// <summary>Runs plugins that were made for the old Torch, inside of Torch's own code.</summary>
    public sealed class TorchLoader : IPluginLoader
    {
        private TorchRunner _runner;

        public bool ReadsChat => true;

        // Torch's types can only be used once their libraries can be found, so they stay out of this class.
        public Task StartAsync(IPluginLoaderHost host, IReadOnlyList<PluginToLoad> plugins)
        {
            host.AddResolver(Libraries.Resolve);
            return RunAsync(() => _runner = TorchRunner.Start(host, plugins));
        }

        public Task GameStartingAsync() => RunAsync(_runner.StartGame);

        public Task<string> RunConsoleCommandAsync(string command) => _runner.RunCommandAsync(command);

        public void Close() => _runner.Close();

        // Torch started plugins on a thread that can create windows, and some do that without showing them.
        private static Task RunAsync(Action work)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    work();
                    done.SetResult(true);
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            }) { IsBackground = true, Name = "Torch" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return done.Task;
        }
    }
}
