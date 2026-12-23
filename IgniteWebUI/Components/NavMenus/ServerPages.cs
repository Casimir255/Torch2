using IgniteAPI.Games;
using MudBlazor;

namespace IgniteWebUI.Components.NavMenus;

/// <summary>One page of a server. <paramref name="Path"/> comes after the server's own address.</summary>
public sealed record ServerPage(string Path, string Title, string Icon);

/// <summary>The pages a server has. They depend on what its game can do.</summary>
public static class ServerPages
{
    private static readonly string[] HasOwnPage = [WellKnownFeatures.Console, WellKnownFeatures.Worlds, WellKnownFeatures.Chat, WellKnownFeatures.Players, WellKnownFeatures.Backups];

    public static List<ServerPage> For(GameDescriptor? game)
    {
        var pages = new List<ServerPage>
        {
            new("", "Overview", Icons.Material.Filled.Dashboard),
            new("consoleviewer", "Console", Icons.Material.Filled.Terminal)
        };

        void AddIf(string feature, ServerPage page)
        {
            if (game?.Features.Any(f => f.Id == feature) == true)
                pages.Add(page);
        }

        AddIf(WellKnownFeatures.Chat, new("chat", "Chat", Icons.Material.Filled.Chat));
        AddIf(WellKnownFeatures.Players, new("players", "Players", Icons.Material.Filled.People));
        AddIf(WellKnownFeatures.Worlds, new("worlds", "Worlds", Icons.Material.Filled.Public));
        AddIf(WellKnownFeatures.Backups, new("backups", "Backups", Icons.Material.Filled.Shield));

        if (game?.SupportsPlugins == true)
            pages.Add(new("plugins", "Plugins", Icons.Material.Filled.Power));

        if (game?.SupportsFiles == true)
            pages.Add(new("files", "Files", Icons.Material.Filled.Folder));

        // Features without a page of their own get a generic one.
        foreach (var feature in game?.Features.Where(f => !HasOwnPage.Contains(f.Id)) ?? [])
            pages.Add(new($"features/{feature.Id}", feature.Name, Icons.Material.Filled.Tune));

        pages.Add(new("performance", "Performance", Icons.Material.Filled.MonitorHeart));
        pages.Add(new("settings", "Settings", Icons.Material.Filled.Settings));
        return pages;
    }

    /// <summary>The address of a server's page, or of its overview when the server doesn't have that page.</summary>
    public static string Link(string serverId, GameDescriptor? game, string page) =>
        page.Length > 0 && For(game).Any(p => p.Path.Equals(page, StringComparison.OrdinalIgnoreCase))
            ? $"/instances/{serverId}/{page}"
            : $"/instances/{serverId}";

    /// <summary>The part after the server's own address, or nothing when this isn't a server's page.</summary>
    public static string CurrentPage(string relativeAddress)
    {
        var parts = relativeAddress.Split('?', '#')[0].Split('/', 3, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 && parts[0].Equals("instances", StringComparison.OrdinalIgnoreCase) ? parts[2] : "";
    }
}
