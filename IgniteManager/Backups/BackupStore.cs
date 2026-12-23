using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteManager.Configs;

namespace IgniteManager.Backups;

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
    public List<WorldBackup> List(string serverId)
    {
        var folder = Folder(serverId);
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

    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Options));
        File.Move(path + ".tmp", path, overwrite: true);
    }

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
