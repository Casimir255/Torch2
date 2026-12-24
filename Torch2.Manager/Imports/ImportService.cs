using System.IO.Compression;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Imports;
using Torch2.API.Machines;
using Torch2.Manager.Configs;
using Torch2.Manager.Performance;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Imports;

/// <summary>
/// Makes servers from those of another program. An <see cref="IServerImporter"/> knows that program, and this copies.
/// The old folder is only read. The new server appears once everything is there.
/// </summary>
public sealed class ImportService : IDisposable
{
    private const long KeepFree = 1L << 30;

    private readonly ManagerConfig _config;
    private readonly ServerSupervisor _supervisor;
    private readonly ILogger<ImportService> _logger;
    private readonly Dictionary<string, IGameModule> _games;
    private readonly List<IServerImporter> _importers;
    private readonly Lock _gate = new();

    private ImportStatus? _status;
    private CancellationTokenSource? _copying;

    public ImportService(ManagerConfig config, IEnumerable<IGameModule> games, ServerSupervisor supervisor, ILogger<ImportService> logger)
        : this(config, games, supervisor, logger,
            ServerImporters.Load(AppContext.BaseDirectory, (file, ex) => logger.LogError(ex, "Couldn't load the importer {File}", file)))
    {
    }

    internal ImportService(ManagerConfig config, IEnumerable<IGameModule> games, ServerSupervisor supervisor, ILogger<ImportService> logger, List<IServerImporter> importers)
    {
        _config = config;
        _supervisor = supervisor;
        _logger = logger;
        _games = games.ToDictionary(g => g.Descriptor.Id);
        _importers = importers.Where(i => _games.TryGetValue(i.GameId, out var game) && game.Descriptor.IsAvailable).ToList();

        // The website offers what is in here.
        foreach (var game in _games.Values)
            game.Descriptor.Imports = [.. _importers.Where(i => i.GameId == game.Descriptor.Id).Select(i => i.Info)];
        if (_importers.Count > 0)
            Clean(); // What is left of an import that was interrupted.
    }

    /// <summary>Copies that aren't servers yet. On the same drive as the servers, so that they can be moved there at once.</summary>
    private string Staging => Path.Combine(_config.FullDataDirectory, "Imports");

    internal Task Copying { get; private set; } = Task.CompletedTask;

    public async Task<OperationResult> HandleAsync(OperationRequest request, CancellationToken ct)
    {
        switch (request.Operation)
        {
            case ImportOperations.Look:
                return OperationResult.Ok(await Task.Run(() => Look(Payload<ImportRequest>(request), ct), ct));

            case ImportOperations.ReadPlugin:
                return OperationResult.Ok(await Task.Run(() => ReadPlugin(Payload<ImportPluginRequest>(request), ct), ct));

            case ImportOperations.Start:
                var started = await Task.Run(() => Start(Payload<StartImportRequest>(request), ct), ct);
                lock (_gate)
                    return OperationResult.Ok(started);

            case ImportOperations.GetStatus:
                lock (_gate)
                    return OperationResult.Ok(_status);

            case ImportOperations.Cancel:
                lock (_gate)
                    _copying?.Cancel();
                return OperationResult.Ok();

            default:
                return OperationResult.Fail("This machine's manager is too old for that. Update it and try again.");
        }
    }

    internal ImportLook Look(ImportRequest request, CancellationToken ct)
    {
        var importer = Importer(request);
        var folders = Guard(() => importer.Find(CheckFolder(request.Folder)));
        if (folders.Count == 0)
            throw new GameOperationException($"There is no {importer.Info.Name} server in {request.Folder}. {importer.Info.FolderHint}.");
        if (folders.Count > 1)
            return new ImportLook { Folders = [.. folders] };

        var source = Guard(() => importer.Read(CheckFolder(folders[0]), ct));
        var (files, skipped) = Split(importer, source);
        if (skipped.Count > 0)
            source.Notes.Add(new() { Text = $"These aren't copied, because Torch2 uses their names itself: {string.Join(", ", skipped.Select(f => f.Target))}." });

        return Guard(() => new ImportLook
        {
            Preview = new ImportPreview
            {
                Folder = source.Folder,
                DataFolder = source.DataFolder,
                Name = source.Name,
                Worlds = [.. source.Worlds.Select(w => new ImportWorld
                {
                    Name = w.Name, IsActive = w.IsActive, SavedUtc = LastChange(w.Path), Size = Size(List(w.Path, w.Target, w.Without, ct))
                })],
                Files = [.. files.Select(f => (File: f, All: List(f.Path, f.Target, [], ct))).Where(f => f.All.Count > 0)
                    .Select(f => new ImportFile { Name = Path.GetFileName(f.File.Path), NamesOldFolder = f.File.NamesOldFolder, Size = Size(f.All) })],
                Plugins = [.. source.Plugins.Select(p => new ImportPlugin { Id = p.Id, Name = p.Name, Version = p.Version, IsActive = p.IsActive, Problem = p.Problem, CanImport = p.CanImport })],
                Settings = source.Settings,
                Notes = source.Notes,
                Problem = importer.FindProblem(source),
                FreeSpace = FreeSpace(),
                AddOn = importer.AddOn,
                GameId = importer.GameId
            }
        });
    }

    internal FilePart ReadPlugin(ImportPluginRequest request, CancellationToken ct) => Guard(() =>
    {
        var plugin = Importer(request).Read(CheckFolder(request.Folder), ct).Plugins.FirstOrDefault(p => p.CanImport && p.Id == request.PluginId)
            ?? throw new GameOperationException("That plugin is no longer there.");
        var file = plugin.Path;
        if (Directory.Exists(file))
        {
            // The website only takes zips. It asks for the pieces one by one, so the zip is made for the first.
            file = Path.Combine(Staging, "plugin.zip");
            if (request.Offset == 0)
            {
                Directory.CreateDirectory(Staging);
                File.Delete(file);
                ZipFile.CreateFromDirectory(plugin.Path, file);
            }
        }

        var part = FilePart.Read(new FileInfo(file), request.Offset) ?? throw new GameOperationException("That plugin is no longer there.");
        if (file != plugin.Path && request.Offset + part.Data.Length >= part.Size)
            Clean();
        return part;
    });

    internal ImportStatus Start(StartImportRequest request, CancellationToken ct)
    {
        var importer = Importer(request);
        var source = Guard(() => importer.Read(CheckFolder(request.Folder), ct));
        if (Guard(() => importer.FindProblem(source)) is { } problem)
            throw new GameOperationException(problem);
        if (request.Name.Trim().Length is 0 or > 100)
            throw new GameOperationException("Enter a name of up to 100 characters.");

        var worlds = source.Worlds.Where(w => request.Worlds.Contains(w.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (worlds.Count == 0)
            throw new GameOperationException("Choose at least one world.");
        if (worlds.GroupBy(w => w.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new GameOperationException("Two of the worlds have the same name. Rename the folder of one of them first.");

        var files = Split(importer, source).Copied.Where(f => request.Files.Contains(Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase));
        var copies = Guard(() => worlds.Select(w => (Name: $"the world {w.Name}", Files: List(w.Path, w.Target, w.Without, ct)))
            .Concat(files.Select(f => (Name: Path.GetFileName(f.Path), Files: List(f.Path, f.Target, [], ct)))).ToList());
        var total = copies.Sum(c => Size(c.Files));
        if (FreeSpace() is var free && total + KeepFree > free)
            throw new GameOperationException($"There isn't enough space on the drive with the servers. This needs {Gigabytes(total + KeepFree)}, and {Gigabytes(free)} is free.");

        lock (_gate)
        {
            if (_status is { IsRunning: true })
                throw new GameOperationException("This machine is already importing a server. Wait until it is done.");
            _copying?.Dispose();
            _copying = new CancellationTokenSource();
            _status = new ImportStatus { Id = Guid.NewGuid().ToString("N"), IsRunning = true, Total = total };
            var (status, stop) = (_status, _copying.Token);
            Copying = Task.Run(() => RunAsync(importer, source, request.Name.Trim(), worlds, copies, status, stop), CancellationToken.None);
            return status;
        }
    }

    private async Task RunAsync(
        IServerImporter importer, ImportSource source, string name, List<SourceWorld> worlds, List<(string Name, List<Copy> Files)> copies, ImportStatus status, CancellationToken ct)
    {
        var folder = Path.Combine(Staging, status.Id);
        try
        {
            Directory.CreateDirectory(folder);

            foreach (var (step, files) in copies)
            {
                Change(() => status.Step = step);
                foreach (var file in files)
                    await CopyAsync(file, folder, bytes => Change(() => status.Copied += bytes), ct);
            }

            Change(() => status.Step = "the settings");
            var server = await CreateAsync(importer, source, name, worlds, folder, status, ct);
            Change(() => status.ServerId = server.Definition.Id);
            _logger.LogInformation("Imported {Server} from {Folder}", name, source.Folder);
        }
        catch (OperationCanceledException)
        {
            Change(() => status.Problem = "The import was cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't import {Folder}", source.Folder);
            Change(() => status.Problem = ex is GameOperationException or IOException or UnauthorizedAccessException
                ? ex.Message : "Something went wrong on the machine. Its log has the details.");
        }
        finally
        {
            Clean();
            Change(() => status.IsRunning = false);
        }
    }

    private void Clean()
    {
        try
        {
            if (Directory.Exists(Staging))
                Directory.Delete(Staging, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Couldn't delete {Folder}: {Reason}", Staging, ex.Message); // The next start tries again.
        }
    }

    private Task<ManagedServer> CreateAsync(IServerImporter importer, ImportSource source, string name, List<SourceWorld> worlds, string folder, ImportStatus status, CancellationToken ct)
    {
        var fields = _games[importer.GameId].Descriptor.Settings;
        var settings = new Dictionary<string, JsonElement>();
        if (fields.FirstOrDefault(f => f.Type == SettingType.World) is { } world)
            settings[world.Key] = SettingValues.ToElement((worlds.FirstOrDefault(w => w.IsActive) ?? worlds[0]).Name);
        if (fields.FirstOrDefault(f => f.Type == SettingType.Port) is { } port)
        {
            var wanted = source.Port ?? port.Default?.GetInt32() ?? 27016;
            var free = _supervisor.FreePort(wanted);
            settings[port.Key] = SettingValues.ToElement(free);
            if (free != wanted)
                Change(() => status.Notes.Add($"Another server here already uses port {wanted}, so this one got {free}. Open that port in your router and firewall."));
        }

        return _supervisor.CreateAsync(new CreateServerRequest
        {
            GameId = importer.GameId,
            Configuration = new ServerConfiguration
            {
                Name = name, AutoStart = source.AutoStart, RestartOnCrash = source.RestartOnCrash, Settings = settings, Notes = $"Imported from {source.Folder}"
            }
        }, data =>
        {
            Directory.Move(folder, data);
            importer.Finish(source, data);
            ct.ThrowIfCancellationRequested();
        });
    }

    private static async Task CopyAsync(Copy copy, string folder, Action<long> copied, CancellationToken ct)
    {
        var target = Path.Combine(folder, copy.Target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var (length, changed) = (copy.Source.Length, copy.Source.LastWriteTimeUtc);
        await using (var from = new FileStream(copy.Source.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, useAsync: true))
        await using (var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, useAsync: true))
        {
            var buffer = new byte[1 << 20];
            for (int count; (count = await from.ReadAsync(buffer, ct)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, count), ct);
                copied(count);
            }
        }

        // Half of an old save and half of a new one would be a broken world.
        copy.Source.Refresh();
        if (!copy.Source.Exists || copy.Source.Length != length || copy.Source.LastWriteTimeUtc != changed)
            throw new GameOperationException($"{copy.Source.FullName} changed while it was copied. Stop everything that uses the old server, and try again.");
        File.SetLastWriteTimeUtc(target, changed);
    }

    /// <summary>What the game or Torch2 keeps under the same name in a server's folder would be replaced or hidden.</summary>
    private (List<SourceFile> Copied, List<SourceFile> Skipped) Split(IServerImporter importer, ImportSource source)
    {
        var rules = (_games[importer.GameId] as IServerFiles)?.GetFileRules(new ServerContext { DataDirectory = Staging }, null, []);
        var taken = (rules?.Hidden.Concat(rules.Fixed) ?? []).Where(p => !p.Contains('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (source.Files.Where(f => !taken.Contains(f.Target)).ToList(), source.Files.Where(f => taken.Contains(f.Target)).ToList());
    }

    private IServerImporter Importer(ImportRequest request) =>
        _importers.FirstOrDefault(i => i.Info.Id == request.Importer) ?? throw new GameOperationException("This machine can't import servers of that kind.");

    private string CheckFolder(string folder)
    {
        folder = folder.Trim().Trim('"');

        // Another computer's share would get this machine's sign-in.
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\") || folder.StartsWith("//"))
            throw new GameOperationException(@"Give the whole path of a folder on the server's machine, such as C:\Torch.");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder))
            throw new GameOperationException($"There is no folder {folder} on the server's machine, or the manager may not open it.");

        // Its own servers have a Torch.cfg too, and someone who may not see them could copy them this way.
        var own = Path.TrimEndingDirectorySeparator(_config.FullDataDirectory) + Path.DirectorySeparatorChar;
        if ((folder + Path.DirectorySeparatorChar).StartsWith(own, StringComparison.OrdinalIgnoreCase))
            throw new GameOperationException("That folder belongs to this manager.");
        return folder;
    }

    private static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new GameOperationException($"The folder can't be read: {ex.Message}", ex);
        }
    }

    /// <summary>All files of a file or folder. Links in it are left out, because they can lead anywhere, also in circles.</summary>
    private static List<Copy> List(string path, string target, IReadOnlyCollection<string> without, CancellationToken ct)
    {
        if (File.Exists(path))
            return [new Copy(new FileInfo(path), target)];

        var files = new List<Copy>();
        Add(new DirectoryInfo(path), target, isTop: true);
        return files;

        void Add(DirectoryInfo folder, string to, bool isTop)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var entry in folder.EnumerateFileSystemInfos().Where(e => e.LinkTarget == null))
            {
                if (entry is FileInfo file)
                    files.Add(new Copy(file, Path.Combine(to, file.Name)));
                else if (!isTop || !without.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                    Add((DirectoryInfo)entry, Path.Combine(to, entry.Name), isTop: false);
            }
        }
    }

    private static long Size(IEnumerable<Copy> files) => files.Sum(f => f.Source.Length);

    private static DateTime LastChange(string world) => new DirectoryInfo(world).EnumerateFiles().Select(f => f.LastWriteTimeUtc).DefaultIfEmpty().Max();

    private long FreeSpace() => PerformanceService.Drive(_config.FullDataDirectory)?.AvailableFreeSpace ?? long.MaxValue;

    private static string Gigabytes(long bytes) => $"{Math.Max(0.1, bytes / (double)(1L << 30)):0.0} GB";

    // The status is sent to the website while the copying changes it.
    private void Change(Action change)
    {
        lock (_gate)
            change();
    }

    private static T Payload<T>(OperationRequest request) where T : class =>
        request.Payload.Deserialize<T>(MachineProtocol.JsonOptions) ?? throw new GameOperationException("The request was empty.");

    public void Dispose()
    {
        lock (_gate)
            _copying?.Cancel();
    }

    private sealed record Copy(FileInfo Source, string Target);
}
