using Torch2.API.Games;
using Torch2.API.Plugins;

namespace Torch2.Web.Services.Plugins
{
    /// <summary>One version of a plugin that was added to the website.</summary>
    public sealed record StoredPlugin(PluginManifest Manifest, string Hash, DateTime AddedUtc)
    {
        public string Id => Manifest.Id;
        public string Name => Manifest.Name;
        public string Version => Manifest.Version;
    }

    /// <summary>
    /// The plugins that servers can use, as packages in Plugins/{id}/{version}.zip in the website's data folder.
    /// Machines download them from here.
    /// </summary>
    public class PluginLibrary
    {
        private readonly string _folder;
        private readonly SemaphoreSlim _gate = new(1, 1);

        // Replaced as a whole when something changes, so it can be read without waiting.
        private volatile IReadOnlyList<StoredPlugin> _plugins;

        public PluginLibrary(string dataDirectory, ILogger<PluginLibrary> logger)
        {
            _folder = Path.Combine(dataDirectory, "Plugins");
            var found = new List<StoredPlugin>();
            foreach (var file in Directory.Exists(_folder) ? Directory.GetFiles(_folder, "*.zip", SearchOption.AllDirectories) : [])
            {
                try
                {
                    var plugin = Read(file);
                    if (Path.GetFullPath(file).Equals(Path.GetFullPath(FilePath(plugin.Id, plugin.Version)), StringComparison.OrdinalIgnoreCase))
                        found.Add(plugin);
                    else
                        logger.LogWarning("Skipped {File}, because its name doesn't match the plugin in it", file);
                }
                catch (Exception ex) when (ex is GameOperationException or IOException)
                {
                    logger.LogWarning("Skipped the plugin package {File}: {Reason}", file, ex.Message);
                }
            }

            _plugins = Sort(found);
        }

        /// <summary>Raised when a version was added or deleted.</summary>
        public event Action? Changed;

        /// <summary>Every version of every plugin, by name and with the newest version first.</summary>
        public IReadOnlyList<StoredPlugin> All => _plugins;

        public StoredPlugin? Find(string id, string version) => _plugins.FirstOrDefault(p => p.Id == id && p.Version == version);

        public StoredPlugin? Newest(string id) => _plugins.FirstOrDefault(p => p.Id == id);

        /// <summary>The newest version of each plugin that servers of this game can load.</summary>
        public IEnumerable<StoredPlugin> ForGame(string? gameId) =>
            _plugins.GroupBy(p => p.Id).Select(versions => versions.First()).Where(p => IsFor(p, gameId));

        public static bool IsFor(StoredPlugin plugin, string? gameId) => plugin.Manifest.Server.Length > 0 && plugin.Manifest.Game == gameId;

        public string? FindFile(string id, string version) => Find(id, version) is { } plugin ? FilePath(plugin.Id, plugin.Version) : null;

        /// <summary>Checks a package and keeps it.</summary>
        /// <exception cref="GameOperationException">The package can't be used. The message says why.</exception>
        public async Task<StoredPlugin> AddAsync(Stream package, CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct);
            var temporary = Path.Combine(_folder, "upload.tmp");
            try
            {
                Directory.CreateDirectory(_folder);
                await using (var target = File.Create(temporary))
                    await package.CopyToAsync(target, ct);

                var plugin = Read(temporary);
                if (Find(plugin.Id, plugin.Version) is { } existing)
                {
                    // Servers that say they run this version would otherwise run different code.
                    return existing.Hash == plugin.Hash ? existing : throw new GameOperationException(
                        $"There already is a different {plugin.Name} {plugin.Version}. Give the new one another version, or delete the old one first.");
                }

                if (_plugins.FirstOrDefault(p => p.Id != plugin.Id && p.Id.Equals(plugin.Id, StringComparison.OrdinalIgnoreCase)) is { } similar)
                    throw new GameOperationException($"The id {plugin.Id} is almost the same as {similar.Id}.");

                var file = FilePath(plugin.Id, plugin.Version);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Move(temporary, file, overwrite: true);
                _plugins = Sort([.. _plugins, plugin]);
                Changed?.Invoke();
                return plugin;
            }
            finally
            {
                File.Delete(temporary);
                _gate.Release();
            }
        }

        public async Task DeleteAsync(StoredPlugin plugin)
        {
            await _gate.WaitAsync();
            try
            {
                File.Delete(FilePath(plugin.Id, plugin.Version));
                _plugins = _plugins.Where(p => p != plugin).ToList();
                Changed?.Invoke();
            }
            finally
            {
                _gate.Release();
            }
        }

        private string FilePath(string id, string version) => Path.Combine(_folder, id, version + ".zip");

        private static StoredPlugin Read(string file)
        {
            using var stream = File.OpenRead(file);
            return new StoredPlugin(PluginPackage.Read(stream), PluginPackage.Hash(file), File.GetLastWriteTimeUtc(file));
        }

        private static List<StoredPlugin> Sort(IEnumerable<StoredPlugin> plugins) => plugins
            .OrderByDescending(p => p.Version, Comparer<string>.Create(PluginPackage.CompareVersions))
            .GroupBy(p => p.Id)
            .OrderBy(versions => versions.First().Name, StringComparer.OrdinalIgnoreCase)
            .SelectMany(versions => versions)
            .ToList();
    }
}
