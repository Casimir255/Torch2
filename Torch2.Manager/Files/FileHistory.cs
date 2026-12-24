using System.Text.Json;
using Torch2.API.Machines;
using Torch2.API.Utils;
using Torch2.Manager.Configs;

namespace Torch2.Manager.Files;

/// <summary>A new version of a file that waits until its server starts.</summary>
public class WaitingFile
{
    public string Id { get; set; } = "";
    public string Path { get; set; } = "";
    public string? User { get; set; }
}

/// <summary>
/// Keeps what is needed to undo changes to a server's files, and the versions that wait for its next start, in
/// FileHistory/{server id}. The caller makes sure that only one thing works on a server at a time.
/// </summary>
public class FileHistory(ManagerConfig config)
{
    private const string IndexFile = "changes.json";

    private static readonly JsonSerializerOptions Options = new(MachineProtocol.JsonOptions) { WriteIndented = true };

    public int MaxChanges { get; init; } = 200;
    public long MaxBytes { get; init; } = 2L << 30;

    public class Index
    {
        /// <summary>Newest first.</summary>
        public List<FileChange> Changes { get; set; } = [];

        public List<WaitingFile> Waiting { get; set; } = [];
    }

    public string Folder(string serverId) =>
        Guid.TryParseExact(serverId, "D", out _)
            ? Path.Combine(config.FullDataDirectory, "FileHistory", serverId)
            : throw new ArgumentException("That isn't a valid server id.", nameof(serverId));

    /// <summary>Where the old version of a change is, or a waiting version, or an upload.</summary>
    public string Kept(string serverId, string id) =>
        Guid.TryParseExact(id, "N", out _) ? Path.Combine(Folder(serverId), id) : throw new ArgumentException("That isn't a valid id.", nameof(id));

    public string NewId(string serverId)
    {
        Directory.CreateDirectory(Folder(serverId));
        return Guid.NewGuid().ToString("N");
    }

    public Index Load(string serverId)
    {
        var file = Path.Combine(Folder(serverId), IndexFile);
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<Index>(File.ReadAllText(file), Options) ?? new Index() : new Index();
        }
        catch (JsonException)
        {
            // Without the list nothing can be undone, but the files themselves can still be used.
            File.Move(file, file + ".broken", overwrite: true);
            return new Index();
        }
    }

    public void Save(string serverId, Index index) =>
        FileTools.WriteInOneStep(Path.Combine(Folder(serverId), IndexFile), JsonSerializer.Serialize(index, Options));

    /// <summary>Adds a change, and lets go of the oldest ones when there are too many.</summary>
    public void Add(string serverId, FileChange change)
    {
        var index = Load(serverId);
        index.Changes.Insert(0, change);

        long size = 0;
        var kept = index.Changes.Where((c, i) => (size += c.Size) <= MaxBytes && i < MaxChanges || i == 0).ToList();
        var removed = index.Changes.Except(kept).ToList();
        index.Changes = kept;
        Save(serverId, index);
        foreach (var old in removed)
            Remove(serverId, old.Id);
    }

    public void Remove(string serverId, string id)
    {
        var path = Kept(serverId, id);
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing refers to it any more, so the next clean-up gets it.
        }
    }

    /// <summary>Removes what nothing refers to, such as uploads that were never finished.</summary>
    public void CleanUp(string serverId)
    {
        if (!Directory.Exists(Folder(serverId)))
            return;

        var index = Load(serverId);
        var known = index.Changes.Select(c => c.Id).Concat(index.Waiting.Select(w => w.Id)).ToHashSet();
        foreach (var name in Directory.GetFileSystemEntries(Folder(serverId)).Select(p => Path.GetFileName(p)))
        {
            if (Guid.TryParseExact(name, "N", out _) && !known.Contains(name))
                Remove(serverId, name);
        }
    }

    public void DeleteAll(string serverId)
    {
        if (Directory.Exists(Folder(serverId)))
            Directory.Delete(Folder(serverId), recursive: true);
    }
}
