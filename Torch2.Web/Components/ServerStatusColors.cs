using Torch2.API.Models;
using MudBlazor;

namespace Torch2.Web.Components;

/// <summary>How a server's state looks and what it is called, everywhere on the website.</summary>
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

    public static string Name(ServerStatusEnum status) => status switch
    {
        ServerStatusEnum.Initializing => "Preparing",
        ServerStatusEnum.Idle => "Open for setup",
        ServerStatusEnum.Error => "Failed",
        _ => status.ToString()
    };
}
