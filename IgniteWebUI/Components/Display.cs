using IgniteWebUI.Models;

namespace IgniteWebUI.Components;

/// <summary>Turns times into text for people.</summary>
public static class Display
{
    /// <summary>A length of time in its two largest units, such as "2d 5h".</summary>
    public static string Duration(TimeSpan time) => time switch
    {
        { TotalDays: >= 1 } => $"{(int)time.TotalDays}d {time.Hours}h",
        { TotalHours: >= 1 } => $"{time.Hours}h {time.Minutes}m",
        { TotalMinutes: >= 1 } => $"{time.Minutes}m",
        _ => "under 1m"
    };

    /// <summary>How long a server has been running, counted on from its last report.</summary>
    public static TimeSpan Uptime(TorchInstance server) => server.GameUpTime + (DateTime.UtcNow - server.LastUpdate);

    /// <summary>The players online and how many fit, such as "5 / 16". Only the first when the limit isn't known.</summary>
    public static string Players(TorchInstance server) =>
        server.MaxPlayers > 0 ? $"{server.PlayersOnline} / {server.MaxPlayers}" : server.PlayersOnline.ToString();

    /// <summary>"warning" or "error" when the game runs too slowly, to use as a CSS class.</summary>
    public static string SimSpeedLevel(TorchInstance server) => server.SimSpeed switch
    {
        < 0.6f => "error",
        < 0.9f => "warning",
        _ => ""
    };

    /// <summary>How long ago something was, such as "5m ago", or the date when that was over a week ago.</summary>
    public static string Ago(DateTime utc, DateTime now) => (now - utc) switch
    {
        { TotalDays: >= 7 } => Exact(utc),
        { TotalMinutes: < 1 } => "just now",
        var elapsed => $"{Duration(elapsed)} ago"
    };

    public static string Ago(DateTime utc) => Ago(utc, DateTime.UtcNow);

    /// <summary>The date and time on this machine's clock.</summary>
    public static string Exact(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
}
