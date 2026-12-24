using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.Manager.Backups;

/// <summary>What is in a backup's zip, so it can be checked and understood without the manager.</summary>
public class BackupManifest
{
    public WorldBackup Backup { get; set; } = new();
    public string GameId { get; set; } = "";
    public string ServerName { get; set; } = "";

    /// <summary>The server's settings at that moment, without secrets.</summary>
    public Dictionary<string, JsonElement> Settings { get; set; } = [];

    /// <summary>The SHA-256 of every file, by its path in the zip.</summary>
    public Dictionary<string, string> Files { get; set; } = [];
}

/// <summary>Writes, checks and unpacks the zip of one backup.</summary>
public static class BackupArchive
{
    public const string WorldFolder = "World";
    public const string CompanionFolder = "Extra";

    /// <summary>The files that belong to the whole server and not to the world.</summary>
    public const string ServerFolder = "Server";
    private const string ManifestFile = "backup.json";

    private static readonly JsonSerializerOptions Options = new(MachineProtocol.JsonOptions) { WriteIndented = true };

    /// <summary>Zips a folder and fills in the manifest's files.</summary>
    public static async Task WriteAsync(string folder, string path, BackupManifest manifest, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
                await using var source = File.OpenRead(file);
                await using var target = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                manifest.Files[name] = await CopyAsync(source, target, ct);
            }

            await using var last = zip.CreateEntry(ManifestFile).Open();
            await JsonSerializer.SerializeAsync(last, manifest, Options, ct);
        }

        stream.Flush(flushToDisk: true);
    }

    public static BackupManifest ReadManifest(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return ReadManifest(zip);
    }

    /// <summary>Reads every file and compares it with what was written. Unpacks them too when given a folder.</summary>
    public static async Task<BackupManifest> CheckAsync(string path, string? unpackTo, CancellationToken ct)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var manifest = ReadManifest(zip);
            foreach (var (name, hash) in manifest.Files)
            {
                var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"{name} is missing.");
                await using var source = entry.Open();
                await using var target = unpackTo == null ? Stream.Null : Create(unpackTo, name);
                if (await CopyAsync(source, target, ct) != hash)
                    throw new InvalidDataException($"{name} has changed.");
            }

            return manifest;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or FileNotFoundException)
        {
            throw new GameOperationException($"The backup is damaged and can't be used. {ex.Message}", ex);
        }
    }

    private static BackupManifest ReadManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry(ManifestFile) ?? throw new InvalidDataException("It has no description.");
        using var stream = entry.Open();
        return JsonSerializer.Deserialize<BackupManifest>(stream, Options) ?? throw new InvalidDataException("Its description is empty.");
    }

    private static FileStream Create(string folder, string name)
    {
        // A zip can be made by anyone, so its names must not lead out of the folder.
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, name));
        if (!path.StartsWith(root, StringComparison.Ordinal))
            throw new InvalidDataException($"{name} isn't a valid name.");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new FileStream(path, FileMode.CreateNew, FileAccess.Write);
    }

    private static async Task<string> CopyAsync(Stream source, Stream target, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
