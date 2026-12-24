using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Torch2.API.Models.SE1;
using Torch2.Manager.Configs;
using Torch2.Manager.Servers;
using Torch2.Manager.Steam;

namespace Torch2.Manager.Games.SE1;

/// <summary>
/// The Steam mods of all servers on this machine, each downloaded once: Mods/se1/{mod}/{version}. A version's folder
/// never changes after it appears, so a new version can arrive while servers still run from the old one.
/// </summary>
public sealed partial class SE1ModStore(ManagerConfig config, IWorkshop workshop, ServerStore servers, ILogger<SE1ModStore> logger)
{
    private const int GameAppId = 244850;

    // Steam sometimes gives up on an item when it is asked for very many at once.
    private const int ItemsPerDownload = 50;
    private const int Attempts = 2;

    private const string InUseFile = "mods-in-use.json";

    // Servers often start together and want the same mods. The later ones wait and then find them here.
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string Root => Path.Combine(config.FullDataDirectory, "Mods", "se1");

    // On the same drive as the mods, so a finished download only has to be moved.
    private string Downloads => Path.Combine(Root, ".downloads");

    /// <summary>Finds the files of each mod, and downloads what is missing. Mods that Steam refuses are left out.</summary>
    public async Task<List<ModFiles>> GetAsync(
        string serverId, IReadOnlyCollection<ModVersion> mods, IProgress<string> progress, Action<string>? log, CancellationToken ct)
    {
        if (_gate.CurrentCount == 0)
            progress.Report("Waiting for another server's mods");
        await _gate.WaitAsync(ct);
        try
        {
            var found = new Dictionary<ulong, long>();
            foreach (var mod in mods)
            {
                if (Versions(mod.Id).Where(v => v >= mod.Updated).DefaultIfEmpty(-1).Max() is >= 0 and var version)
                    found[mod.Id] = version;
            }

            var missing = mods.Select(m => m.Id).Distinct().Where(id => !found.ContainsKey(id)).ToList();
            if (missing.Count > 0)
                await DownloadAsync(missing, found, progress, log, ct);

            SaveInUse(serverId, found);
            DeleteOldVersions();
            return found.Select(f => new ModFiles { Id = f.Key, Path = ContentPath(f.Key, f.Value) }).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DownloadAsync(
        List<ulong> missing, Dictionary<ulong, long> found, IProgress<string> progress, Action<string>? log, CancellationToken ct)
    {
        var done = 0;
        void Report() => progress.Report($"Downloading mods, {Math.Min(done, missing.Count)} of {missing.Count}");
        void OnLine(string line)
        {
            log?.Invoke(line);
            if (!line.StartsWith("Success. Downloaded item", StringComparison.Ordinal))
                return;
            Interlocked.Increment(ref done);
            Report();
        }

        Report();
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            foreach (var items in missing.Where(id => !found.ContainsKey(id)).Chunk(ItemsPerDownload))
            {
                DeleteDownloads();
                try
                {
                    await workshop.DownloadItemsAsync(GameAppId, items, Downloads, OnLine, ct);
                    foreach (var (id, version) in TakeDownloads(items))
                        found[id] = version;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Couldn't store downloaded mods");
                }
                finally
                {
                    DeleteDownloads();
                }
            }
        }

        if (missing.Where(id => !found.ContainsKey(id)).ToList() is { Count: > 0 } failed)
            logger.LogWarning("Steam didn't give these mods: {Mods}", string.Join(", ", failed));
    }

    /// <summary>Moves finished downloads to their place, and returns the version of each.</summary>
    private List<(ulong Id, long Version)> TakeDownloads(IEnumerable<ulong> items)
    {
        var workshopFolder = Path.Combine(Downloads, "steamapps", "workshop");
        var record = Path.Combine(workshopFolder, $"appworkshop_{GameAppId}.acf");
        if (!File.Exists(record))
            return [];

        var versions = ReadVersions(File.ReadAllText(record));
        var taken = new List<(ulong, long)>();
        foreach (var id in items)
        {
            var source = Path.Combine(workshopFolder, "content", GameAppId.ToString(), id.ToString());
            if (!versions.TryGetValue(id, out var version) || !Directory.Exists(source) || !Directory.EnumerateFileSystemEntries(source).Any())
                continue;

            var target = VersionFolder(id, version);
            if (!Directory.Exists(target))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.Move(source, target);
            }

            taken.Add((id, version));
        }

        return taken;
    }

    /// <summary>Reads which items Steam finished, and when their authors last changed them, from Steam's own record.</summary>
    internal static Dictionary<ulong, long> ReadVersions(string record)
    {
        // The next part of the record also lists items that failed.
        var start = record.IndexOf("\"WorkshopItemsInstalled\"", StringComparison.Ordinal);
        if (start < 0)
            return [];
        var end = record.IndexOf("\"WorkshopItemDetails\"", start, StringComparison.Ordinal);
        var installed = end < 0 ? record[start..] : record[start..end];
        return InstalledItem().Matches(installed).ToDictionary(
            m => ulong.Parse(m.Groups["id"].Value, CultureInfo.InvariantCulture),
            m => long.Parse(m.Groups["updated"].Value, CultureInfo.InvariantCulture));
    }

    [GeneratedRegex("\"(?<id>\\d+)\"\\s*\\{[^{}]*\"timeupdated\"\\s*\"(?<updated>\\d+)\"[^{}]*\\}")]
    private static partial Regex InstalledItem();

    private string ModFolder(ulong id) => Path.Combine(Root, id.ToString(CultureInfo.InvariantCulture));

    private string VersionFolder(ulong id, long version) =>
        Path.Combine(ModFolder(id), version.ToString(CultureInfo.InvariantCulture));

    private List<long> Versions(ulong id) =>
        Directory.Exists(ModFolder(id))
            ? [.. Directory.GetDirectories(ModFolder(id)).Select(f => long.TryParse(Path.GetFileName(f), out var v) ? v : -1).Where(v => v >= 0)]
            : [];

    /// <summary>Old mods are one packed file, and the game expects the path of that file instead of its folder.</summary>
    private string ContentPath(ulong id, long version)
    {
        var folder = VersionFolder(id, version);
        return Directory.EnumerateFiles(folder, "*_legacy.bin").FirstOrDefault() ?? folder;
    }

    /// <summary>
    /// Remembers what a server loaded last. It is kept in the server's folder, because servers can go on running
    /// while the manager restarts.
    /// </summary>
    private void SaveInUse(string serverId, Dictionary<ulong, long> mods)
    {
        var folder = servers.DataDirectory(serverId);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, InUseFile), JsonSerializer.Serialize(mods));
    }

    /// <summary>Deletes versions that have a newer one and that no server loaded last.</summary>
    private void DeleteOldVersions()
    {
        try
        {
            var inUse = new HashSet<(ulong, long)>();
            foreach (var server in servers.LoadAll())
            {
                var file = Path.Combine(servers.DataDirectory(server.Id), InUseFile);
                if (!File.Exists(file))
                    continue;
                foreach (var mod in JsonSerializer.Deserialize<Dictionary<ulong, long>>(File.ReadAllText(file)) ?? [])
                    inUse.Add((mod.Key, mod.Value));
            }

            foreach (var folder in Directory.Exists(Root) ? Directory.GetDirectories(Root) : [])
            {
                if (!ulong.TryParse(Path.GetFileName(folder), out var id))
                    continue;
                foreach (var version in Versions(id).OrderDescending().Skip(1).Where(v => !inUse.Contains((id, v))))
                    Directory.Delete(VersionFolder(id, version), recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Only costs disk space, and the next start tries again.
            logger.LogWarning(ex, "Couldn't delete old versions of mods");
        }
    }

    private void DeleteDownloads()
    {
        try
        {
            if (Directory.Exists(Downloads))
                Directory.Delete(Downloads, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Couldn't clean up after a mod download");
        }
    }
}
