#nullable enable
using Torch2.API.Machines;
using Torch2.API.Plugins;
using NLog;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Torch2.PluginsAPI;

namespace Torch2.Utils.Plugins
{
    // What a plugin gets when it asks for one of the library's interfaces. Every plugin has its own objects, so an
    // error in a handler can be blamed on the right one.

    internal sealed class PluginInfo : IPluginInfo
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string DataFolder { get; set; } = "";
        public string PackageFolder { get; set; } = "";
    }

    /// <summary>Somebody on the website who uses one plugin.</summary>
    internal sealed class WebsiteUser : IWebsiteUser
    {
        private readonly PluginUser _user;
        private readonly PluginToLoad _plugin;

        public WebsiteUser(PluginUserRequest request, PluginToLoad plugin)
        {
            _user = request.User ?? new PluginUser { MayDoEverything = true };
            _plugin = plugin;
        }

        public string Name => _user.Name;

        public bool Can(string permission)
        {
            Check(_plugin, permission);
            return _user.Can(permission);
        }

        /// <summary>For a page or call, which can also need no permission of the plugin's own.</summary>
        public void Need(string permission)
        {
            if (!_user.Can(permission))
                throw new PluginException("You don't have permission to do that.");
        }

        /// <summary>A mistake in a permission would otherwise only show to people who aren't administrators.</summary>
        public static void Check(PluginToLoad plugin, string permission)
        {
            if (plugin.Permissions.All(p => p.Id != permission))
                throw new PluginException($"The plugin uses the permission '{permission}', but its plugin.json doesn't have it.");
        }
    }

    internal sealed class PluginLog : ILog
    {
        private readonly Logger _logger;

        public PluginLog(string plugin) => _logger = LogManager.GetLogger(plugin);

        public void Debug(string message) => _logger.Debug("{0}", message);
        public void Info(string message) => _logger.Info("{0}", message);
        public void Warn(string message, Exception? exception = null) => _logger.Warn(exception, "{0}", message);
        public void Error(string message, Exception? exception = null) => _logger.Error(exception, "{0}", message);
    }

    internal sealed class PluginServer : IServer
    {
        private readonly IPluginGame _game;
        private readonly Func<bool> _isRunning;
        private readonly ILog _log;

        public PluginServer(IPluginGame game, Func<bool> isRunning, ILog log)
        {
            _game = game;
            _isRunning = isRunning;
            _log = log;
        }

        public string Id => _game.ServerId;
        public string Name => _game.ServerName;
        public string World => _game.World;
        public string DataFolder => _game.DataFolder;
        public bool IsRunning => _isRunning();

        public Task RunOnGameThreadAsync(Action action) => _game.RunOnGameThreadAsync(() =>
        {
            action();
            return true;
        });

        public Task<T> RunOnGameThreadAsync<T>(Func<T> function) => _game.RunOnGameThreadAsync(function);

        public Task RestartAsync(string reason)
        {
            _log.Info($"Asked for a restart: {reason}");
            return _game.RestartAsync();
        }
    }

    internal sealed class PluginPlayers : IPlayers
    {
        private readonly IPluginGame _game;
        private readonly ILog _log;

        public PluginPlayers(IPluginGame game, ILog log)
        {
            _game = game;
            _log = log;
        }

        public IReadOnlyList<Player> Online => _game.OnlinePlayers;

        public event Action<Player>? Joined;
        public event Action<Player>? Left;

        public void RaiseJoined(Player player) => Joined.RaiseEach(_log, handler => handler(player));
        public void RaiseLeft(Player player) => Left.RaiseEach(_log, handler => handler(player));
    }

    internal sealed class PluginChat : IChat
    {
        private readonly IPluginGame _game;
        private readonly ILog _log;

        public PluginChat(IPluginGame game, ILog log)
        {
            _game = game;
            _log = log;
        }

        public event Action<ChatMessage>? Received;

        public void Send(string message, string author = "Server", Player? to = null) => _game.SendChat(message, author, to);

        public void RaiseReceived(ChatMessage message) => Received.RaiseEach(_log, handler => handler(message));
    }

    internal sealed class PluginCommandEvents : ICommands
    {
        private readonly ILog _log;

        public PluginCommandEvents(ILog log) => _log = log;

        public event Action<CommandRun>? Running;
        public event Action<CommandRun>? Finished;
        public event Action<CommandRun>? Unknown;

        public void RaiseRunning(CommandRun run) => Running.RaiseEach(_log, handler => handler(run));
        public void RaiseFinished(CommandRun run) => Finished.RaiseEach(_log, handler => handler(run));
        public void RaiseUnknown(CommandRun run) => Unknown.RaiseEach(_log, handler => handler(run));
    }

    internal sealed class PluginWebsite : IWebsite
    {
        private readonly ConcurrentDictionary<string, (string Permission, Func<JsonElement, IWebsiteUser, Task<object?>> Answer)> _calls = new();
        private readonly IPluginGame _game;
        private readonly PluginToLoad _plugin;

        public PluginWebsite(IPluginGame game, PluginToLoad plugin)
        {
            _game = game;
            _plugin = plugin;
        }

        public void Publish(string name, object? payload = null) => _game.Send(ServerEvents.PluginMessage, new PluginMessage
        {
            PluginId = _plugin.Id,
            Name = name,
            Payload = JsonSerializer.SerializeToElement(payload, MachineProtocol.JsonOptions)
        });

        public void OnCall<TRequest, TAnswer>(string name, Func<TRequest, Task<TAnswer>> answer) =>
            _calls[name] = ("", async (payload, _) => await answer(payload.Deserialize<TRequest>(MachineProtocol.JsonOptions)!));

        public void OnCall<TRequest, TAnswer>(string name, string permission, Func<TRequest, IWebsiteUser, Task<TAnswer>> answer)
        {
            WebsiteUser.Check(_plugin, permission);
            _calls[name] = (permission, async (payload, user) => await answer(payload.Deserialize<TRequest>(MachineProtocol.JsonOptions)!, user));
        }

        public Task<object?> CallAsync(string name, JsonElement payload, WebsiteUser user)
        {
            if (!_calls.TryGetValue(name, out var call))
                throw new PluginException($"The plugin on the server doesn't know the call '{name}'. It may be another version than the website's part.");
            user.Need(call.Permission);
            return call.Answer(payload, user);
        }
    }
}
