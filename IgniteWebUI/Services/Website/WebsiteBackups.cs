using System.Globalization;
using System.IO.Compression;
using System.Net.Mime;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Machines;
using Microsoft.Data.Sqlite;

namespace IgniteWebUI.Services.Website;

public sealed record WebsiteBackup(string Name, DateTime CreatedUtc, long Size);

/// <summary>
/// Copies what the website itself remembers: users, machines, mod lists, players, dashboards, plugins and settings.
/// Makes a copy every day and keeps the newest few. A copy has the same folders as the website, so restoring one is
/// unpacking it over them.
/// </summary>
public sealed class WebsiteBackups(string dataDirectory, IgniteWebUICfg config, TimeProvider time, ILogger<WebsiteBackups> logger) : BackgroundService
{
    public const int Kept = 7;

    private const string Database = "Torch2.db";
    private const string Prefix = "Torch2-website-";
    private const string Stamp = "yyyy-MM-dd_HH-mm-ss";

    private static readonly TimeSpan Every = TimeSpan.FromDays(1);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(10);

    private readonly string _folder = Path.Combine(dataDirectory, "Backups");
    private readonly SemaphoreSlim _busy = new(1, 1);

    /// <summary>Why the last daily copy failed, until one works again.</summary>
    public string? Problem { get; private set; }

    /// <summary>The daily copies, newest first.</summary>
    public List<WebsiteBackup> List()
    {
        var found = new List<WebsiteBackup>();
        foreach (var file in new DirectoryInfo(_folder) is { Exists: true } folder ? folder.GetFiles($"{Prefix}*.zip") : [])
        {
            // The name has the time, because copying a file to another place can change its date.
            var stamp = Path.GetFileNameWithoutExtension(file.Name)[Prefix.Length..];
            if (DateTime.TryParseExact(stamp, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var created))
                found.Add(new(file.Name, created, file.Length));
        }

        return [.. found.OrderByDescending(b => b.CreatedUtc)];
    }

    /// <summary>Opens a daily copy, or returns null when there is none with that name.</summary>
    public FileStream? Open(string name)
    {
        try
        {
            return List().Any(b => b.Name == name)
                ? new FileStream(Path.Combine(_folder, name), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)
                : null;
        }
        catch (FileNotFoundException)
        {
            return null; // It was just replaced by a newer one.
        }
    }

    /// <summary>Makes a copy of how everything is now, only to download. Closing it deletes it.</summary>
    public async Task<(FileStream File, string Name)> CreateDownloadAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(_folder);
        var temporary = Path.Combine(_folder, $"{Guid.NewGuid():N}.tmp");
        var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            await WriteAsync(file, ct);
            file.Position = 0;
            return (file, NameOf(time.GetUtcNow()));
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }

    /// <summary>Makes the daily copy when the newest one is a day old. Returns false when that wasn't needed or didn't work.</summary>
    public async Task<bool> MakeDailyAsync(CancellationToken ct = default)
    {
        try
        {
            var now = time.GetUtcNow();
            if (List().FirstOrDefault() is { } newest && now - newest.CreatedUtc < Every)
                return false;

            Directory.CreateDirectory(_folder);
            foreach (var left in Directory.GetFiles(_folder, "daily*.tmp"))
                File.Delete(left);

            var temporary = Path.Combine(_folder, "daily.tmp");
            await using (var file = File.Create(temporary))
                await WriteAsync(file, ct);
            File.Move(temporary, Path.Combine(_folder, NameOf(now)), overwrite: true);

            // Only after the new one is there, so a failure never costs an old one.
            foreach (var old in List().Skip(Kept))
                File.Delete(Path.Combine(_folder, old.Name));
            Problem = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            logger.LogError(ex, "Couldn't make the daily backup of the website");
            Problem = ex.Message;
            return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Not right at the start, which is busy enough.
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken);
            using var timer = new PeriodicTimer(CheckEvery, time);
            do
                await MakeDailyAsync(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The website stops.
        }
    }

    private static string NameOf(DateTimeOffset now) => Prefix + now.UtcDateTime.ToString(Stamp, CultureInfo.InvariantCulture) + ".zip";

    private async Task WriteAsync(Stream target, CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        var database = Path.Combine(_folder, "database.tmp");
        try
        {
            CopyDatabase(database);
            using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
            await AddAsync(zip, database, $"Data/{Database}", ct);
            foreach (var file in Directory.EnumerateFiles(dataDirectory, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(dataDirectory, file).Replace('\\', '/');
                if (Belongs(name))
                    await AddAsync(zip, file, "Data/" + name, ct);
            }

            if (File.Exists(config.filePath))
                await AddAsync(zip, config.filePath, Path.GetFileName(config.filePath), ct);
        }
        finally
        {
            File.Delete(database);
            _busy.Release();
        }
    }

    /// <summary>The database is copied its own way, and the key of the certificate shouldn't leave this computer.</summary>
    private static bool Belongs(string name) =>
        !name.StartsWith(Database, StringComparison.OrdinalIgnoreCase)
        && !name.StartsWith("Backups/", StringComparison.OrdinalIgnoreCase)
        && !name.StartsWith(WebsiteCertificate.Folder + "/", StringComparison.OrdinalIgnoreCase)
        && !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);

    // SQLite does this itself, so the copy is whole even when somebody changes something right now.
    private void CopyDatabase(string to)
    {
        File.Delete(to);
        using var source = new SqliteConnection($"Data Source={Path.Combine(dataDirectory, Database)};Mode=ReadOnly;Pooling=False");
        using var copy = new SqliteConnection($"Data Source={to};Pooling=False");
        source.Open();
        copy.Open();
        source.BackupDatabase(copy);
    }

    private static async Task AddAsync(ZipArchive zip, string file, string name, CancellationToken ct)
    {
        FileStream source;
        try
        {
            source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return; // Deleted since the list was made.
        }

        await using (source)
        await using (var entry = zip.CreateEntry(name).Open())
            await source.CopyToAsync(entry, ct);
    }
}

public static class WebsiteBackupDownloads
{
    public const string NewLink = "/settings/backup/download";

    public static string Link(WebsiteBackup backup) => $"/settings/backups/{Uri.EscapeDataString(backup.Name)}";

    /// <summary>Lets signed-in people save a backup of the website.</summary>
    public static void MapWebsiteBackupDownloads(this WebApplication app)
    {
        app.MapGet(NewLink, async (WebsiteBackups backups, AccessService access, HistoryService history, HttpContext http) =>
        {
            if (access.Refuse(http, Permissions.WebsiteBackups) is { } refused)
                return refused;
            try
            {
                var (file, name) = await backups.CreateDownloadAsync(http.RequestAborted);
                await history.AddAsync(AccessService.CallerOf(http.User), "downloaded a backup of the website");
                return Send(http, file, name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
            {
                return Results.Text($"The backup couldn't be made: {ex.Message}", statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapGet("/settings/backups/{name}", async (string name, WebsiteBackups backups, AccessService access, HistoryService history, HttpContext http) =>
        {
            if (access.Refuse(http, Permissions.WebsiteBackups) is { } refused)
                return refused;
            if (backups.Open(name) is not { } file)
                return Results.NotFound();
            await history.AddAsync(AccessService.CallerOf(http.User), "downloaded a backup of the website");
            return Send(http, file, name);
        });
    }

    private static IResult Send(HttpContext http, FileStream file, string name)
    {
        FileDownloads.SetHeaders(http.Response, MediaTypeNames.Application.Zip, name);
        return Results.Stream(file, MediaTypeNames.Application.Zip);
    }
}
