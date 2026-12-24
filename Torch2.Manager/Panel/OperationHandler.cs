using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Imports;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Manager.AddOns;
using Torch2.Manager.Backups;
using Torch2.Manager.Configs;
using Torch2.Manager.Files;
using Torch2.Manager.Imports;
using Torch2.Manager.Performance;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Panel;

/// <summary>
/// Carries out what the website asks for. Starting and stopping can take minutes, so those only begin here and
/// their outcome shows in the server's state.
/// </summary>
public class OperationHandler(
    ServerSupervisor supervisor, ServerStore store, BackupService backups, ServerFiles files, PerformanceService performance,
    MachineSettingsService machine, AddOnService addOns, ImportService imports, ILogger<OperationHandler> logger)
{
    public async Task<OperationResult> HandleAsync(OperationRequest request, CancellationToken ct)
    {
        OperationResult result;
        try
        {
            result = await ExecuteAsync(request, ct);
        }
        catch (GameOperationException ex)
        {
            result = OperationResult.Fail(ex.Message);
        }
        catch (OperationCanceledException)
        {
            result = OperationResult.Fail("The server took too long to answer.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "{Operation} failed", request.Operation);
            result = OperationResult.Fail("Something went wrong on the machine. Its log has the details.");
        }

        result.Id = request.Id;
        return result;
    }

    private async Task<OperationResult> ExecuteAsync(OperationRequest request, CancellationToken ct)
    {
        switch (request.Operation)
        {
            case MachineOperations.CreateServer:
                var created = await supervisor.CreateAsync(Payload<CreateServerRequest>(request));
                return OperationResult.Ok(created.Snapshot());

            case MachineOperations.DeleteServer:
                await backups.DeleteServerAsync(request.ServerId,
                    request.Payload.ValueKind == JsonValueKind.Object && Payload<DeleteServerRequest>(request).DeleteBackups);
                return OperationResult.Ok();

            case MachineOperations.GetSettings:
                return OperationResult.Ok(supervisor.GetConfiguration(request.ServerId));

            case MachineOperations.SaveSettings:
                await supervisor.SaveConfigurationAsync(request.ServerId, Payload<ServerConfiguration>(request));
                return SavedSettings(request.ServerId);

            case MachineOperations.InvokeFeature:
                return OperationResult.Ok(await supervisor.InvokeFeatureAsync(request.ServerId, Payload<FeatureRequest>(request), ct));

            case MachineOperations.GetWorlds:
                return OperationResult.Ok(supervisor.GetWorlds(request.ServerId));

            case MachineOperations.ChooseWorld:
                await supervisor.ChooseWorldAsync(request.ServerId, Payload<WorldChoice>(request).World);
                return SavedSettings(request.ServerId);

            case MachineOperations.GetMods:
                return OperationResult.Ok(supervisor.GetMods(request.ServerId));

            case MachineOperations.SetMods:
                await supervisor.SetModsAsync(request.ServerId, Payload<ModSelection>(request));
                return OperationResult.Ok();

            case MachineOperations.GetWorldSettings:
                return OperationResult.Ok(await supervisor.GetWorldSettingsAsync(request.ServerId, Payload<WorldSettingsRequest>(request).World, ct));

            case MachineOperations.ExportWorldSettings:
                return OperationResult.Ok(await supervisor.ExportWorldSettingsAsync(request.ServerId, Payload<WorldSettingsRequest>(request).World, ct));

            case MachineOperations.ReadWorldSettingsFile:
                return OperationResult.Ok(await supervisor.ReadWorldSettingsFileAsync(request.ServerId, Payload<WorldSettingsFile>(request), ct));

            case MachineOperations.SaveWorldSettings:
                var change = Payload<WorldSettingsChange>(request);
                await supervisor.SaveWorldSettingsAsync(request.ServerId, change, ct);
                return OperationResult.Ok(
                    supervisor.Get(request.ServerId) is { IsActive: true, State: not ServerState.Ready } running
                    && change.World.Equals(running.CurrentWorld, StringComparison.OrdinalIgnoreCase)
                        ? "Saved. Restart the server to use the new settings."
                        : "Saved.");

            case MachineOperations.GetPlayers:
                return OperationResult.Ok(await supervisor.GetPlayersAsync(request.ServerId, ct));

            case MachineOperations.GetPlugins:
                return OperationResult.Ok(supervisor.GetPlugins(request.ServerId));

            case MachineOperations.SetPlugin:
                await supervisor.SetPluginAsync(request.ServerId, Payload<PluginChoice>(request), ct);
                return OperationResult.Ok();

            case MachineOperations.RemovePlugin:
                await supervisor.RemovePluginAsync(request.ServerId, Payload<PluginRequest>(request).PluginId);
                return OperationResult.Ok();

            case MachineOperations.GetPluginSettings:
                return OperationResult.Ok(supervisor.GetPluginSettings(request.ServerId, Payload<PluginRequest>(request).PluginId));

            case MachineOperations.SavePluginSettings:
                await supervisor.SavePluginSettingsAsync(request.ServerId, Payload<SavePluginSettings>(request), ct);
                return OperationResult.Ok();

            case MachineOperations.OpenPluginPage or MachineOperations.RunPluginPageAction or MachineOperations.CallPlugin:
                return OperationResult.Ok(await supervisor.AskPluginAsync(request.ServerId, request.Operation, request.Payload, ct));

            case MachineOperations.StartServer:
                return Begin(request, server => server.StartAsync(LaunchMode.Normal),
                    server => server.IsActive && server.State != ServerState.Ready ? "The server is already on." : null);

            case MachineOperations.OpenServer:
                return Begin(request, server => server.StartAsync(LaunchMode.Setup), server =>
                    !server.Game.Descriptor.SupportsSetupMode ? "This game can't be opened without starting it."
                    : server.IsActive ? "The server is already on."
                    : null);

            case MachineOperations.StopServer:
                return Begin(request, server => server.StopAsync());

            case MachineOperations.RestartServer:
                return Begin(request, server => server.RestartAsync());

            case MachineOperations.KillServer:
                supervisor.Get(request.ServerId).Kill();
                return OperationResult.Ok();

            case MachineOperations.GetMachineSettings:
                return OperationResult.Ok(machine.Get());

            case MachineOperations.SaveMachineSettings:
                machine.Save(Payload<MachineSettings>(request));
                return OperationResult.Ok(machine.Get());

            case MachineOperations.GetPerformance:
                return OperationResult.Ok(performance.Report(request.ServerId, Payload<PerformanceRequest>(request)));

            case MachineOperations.GetAddOns:
                return OperationResult.Ok(await addOns.GetAsync(ct));

            case MachineOperations.InstallAddOn:
                await addOns.InstallAsync(Payload<AddOnRequest>(request), ct);
                return OperationResult.Ok();

            case MachineOperations.UninstallAddOn:
                await addOns.UninstallAsync(Payload<AddOnRequest>(request), ct);
                return OperationResult.Ok();

            case MachineOperations.GetLogFiles:
                return OperationResult.Ok(LogFolder.List(LogDirectory(request.ServerId)));

            case MachineOperations.ReadLogFile:
                var wanted = Payload<LogFileRequest>(request);
                return LogFolder.Read(LogDirectory(request.ServerId), wanted.Name, wanted.Offset) is { } part
                    ? OperationResult.Ok(part)
                    : OperationResult.Fail("That log file no longer exists.");

            case MachineOperations.GetBackups:
                return OperationResult.Ok(backups.GetStatus(request.ServerId));

            case MachineOperations.CreateBackup:
                backups.BeginCreate(request.ServerId);
                return OperationResult.Ok();

            case MachineOperations.RestoreBackup:
                var restore = Payload<BackupRequest>(request);
                backups.BeginRestore(request.ServerId, restore.BackupId, restore.WithSettings, restore.WithServerFiles);
                return OperationResult.Ok();

            case MachineOperations.OpenBackupAsWorld:
                return OperationResult.Ok(await backups.OpenAsWorldAsync(request.ServerId, Payload<BackupRequest>(request).BackupId, ct));

            case MachineOperations.KeepBackup:
                var keep = Payload<BackupRequest>(request);
                backups.Keep(request.ServerId, keep.BackupId, keep.Keep);
                return OperationResult.Ok();

            case MachineOperations.DeleteBackup:
                backups.Delete(request.ServerId, Payload<BackupRequest>(request).BackupId);
                return OperationResult.Ok();

            case MachineOperations.ReadBackup:
                var piece = Payload<BackupPartRequest>(request);
                return OperationResult.Ok(backups.Read(request.ServerId, piece.BackupId, piece.Offset));

            case MachineOperations.SaveBackupOptions:
                backups.SaveOptions(request.ServerId, Payload<BackupOptions>(request));
                return OperationResult.Ok();

            case MachineOperations.DismissUndo:
                backups.DismissUndo(request.ServerId);
                return OperationResult.Ok();

            case MachineOperations.ListFiles:
                return OperationResult.Ok(files.List(supervisor.Get(request.ServerId), Payload<FileRequest>(request).Path));

            case MachineOperations.OpenFile:
                return OperationResult.Ok(files.Open(supervisor.Get(request.ServerId), Payload<FileRequest>(request).Path));

            case MachineOperations.ReadFile:
                var read = Payload<FileRequest>(request);
                return OperationResult.Ok(files.Read(supervisor.Get(request.ServerId), read.Path, read.Offset));

            case MachineOperations.SaveFile:
                return OperationResult.Ok(files.Save(supervisor.Get(request.ServerId), Payload<SaveFileRequest>(request)));

            case MachineOperations.UploadFile:
                return OperationResult.Ok(message: files.Upload(supervisor.Get(request.ServerId), Payload<UploadPart>(request)));

            case MachineOperations.PlaceFile:
                files.PlaceUpload(supervisor.Get(request.ServerId), Payload<PlaceFileRequest>(request));
                return OperationResult.Ok();

            case MachineOperations.RenameFile:
                files.Rename(supervisor.Get(request.ServerId), Payload<RenameFileRequest>(request));
                return OperationResult.Ok();

            case MachineOperations.DeleteFile:
                files.Delete(supervisor.Get(request.ServerId), Payload<FileChangeRequest>(request));
                return OperationResult.Ok();

            case MachineOperations.CancelFile:
                files.Cancel(supervisor.Get(request.ServerId), Payload<FileRequest>(request).Path);
                return OperationResult.Ok();

            case MachineOperations.GetFileChanges:
                return OperationResult.Ok(files.GetChanges(supervisor.Get(request.ServerId)));

            case MachineOperations.UndoFile:
                files.Undo(supervisor.Get(request.ServerId), Payload<UndoFileRequest>(request));
                return OperationResult.Ok();

            case var import when import.StartsWith(ImportOperations.Prefix, StringComparison.Ordinal):
                return await imports.HandleAsync(request, ct);

            default:
                return OperationResult.Fail("This machine's manager is too old for that. Update it and try again.");
        }
    }

    private OperationResult SavedSettings(string serverId) => OperationResult.Ok(supervisor.Get(serverId) is { IsActive: true, State: not ServerState.Ready }
        ? "Saved. Restart the server to use the new settings."
        : "Saved.");

    private string LogDirectory(string serverId) =>
        Path.Combine(serverId.Length == 0 ? ManagerConfig.Home : store.DataDirectory(supervisor.Get(serverId).Definition.Id), "Logs");

    private OperationResult Begin(OperationRequest request, Func<ManagedServer, Task> work, Func<ManagedServer, string?>? refuse = null)
    {
        var server = supervisor.Get(request.ServerId);
        if (refuse?.Invoke(server) is { } reason)
            return OperationResult.Fail(reason);

        _ = Task.Run(async () =>
        {
            try
            {
                await work(server);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "{Operation} failed for {Server}", request.Operation, server.Definition.Name);
            }
        });
        return OperationResult.Ok();
    }

    private static T Payload<T>(OperationRequest request) where T : class =>
        request.Payload.Deserialize<T>(MachineProtocol.JsonOptions) ?? throw new GameOperationException("The request was empty.");
}
