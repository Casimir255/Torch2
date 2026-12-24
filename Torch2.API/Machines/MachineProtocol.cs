using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Torch2.API.Games;
using Torch2.API.Plugins;

namespace Torch2.API.Machines
{
    /// <summary>Names shared by the website's machine hub and the manager.</summary>
    public static class MachineProtocol
    {
        /// <summary>Raise this when a change means old managers can't work with a new website.</summary>
        public const int Version = 2;

        public const string HubPath = "/hubs/machine";
        public const string EnrollPath = "/api/machines/enroll";

        /// <summary>Where a machine downloads a plugin's package, signed in with its key.</summary>
        public static string PluginPath(string id, string version) => $"/api/machines/plugins/{id}/{version}";

        // Manager to website
        public const string Hello = "Hello";
        public const string ReportServers = "ReportServers";
        public const string ReportMachine = "ReportMachine";
        public const string ReportEvents = "ReportEvents";
        public const string CompleteOperation = "CompleteOperation";

        // Website to manager
        public const string Execute = "Execute";

        /// <summary>Applies the serializer settings that both ends must share.</summary>
        public static JsonSerializerOptions Configure(JsonSerializerOptions options)
        {
            options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.PropertyNameCaseInsensitive = true;
            options.Converters.Add(new JsonStringEnumConverter());
            return options;
        }

        public static readonly JsonSerializerOptions JsonOptions = Configure(new JsonSerializerOptions());
    }

    public static class MachineOperations
    {
        public const string CreateServer = "server.create";
        public const string DeleteServer = "server.delete";
        public const string StartServer = "server.start";
        public const string OpenServer = "server.open";
        public const string StopServer = "server.stop";
        public const string RestartServer = "server.restart";
        public const string KillServer = "server.kill";
        public const string GetSettings = "server.settings.get";
        public const string SaveSettings = "server.settings.save";
        public const string InvokeFeature = "server.feature";
        /// <summary>Answers with the names of the server's worlds.</summary>
        public const string GetWorlds = "server.worlds.get";

        /// <summary>Takes a <see cref="WorldChoice"/>, the world that loads when the server starts.</summary>
        public const string ChooseWorld = "server.world.choose";
        public const string GetMods = "server.mods.get";
        public const string SetMods = "server.mods.set";

        /// <summary>Takes a <see cref="WorldSettingsRequest"/> and answers with <see cref="WorldSettings"/>.</summary>
        public const string GetWorldSettings = "server.world.settings.get";

        /// <summary>Takes a <see cref="WorldSettingsChange"/>.</summary>
        public const string SaveWorldSettings = "server.world.settings.save";

        /// <summary>Takes a <see cref="WorldSettingsRequest"/> and answers with a <see cref="WorldSettingsFile"/>.</summary>
        public const string ExportWorldSettings = "server.world.settings.export";

        /// <summary>Takes a <see cref="WorldSettingsFile"/> and answers with the <see cref="WorldSettings"/> in it. Saves nothing.</summary>
        public const string ReadWorldSettingsFile = "server.world.settings.read";

        /// <summary>Answered with a <see cref="PlayerList"/>. The manager asks the server's process with the same name.</summary>
        public const string GetPlayers = "server.players.get";

        public const string GetPlugins = "plugins.get";

        /// <summary>Takes a <see cref="PluginChoice"/>. Adds the plugin to the server, or changes how it is used.</summary>
        public const string SetPlugin = "plugins.set";
        public const string RemovePlugin = "plugins.remove";
        public const string GetPluginSettings = "plugins.settings.get";
        public const string SavePluginSettings = "plugins.settings.save";

        /// <summary>These are answered by the plugin itself, so its server has to be on.</summary>
        public const string OpenPluginPage = PluginRequests.OpenPage;
        public const string RunPluginPageAction = PluginRequests.RunPageAction;
        public const string CallPlugin = PluginRequests.Call;

        /// <summary>Answered with the <see cref="MachineSettings"/> of the machine itself.</summary>
        public const string GetMachineSettings = "machine.settings.get";

        /// <summary>Takes <see cref="MachineSettings"/> and answers with what they are now.</summary>
        public const string SaveMachineSettings = "machine.settings.save";

        /// <summary>Takes a <see cref="PerformanceRequest"/>. Without a server it is about the whole machine.</summary>
        public const string GetPerformance = "performance.get";

        /// <summary>Answered with a list of <see cref="AddOnStatus"/> for all games of the machine.</summary>
        public const string GetAddOns = "addons.get";

        /// <summary>Takes an <see cref="AddOnRequest"/>. Also updates an add-on that is installed.</summary>
        public const string InstallAddOn = "addons.install";

        /// <summary>Takes an <see cref="AddOnRequest"/>.</summary>
        public const string UninstallAddOn = "addons.uninstall";

        /// <summary>Lists the log files of a server, or of the manager itself when no server is given.</summary>
        public const string GetLogFiles = "logs.get";

        /// <summary>Takes a <see cref="LogFileRequest"/> and returns a <see cref="FilePart"/>.</summary>
        public const string ReadLogFile = "logs.read";

        public const string GetBackups = "backups.get";
        public const string CreateBackup = "backups.create";
        public const string RestoreBackup = "backups.restore";
        public const string OpenBackupAsWorld = "backups.copy";
        public const string KeepBackup = "backups.keep";
        public const string DeleteBackup = "backups.delete";
        public const string SaveBackupOptions = "backups.options";

        /// <summary>Takes a <see cref="BackupPartRequest"/> and returns a <see cref="FilePart"/> of the backup's zip.</summary>
        public const string ReadBackup = "backups.read";
        public const string DismissUndo = "backups.dismiss";

        /// <summary>Takes a <see cref="FileRequest"/> and answers with a <see cref="FolderListing"/>.</summary>
        public const string ListFiles = "files.list";

        /// <summary>Takes a <see cref="FileRequest"/> and answers with a <see cref="FileText"/>.</summary>
        public const string OpenFile = "files.open";

        /// <summary>Takes a <see cref="FileRequest"/> and answers with a <see cref="FilePart"/>.</summary>
        public const string ReadFile = "files.read";

        /// <summary>Takes a <see cref="SaveFileRequest"/> and answers with a <see cref="SaveFileResult"/>.</summary>
        public const string SaveFile = "files.save";

        /// <summary>Takes an <see cref="UploadPart"/> and answers with the upload's id.</summary>
        public const string UploadFile = "files.upload";

        /// <summary>Takes a <see cref="PlaceFileRequest"/>.</summary>
        public const string PlaceFile = "files.place";

        /// <summary>Takes a <see cref="RenameFileRequest"/>.</summary>
        public const string RenameFile = "files.rename";

        /// <summary>Takes a <see cref="FileChangeRequest"/>.</summary>
        public const string DeleteFile = "files.delete";

        /// <summary>Takes a <see cref="FileRequest"/>. Forgets the version that waits for the next start.</summary>
        public const string CancelFile = "files.cancel";

        /// <summary>Answers with a list of <see cref="FileChange"/>, newest first.</summary>
        public const string GetFileChanges = "files.changes";

        /// <summary>Takes an <see cref="UndoFileRequest"/>.</summary>
        public const string UndoFile = "files.undo";
    }

    /// <summary>Events a server can send. The website ignores names it doesn't know.</summary>
    public static class ServerEvents
    {
        public const string Log = "log";
        public const string LogHistory = "log.history";
        public const string Chat = "chat";

        /// <summary>A list of <see cref="PluginReport"/>, sent when plugins were loaded or something about them changed.</summary>
        public const string Plugins = "plugins";

        /// <summary>A <see cref="BackupStatus"/>, sent whenever something about the backups changes.</summary>
        public const string Backups = "backups";

        /// <summary>A <see cref="Torch2.API.Plugins.PluginMessage"/> from a plugin to its own pages.</summary>
        public const string PluginMessage = "plugins.message";
        public const string Status = "status";
        public const string Worlds = "worlds";
        public const string WorldTemplates = "worlds.templates";
    }

    public class EnrollRequest
    {
        public string Code { get; set; } = "";
        public string MachineName { get; set; } = "";
    }

    public class EnrollResponse
    {
        public string MachineId { get; set; } = "";
        public string Key { get; set; } = "";
    }

    public class MachineInfo
    {
        public int ProtocolVersion { get; set; } = MachineProtocol.Version;
        public string MachineName { get; set; } = "";
        public string OperatingSystem { get; set; } = "";
        public string ManagerVersion { get; set; } = "";

        /// <summary>See <see cref="MachineReport.LowDiskFree"/>.</summary>
        public long? LowDiskFree { get; set; }

        public List<GameDescriptor> Games { get; set; } = new();
        public List<ServerSnapshot> Servers { get; set; } = new();
    }

    public enum ServerState
    {
        Stopped,
        Installing,
        Starting,

        /// <summary>The server is open for setup, but the game isn't started.</summary>
        Ready,
        Running,
        Stopping,

        /// <summary>The process ended when it shouldn't have.</summary>
        Crashed,

        /// <summary>The last attempt to install or start didn't work.</summary>
        Failed
    }

    public class ServerSnapshot
    {
        public string Id { get; set; } = "";
        public string GameId { get; set; } = "";
        public string Name { get; set; } = "";
        public ServerState State { get; set; }
        public DateTime StateSince { get; set; }

        /// <summary>What the server is busy with, or why it failed.</summary>
        public string? Message { get; set; }

        public int? Port { get; set; }

        /// <summary>The world the server is set to run, or null when its game has no worlds.</summary>
        public string? World { get; set; }

        public bool AutoStart { get; set; }
        public bool RestartOnCrash { get; set; }
        public List<PluginChoice> Plugins { get; set; } = new();
    }

    public class ServerEvent
    {
        public string ServerId { get; set; } = "";
        public string Name { get; set; } = "";
        public JsonElement Payload { get; set; }
    }

    public class OperationRequest
    {
        public string Id { get; set; } = "";
        public string Operation { get; set; } = "";
        public string ServerId { get; set; } = "";
        public JsonElement Payload { get; set; }
    }

    public class OperationResult
    {
        public string Id { get; set; } = "";
        public bool Success { get; set; }

        /// <summary>Text for the user: the answer when it worked, or the reason when it didn't.</summary>
        public string? Message { get; set; }

        public JsonElement? Data { get; set; }

        public static OperationResult Ok(string? message = null) => new() { Success = true, Message = message };

        public static OperationResult Ok<T>(T data) =>
            new() { Success = true, Data = JsonSerializer.SerializeToElement(data, MachineProtocol.JsonOptions) };

        public static OperationResult Fail(string message) => new() { Success = false, Message = message };
    }

    public class CreateServerRequest
    {
        public string GameId { get; set; } = "";
        public ServerConfiguration Configuration { get; set; } = new();
    }

    /// <summary>When the manager restarts a server by itself. Without an interval and times it never does.</summary>
    public class RestartSchedule
    {
        /// <summary>Minutes from the server's start to its restart, or 0.</summary>
        public int EveryMinutes { get; set; }

        /// <summary>Times of the day like "04:00", in the machine's own time zone.</summary>
        public List<string> Times { get; set; } = new();

        /// <summary>How long before a restart the players are told.</summary>
        public int WarnMinutes { get; set; } = 10;
    }

    public class ServerConfiguration
    {
        public string Name { get; set; } = "";
        public bool AutoStart { get; set; }
        public bool RestartOnCrash { get; set; } = true;
        public RestartSchedule Restarts { get; set; } = new();

        /// <summary>For the people who manage the server. Players don't see it.</summary>
        public string Notes { get; set; } = "";

        public Dictionary<string, JsonElement> Settings { get; set; } = new();

        /// <summary>Secrets that have a value. Their values are never sent to the website.</summary>
        public List<string> SavedSecrets { get; set; } = new();

        /// <summary>The choices of fields whose choices differ per server, such as its worlds. By field key.</summary>
        public Dictionary<string, List<string>> Options { get; set; } = new();
    }

    public class WorldChoice
    {
        public string World { get; set; } = "";
    }

    public class FeatureRequest
    {
        public string Feature { get; set; } = "";
        public string Action { get; set; } = "";
        public JsonElement Args { get; set; }

        /// <summary>Who asked for it. The website fills this in.</summary>
        public string? User { get; set; }
    }
}
