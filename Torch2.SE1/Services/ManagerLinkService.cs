using Torch2.API.DTOs.Instances;
using Torch2.API.Links;
using Torch2.API.Machines;
using Torch2.API.Models;
using Torch2.API.Models.SE1;
using Torch2.API.Plugins;
using Torch2.API.Utils;
using Torch2.SE1.Patches;
using Torch2.Utils.Logging;
using Torch2.Utils.Plugins;
using Torch2.Utils.Services;
using Torch2.Utils.Services.Commands.Contexts;
using Torch2.Utils.Services.WebPanel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NLog;
using Sandbox;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Torch2.SE1.Services
{
    /// <summary>Reports this server to the Torch2 Manager, and does what the manager asks.</summary>
    public class ManagerLinkService : BackgroundService
    {
        private readonly Logger _logger = LogManager.GetCurrentClassLogger();
        private readonly ManagerLink _link;
        private readonly ConfigService _configs;
        private readonly WorldManager _worlds;
        private readonly ServerStateService _serverState;
        private readonly CommandService _commands;
        private readonly GameService _game;
        private readonly WorldCopyService _copies;
        private readonly PluginHost _plugins;
        private readonly IServiceProvider _provider;
        private volatile bool _gameThreadAsked;

        public ManagerLinkService(ManagerLink link, ConfigService configs, WorldManager worlds, ServerStateService serverState,
            CommandService commands, GameService game, GameChatService chat, WorldCopyService copies, PluginHost plugins, IServiceProvider provider)
        {
            _link = link;
            _configs = configs;
            _worlds = worlds;
            _serverState = serverState;
            _commands = commands;
            _game = game;
            _copies = copies;
            _plugins = plugins;
            _provider = provider;

            if (_link.Client == null)
                return;

            SharedModsPatch.Manager = _link.Client;
            _link.Client.RequestReceived = HandleRequestAsync;
            _link.Client.Connected = SendEverything;
            _worlds.WorldsChanged += all => _link.Send(ServerEvents.Worlds, all);
            chat.OnChatReceived += message => _link.Send(ServerEvents.Chat, message);
            _serverState.ServerStatusChanged += (_, status) => OnStatusChanged(status);
            _plugins.ReportsChanged += SendPlugins;
            _plugins.Progress += message => _link.Client.ReportState(ServerState.Starting, message);
            LogBuffer.Instance.Listen(line => _link.Send(ServerEvents.Log, line));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (_link.Client == null)
                return;

            var running = _link.Client.RunAsync(stoppingToken);
            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Task.Delay(1000, stoppingToken);
                    if (_serverState.CurrentServerStatus != ServerStatusEnum.Running)
                        continue;
                    SendStatus();
                    AskGameThread();
                }
            }
            catch (OperationCanceledException)
            {
            }

            await running;
        }

        /// <summary>The answer comes from the game's own thread, so there is none while that hangs.</summary>
        private void AskGameThread()
        {
            if (_gameThreadAsked || !(MySandboxGame.Static is { } game))
                return;
            _gameThreadAsked = true;
            game.Invoke(() =>
            {
                _gameThreadAsked = false;
                SendAlive();
            }, nameof(ManagerLinkService));
        }

        private void SendAlive() => _link.Send(LinkNames.Alive, !Debugger.IsAttached);

        private void SendEverything()
        {
            // Lets a manager that was restarted also notice a game that already hangs.
            if (_serverState.CurrentServerStatus == ServerStatusEnum.Running)
                SendAlive();
            _link.Send(ServerEvents.Worlds, _worlds.GetAllWorlds());
            SendPlugins();
            SendStatus();
        }

        private void SendPlugins() => _link.Send(ServerEvents.Plugins, _plugins.Reports);

        private void SendStatus()
        {
            try
            {
                var running = _serverState.CurrentServerStatus == ServerStatusEnum.Running;
                _link.Send(ServerEvents.Status, new TorchInstanceBase
                {
                    InstanceID = _configs.Identification.InstanceID.ToString(),
                    Name = _configs.InstanceName,
                    TargetWorld = _worlds.LoadedWorld,
                    TorchVersion = ProgramVersion.Of(typeof(ManagerLinkService).Assembly),
                    ServerStatus = _serverState.CurrentServerStatus,
                    CurrentStateCmd = _serverState.CurrentStateRequest,
                    StateTime = _serverState.GetStateTime(),
                    GameUpTime = running ? _serverState.GetGameRunningTime() : TimeSpan.Zero,
                    SimSpeed = running ? _game.SimSpeed : 0,
                    PlayersOnline = running ? (ushort)_game.PlayersOnline : (ushort)0,
                    MaxPlayers = running ? (ushort)_game.MaxPlayers : (ushort)0,
                    TotalGrids = running ? (uint)_game.TotalGrids : 0,

                    // A counter the runtime keeps anyway, so this doesn't start a collection.
                    ManagedMemory = GC.GetTotalMemory(false)
                });
            }
            catch (Exception ex)
            {
                // The game's own values can be half gone while a session loads or closes.
                _logger.Debug(ex, "Couldn't read the game's status");
            }
        }

        private void OnStatusChanged(ServerStatusEnum status)
        {
            switch (status)
            {
                case ServerStatusEnum.Idle:
                    // Shown as starting when the game is about to start, because "ready" waits for the user.
                    _link.Client.ReportState(ManagedEnvironment.StartGame ? ServerState.Starting : ServerState.Ready);
                    SendStatus();
                    break;

                case ServerStatusEnum.Starting:
                    _link.Client.ReportState(ServerState.Starting, "Loading the world");
                    break;

                case ServerStatusEnum.Running:
                    _link.Client.ReportState(ServerState.Running);
                    break;

                case ServerStatusEnum.Stopping:
                case ServerStatusEnum.Stopped:
                    _link.Client.ReportState(ServerState.Stopping);
                    break;

                case ServerStatusEnum.Error:
                    // The game can't start again in the same process, so the manager gets to decide what happens next.
                    _link.Client.ReportState(ServerState.Failed, _game.StartProblem ?? "The game couldn't start or stop. The console has the details.");
                    ExitSoon(1);
                    break;
            }
        }

        private async Task<object> HandleRequestAsync(string name, JsonElement payload)
        {
            switch (name)
            {
                case LinkNames.Settings:
                    ManagedEnvironment.Update(payload.Deserialize<Dictionary<string, string>>());
                    return null;

                case LinkNames.Start:
                    if (payload.ValueKind == JsonValueKind.Object)
                        ManagedEnvironment.Update(payload.Deserialize<Dictionary<string, string>>());
                    if (!_serverState.RequestServerStateChange(ServerStateCommand.Start))
                        throw new InvalidOperationException("The game is already starting.");
                    return null;

                case LinkNames.Stop:
                    Stop();
                    return null;

                case LinkNames.Command:
                    return await RunCommandAsync(payload.Deserialize<LinkCommand>(MachineProtocol.JsonOptions));

                case LinkNames.ConsoleLine:
                    var line = payload.Deserialize<LinkConsoleLine>(MachineProtocol.JsonOptions);
                    return await _commands.RunLineAsync(line.Text, line.User ?? "The website");

                case MachineOperations.GetPlayers:
                    return await _provider.GetRequiredService<PlayerService>().GetPlayersAsync();

                case SE1Requests.CopyWorld:
                    await _copies.CopyAsync(payload.Deserialize<WorldCopyRequest>(MachineProtocol.JsonOptions));
                    return null;

                case SE1Requests.Announce:
                    return await _copies.AnnounceAsync(payload.GetString());

                case PluginRequests.SaveSettings:
                    _plugins.SaveSettings(payload.Deserialize<SavePluginSettings>(MachineProtocol.JsonOptions));
                    return null;

                case PluginRequests.OpenPage:
                    return await _plugins.OpenPageAsync(payload.Deserialize<PageRequest>(MachineProtocol.JsonOptions));

                case PluginRequests.RunPageAction:
                    return await _plugins.RunPageActionAsync(payload.Deserialize<PageActionRequest>(MachineProtocol.JsonOptions));

                case PluginRequests.Call:
                    return await _plugins.CallAsync(payload.Deserialize<PluginCall>(MachineProtocol.JsonOptions));

                default:
                    throw new InvalidOperationException($"Torch2.SE1 doesn't know the request '{name}'.");
            }
        }

        private void Stop()
        {
            switch (_serverState.CurrentServerStatus)
            {
                case ServerStatusEnum.Running:
                    // ServiceManager exits the process once every service has stopped.
                    _serverState.RequestServerStateChange(ServerStateCommand.Stop);
                    break;

                case ServerStatusEnum.Stopping:
                case ServerStatusEnum.Stopped:
                    break;

                case ServerStatusEnum.Starting:
                    // Keen's loading can't be interrupted. The manager ends the process instead.
                    throw new InvalidOperationException("The world is still loading.");

                default:
                    _link.Client.ReportState(ServerState.Stopping);
                    ExitSoon(0);
                    break;
            }
        }

        private async Task<string> RunCommandAsync(LinkCommand request)
        {
            if (!_commands.TryGetCommand(request.Path, out var command))
                throw new InvalidOperationException($"Torch2.SE1 has no command called '{request.Path}'.");

            var context = new WebPanelContext(command, request.Args, request.User ?? "The website");
            await context.RunAsync(_provider);
            if (context.Failed)
                throw new InvalidOperationException(context.Response);
            return context.Response;
        }

        /// <summary>Leaves a moment for the last answer and log lines to reach the manager.</summary>
        private static void ExitSoon(int exitCode)
        {
            Task.Delay(1000).ContinueWith(_ =>
            {
                LogManager.Shutdown();
                Environment.Exit(exitCode);
            });
        }
    }
}
