using IgniteAPI.Models;
using MudBlazor;

namespace IgniteWebUI.Components;

public static class ServerStatusColors
{
    public static Color Of(ServerStatusEnum status) => status switch
    {
        ServerStatusEnum.Running => Color.Success,
        ServerStatusEnum.Starting or ServerStatusEnum.Stopping => Color.Warning,
        ServerStatusEnum.Initializing or ServerStatusEnum.Installing or ServerStatusEnum.Idle => Color.Info,
        ServerStatusEnum.Error => Color.Error,
        _ => Color.Default
    };
}
