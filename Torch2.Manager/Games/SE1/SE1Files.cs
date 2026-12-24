using System.Text.RegularExpressions;
using Torch2.API.Games;
using Torch2.API.Models.SE1;
using Torch2.API.Plugins;

namespace Torch2.Manager.Games.SE1;

/// <summary>What the files of a Space Engineers server are, and which ones to leave alone.</summary>
internal static class SE1Files
{
    // The game's own settings are on the Settings page. The file also has the server's password and remote key.
    private static readonly string[] Hidden =
    [
        SE1ServerFolder.SettingsFile, "pending-settings.json", "pending-settings.json.applying", "Instance.id",
        PluginLoadList.FileName, "mods-in-use.json", "PluginFiles", "Plugins", "Mods", "WorldMods", "WorldSettings", "Profiles",
        "Backups", "Game", "SteamCMD", ".restore", $"Config/{SE1ServerFolder.DedicatedFile}", "Config/given-server-name.txt",
        $"{PluginDescription.Root}/*/{PluginDescription.FileName}", $"{PluginDescription.Root}/*/{PluginDescription.SettingsFile}"
    ];

    private static readonly string[] SettingsTypes = [".cfg", ".config", ".ini", ".json", ".txt", ".xml", ".yaml", ".yml"];

    public static ServerFileRules GetRules(ServerContext server, string? world, IReadOnlyList<PluginChoice> plugins)
    {
        var folder = new SE1ServerFolder(server.DataDirectory);
        var rules = new ServerFileRules();
        rules.Hidden.AddRange(Hidden);
        rules.Fixed.AddRange(["Config", "Config/Storage", "Logs", PluginDescription.Root, $"{PluginDescription.Root}/*"]);

        // Someone can have moved the worlds out of the server's folder. Then they aren't shown.
        var worlds = Path.GetRelativePath(folder.Root, folder.Worlds).Replace('\\', '/');
        var hasWorlds = worlds != "." && !worlds.StartsWith("..") && !Path.IsPathRooted(worlds);
        if (hasWorlds)
        {
            rules.Fixed.AddRange([worlds, $"{worlds}/*"]);
            if (world != null)
            {
                rules.InUse.Add($"{worlds}/{world}");
                rules.NotInUse.Add($"{worlds}/{world}/Storage");
                rules.Shortcuts.Add(new() { Name = "Mod settings", Path = $"{worlds}/{world}/Storage" });
            }
        }

        rules.Shortcuts.Add(new() { Name = "Mod settings of the whole server", Path = "Config/Storage" });
        rules.Shortcuts.Add(new() { Name = "Plugin files", Path = PluginDescription.Root });
        if (hasWorlds)
            rules.Shortcuts.Add(new() { Name = "Worlds", Path = worlds });
        rules.Shortcuts.Add(new() { Name = "Logs", Path = "Logs" });

        AddModNames(rules, folder, hasWorlds ? worlds : null);
        AddPluginNames(rules, folder, plugins);

        rules.BackupFolders.AddRange(["", "Config/Storage"]);
        rules.IsBackedUp = path => !path.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
            && (path.StartsWith("Config/Storage/", StringComparison.OrdinalIgnoreCase)
                || (!path.Contains('/') && SettingsTypes.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)));
        return rules;
    }

    /// <summary>The game names a mod's folder after the mod's file, which is its number in the workshop.</summary>
    private static void AddModNames(ServerFileRules rules, SE1ServerFolder folder, string? worlds)
    {
        var mods = new SE1WorldMods(folder);
        var everywhere = new Dictionary<string, string>();
        foreach (var world in worlds == null ? [] : folder.GetWorldNames())
        {
            List<ModReference> known;
            try
            {
                var read = mods.Read(world);
                known = [.. read.Chosen ?? [], .. read.Installed ?? []];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                continue; // Only the names are missing then.
            }

            var names = known.Where(m => m.Name.Length > 0).DistinctBy(m => m.Id).ToDictionary(m => m.Id, m => m.Name);
            foreach (var (id, name) in names)
                everywhere.TryAdd(id, name);
            Label($"{worlds}/{world}/Storage", names);
        }

        Label("Config/Storage", everywhere);

        void Label(string storage, Dictionary<string, string> names)
        {
            var path = Path.Combine(folder.Root, storage);
            foreach (var mod in Directory.Exists(path) ? Directory.EnumerateDirectories(path).Select(p => Path.GetFileName(p)) : [])
            {
                var id = Regex.Match(mod, @"^(\d+)\.sbm_").Groups[1].Value;
                if (names.TryGetValue(id, out var name))
                    rules.Labels[$"{storage}/{mod}"] = name;
            }
        }
    }

    private static void AddPluginNames(ServerFileRules rules, SE1ServerFolder folder, IReadOnlyList<PluginChoice> plugins)
    {
        foreach (var plugin in plugins)
            rules.Labels[$"{PluginDescription.Root}/{plugin.Id}"] = plugin.Name;

        // Older plugins put their files here under a name of their own, which is nearly always like the plugin's.
        if (!Directory.Exists(folder.Root))
            return;
        foreach (var path in Directory.EnumerateFileSystemEntries(folder.Root))
        {
            var name = Path.GetFileName(path);
            var plain = Letters(name.Split('.')[0]);
            if (plugins.FirstOrDefault(p => Letters(p.Name) is { Length: > 2 } wanted && plain.StartsWith(wanted)) is { } owner)
                rules.Labels[name] = owner.Name;
        }

        static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }
}
