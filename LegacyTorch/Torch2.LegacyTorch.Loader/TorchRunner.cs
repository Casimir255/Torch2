using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Torch2.API.Plugins;
using NLog;
using Torch;
using Torch.API;
using Torch.API.Managers;
using Torch.Commands;
using Torch.Managers;
using Torch.Server;

namespace Torch2.LegacyTorch
{
    /// <summary>Starts Torch with the chosen plugins, and passes on what happens on the server.</summary>
    internal sealed class TorchRunner
    {
        private const string PluginFolder = "Plugins";

        // The zips that were copied for the last start, one per line.
        private const string CopiesFile = "copied-by-torch2.txt";

        private static readonly Logger Log = LogManager.GetLogger("Torch");

        private readonly IPluginLoaderHost _host;
        private readonly TorchServer _server;
        private readonly IReadOnlyList<PluginToLoad> _plugins;

        private TorchRunner(IPluginLoaderHost host, IReadOnlyList<PluginToLoad> plugins)
        {
            _host = host;
            _plugins = plugins;

            Torch2Host.PluginFolder = CopyPlugins(Path.Combine(host.DataFolder, PluginFolder), plugins);
            Torch2Host.IsProvided = Libraries.IsProvided;
            Torch2Host.Prepare = OldLogCalls.Replace;
            Torch2Host.ShowProgress = host.ShowProgress;
            Torch2Host.ChatReceived = host.ChatReceived;
            Torch2Host.Restart = Restart;
            Torch2Host.Stop = host.Stop;
            RelaunchPatch.Apply(host);
            LogTargets.Add();

            _server = new TorchServer(LoadConfig(host, plugins));
            _ = new Initializer(_server);
            _server.Init();
            PluginControls.Create(_server.Managers.GetManager<PluginManager>());
        }

        public static TorchRunner Start(IPluginLoaderHost host, IReadOnlyList<PluginToLoad> plugins)
        {
            var runner = new TorchRunner(host, plugins);
            var manager = runner._server.Managers.GetManager<PluginManager>();
            foreach (var plugin in plugins)
            {
                var id = ToGuid(plugin);
                if (manager.Problems.TryGetValue(id, out var problem))
                    plugin.Problem = problem;
                else if (!manager.Plugins.ContainsKey(id))
                    plugin.Problem = "Torch didn't load it. The server's console has the details.";
            }

            return runner;
        }

        public void StartGame()
        {
            // Some plugins hold the start here until they are ready.
            var names = _plugins.Where(p => p.Problem == null).Select(p => p.Name).ToList();
            if (names.Count > 0)
                _host.ShowProgress($"Waiting for {string.Join(", ", names)}");
            _server.LoadInstance();
            _server.Start();
        }

        public async Task<string> RunCommandAsync(string command)
        {
            var commands = _server.CurrentSession?.Managers.GetManager<CommandManager>();
            if (commands == null)
                return null;

            var answers = new List<string>();
            var isDone = false;
            var isKnown = await _server.InvokeAsync(() => commands.HandleCommandFromServer("!" + command.TrimStart('!'), answer =>
            {
                lock (answers)
                {
                    // Some plugins answer later, for example when they measured something for a while.
                    if (isDone)
                        Log.Info(answer.Message);
                    else
                        answers.Add(answer.Message);
                }
            }));

            lock (answers)
            {
                isDone = true;
                return isKnown ? string.Join(Environment.NewLine, answers) : null;
            }
        }

        public void Close() => _server.Destroy();

        private void Restart() => _host.RestartAsync().ContinueWith(
            t => Log.Error($"The server couldn't restart. {t.Exception.InnerException.Message}"), TaskContinuationOptions.OnlyOnFaulted);

        /// <summary>Puts the zips where plugins expect them. Torch may delete a zip, so it never gets the original.</summary>
        private static string CopyPlugins(string folder, IReadOnlyList<PluginToLoad> plugins)
        {
            Directory.CreateDirectory(folder);
            var list = Path.Combine(folder, CopiesFile);
            foreach (var name in File.Exists(list) ? File.ReadAllLines(list) : Array.Empty<string>())
                File.Delete(Path.Combine(folder, Path.GetFileName(name)));

            var copies = plugins.ToDictionary(p => string.Concat(p.Name.Split(Path.GetInvalidFileNameChars())) + ".zip", p => p.Assembly, StringComparer.OrdinalIgnoreCase);
            File.WriteAllLines(list, copies.Keys);
            foreach (var copy in copies)
                File.Copy(copy.Value, Path.Combine(folder, copy.Key), true);
            return folder;
        }

        private static TorchConfig LoadConfig(IPluginLoaderHost host, IReadOnlyList<PluginToLoad> plugins)
        {
            var file = Path.Combine(host.DataFolder, "Torch.cfg");
            var isNew = !File.Exists(file);
            var saved = Persistent<TorchConfig>.Load(file);
            var config = saved.Data;
            config.Persistent = saved;

            // Afterwards it belongs to the plugins. Nexus gives the server another name, and restarts it when that isn't kept.
            if (isNew)
                config.InstanceName = host.ServerName;
            config.InstancePath = host.DataFolder;
            config.NoGui = true;
            config.LocalPlugins = false;
            config.Plugins = plugins.Select(ToGuid).ToList();
            saved.Save();
            return config;
        }

        private static Guid ToGuid(PluginToLoad plugin) => Guid.Parse(plugin.Id.Substring(plugin.Id.IndexOf('-') + 1));
    }
}
