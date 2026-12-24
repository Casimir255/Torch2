using Torch2.API.Games;
using Torch2.API.Plugins;
using Torch2.Manager.Configs;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Plugins;

/// <summary>Where packages come from. Normally that is the website.</summary>
public interface IPluginSource
{
    Task DownloadAsync(string id, string version, string file, CancellationToken ct);
}

/// <summary>
/// The plugins of all servers on this machine, each package downloaded once: Plugins/{id}/{version}-{hash}. A folder
/// never changes after it appears, so running servers can keep using an old version.
/// </summary>
public sealed class PluginStore(ManagerConfig config, IPluginSource source, ServerStore servers, ILogger<PluginStore> logger)
{
    // A second server that needs the same plugin waits here, and then finds it.
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string Root => Path.Combine(config.FullDataDirectory, "Plugins");

    /// <summary>The folder with the plugin's unpacked files. Downloads them when this machine doesn't have them.</summary>
    public async Task<string> GetAsync(PluginChoice plugin, IProgress<string>? progress, CancellationToken ct)
    {
        if (!PluginPackage.IsId(plugin.Id) || !PluginPackage.TryParseVersion(plugin.Version, out _) || !IsHash(plugin.Hash))
            throw new GameOperationException("That isn't a valid plugin.");

        await _gate.WaitAsync(ct);
        try
        {
            var folder = Path.Combine(Root, plugin.Id, FolderName(plugin.Version, plugin.Hash));
            if (Directory.Exists(folder))
                return folder;

            progress?.Report($"Downloading {plugin.Name} {plugin.Version}");
            var staging = Path.Combine(Root, ".downloads");
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
            try
            {
                var package = Path.Combine(staging, "package.zip");
                await source.DownloadAsync(plugin.Id, plugin.Version, package, ct);
                if (!PluginPackage.Hash(package).Equals(plugin.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new GameOperationException($"The download of {plugin.Name} {plugin.Version} isn't the package that was chosen. Choose the plugin again.");

                var files = Path.Combine(staging, "files");
                PluginPackage.Unpack(package, files);
                Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
                Directory.Move(files, folder);
            }
            finally
            {
                Directory.Delete(staging, recursive: true);
            }

            logger.LogInformation("Downloaded the plugin {Plugin} {Version}", plugin.Name, plugin.Version);
            return folder;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Deletes the versions that no server is set to use or loaded last.</summary>
    public async Task CleanUpAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!Directory.Exists(Root))
                return;

            var used = servers.LoadAll()
                .SelectMany(s => s.Plugins.Select(p => Path.Combine(Root, p.Id, FolderName(p.Version, p.Hash)))
                    .Concat(ServerPlugins.ReadLoadList(servers.DataDirectory(s.Id)).Select(p => Path.Combine(Root, p.Id, FolderName(p.Version, p.Hash)))))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var version in Directory.GetDirectories(Root).SelectMany(Directory.GetDirectories).Where(v => !used.Contains(v)))
                Directory.Delete(version, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only costs disk space, and it is tried again after the next change.
            logger.LogWarning(ex, "Couldn't delete old plugins");
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsHash(string hash) => hash.Length == 64 && hash.All(char.IsAsciiHexDigit);

    private static string FolderName(string version, string hash) => $"{version}-{(hash.Length > 12 ? hash[..12] : hash).ToLowerInvariant()}";
}
