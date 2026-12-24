#nullable enable
using Torch2.API.Machines;
using Torch2.API.Plugins;
using NLog;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Torch2.PluginsAPI;

namespace Torch2.Utils.Plugins
{
    /// <summary>
    /// Loads the plugins that the manager listed for this server, and tells them what happens in the game. The game's
    /// own service calls the methods here at the right moments.
    /// </summary>
    public sealed class PluginHost : IPluginLoaderHost
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private readonly IPluginGame _game;
        private readonly PluginCommands _commands;
        private readonly PluginLoaders _loaders = new();
        private volatile IReadOnlyList<LoadedPlugin> _plugins = Array.Empty<LoadedPlugin>();
        private volatile IReadOnlyList<PluginToLoad> _listed = Array.Empty<PluginToLoad>();
        private volatile bool _worldIsLoaded;

        public PluginHost(IPluginGame game)
        {
            _game = game;
            _commands = new PluginCommands(game);
        }

        /// <summary>What it is doing while the server waits for it.</summary>
        public event Action<string>? Progress;

        /// <summary>A plugin loaded, failed, or needs a restart.</summary>
        public event Action? ReportsChanged;

        public List<PluginReport> Reports => _listed.Select(p => new PluginReport
        {
            Id = p.Id, Version = p.Version, Problem = p.Problem, Warnings = p.Warnings, NeedsRestart = Find(p.Id)?.Settings?.NeedsRestart == true
        }).ToList();

        /// <summary>Has a folder with a loader for each format besides the own one.</summary>
        public string LoaderFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "Loaders");

        /// <summary>True when the game doesn't have to show the chat to <see cref="ChatReceived(Player, string, string)"/>, because a loader does.</summary>
        public bool LoaderReadsChat => _loaders.Running.Any(l => l.ReadsChat);

        /// <summary>The first word of each plugin's commands.</summary>
        public IEnumerable<(string Name, string Description)> CommandNames => _commands.Groups;

        /// <summary>Loads the plugins, and lets them prepare before the game is created. That can take as long as they need.</summary>
        /// <exception cref="PluginException">A plugin that the server requires doesn't work.</exception>
        public async Task StartAsync()
        {
            var file = Path.Combine(_game.DataFolder, PluginLoadList.FileName);
            if (_listed.Count > 0 || !File.Exists(file))
                return;

            var list = JsonSerializer.Deserialize<PluginLoadList>(File.ReadAllText(file), MachineProtocol.JsonOptions)?.Plugins ?? new();
            var loaded = new List<LoadedPlugin>();
            var done = new List<PluginToLoad>();
            foreach (var plugin in list.Where(p => p.Format.Length == 0))
            {
                Progress?.Invoke($"Starting {plugin.Name}");
                plugin.Problem ??= await TryStartAsync(plugin, loaded);
                Report(plugin);
            }

            // These load together, because their loader decides about the order.
            foreach (var format in list.Where(p => p.Format.Length > 0).GroupBy(p => p.Format))
            {
                Progress?.Invoke($"Starting {string.Join(", ", format.Select(p => p.Name))}");
                await _loaders.StartAsync(LoaderFolder, format.Key, this, format.ToList());
                foreach (var plugin in format)
                    Report(plugin);
            }

            Progress?.Invoke("Loading the world");

            void Report(PluginToLoad plugin)
            {
                done.Add(plugin);
                _listed = done.ToList();
                _plugins = loaded.ToList();
                ReportsChanged?.Invoke();

                if (plugin.Problem == null)
                    Logger.Info($"Loaded the plugin {plugin.Name} {plugin.Version}");
                else if (plugin.Required)
                    throw new PluginException($"{plugin.Name} is required, but it didn't load. {plugin.Problem}");
                else
                    Logger.Error($"The server runs without the plugin {plugin.Name}. {plugin.Problem}");
            }
        }

        /// <summary>The game's settings are ready, and the game is created next. A loader can change them, and take as long as it needs.</summary>
        public async Task GameStartingAsync()
        {
            foreach (var loader in _loaders.Running)
                await loader.GameStartingAsync();
            if (_loaders.Running.Count > 0)
                Progress?.Invoke("Loading the world");
        }

        public void WorldLoaded()
        {
            _worldIsLoaded = true;
            ForEach("loading the world", plugin => plugin.Main?.WorldLoaded());
        }

        public void WorldSaved() => ForEach("saving the world", plugin => plugin.Main?.WorldSaved());

        public void WorldClosing()
        {
            if (!_worldIsLoaded)
                return;
            ForEach("closing the world", plugin => plugin.Main?.WorldClosing(), backwards: true);
            _worldIsLoaded = false;
        }

        /// <summary>The last thing that happens to the plugins, once the world is gone.</summary>
        public void Close()
        {
            ForEach("stopping", plugin => plugin.Dispose(), backwards: true);
            _plugins = Array.Empty<LoadedPlugin>();
            _loaders.Close();
        }

        public void PlayerJoined(Player player) => ForEach("a player joining", plugin => plugin.Players.RaiseJoined(player));

        public void PlayerLeft(Player player) => ForEach("a player leaving", plugin => plugin.Players.RaiseLeft(player));

        /// <summary>Handles a message from the game's chat. Has to be called on the game's thread.</summary>
        /// <returns>True when other players shouldn't get it.</returns>
        public bool ChatReceived(Player player, string text, string channel)
        {
            if (_plugins.Count == 0)
                return false;

            if (text.StartsWith("!") && PluginCommands.LooksLikeCommand(text.Substring(1)))
            {
                var run = new CommandRun(text.Substring(1).Trim(), new Caller(player, answer => _game.SendChat(answer, "Server", player)));
                if (_commands.Knows(run.Text))
                {
                    Logger.Info($"{player.Name} used {text}");
                    _ = RunCommandAsync(run);

                    // The loader adds the help for its own commands.
                    return !(_loaders.Running.Count > 0 && PluginCommands.IsHelp(run.Text));
                }

                foreach (var plugin in _plugins)
                {
                    plugin.Commands.RaiseUnknown(run);
                    if (run.Handled)
                        return true;
                }

                if (_commands.Groups.Any() && _loaders.Running.Count == 0)
                {
                    run.Caller.Respond("There is no such command. Type !help to see what you can use.");
                    return true;
                }
            }

            var message = new ChatMessage(player, text, channel);
            foreach (var plugin in _plugins)
                plugin.Chat.RaiseReceived(message);
            return message.Block;
        }

        /// <summary>Runs a console command that nothing else knows. Returns null when no loader knows it either.</summary>
        public async Task<string?> RunLoaderCommandAsync(string text)
        {
            foreach (var loader in _loaders.Running)
            {
                if (await loader.RunConsoleCommandAsync(text) is { } answer)
                    return answer;
            }

            return null;
        }

        /// <summary>Runs a command from the server's console and returns everything it answered.</summary>
        public async Task<string> RunConsoleCommandAsync(string text)
        {
            var answers = new StringBuilder();
            var run = new CommandRun(text, new Caller(null, answer =>
            {
                lock (answers)
                    answers.AppendLine(answer);
            }));
            try
            {
                await await _game.RunOnGameThreadAsync(() => RunCommandAsync(run));
            }
            catch (InvalidOperationException ex)
            {
                return ex.Message;
            }

            lock (answers)
                return answers.ToString().TrimEnd();
        }

        public void SaveSettings(SavePluginSettings request)
        {
            var settings = Get(request.PluginId).Settings ?? throw new PluginException("The plugin has no settings.");
            settings.Change(request.Values);
            ReportsChanged?.Invoke();
        }

        public Task<PageModel> OpenPageAsync(PageRequest request) =>
            RunForWebsiteAsync(request, plugin => _game.RunOnGameThreadAsync(() => Build(plugin, request).Model));

        /// <summary>Presses a button. The page is built again to find the button, and once more to show what changed.</summary>
        public Task<PageActionResult> RunPageActionAsync(PageActionRequest request) => RunForWebsiteAsync(request, async plugin =>
        {
            var message = await await _game.RunOnGameThreadAsync(() => Build(plugin, request).RunAsync(request.ButtonId, request.Values));
            return new PageActionResult { Message = message, Page = await _game.RunOnGameThreadAsync(() => Build(plugin, request).Model) };
        });

        public Task<object?> CallAsync(PluginCall call) => RunForWebsiteAsync(call, plugin => plugin.Website.CallAsync(call.Name, call.Payload, new WebsiteUser(call, plugin.Source)));

        string IPluginLoaderHost.ServerName => _game.ServerName;

        string IPluginLoaderHost.DataFolder => _game.DataFolder;

        void IPluginLoaderHost.AddResolver(Func<System.Reflection.AssemblyName, System.Reflection.Assembly?> resolver) => PluginAssemblies.Add(resolver);

        void IPluginLoaderHost.ShowProgress(string message) => Progress?.Invoke(message);

        bool IPluginLoaderHost.ChatReceived(ulong steamId, string text, string channel) =>
            _plugins.Count > 0 && ChatReceived(_game.GetPlayer(steamId), text, channel);

        Task IPluginLoaderHost.RestartAsync() => _game.RestartAsync();

        void IPluginLoaderHost.Stop() => _game.Stop();

        private async Task<T> RunForWebsiteAsync<T>(PluginRequest request, Func<LoadedPlugin, Task<T>> work)
        {
            var plugin = Get(request.PluginId);
            try
            {
                return await work(plugin);
            }
            catch (Exception ex) when (ex is not (PluginException or GameNotRunningException))
            {
                plugin.Log.Error("Something the website asked for failed", ex);
                throw new PluginException("The plugin had an error. The server's console has the details.");
            }
        }

        private static PageModelBuilder Build(LoadedPlugin plugin, PageRequest request)
        {
            var attribute = plugin.FindPage(request.PageId, out var page);
            var user = new WebsiteUser(request, plugin.Source);
            user.Need(attribute.Permission);
            var builder = new PageModelBuilder(user) { Model = { Title = attribute.Title, RefreshSeconds = attribute.RefreshSeconds } };
            page.Build(builder);
            return builder;
        }

        private async Task<string?> TryStartAsync(PluginToLoad source, List<LoadedPlugin> loaded)
        {
            LoadedPlugin? plugin = null;
            try
            {
                var dependencies = source.Dependencies
                    .Select(id => loaded.FirstOrDefault(p => p.Source.Id == id) ?? throw new PluginException($"It needs the plugin {id}, which didn't load."))
                    .ToList();
                plugin = LoadedPlugin.Load(source, dependencies, _game, () => _worldIsLoaded);
                if (plugin.Main != null)
                    await plugin.Main.StartingAsync();
                foreach (var type in plugin.CommandClasses)
                    _commands.Add(type, plugin.Create);
                loaded.Add(plugin);
                return null;
            }
            catch (Exception ex)
            {
                plugin?.Dispose();
                var reason = ex is AggregateException { InnerException: { } inner } ? inner : ex;
                if (reason is not PluginException)
                    Logger.Error(ex, $"The plugin {source.Name} had an error while it started");
                return reason.Message;
            }
        }

        private async Task RunCommandAsync(CommandRun run)
        {
            foreach (var plugin in _plugins)
            {
                plugin.Commands.RaiseRunning(run);
                if (run.Refusal != null)
                {
                    run.Caller.Respond(run.Refusal);
                    return;
                }
            }

            try
            {
                if (!_commands.Knows(run.Text))
                    throw new PluginException("There is no such command.");
                await _commands.RunAsync(run.Text, run.Caller);
            }
            catch (PluginException ex)
            {
                run.Error = ex;
                run.Caller.Respond(ex.Message);
            }
            catch (Exception ex)
            {
                run.Error = ex;
                Logger.Error(ex, $"The command '{run.Text}' failed");
                run.Caller.Respond("The command failed. The server's console has the details.");
            }

            foreach (var plugin in _plugins)
                plugin.Commands.RaiseFinished(run);
        }

        private LoadedPlugin? Find(string id) => _plugins.FirstOrDefault(p => p.Source.Id == id);

        private LoadedPlugin Get(string id) => Find(id) ?? throw new PluginException("The plugin isn't running on this server.");

        private void ForEach(string moment, Action<LoadedPlugin> action, bool backwards = false)
        {
            foreach (var plugin in backwards ? _plugins.Reverse() : _plugins)
            {
                try
                {
                    action(plugin);
                }
                catch (Exception ex)
                {
                    plugin.Log.Error($"An error during {moment}", ex);
                }
            }
        }

        private sealed class Caller : ICommandCaller
        {
            private readonly Action<string> _respond;

            public Caller(Player? player, Action<string> respond)
            {
                Player = player;
                _respond = respond;
            }

            public Player? Player { get; }

            public void Respond(string message) => _respond(message);
        }
    }

    /// <summary>Something needs the game, which isn't running yet or any more.</summary>
    public sealed class GameNotRunningException : InvalidOperationException
    {
        public GameNotRunningException() : base("The game isn't running yet. Try again when the server has started.") { }
    }
}
