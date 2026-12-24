using IgniteAPI.Games;
using IgniteWebUI.Components.Instances;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Accounts;
using MudBlazor;

namespace IgniteWebUI.Components.NavMenus;

/// <summary>One page of a server. <paramref name="Path"/> comes after the server's own address, and <paramref name="Page"/> says who may open it.</summary>
public sealed record ServerPage(string Path, string Title, string Icon, Type Page);

/// <summary>The pages a server has. They depend on what its game can do.</summary>
public static class ServerPages
{
    private static readonly string[] HasOwnPage = [WellKnownFeatures.Console, WellKnownFeatures.Worlds, WellKnownFeatures.Chat, WellKnownFeatures.Players, WellKnownFeatures.Backups];

    public static List<ServerPage> For(GameDescriptor? game)
    {
        var pages = new List<ServerPage>
        {
            new("", "Overview", Icons.Material.Filled.Dashboard, typeof(InstanceOverview)),
            new("consoleviewer", "Console", Icons.Material.Filled.Terminal, typeof(ConsoleViewer))
        };

        void AddIf(string feature, ServerPage page)
        {
            if (game?.Features.Any(f => f.Id == feature) == true)
                pages.Add(page);
        }

        AddIf(WellKnownFeatures.Chat, new("chat", "Chat", Icons.Material.Filled.Chat, typeof(ChatPlayers)));
        AddIf(WellKnownFeatures.Players, new("players", "Players", Icons.Material.Filled.People, typeof(InstancePlayers)));
        AddIf(WellKnownFeatures.Worlds, new("worlds", "Worlds", Icons.Material.Filled.Public, typeof(InstanceWorlds)));
        AddIf(WellKnownFeatures.Backups, new("backups", "Backups", Icons.Material.Filled.Shield, typeof(InstanceBackups)));

        if (game?.SupportsPlugins == true)
            pages.Add(new("plugins", "Plugins", Icons.Material.Filled.Power, typeof(InstancePlugins)));

        if (game?.SupportsFiles == true)
            pages.Add(new("files", "Files", Icons.Material.Filled.Folder, typeof(InstanceFiles)));

        // Features without a page of their own get a generic one.
        foreach (var feature in game?.Features.Where(f => !HasOwnPage.Contains(f.Id)) ?? [])
            pages.Add(new(FeaturePath(feature), feature.Name, Icons.Material.Filled.Tune, typeof(InstanceFeature)));

        pages.Add(new("performance", "Performance", Icons.Material.Filled.MonitorHeart, typeof(InstancePerformance)));
        pages.Add(new("settings", "Settings", Icons.Material.Filled.Settings, typeof(InstanceSettings)));
        pages.Add(new("history", "History", Icons.Material.Filled.History, typeof(InstanceHistory)));
        pages.Add(new("access", "Access", Icons.Material.Filled.Lock, typeof(InstanceAccess)));
        return pages;
    }

    /// <summary>Only the pages that somebody may open.</summary>
    public static List<ServerPage> For(GameDescriptor? game, MyAccess access, TorchInstance server)
    {
        return [.. For(game).Where(p => access.MayOpen(p.Page, server) && (p.Page != typeof(InstanceFeature) || HasActions(p)))];

        // Each action of a feature has its own permission. Without any of them the page is only worth opening when it has no actions at all.
        bool HasActions(ServerPage page)
        {
            var feature = game!.Features.First(f => FeaturePath(f) == page.Path);
            return feature.Actions.Count == 0 || feature.Actions.Any(a => access.Can(OperationRules.PermissionOf(feature.Id, a.Id, game), server));
        }
    }

    private static string FeaturePath(FeatureDescriptor feature) => $"features/{feature.Id}";

    /// <summary>The address of a server's page, or of its overview when the server doesn't have that page or this person can't open it.</summary>
    public static string Link(string serverId, GameDescriptor? game, string page, MyAccess access, TorchInstance server) =>
        page.Length > 0 && For(game, access, server).Any(p => p.Path.Equals(page, StringComparison.OrdinalIgnoreCase))
            ? $"/instances/{serverId}/{page}"
            : $"/instances/{serverId}";

    /// <summary>The part after the server's own address, or nothing when this isn't a server's page.</summary>
    public static string CurrentPage(string relativeAddress)
    {
        var parts = relativeAddress.Split('?', '#')[0].Split('/', 3, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 && parts[0].Equals("instances", StringComparison.OrdinalIgnoreCase) ? parts[2] : "";
    }
}
