using System.Text.Json;
using Torch2.API.Machines;
using Torch2.Manager.Configs;

namespace Torch2.Manager.Servers;

/// <summary>Keeps each server's definition in its own folder: Servers/{id}/server.json, with its files in data.</summary>
public class ServerStore(ManagerConfig config, ILogger<ServerStore> logger)
{
    private const string DefinitionFile = "server.json";
    private const string ProcessFile = "process.json";

    private static readonly JsonSerializerOptions Options = new(MachineProtocol.JsonOptions) { WriteIndented = true };

    // Windows can't replace a file while something reads it.
    private readonly Lock _files = new();

    private string Root => Path.Combine(config.FullDataDirectory, "Servers");

    public string DataDirectory(string serverId) => Path.Combine(Folder(serverId), "data");

    public List<ServerDefinition> LoadAll()
    {
        Directory.CreateDirectory(Root);
        var servers = new List<ServerDefinition>();
        foreach (var folder in Directory.GetDirectories(Root))
        {
            if (Read<ServerDefinition>(Path.Combine(folder, DefinitionFile)) is not { } server)
                continue;

            // The folder decides where files are read and deleted, so the two must agree.
            if (server.Id == Path.GetFileName(folder))
                servers.Add(server);
            else
                logger.LogWarning("Skipped {Folder} because its server.json has a different id", folder);
        }

        return servers;
    }

    public void Save(ServerDefinition server)
    {
        Directory.CreateDirectory(DataDirectory(server.Id));
        var content = JsonSerializer.Serialize(server, Options);
        lock (_files)
            PrivateFile.Write(Path.Combine(Folder(server.Id), DefinitionFile), content);
    }

    /// <summary>Keeps a copy of the definition from before it is converted.</summary>
    public void Backup(string serverId)
    {
        var path = Path.Combine(Folder(serverId), DefinitionFile);
        if (File.Exists(path))
            PrivateFile.Write(Path.Combine(Folder(serverId), "server.before-conversion.json"), File.ReadAllText(path));
    }

    public void Delete(string serverId) => Directory.Delete(Folder(serverId), recursive: true);

    public RunningProcess? LoadProcess(string serverId) => Read<RunningProcess>(Path.Combine(Folder(serverId), ProcessFile));

    public void SaveProcess(string serverId, RunningProcess? process)
    {
        var path = Path.Combine(Folder(serverId), ProcessFile);
        if (process != null)
        {
            PrivateFile.Write(path, JsonSerializer.Serialize(process, Options));
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover file does no harm, because a process is only used when its start time matches as well.
            logger.LogWarning("Couldn't delete {Path}: {Reason}", path, ex.Message);
        }
    }

    private string Folder(string serverId) =>
        Guid.TryParseExact(serverId, "D", out _)
            ? Path.Combine(Root, serverId)
            : throw new ArgumentException("That isn't a valid server id.", nameof(serverId));

    private T? Read<T>(string path) where T : class
    {
        try
        {
            lock (_files)
                return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Couldn't read {Path}", path);
            return null;
        }
    }
}
