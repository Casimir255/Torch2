using System.Collections.Concurrent;
using IgniteAPI.Plugins;
using IgniteWebUI.Services.Plugins;

namespace IgniteWebUI.Services.Accounts;

/// <summary>Every permission that a role can have: the website's own ones, and those of plugins.</summary>
public class PermissionCatalog(PluginLibrary library)
{
    private const string Prefix = "plugin:";

    // Of plugins that aren't on the website, because a server loads them from a folder.
    private readonly ConcurrentDictionary<string, (string Name, List<PluginPermission> Permissions)> _fromServers = new();

    /// <summary>In groups that belong together. The groups of plugins come last.</summary>
    public IReadOnlyList<Permission> All
    {
        get
        {
            var plugins = library.All.GroupBy(p => p.Id).Select(p => (Id: p.Key, p.First().Name, p.First().Manifest.Permissions)).ToList();
            plugins.AddRange(_fromServers.Where(p => plugins.All(known => known.Id != p.Key)).Select(p => (p.Key, p.Value.Name, p.Value.Permissions)));
            return
            [
                .. Permissions.All,
                .. plugins.Where(p => p.Permissions.Count > 0).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .SelectMany(p => p.Permissions.Select(own => new Permission(IdOf(p.Id, own.Id), GroupOf(p.Id, p.Name), own.Name, own.Description, own.Careful)))
            ];
        }
    }

    /// <summary>The permission of a plugin the way roles keep it.</summary>
    public static string IdOf(string pluginId, string permission) => $"{PrefixOf(pluginId)}{permission}";

    public static string PrefixOf(string pluginId) => $"{Prefix}{pluginId}/";

    /// <summary>A server said that it uses this plugin. Only what a package could have too counts, because a machine can say anything.</summary>
    public void Learn(PluginStatus plugin)
    {
        var own = plugin.Permissions.Where(p => PluginPackage.IsId(p.Id) && !string.IsNullOrWhiteSpace(p.Name))
            .DistinctBy(p => p.Id).Take(PluginPackage.MaxPermissions).ToList();
        if (own.Count > 0 && PluginPackage.IsId(plugin.Choice.Id))
            _fromServers[plugin.Choice.Id] = (plugin.Choice.Name, own);
    }

    /// <summary>Whether this is a permission of Torch2, or looks like one of a plugin. Roles are stored as text, so nothing else may get into them.</summary>
    public static bool IsValid(string permission) =>
        Permissions.All.Any(p => p.Id == permission)
        || (permission.StartsWith(Prefix, StringComparison.Ordinal) && permission[Prefix.Length..].Split('/') is [var plugin, var own]
            && PluginPackage.IsId(plugin) && PluginPackage.IsId(own));

    // Says that it is a plugin, so its name can't look like one of Torch2's own groups.
    private static string GroupOf(string id, string name) => $"Plugin: {(string.IsNullOrWhiteSpace(name) ? id : name)}";
}
