using System.Collections.Concurrent;

namespace Torch2.Manager.Servers;

/// <summary>
/// Tracks which servers run from which game files, so files that are in use are never updated. Servers on the same
/// game version share one copy.
/// </summary>
public class InstallUsage
{
    private readonly ConcurrentDictionary<string, string> _folderByServer = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public void Reserve(string folder, string serverId) => _folderByServer[serverId] = Path.GetFullPath(folder);

    public void Release(string serverId) => _folderByServer.TryRemove(serverId, out _);

    /// <summary>
    /// Runs <paramref name="install"/> with nobody else touching the folder, then reserves the folder for the server.
    /// The argument tells it whether other servers are running from these files.
    /// </summary>
    public async Task PrepareAsync(string folder, string serverId, Func<bool, Task> install, CancellationToken ct)
    {
        folder = Path.GetFullPath(folder);
        var gate = _locks.GetOrAdd(folder, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var usedByOthers = _folderByServer.Any(entry =>
                entry.Key != serverId && string.Equals(entry.Value, folder, StringComparison.OrdinalIgnoreCase));
            await install(usedByOthers);
            Reserve(folder, serverId);
        }
        finally
        {
            gate.Release();
        }
    }
}
