using IgniteAPI.DTOs.Instances;
using IgniteAPI.DTOs.WebSockets;
using IgniteAPI.Links;
using IgniteAPI.Machines;
using IgniteAPI.Models;
using IgniteAPI.Models.Configs;
using InstanceUtils.Logging;
using InstanceUtils.Services;
using InstanceUtils.Services.Commands.Contexts;
using InstanceUtils.Services.WebPanel;
using Microsoft.Extensions.Hosting;
using NLog;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace IgniteSE1.Services
{
    /// <summary>Reports this server to the Ignite Manager, and does what the manager asks.</summary>
    public class ManagerLinkService : BackgroundService
    {
        private readonly Logger _logger = LogManager.GetCurrentClassLogger();
        private readonly ManagerLink _link;
        private readonly ConfigService _configs;
        private readonly ProfileManager _profiles;
        private readonly ServerStateService _serverState;
        private readonly CommandService _commands;
        private readonly GameService _game;
        private readonly IServiceProvider _provider;

        public ManagerLinkService(ManagerLink link, ConfigService configs, ProfileManager profiles, ServerStateService serverState,
            CommandService commands, GameService game, GameChatService chat, IServiceProvider provider)
        {
            _link = link;
            _configs = configs;
            _profiles = profiles;
            _serverState = serverState;
            _commands = commands;
            _game = game;
            _provider = provider;

            if (_link.Client == null)
                return;

            _link.Client.RequestReceived = HandleRequestAsync;
            _link.Client.Connected = SendEverything;
            _profiles.ProfilesChanged += profiles => _link.Send(ServerEvents.Profiles, profiles);
            _profiles.WorldsChanged += worlds => _link.Send(ServerEvents.Worlds, worlds);
            chat.OnChatReceived += message => _link.Send(ServerEvents.Chat, message);
            _serverState.ServerStatusChanged += (_, status) => OnStatusChanged(status);
            LogBuffer.Instance.OnLog += line => _link.Send(ServerEvents.Log, line);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (_link.Client == null)
                return;

            // Lines from before this service existed.
            foreach (var line in LogBuffer.Instance.GetHistory())
                _link.Send(ServerEvents.Log, line);

            var running = _link.Client.RunAsync(stoppingToken);
            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    await Task.Delay(1000, stoppingToken);
                    if (_serverState.CurrentServerStatus == ServerStatusEnum.Running)
                        SendStatus();
                }
            }
            catch (OperationCanceledException)
            {
            }

            await running;
        }

        private void SendEverything()
        {
            _link.Send(ServerEvents.Profiles, _profiles.GetAllInstances());
            _link.Send(ServerEvents.Worlds, _profiles.GetAllWorlds());
            SendStatus();
        }

        private void SendStatus()
        {
            try
            {
                ProfileCfg cfg = _profiles.GetCurrentProfile();
                var running = _serverState.CurrentServerStatus == ServerStatusEnum.Running;
                _link.Send(ServerEvents.Status, new TorchInstanceBase
                {
                    InstanceID = _configs.Identification.InstanceID.ToString(),
                    Name = _configs.InstanceName,
                    ProfileName = cfg?.InstanceName ?? "",
                    TargetWorld = cfg?.TargetWorld ?? "",
                    TorchVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "v0.0.0",
                    ServerStatus = _serverState.CurrentServerStatus,
                    CurrentStateCmd = _serverState.CurrentStateRequest,
                    StateTime = _serverState.GetStateTime(),
                    GameUpTime = running ? _serverState.GetGameRunningTime() : TimeSpan.Zero,
                    SimSpeed = running ? _game.SimSpeed : 0,
                    PlayersOnline = running ? (ushort)_game.PlayersOnline : (ushort)0,
                    TotalGrids = running ? (uint)_game.TotalGrids : 0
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
                    _link.Client.ReportState(ServerState.Failed, "The game couldn't start or stop. The console has the details.");
                    ExitSoon(1);
                    break;
            }
        }

        private async Task<object> HandleRequestAsync(string name, JsonElement payload)
        {
            switch (name)
            {
                case LinkNames.Start:
                    if (!_serverState.RequestServerStateChange(ServerStateCommand.Start))
                        throw new InvalidOperationException("The game is already starting.");
                    return null;

                case LinkNames.Stop:
                    Stop();
                    return null;

                case LinkNames.Command:
                    return await RunCommandAsync(payload.Deserialize<LinkCommand>(MachineProtocol.JsonOptions));

                default:
                    throw new InvalidOperationException($"IgniteSE1 doesn't know the request '{name}'.");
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
                throw new InvalidOperationException($"IgniteSE1 has no command called '{request.Path}'.");

            _logger.Info($"Running {request.Path} for the website");
            var context = new WebPanelContext(command, new SocketMsgEnvelope(request.Path) { Args = request.Args });
            await context.RunCommandAsync(_provider);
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
