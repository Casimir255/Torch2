using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Plugins;

/// <summary>Gets a server's plugins ready before it starts, and reads and changes their settings.</summary>
public sealed class ServerPlugins(PluginStore store, ILogger<ServerPlugins> logger)
{
    // Held until a server's list is written, so a clean-up never deletes files that the list is about to name.
    private readonly SemaphoreSlim _preparing = new(1, 1);

    /// <summary>What the server was told to load at its last start.</summary>
    public static List<PluginToLoad> ReadLoadList(string dataDirectory) =>
        Read<PluginLoadList>(Path.Combine(dataDirectory, PluginLoadList.FileName))?.Plugins ?? [];

    /// <summary>Checks that this machine can get the plugin, before a server is set to use it. A folder says itself which plugin it has.</summary>
    public async Task<PluginChoice> FetchAsync(PluginChoice plugin, ServerDefinition server, IGameModule game, CancellationToken ct)
    {
        if (plugin.Folder.Length == 0)
        {
            var files = await store.GetAsync(plugin, null, ct);
            if (game is IGameAddOns)
                CheckAddOn(PluginPackage.ReadUnpacked(files), server, game);
            return plugin;
        }

        // Windows puts quotes around a path that is copied in Explorer.
        var folder = plugin.Folder.Trim().Trim('"');
        var (manifest, _) = PluginFolders.Read(folder);
        if (manifest.Game != game.Descriptor.Id)
            throw new GameOperationException($"{manifest.Name} is for another game.");
        CheckAddOn(manifest, server, game);
        return new PluginChoice { Id = manifest.Id, Name = manifest.Name, Version = manifest.Version, Folder = folder, Required = plugin.Required };
    }

    // A plugin that the server already uses can still be changed, for example so that it is no longer required.
    private static void CheckAddOn(PluginManifest manifest, ServerDefinition server, IGameModule game)
    {
        if (manifest.Format.Length > 0 && game is IGameAddOns addOns && server.Plugins.All(p => p.Id != manifest.Id)
            && !Directory.Exists(Path.Combine(addOns.AddOnFolder, manifest.Format)))
            throw new GameOperationException($"{manifest.Name} needs an add-on that isn't installed on this machine. On the Machines page, choose Add-ons in the machine's menu.");
    }

    public async Task CleanUpAsync()
    {
        await _preparing.WaitAsync();
        try
        {
            await store.CleanUpAsync();
        }
        finally
        {
            _preparing.Release();
        }
    }

    /// <summary>
    /// Downloads what is missing and writes the list that the server loads. A plugin that can't be used is only a
    /// warning, unless the server requires it.
    /// </summary>
    public async Task PrepareAsync(ServerDefinition server, ServerContext context, IProgress<string> progress, CancellationToken ct)
    {
        await _preparing.WaitAsync(ct);
        try
        {
            PluginFolders.CleanUp(context.DataDirectory, server.Plugins);
            var found = new List<(PluginToLoad Plugin, PluginManifest? Manifest)>();
            foreach (var choice in server.Plugins)
                found.Add(await FindAsync(choice, server.GameId, context.DataDirectory, progress, ct));

            var plugins = Order(found);
            foreach (var plugin in plugins.Where(p => p.Problem != null))
            {
                if (plugin.Required)
                    throw new GameOperationException($"{plugin.Name} is required, but it can't be loaded. {plugin.Problem}");
                context.WriteLog?.Invoke($"Error: The server starts without {plugin.Name}. {plugin.Problem}");
            }

            Directory.CreateDirectory(context.DataDirectory);
            var file = Path.Combine(context.DataDirectory, PluginLoadList.FileName);
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new PluginLoadList { Plugins = plugins }, MachineProtocol.JsonOptions), ct);
        }
        finally
        {
            _preparing.Release();
        }
    }

    public static List<PluginStatus> GetStatus(ServerDefinition server, string dataDirectory, IReadOnlyCollection<PluginReport> reports) =>
        server.Plugins.Select(choice =>
        {
            var report = reports.FirstOrDefault(r => r.Id == choice.Id);
            var description = Describe(dataDirectory, choice.Id);
            return new PluginStatus
            {
                Choice = choice,
                State = report == null ? PluginState.NotLoaded : report.Problem == null ? PluginState.Loaded : PluginState.Failed,
                LoadedVersion = report?.Version,
                Problem = report?.Problem,
                Warnings = report?.Warnings ?? [],
                NeedsRestart = report?.NeedsRestart == true,
                IsKnown = description != null,
                HasSettings = description?.Settings.Count > 0,
                Pages = description?.Pages ?? [],
                Permissions = description?.Permissions ?? []
            };
        }).ToList();

    public static PluginSettings GetSettings(string dataDirectory, string pluginId)
    {
        var fields = Describe(dataDirectory, pluginId)?.Settings
            ?? throw new GameOperationException("The plugin's settings aren't known yet. Start the server once with it.");
        var values = ReadValues(dataDirectory, pluginId);
        foreach (var field in fields.Where(f => f.Default != null))
            values.TryAdd(field.Key, field.Default!.Value);

        return new PluginSettings
        {
            Fields = fields,
            Values = SettingValues.WithoutSecrets(fields, values),
            SavedSecrets = fields.Where(f => f.Type == SettingType.Secret && values.ContainsKey(f.Key)).Select(f => f.Key).ToList()
        };
    }

    /// <summary>Changes the settings file of a plugin that isn't running. A running one saves them itself.</summary>
    public static void SaveSettings(string dataDirectory, SavePluginSettings request)
    {
        var fields = Describe(dataDirectory, request.PluginId)?.Settings
            ?? throw new GameOperationException("The plugin's settings aren't known yet. Start the server once with it.");
        if (!SettingValues.TryMerge(fields, ReadValues(dataDirectory, request.PluginId), request.Values, out var merged, out var error))
            throw new GameOperationException(error);
        SettingValues.KeepEmptyTexts(fields, merged);
        PrivateFile.Write(
            Path.Combine(Folder(dataDirectory, request.PluginId), PluginDescription.SettingsFile),
            JsonSerializer.Serialize(merged, new JsonSerializerOptions(MachineProtocol.JsonOptions) { WriteIndented = true }));
    }

    private async Task<(PluginToLoad, PluginManifest?)> FindAsync(PluginChoice choice, string gameId, string dataDirectory, IProgress<string> progress, CancellationToken ct)
    {
        var plugin = new PluginToLoad { Id = choice.Id, Name = choice.Name, Version = choice.Version, Hash = choice.Hash, Required = choice.Required };
        try
        {
            var fromFolder = choice.Folder.Length > 0;
            string folder;
            PluginManifest manifest;
            if (fromFolder)
            {
                (manifest, folder) = PluginFolders.Copy(choice.Folder, dataDirectory);
                plugin.Version = manifest.Version;
            }
            else
            {
                folder = await store.GetAsync(choice, progress, ct);
                manifest = PluginPackage.ReadUnpacked(folder);
            }

            plugin.Format = manifest.Format;
            plugin.Permissions = manifest.Permissions;
            plugin.Dependencies = manifest.Dependencies.Select(d => d.Id).ToList();
            if (fromFolder && manifest.Id != choice.Id)
                plugin.Problem = $"The folder {choice.Folder} now has the plugin {manifest.Id}. Add it again.";
            else if (manifest.Id != choice.Id || manifest.Version != plugin.Version)
                plugin.Problem = "Its package is for another plugin or version.";
            else if (manifest.Server.Length == 0)
                plugin.Problem = "It only has a part for the website.";
            else if (manifest.Game != gameId)
                plugin.Problem = "It is for another game.";
            else
                plugin.Assembly = Path.Combine(folder, PluginPackage.ServerFolder, manifest.Server);
            return (plugin, manifest);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Couldn't get the plugin {Plugin} {Version}", choice.Name, choice.Version);
            plugin.Problem = ex is GameOperationException ? ex.Message : $"It couldn't be downloaded: {ex.Message}";
            return (plugin, null);
        }
    }

    /// <summary>Puts every plugin after the ones it depends on. One that misses a dependency gets a problem.</summary>
    internal static List<PluginToLoad> Order(List<(PluginToLoad Plugin, PluginManifest? Manifest)> found)
    {
        var ordered = new List<PluginToLoad>();
        var visiting = new HashSet<string>();
        foreach (var plugin in found)
            Visit(plugin);
        return ordered;

        void Visit((PluginToLoad Plugin, PluginManifest? Manifest) item)
        {
            var (plugin, manifest) = item;
            if (ordered.Contains(plugin))
                return;

            visiting.Add(plugin.Id);
            foreach (var dependency in manifest?.Dependencies ?? [])
            {
                var other = found.FirstOrDefault(f => f.Plugin.Id == dependency.Id);
                if (other.Plugin == null)
                {
                    plugin.Problem ??= $"It needs the plugin {dependency.Id}, which this server doesn't use.";
                    continue;
                }

                // Plugins in other formats load after all others.
                if (other.Plugin.Format.Length > 0 && plugin.Format.Length == 0)
                    plugin.Problem ??= $"It needs {other.Plugin.Name}, but plugins for Torch2 can't use plugins of other kinds.";
                if (dependency.MinVersion.Length > 0 && PluginPackage.CompareVersions(other.Plugin.Version, dependency.MinVersion) < 0)
                    plugin.Problem ??= $"It needs {other.Plugin.Name} {dependency.MinVersion} or newer, but the server uses {other.Plugin.Version}.";
                if (visiting.Contains(dependency.Id))
                {
                    plugin.Problem ??= $"It and {other.Plugin.Name} need each other.";
                    continue;
                }

                Visit(other);
                if (other.Plugin.Problem != null)
                    plugin.Problem ??= $"It needs {other.Plugin.Name}, which can't be loaded.";
            }

            visiting.Remove(plugin.Id);
            ordered.Add(plugin);
        }
    }

    private static PluginDescription? Describe(string dataDirectory, string pluginId) =>
        Read<PluginDescription>(Path.Combine(Folder(dataDirectory, pluginId), PluginDescription.FileName));

    private static Dictionary<string, JsonElement> ReadValues(string dataDirectory, string pluginId)
    {
        var file = Path.Combine(Folder(dataDirectory, pluginId), PluginDescription.SettingsFile);
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(file), MachineProtocol.JsonOptions) ?? [] : [];
        }
        catch (JsonException)
        {
            // Saving over it would lose whatever someone was editing by hand.
            throw new GameOperationException($"The plugin's settings file has a mistake in it: {file}");
        }
    }

    private static string Folder(string dataDirectory, string pluginId) =>
        PluginPackage.IsId(pluginId)
            ? Path.Combine(dataDirectory, PluginDescription.Root, pluginId)
            : throw new GameOperationException("That isn't a valid plugin.");

    private static T? Read<T>(string file) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), MachineProtocol.JsonOptions) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null; // Written again at the next start.
        }
    }
}
