using IgniteWebUI.Components.Pages;
using MudBlazor;

namespace IgniteWebUI.Components.NavMenus;

/// <summary>A page about more than one server. <paramref name="Page"/> says who may open it.</summary>
public sealed record SitePage(string Path, string Title, string Icon, Type Page);

/// <summary>The pages in the menu that aren't about one server.</summary>
public static class SitePages
{
    public static SitePage AllServers { get; } = new("/instances", "All servers", Icons.Material.Filled.Dns, typeof(Pages.Instances));

    public static IReadOnlyList<SitePage> AcrossServers { get; } =
    [
        new("/gamechat", "Chat", Icons.Material.Filled.Chat, typeof(ChatViewer)),
        new("/players", "Players", Icons.Material.Filled.People, typeof(Players)),
        new("/logs", "Logs", Icons.Material.Filled.Terminal, typeof(LogViewer)),
        new("/mods", "Mod lists", Icons.Material.Filled.Extension, typeof(Pages.Mods)),
        new("/plugins", "Plugins", Icons.Material.Filled.Power, typeof(Pages.Plugins))
    ];

    public static IReadOnlyList<SitePage> Administration { get; } =
    [
        new("/machines", "Machines", Icons.Material.Filled.Computer, typeof(Machines)),
        new("/users", "Users", Icons.Material.Filled.Group, typeof(Users)),
        new("/roles", "Roles", Icons.Material.Filled.Badge, typeof(Roles)),
        new("/history", "History", Icons.Material.Filled.History, typeof(History)),
        new("/settings", "Website settings", Icons.Material.Filled.Settings, typeof(Pages.Settings))
    ];

    /// <summary>The page with this address, or null when it isn't in the menu.</summary>
    public static SitePage? Find(string path) =>
        AcrossServers.Concat(Administration).Append(AllServers).FirstOrDefault(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
}
