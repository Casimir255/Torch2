using Torch2.API.Attributes;
using Torch2.API.Utils;
using YamlDotNet.Serialization;

namespace Torch2.Manager.Configs;

public class ManagerConfig : ConfigBase<ManagerConfig>
{
    private const string NameVariable = "TORCH2_MANAGER_NAME";

    [EnvVar(NameVariable)]
    [YamlMember(Description = "Name this machine shows on the website. Empty uses the computer's name")]
    public string MachineName { get; set; } = "";

    [EnvVar("TORCH2_MANAGER_DATA")]
    [YamlMember(Description = "Folder for servers, game files and SteamCMD")]
    public string DataDirectory { get; set; } = "Data";

    [YamlMember(Description = "Path to Torch2.SE1.exe, which runs Space Engineers servers")]
    public string SE1HostPath { get; set => field = OldNames.ServerProgram(value); } = "Hosts/SE1/Torch2.SE1.exe";

    [YamlMember(Description = "Seconds a server gets to shut down before it is ended. 0 means no limit. Careful: a server that gets stuck while stopping then never closes by itself, and neither does the manager that waits for it")]
    public int StopTimeoutSeconds { get; set; } = 120;

    [YamlIgnore]
    public TimeSpan StopTimeout => StopTimeoutSeconds == 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(StopTimeoutSeconds);

    [YamlMember(Description = "Stop the servers when the manager exits. When false they keep running, and the manager picks them up again when it starts")]
    public bool StopServersOnExit { get; set; } = true;

    [YamlMember(Description = "Warn on the website when less than this many gigabytes are free on the drive with the servers. 0 never warns")]
    public int LowDiskGigabytes { get; set; } = 10;

    [YamlMember(Description = "Other programs the website may run on this machine. They can only be added here, never from the website")]
    public List<AppDefinition> Apps { get; set; } = [];

    /// <summary>
    /// Where the manager keeps its settings, its key and its data. A container sets it to a folder that outlives the
    /// container. Otherwise it is the manager's own folder.
    /// </summary>
    public static string Home => OldNames.GetVariable("TORCH2_MANAGER_HOME") is { Length: > 0 } home
        ? Path.GetFullPath(home)
        : AppContext.BaseDirectory;

    /// <summary>The name the website shows.</summary>
    [YamlIgnore]
    public string DisplayName => MachineName.Length > 0 ? MachineName : Environment.MachineName;

    /// <summary>An environment variable wins over the settings file, so changing the name there would do nothing.</summary>
    public static bool IsNameFixed => OldNames.GetVariable(NameVariable) != null;

    [YamlIgnore]
    public string FullDataDirectory => Path.GetFullPath(DataDirectory, Home);

    /// <summary>Finds a program. Relative paths start at the manager's own folder, wherever it is started from.</summary>
    public static string Resolve(string path) => Path.GetFullPath(path, AppContext.BaseDirectory);
}

/// <summary>A program that isn't a supported game but should be managed the same way.</summary>
public class AppDefinition
{
    [YamlMember(Description = "Short identifier, for example se2-community")]
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public string Executable { get; set; } = "";

    [YamlMember(Description = "{port}, {data} and {name} are replaced with the server's own values")]
    public List<string> Arguments { get; set; } = [];

    [YamlMember(Description = "Empty uses the server's own data folder")]
    public string WorkingDirectory { get; set; } = "";

    [YamlMember(Description = "Console command that shuts the program down. Without one it is ended")]
    public string StopCommand { get; set; } = "";
}
