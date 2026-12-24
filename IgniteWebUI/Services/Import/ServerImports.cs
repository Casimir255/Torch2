using System.Collections.Concurrent;
using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Imports;
using IgniteAPI.Machines;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.Plugins;

namespace IgniteWebUI.Services.Import;

/// <summary>An import that somebody started, as the website knows it.</summary>
public sealed class ImportRun(string name)
{
    public string Name { get; } = name;
    public bool IsRunning { get; internal set; } = true;

    /// <summary>What is happening, such as "Copying the world Mars".</summary>
    public string Step { get; internal set; } = "Starting";
    public long Copied { get; internal set; }
    public long Total { get; internal set; }
    public bool CanCancel { get; internal set; }

    /// <summary>Why there is no new server.</summary>
    public string? Problem { get; internal set; }
    public string ServerId { get; internal set; } = "";

    /// <summary>What somebody should know or do afterwards.</summary>
    public IReadOnlyList<string> Notes { get; internal set; } = [];

    internal void AddNote(string note) => Notes = [.. Notes, note];
}

/// <summary>
/// Imports servers from other programs. The machine copies the files. The plugins go through the website's library,
/// because servers get theirs from there. It goes on when the person closes the page.
/// </summary>
public sealed class ServerImports(MachineRegistry machines, InstanceManager servers, PluginLibrary library, ServerPluginService serverPlugins, AccessService access, HistoryService history, ILogger<ServerImports> logger)
{
    public static readonly IReadOnlyList<string> Needs = [Permissions.CreateServers, Permissions.ManagePlugins];

    // For the machine's own restart of the connection. A manager that was started again has forgotten the import.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, ImportRun> _runs = new();

    /// <summary>How often the machine is asked.</summary>
    internal TimeSpan Pause { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Raised on any thread when an import went on.</summary>
    public event Action? Changed;

    /// <summary>What an operation of an import needs, and what the history says about it.</summary>
    public static OperationRule Rule(string operation, object? payload) => new(Needs, operation switch
    {
        ImportOperations.Start when payload is StartImportRequest start => $"started importing the server {start.Name} from {start.Folder}",
        ImportOperations.Cancel => "cancelled an import",
        _ => null
    });

    /// <summary>The import of a machine that runs now, or null.</summary>
    public ImportRun? Running(string machineId) => _runs.GetValueOrDefault(machineId) is { IsRunning: true } run ? run : null;

    public async Task<(ImportLook? Look, string? Problem)> LookAsync(Caller caller, string machineId, ImportRequest request)
    {
        var result = await machines.ExecuteAsync(caller, machineId, ImportOperations.Look, payload: request);
        var look = result.Success ? result.Data?.Deserialize<ImportLook>(MachineProtocol.JsonOptions) : null;
        return (look, look == null ? result.Message ?? "The machine sent no answer." : null);
    }

    /// <summary>Starts an import. Returns why it didn't start, or the run.</summary>
    public async Task<(ImportRun? Run, string? Problem)> StartAsync(Caller caller, string machineId, StartImportRequest request, ImportPreview preview, IReadOnlyList<ImportPlugin> plugins)
    {
        var run = new ImportRun(request.Name);
        var result = await machines.ExecuteAsync(caller, machineId, ImportOperations.Start, payload: request);
        if (!result.Success || result.Data?.Deserialize<ImportStatus>(MachineProtocol.JsonOptions) is not { } status)
            return (null, result.Message ?? "The machine sent no answer.");

        run.CanCancel = true;
        Show(run, status);
        _runs[machineId] = run;
        _ = Task.Run(() => RunAsync(caller, machineId, request, preview, plugins, run, status.Id));
        return (run, null);
    }

    public Task CancelAsync(Caller caller, string machineId) => machines.ExecuteAsync(caller, machineId, ImportOperations.Cancel);

    private async Task RunAsync(Caller caller, string machineId, StartImportRequest request, ImportPreview preview, IReadOnlyList<ImportPlugin> plugins, ImportRun run, string id)
    {
        try
        {
            var status = await FollowAsync(caller, machineId, run, id);
            run.CanCancel = false;
            if (status.Problem != null)
            {
                run.Problem = status.Problem;
                return;
            }

            (run.ServerId, run.Notes) = (status.ServerId, status.Notes);
            if (plugins.Count > 0)
                await AddPluginsAsync(caller, machineId, request, preview, plugins, run);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The import of {Name} failed", request.Name);
            if (run.ServerId.Length > 0)
                run.AddNote("Something went wrong while the plugins were added. Look at the server's Plugins page.");
            else
                run.Problem = "Something went wrong. The website's log has the details.";
        }
        finally
        {
            run.IsRunning = false;
            Changed?.Invoke();
        }
    }

    private async Task<ImportStatus> FollowAsync(Caller caller, string machineId, ImportRun run, string id)
    {
        var lastAnswer = DateTime.UtcNow;
        while (true)
        {
            await Task.Delay(Pause);
            var result = await machines.ExecuteAsync(caller, machineId, ImportOperations.GetStatus);
            if (result.Success)
            {
                lastAnswer = DateTime.UtcNow;
                if (result.Data?.Deserialize<ImportStatus>(MachineProtocol.JsonOptions) is not { } status || status.Id != id)
                    return new ImportStatus { Problem = "The manager on the machine was started again, so the import stopped. Nothing of it was kept. Try again." };
                Show(run, status);
                if (!status.IsRunning)
                    return status;
            }
            else if (DateTime.UtcNow - lastAnswer > Patience)
            {
                return new ImportStatus { Problem = $"The machine doesn't answer any more: {result.Message} It may still finish the copy. The server shows up here then, without its plugins." };
            }
        }
    }

    private void Show(ImportRun run, ImportStatus status)
    {
        (run.Copied, run.Total) = (status.Copied, status.Total);
        if (status.Step.Length > 0)
            run.Step = $"Copying {status.Step}";
        Changed?.Invoke();
    }

    private void Show(ImportRun run, string step)
    {
        run.Step = step;
        Changed?.Invoke();
    }

    private async Task AddPluginsAsync(Caller caller, string machineId, StartImportRequest request, ImportPreview preview, IReadOnlyList<ImportPlugin> plugins, ImportRun run)
    {
        // All of them first, because some need others.
        var stored = new List<StoredPlugin>();
        foreach (var plugin in plugins)
        {
            Show(run, $"Adding the plugin {plugin.Name}");
            try
            {
                stored.Add(library.Find(plugin.Id, plugin.Version) ?? await FetchAsync(caller, machineId, request, plugin));
            }
            catch (GameOperationException ex)
            {
                run.AddNote($"The plugin {plugin.Name} wasn't added: {ex.Message}");
            }
        }

        if (stored.Count == 0)
            return;
        if (await PrepareAddOnAsync(caller, machineId, preview, run) is { } missing)
        {
            run.AddNote($"{missing} Then choose the plugins on the server's Plugins page. They are in the library already.");
            return;
        }

        Show(run, "Giving the server its plugins");
        if (await FindServerAsync(run.ServerId) is not { } server)
        {
            run.AddNote("The server didn't show up in time, so it has no plugins yet. Choose them on its Plugins page. They are in the library already.");
            return;
        }

        foreach (var plugin in stored)
        {
            var used = await serverPlugins.UseAsync(caller, server, plugin, required: false, autoUpdate: false);
            if (!used.Success)
                run.AddNote($"The server doesn't use the plugin {plugin.Name} yet: {used.Message}");
        }
    }

    private async Task<StoredPlugin> FetchAsync(Caller caller, string machineId, StartImportRequest request, ImportPlugin plugin)
    {
        async Task<FilePart?> ReadAsync(long offset)
        {
            var result = await machines.ExecuteAsync(caller, machineId, ImportOperations.ReadPlugin, payload:
                new ImportPluginRequest { Importer = request.Importer, Folder = request.Folder, PluginId = plugin.Id, Offset = offset });
            return result.Success ? result.Data?.Deserialize<FilePart>(MachineProtocol.JsonOptions) : throw new GameOperationException(result.Message ?? "The machine sent no answer.");
        }

        var file = Path.GetTempFileName();
        try
        {
            await using var stream = new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
            if (!await FileDownloads.CopyAsync(await ReadAsync(0), ReadAsync, stream, CancellationToken.None))
                throw new GameOperationException("The machine didn't send all of it.");
            stream.Position = 0;
            var added = await library.AddAsync(stream);
            await history.AddAsync(caller, $"added the plugin {added.Name} {added.Version} to the website");
            return added;
        }
        catch (InvalidDataException)
        {
            throw new GameOperationException("The file is damaged.");
        }
    }

    /// <summary>Installs what the plugins need on the machine. Returns what somebody has to do instead, or null.</summary>
    private async Task<string?> PrepareAddOnAsync(Caller caller, string machineId, ImportPreview preview, ImportRun run)
    {
        if (preview.AddOn.Length == 0 || !access.Can(caller, Permissions.ManageMachines))
            return null; // The machine says so itself when the add-on is missing.

        var result = await machines.ExecuteAsync(caller, machineId, MachineOperations.GetAddOns);
        var addOn = (result.Success ? result.Data?.Deserialize<List<AddOnStatus>>(MachineProtocol.JsonOptions) : null)
            ?.FirstOrDefault(a => a.GameId == preview.GameId && a.Id == preview.AddOn);
        if (addOn is not { InstalledVersion: null })
            return null;

        Show(run, $"Installing the add-on {addOn.Name}");
        var installed = await machines.ExecuteAsync(caller, machineId, MachineOperations.InstallAddOn, payload: new AddOnRequest { GameId = addOn.GameId, Id = addOn.Id });
        return installed.Success ? null : $"The add-on {addOn.Name} couldn't be installed: {installed.Message} Install it on the Machines page.";
    }

    // The machine tells about new servers in a message of its own.
    private async Task<TorchInstance?> FindServerAsync(string id)
    {
        for (var tries = 0; tries < 100; tries++)
        {
            if (servers.GetInstanceByID(id) is { } server)
                return server;
            await Task.Delay(100);
        }

        return null;
    }
}
