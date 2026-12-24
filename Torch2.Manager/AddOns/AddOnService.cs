using System.Diagnostics;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Utils;
using Torch2.Manager.Plugins;
using Torch2.Manager.Servers;

namespace Torch2.Manager.AddOns;

/// <summary>Installs the add-ons that came with this manager for its games. See <see cref="IGameAddOns"/>.</summary>
public sealed class AddOnService(IEnumerable<IGameModule> games, ServerSupervisor supervisor, ServerStore store, ILogger<AddOnService> logger)
{
    private readonly Dictionary<string, IGameAddOns> _games = games
        .Where(g => g is IGameAddOns && g.Descriptor.IsAvailable)
        .ToDictionary(g => g.Descriptor.Id, g => (IGameAddOns)g);

    private readonly SemaphoreSlim _changes = new(1, 1);

    /// <summary>The add-ons that can be installed, each in a folder of its own.</summary>
    internal string Source { get; set; } = Path.Combine(AppContext.BaseDirectory, AddOnManifest.Folder);

    public async Task<List<AddOnStatus>> GetAsync(CancellationToken ct)
    {
        await _changes.WaitAsync(ct);
        try
        {
            var shipped = Folders(Source).Select(f => (Id: Path.GetFileName(f), Manifest: ReadManifest(f))).ToList();
            return _games
                .SelectMany(game => shipped.Where(s => s.Manifest?.Game == game.Key).Select(s => s.Id)
                    .Concat(Folders(game.Value.AddOnFolder).Where(IsAddOn).Select(f => Path.GetFileName(f)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(id => Status(game.Key, id)))
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        finally
        {
            _changes.Release();
        }
    }

    /// <summary>Installs an add-on, or replaces the installed one with the one that came with the manager.</summary>
    public Task InstallAsync(AddOnRequest request, CancellationToken ct) => ChangeAsync(request, status =>
    {
        if (status.AvailableVersion == null)
            throw new GameOperationException("This manager came without that add-on.");
        Replace(Installed(request), Path.Combine(Source, request.Id));
        logger.LogInformation("Installed the add-on {AddOn} {Version}", status.Name, status.AvailableVersion);
    }, ct);

    public Task UninstallAsync(AddOnRequest request, CancellationToken ct) => ChangeAsync(request, status =>
    {
        if (status.InstalledVersion == null)
            return;
        Replace(Installed(request), null);
        logger.LogInformation("Uninstalled the add-on {AddOn}", status.Name);
    }, ct);

    private async Task ChangeAsync(AddOnRequest request, Action<AddOnStatus> change, CancellationToken ct)
    {
        // The id becomes part of a path. Only folders that exist are accepted.
        if (!_games.TryGetValue(request.GameId, out var game)
            || !Folders(Source).Concat(Folders(game.AddOnFolder)).Any(f => Path.GetFileName(f).Equals(request.Id, StringComparison.OrdinalIgnoreCase)))
            throw new GameOperationException("This machine doesn't have that add-on.");

        await _changes.WaitAsync(ct);
        try
        {
            var status = Status(request.GameId, request.Id);
            if (status.InstalledVersion != null && status.InUseBy.Count > 0)
                throw new GameOperationException($"Stop these servers first, because they use its files: {string.Join(", ", status.InUseBy)}.");
            change(status);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Couldn't change the add-on {AddOn}", request.Id);
            throw new GameOperationException($"The files in {Installed(request)} couldn't be changed. Another program may be using them. {ex.Message}", ex);
        }
        finally
        {
            _changes.Release();
        }
    }

    private AddOnStatus Status(string gameId, string id)
    {
        var source = Path.Combine(Source, id);
        var installed = Path.Combine(_games[gameId].AddOnFolder, id);
        var shipped = ReadManifest(source) is { } own && own.Game == gameId ? own : null;
        var manifest = shipped ?? ReadManifest(installed);
        var isInstalled = Directory.Exists(installed);

        var servers = supervisor.Servers
            .Where(s => s.Definition.GameId == gameId)
            .Select(s => (Server: s, Loads: ServerPlugins.ReadLoadList(store.DataDirectory(s.Definition.Id))
                .Where(p => p.Format.Equals(id, StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).ToList()))
            .OrderBy(s => s.Server.Definition.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new AddOnStatus
        {
            GameId = gameId,
            Id = id,
            Name = manifest?.Name is { Length: > 0 } name ? name : id,
            Description = manifest?.Description ?? "",
            InstalledVersion = isInstalled ? Version(installed) : null,
            AvailableVersion = shipped != null ? Version(source) : null,
            HasUpdate = isInstalled && shipped != null && !HasSameFiles(source, installed),
            UsedBy = servers.Where(s => s.Server.Definition.Plugins.Any(p => s.Loads.Contains(p.Id))).Select(s => s.Server.Definition.Name).ToList(),
            // What a server that is just starting will load isn't known yet.
            InUseBy = !isInstalled ? [] : servers
                .Where(s => s.Server.IsActive && (s.Loads.Count > 0 || s.Server.State is ServerState.Installing or ServerState.Starting))
                .Select(s => s.Server.Definition.Name).ToList()
        };
    }

    private string Installed(AddOnRequest request) => Path.Combine(_games[request.GameId].AddOnFolder, request.Id);

    /// <summary>Changes the whole folder in one step, so a failure never leaves a mix of two versions.</summary>
    private static void Replace(string folder, string? source)
    {
        // Outside of the add-on folder, so that nothing takes them for an add-on.
        var parent = Path.GetDirectoryName(folder)!;
        var next = $"{parent}.new";
        var old = $"{parent}.old";
        Delete(next);
        Delete(old);

        if (source != null)
        {
            Directory.CreateDirectory(parent);
            FileTools.CopyFolder(source, next);
        }

        if (Directory.Exists(folder))
        {
            CheckUnused(folder);
            Directory.Move(folder, old);
        }

        if (source != null)
        {
            try
            {
                Directory.Move(next, folder);
            }
            catch when (Directory.Exists(old))
            {
                Directory.Move(old, folder);
                throw;
            }
        }

        try
        {
            Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is no longer used, and the next change deletes it.
        }

        if (source == null && !Directory.EnumerateFileSystemEntries(parent).Any())
            Directory.Delete(parent);
    }

    // Windows lets a folder be renamed while a program runs DLLs from it, but not those DLLs be written to.
    private static void CheckUnused(string folder)
    {
        foreach (var file in Directory.GetFiles(folder, "*.dll", SearchOption.AllDirectories))
            File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
    }

    private static void Delete(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    private static string[] Folders(string folder) => Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];

    private static bool IsAddOn(string folder) => Loader(folder) != null;

    private static string? Loader(string folder) => Directory.GetFiles(folder, "*.Loader.dll").FirstOrDefault();

    private static string Version(string folder) =>
        Loader(folder) is { } loader ? FileVersionInfo.GetVersionInfo(loader).ProductVersion?.Split('+')[0] ?? "" : "";

    private static bool HasSameFiles(string source, string installed) =>
        Directory.GetFiles(source, "*", SearchOption.AllDirectories).All(file =>
        {
            var other = new FileInfo(Path.Combine(installed, Path.GetRelativePath(source, file)));
            return other.Exists && other.Length == new FileInfo(file).Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(other.FullName));
        });

    private AddOnManifest? ReadManifest(string folder)
    {
        var file = Path.Combine(folder, AddOnManifest.FileName);
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<AddOnManifest>(File.ReadAllText(file), MachineProtocol.JsonOptions) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            logger.LogWarning(ex, "Couldn't read {File}", file);
            return null;
        }
    }
}
