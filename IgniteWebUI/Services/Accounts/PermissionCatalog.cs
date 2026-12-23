using System.Collections.Concurrent;
using IgniteAPI.Plugins;
using IgniteWebUI.Services.Plugins;

namespace IgniteWebUI.Services.Accounts;

/// <summary>Every permission that a role can have: the website's own ones, and those of plugins.</summary>
public class PermissionCatalog(PluginLibrary library)
{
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
                    .SelectMany(p => p.Permissions.Select(own => new Permission(IdOf(p.Id, own.Id), p.Name, own.Name, own.Description, own.Careful)))
            ];
        }
    }

    /// <summary>The permission of a plugin the way roles keep it.</summary>
    public static string IdOf(string pluginId, string permission) => $"{PrefixOf(pluginId)}{permission}";

    public static string PrefixOf(string pluginId) => $"plugin:{pluginId}/";

    /// <summary>A server said that it uses this plugin.</summary>
    public void Learn(PluginStatus plugin)
    {
        if (plugin.Permissions.Count > 0)
            _fromServers[plugin.Choice.Id] = (plugin.Choice.Name, plugin.Permissions);
    }
}
