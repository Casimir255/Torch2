using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;

namespace IgniteWebUI.Services.Accounts;

/// <summary>What somebody needs before a machine does something for them, and what the history says about it.</summary>
/// <param name="Permissions">All of them are needed.</param>
/// <param name="Done">Such as "restarted the server". Null when nothing changes, so it isn't kept.</param>
public sealed record OperationRule(IReadOnlyList<string> Permissions, string? Done = null)
{
    public OperationRule(string permission, string? done = null) : this([permission], done) { }

    /// <summary>For an operation that changes something, but is only a part of one that is kept.</summary>
    public bool ChangesSomething { get; init; } = Done != null;
}

public static class OperationRules
{
    /// <summary>The rule of an operation. One that isn't known here needs an administrator, so nothing new is open by accident.</summary>
    public static OperationRule Of(string operation, string serverId, object? payload, GameDescriptor? game) => operation switch
    {
        MachineOperations.CreateServer => new(Permissions.CreateServers, $"created the server {(payload as CreateServerRequest)?.Configuration.Name}"),
        MachineOperations.DeleteServer => payload is DeleteServerRequest { DeleteBackups: true }
            ? new([Permissions.DeleteServer, Permissions.DeleteBackups], "deleted the server and its backups")
            : new(Permissions.DeleteServer, "deleted the server"),
        MachineOperations.StartServer => new(Permissions.StartStop, "started the server"),
        MachineOperations.OpenServer => new(Permissions.StartStop, "opened the server for setup"),
        MachineOperations.StopServer => new(Permissions.StartStop, "stopped the server"),
        MachineOperations.RestartServer => new(Permissions.StartStop, "restarted the server"),
        MachineOperations.KillServer => new(Permissions.ForceStop, "force stopped the server"),

        MachineOperations.GetSettings => new(Permissions.ChangeSettings),
        MachineOperations.SaveSettings => new(Permissions.ChangeSettings, "changed the server settings"),
        MachineOperations.InvokeFeature => OfFeature(payload as FeatureRequest, game),

        MachineOperations.GetWorlds => new(Permissions.ViewServer),
        MachineOperations.ChooseWorld => new(Permissions.ManageWorlds, $"chose the world {(payload as WorldChoice)?.World}"),
        MachineOperations.GetMods => new(Permissions.ViewServer),
        MachineOperations.SetMods => new(Permissions.ChooseMods, payload is ModSelection mods
            ? mods.ModListId != null ? $"gave {mods.World} the mods of {mods.ModListName}" : $"stopped using a mod list for {mods.World}"
            : "changed the mods"),
        MachineOperations.GetWorldSettings or MachineOperations.ExportWorldSettings => new(Permissions.ChangeWorldSettings),
        MachineOperations.ReadWorldSettingsFile => new(Permissions.ChangeWorldSettings),
        MachineOperations.SaveWorldSettings => new(Permissions.ChangeWorldSettings, $"changed the settings of the world {(payload as WorldSettingsChange)?.World}"),

        MachineOperations.GetPlayers => new(Permissions.ViewPlayers),

        MachineOperations.GetPlugins => new(Permissions.ViewServer),
        MachineOperations.SetPlugin => OfPlugin(payload as PluginChoice),
        MachineOperations.RemovePlugin => new(Permissions.ChoosePlugins, $"removed the plugin {(payload as PluginRequest)?.PluginId}"),
        MachineOperations.GetPluginSettings => new(Permissions.ChangePluginSettings),
        MachineOperations.SavePluginSettings => new(Permissions.ChangePluginSettings, $"changed the settings of the plugin {(payload as SavePluginSettings)?.PluginId}"),

        // MachineRegistry looks at the plugin's permissions too, and the plugin on the server knows what each page needs.
        MachineOperations.OpenPluginPage => new(Permissions.ViewServer),
        MachineOperations.RunPluginPageAction => new(Permissions.ViewServer, $"used a page of the plugin {(payload as PluginRequest)?.PluginId}"),
        MachineOperations.CallPlugin => new(Permissions.ViewServer) { ChangesSomething = true },

        MachineOperations.GetMachineSettings => new(Permissions.ManageMachines),
        MachineOperations.SaveMachineSettings => new(Permissions.ManageMachines, "changed the machine settings"),
        MachineOperations.GetAddOns => new(Permissions.ManageMachines),
        MachineOperations.InstallAddOn => new(Permissions.ManageMachines, $"installed the add-on {(payload as AddOnRequest)?.Id}"),
        MachineOperations.UninstallAddOn => new(Permissions.ManageMachines, $"removed the add-on {(payload as AddOnRequest)?.Id}"),

        MachineOperations.GetPerformance => new(serverId.Length > 0 ? Permissions.ViewServer : Permissions.ViewMachines),
        MachineOperations.GetLogFiles or MachineOperations.ReadLogFile => new(serverId.Length > 0 ? Permissions.ReadLogs : Permissions.ViewMachines),

        MachineOperations.GetBackups => new(Permissions.ViewServer),
        MachineOperations.CreateBackup => new(Permissions.MakeBackups, "started a backup"),
        MachineOperations.KeepBackup => new(Permissions.MakeBackups, payload is BackupRequest { Keep: false } ? "stopped keeping a backup forever" : "marked a backup to keep forever"),
        MachineOperations.RestoreBackup => new(Permissions.RestoreBackups, $"restored the backup {(payload as BackupRequest)?.BackupId}"),
        MachineOperations.OpenBackupAsWorld => new(Permissions.RestoreBackups, $"opened the backup {(payload as BackupRequest)?.BackupId} as a new world"),
        MachineOperations.DismissUndo => new(Permissions.RestoreBackups) { ChangesSomething = true },
        MachineOperations.DeleteBackup => new(Permissions.DeleteBackups, $"deleted the backup {(payload as BackupRequest)?.BackupId}"),
        MachineOperations.SaveBackupOptions => new(Permissions.DeleteBackups, "changed how backups are kept"),
        // Read in pieces. The first one is the download.
        MachineOperations.ReadBackup => new(Permissions.DownloadBackups),

        MachineOperations.ListFiles or MachineOperations.OpenFile or MachineOperations.ReadFile or MachineOperations.GetFileChanges => new(Permissions.ReadFiles),
        MachineOperations.SaveFile => new(Permissions.ChangeFiles, $"changed the file {(payload as FileChangeRequest)?.Path}"),
        MachineOperations.UploadFile => new(Permissions.ChangeFiles) { ChangesSomething = true },
        MachineOperations.PlaceFile => new(Permissions.ChangeFiles, $"uploaded the file {(payload as FileChangeRequest)?.Path}"),
        MachineOperations.RenameFile => new(Permissions.ChangeFiles, $"renamed the file {(payload as RenameFileRequest)?.Path} to {(payload as RenameFileRequest)?.NewName}"),
        MachineOperations.DeleteFile => new(Permissions.ChangeFiles, $"deleted the file {(payload as FileChangeRequest)?.Path}"),
        MachineOperations.CancelFile => new(Permissions.ChangeFiles, $"cancelled the waiting change of the file {(payload as FileRequest)?.Path}"),
        MachineOperations.UndoFile => new(Permissions.ChangeFiles, "undid a file change"),

        _ => new(Permissions.Administrator, $"used {operation}")
    };

    /// <summary>What an action of a game needs. A game can say it for its own actions, but not for the ones every game shares.</summary>
    public static string PermissionOf(string feature, string action, GameDescriptor? game) => (feature, action) switch
    {
        (WellKnownFeatures.Worlds, "list" or "custom") => Permissions.ViewServer,
        (WellKnownFeatures.Worlds, "create" or "delete") => Permissions.ManageWorlds,
        (WellKnownFeatures.Players, "kick") => Permissions.KickPlayers,
        (WellKnownFeatures.Players, "ban" or "unban") => Permissions.BanPlayers,
        (WellKnownFeatures.Players, "rank") => Permissions.ChangeRanks,
        (WellKnownFeatures.Console, _) => Permissions.RunCommands,
        _ when game?.Features.FirstOrDefault(f => f.Id == feature)?.Actions.FirstOrDefault(a => a.Id == action)?.Permission is { } named
            && Permissions.All.Any(p => p.Id == named && p.OnServers) => named,
        _ => Permissions.Administrator
    };

    private static OperationRule OfFeature(FeatureRequest? request, GameDescriptor? game)
    {
        if (request == null)
            return new(Permissions.Administrator, "used an unknown action");

        string? Input(string name) =>
            request.Args.ValueKind == JsonValueKind.Object && request.Args.TryGetProperty(name, out var value) ? value.ToString() : null;

        var permission = PermissionOf(request.Feature, request.Action, game);
        return new(permission, (request.Feature, request.Action) switch
        {
            (WellKnownFeatures.Worlds, "list" or "custom") => null,
            (WellKnownFeatures.Worlds, "create") => $"created the world {Input("worldname")}",
            (WellKnownFeatures.Worlds, "delete") => $"deleted the world {Input("worldname")}",
            (WellKnownFeatures.Players, "kick") => $"kicked the player {Input(PlayerInput.Player)}",
            (WellKnownFeatures.Players, "ban") => $"banned the player {Input(PlayerInput.Player)}",
            (WellKnownFeatures.Players, "unban") => $"unbanned the player {Input(PlayerInput.Player)}",
            (WellKnownFeatures.Players, "rank") => $"changed the rank of the player {Input(PlayerInput.Player)} to {Input(PlayerInput.Rank)}",
            (WellKnownFeatures.Console, _) => $"ran the command {Input("text")}",
            _ => $"used {game?.Features.FirstOrDefault(f => f.Id == request.Feature)?.Actions.FirstOrDefault(a => a.Id == request.Action)?.Name ?? request.Action}"
        });
    }

    // A folder on the machine can hold any program, so it needs what adding a plugin to the website needs.
    private static OperationRule OfPlugin(PluginChoice? choice) => choice == null || choice.Folder.Length > 0
        ? new([Permissions.ChoosePlugins, Permissions.ManagePlugins], $"set the plugin from the folder {choice?.Folder}")
        : new(Permissions.ChoosePlugins, $"set the plugin {choice.Name} {choice.Version}");
}
