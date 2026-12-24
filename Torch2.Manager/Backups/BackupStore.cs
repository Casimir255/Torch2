using Torch2.API.Utils;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Manager.Configs;

namespace Torch2.Manager.Backups;

/// <summary>What the manager remembers about a server's backups besides the backups themselves.</summary>
public class BackupState
{
    public string ServerName { get; set; } = "";
    public BackupOptions Options { get; set; } = new();
    public RestoreRecord? LastRestore { get; set; }

    /// <summary>The version of the game that last ran the worlds.</summary>
    public string? GameVersion { get; set; }
}

/// <summary>
/// Keeps backups in Backups/{server id}, outside the server's own folder, because that goes when the server is
/// deleted. Each backup is a zip with a small file beside it that saves opening the zip to list it.
/// </summary>
public class BackupStore(ManagerConfig config, ILogger<BackupStore> logger)
{
    private const string StateFile = "backups.json";
    private const string Partial = ".partial";

    private static readonly JsonSerializerOptions Options = new(MachineProtocol.JsonOptions) { WriteIndented = true };

    public string Folder(string serverId) =>
        Guid.TryParseExact(serverId, "D", out _)
            ? Path.Combine(config.FullDataDirectory, "Backups", serverId)
            : throw new ArgumentException("That isn't a valid server id.", nameof(serverId));

    public BackupState LoadState(string serverId) => Read<BackupState>(Path.Combine(Folder(serverId), StateFile)) ?? new BackupState();

    public void SaveState(string serverId, BackupState state) => Write(Path.Combine(Folder(serverId), StateFile), state);

    /// <summary>Newest first.</summary>
    public List<WorldBackup> List(string serverId) => ListIn(Folder(serverId));

    private List<WorldBackup> ListIn(string folder)
    {
        var backups = new List<WorldBackup>();
        if (!Directory.Exists(folder))
            return backups;

        foreach (var zip in Directory.GetFiles(folder, "*.zip"))
        {
            var id = Path.GetFileNameWithoutExtension(zip);
            var backup = Read<WorldBackup>(Path.ChangeExtension(zip, ".json")) ?? Recover(zip);
            if (backup == null)
                continue;

            backup.Id = id;
            backup.SizeBytes = new FileInfo(zip).Length;
            backups.Add(backup);
        }

        return [.. backups.OrderByDescending(b => b.CreatedUtc)];
    }

    public WorldBackup Get(string serverId, string id) =>
        List(serverId).FirstOrDefault(b => b.Id == id) ?? throw new GameOperationException("That backup no longer exists.");

    public string ZipPath(string serverId, WorldBackup backup) => Path.Combine(Folder(serverId), backup.Id + ".zip");

    /// <summary>Reads the piece of a backup's zip that starts at the offset.</summary>
    public FilePart Read(string serverId, string id, long offset)
    {
        // Looked up in the folder instead of made into a path, so no id can lead outside of it.
        var folder = new DirectoryInfo(Folder(serverId));
        var zip = folder.Exists ? folder.EnumerateFiles("*.zip").FirstOrDefault(f => f.Name == id + ".zip") : null;
        return (zip == null ? null : FilePart.Read(zip, offset)) ?? throw new GameOperationException("That backup no longer exists.");
    }

    public static string NewId(DateTime utc) => $"{utc.ToLocalTime():yyyy-MM-dd_HH-mm-ss}_{Guid.NewGuid().ToString("N")[..4]}";

    /// <summary>Zips the folder and checks the result. It only counts as a backup once that worked.</summary>
    public async Task AddAsync(string serverId, string folder, BackupManifest manifest, CancellationToken ct)
    {
        var path = ZipPath(serverId, manifest.Backup);
        Directory.CreateDirectory(Folder(serverId));
        try
        {
            await BackupArchive.WriteAsync(folder, path + Partial, manifest, ct);
            await BackupArchive.CheckAsync(path + Partial, null, ct);
            manifest.Backup.SizeBytes = new FileInfo(path + Partial).Length;
            Update(serverId, manifest.Backup);
            File.Move(path + Partial, path);
        }
        catch
        {
            File.Delete(path + Partial);
            File.Delete(Path.ChangeExtension(path, ".json"));
            throw;
        }
    }

    public void Update(string serverId, WorldBackup backup) => Write(Path.Combine(Folder(serverId), backup.Id + ".json"), backup);

    public void Delete(string serverId, WorldBackup backup)
    {
        var path = ZipPath(serverId, backup);
        File.Delete(path);
        File.Delete(Path.ChangeExtension(path, ".json"));
    }

    public void DeleteAll(string serverId)
    {
        if (Directory.Exists(Folder(serverId)))
            Directory.Delete(Folder(serverId), recursive: true);
    }

    #region Second folder

    /// <summary>Each server has its own folder in the second one, just like in the first.</summary>
    public string CopyFolder(string serverId, string secondFolder) => Path.Combine(secondFolder, Path.GetFileName(Folder(serverId)));

    /// <summary>Finds out now, and not at the first backup, whether the folder can be used.</summary>
    public string CheckSecondFolder(string folder)
    {
        folder = folder.Trim();
        if (folder.Length == 0)
            return "";
        if (!Path.IsPathFullyQualified(folder))
            throw new GameOperationException("Write the folder's whole path.");

        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var first = Path.GetFullPath(Path.Combine(config.FullDataDirectory, "Backups"));
        if ((folder + Path.DirectorySeparatorChar).StartsWith(first + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new GameOperationException("The backups are already in that folder. Choose one on another drive or computer.");

        try
        {
            Directory.CreateDirectory(folder);
            var test = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
            File.WriteAllText(test, "");
            File.Delete(test);
            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GameOperationException($"The manager can't write to that folder: {ex.Message}");
        }
    }

    /// <summary>
    /// Copies the backups that the second folder doesn't have yet. Copies whose backup is gone stay until the usual
    /// rules remove them, so losing the first folder never empties the second one.
    /// </summary>
    public async Task CopyAsync(string serverId, string serverName, CancellationToken ct)
    {
        var state = LoadState(serverId);
        var target = CopyFolder(serverId, state.Options.SecondFolder);
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(target, "*" + Partial))
            File.Delete(file);

        // The folder is named after an id, so this tells whose backups they are.
        state.ServerName = serverName;
        Write(Path.Combine(target, StateFile), state);

        var backups = List(serverId);
        var copies = ListIn(target).ToDictionary(b => b.Id);
        foreach (var backup in backups)
        {
            var source = ZipPath(serverId, backup);
            var path = Path.Combine(target, backup.Id + ".zip");
            if (!copies.TryGetValue(backup.Id, out var copy))
            {
                try
                {
                    await using (var from = File.OpenRead(source))
                    await using (var to = File.Create(path + Partial))
                        await from.CopyToAsync(to, ct);
                }
                catch (FileNotFoundException) when (!File.Exists(source))
                {
                    continue; // It was removed meanwhile.
                }

                await BackupArchive.CheckAsync(path + Partial, null, ct);
                FileTools.MoveOver(path + Partial, path);
            }

            if (copy == null || copy.Kept != backup.Kept || copy.Reason != backup.Reason)
                Write(Path.ChangeExtension(path, ".json"), backup);
        }

        var current = backups.Select(b => b.Id).ToHashSet();
        var all = ListIn(target);
        foreach (var old in BackupRetention.Expired(all, state.Options.History, DateTime.UtcNow)
                     .Concat(BackupRetention.OverLimit(all, state.Options.MaxGigabytes * (1L << 30)))
                     .Where(b => !current.Contains(b.Id)).DistinctBy(b => b.Id))
            DeleteCopy(serverId, state.Options.SecondFolder, old);
    }

    public void DeleteCopy(string serverId, string secondFolder, WorldBackup backup)
    {
        var path = Path.Combine(CopyFolder(serverId, secondFolder), backup.Id + ".zip");
        if (!Directory.Exists(Path.GetDirectoryName(path)))
            return;
        File.Delete(path);
        File.Delete(Path.ChangeExtension(path, ".json"));
    }

    /// <summary>Only removes backups. Anything else someone put in the folder stays.</summary>
    public void DeleteAllCopies(string serverId, string secondFolder)
    {
        var folder = CopyFolder(serverId, secondFolder);
        if (!Directory.Exists(folder))
            return;
        foreach (var copy in ListIn(folder))
            DeleteCopy(serverId, secondFolder, copy);
        File.Delete(Path.Combine(folder, StateFile));
        if (!Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }

    #endregion

    /// <summary>Removes what an interrupted backup left behind.</summary>
    public void CleanUp(string serverId)
    {
        var folder = Folder(serverId);
        if (!Directory.Exists(folder))
            return;

        foreach (var file in Directory.GetFiles(folder, "*" + Partial))
            File.Delete(file);
        if (Directory.Exists(WorkFolder(serverId)))
            Directory.Delete(WorkFolder(serverId), recursive: true);
    }

    /// <summary>For the copy of a world until it is zipped.</summary>
    public string WorkFolder(string serverId) => Path.Combine(Folder(serverId), "work");

    private WorldBackup? Recover(string zip)
    {
        try
        {
            return BackupArchive.ReadManifest(zip).Backup;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
        {
            logger.LogWarning("Skipped {Path}, which isn't a readable backup: {Reason}", zip, ex.Message);
            return null;
        }
    }

    private static void Write<T>(string path, T value) => FileTools.WriteInOneStep(path, JsonSerializer.Serialize(value, Options));

    private T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Couldn't read {Path}: {Reason}", path, ex.Message);
            return null;
        }
    }
}
