using IgniteAPI.Models;
using IgniteWebUI.Components.Dialogs;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Machines;
using MudBlazor;

namespace IgniteWebUI.Services.InstanceServices;

/// <summary>
/// Starts and stops servers for the user, and knows when that is possible. Asks first when it would throw players out.
/// </summary>
public class ServerControl(InstanceCommandService commands, MachineRegistry machines, IDialogService dialogs)
{
    public static bool CanStart(ServerStatusEnum status) =>
        status is ServerStatusEnum.Idle or ServerStatusEnum.Stopped or ServerStatusEnum.Error;

    public static bool CanRestart(ServerStatusEnum status) => status == ServerStatusEnum.Running;

    public static bool CanStop(ServerStatusEnum status) =>
        status is ServerStatusEnum.Running or ServerStatusEnum.Starting or ServerStatusEnum.Initializing
            or ServerStatusEnum.Installing or ServerStatusEnum.Idle;

    /// <summary>True when the server can be opened for setup, without starting the game.</summary>
    public bool CanOpen(TorchInstance server) =>
        server.ServerStatus is ServerStatusEnum.Stopped or ServerStatusEnum.Error
        && machines.FindGame(server.MachineId, server.GameId)?.SupportsSetupMode == true;

    public Task StartAsync(TorchInstance server) => commands.SendCommand(server, "Server/Start");

    public Task OpenAsync(TorchInstance server) => commands.SendCommand(server, "Server/Open");

    public async Task RestartAsync(TorchInstance server)
    {
        if (await MayInterruptAsync(server, "Restart"))
            await commands.SendCommand(server, "Server/Restart");
    }

    public async Task StopAsync(TorchInstance server)
    {
        if (await MayInterruptAsync(server, "Stop"))
            await commands.SendCommand(server, "Server/Stop");
    }

    private async Task<bool> MayInterruptAsync(TorchInstance server, string action)
    {
        if (server.ServerStatus != ServerStatusEnum.Running || server.PlayersOnline == 0)
            return true;

        var players = server.PlayersOnline == 1 ? "1 player is" : $"{server.PlayersOnline} players are";
        return await dialogs.ConfirmAsync($"{action} {server.Name}?", $"{players} online and will be disconnected.", action);
    }
}
