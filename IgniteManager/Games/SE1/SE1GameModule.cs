using IgniteAPI.Games;
using IgniteAPI.Links;
using IgniteManager.Configs;
using IgniteManager.Servers;
using IgniteManager.Steam;

namespace IgniteManager.Games.SE1;

/// <summary>Space Engineers. Each server is an IgniteSE1 process, which loads the game and talks back over the link.</summary>
public class SE1GameModule : IGameModule
{
    private const int DedicatedServerAppId = 298740;
    private const string Port = "port";
    private const string Branch = "branch";
    private const string BranchPassword = "branchPassword";
    private const string UpdateOnStart = "updateOnStart";

    private readonly ManagerConfig _config;
    private readonly SteamCmd _steam;
    private readonly InstallUsage _installs;

    public GameDescriptor Descriptor { get; }
    public IReadOnlyList<IGameFeature> Features { get; }

    public SE1GameModule(ManagerConfig config, SteamCmd steam, InstallUsage installs)
    {
        _config = config;
        _steam = steam;
        _installs = installs;
        Features = SE1Features.Create();

        var reason = !OperatingSystem.IsWindows() ? "Space Engineers servers only run on Windows."
            : !File.Exists(HostPath) ? $"IgniteSE1.exe wasn't found at {HostPath}. Set sE1HostPath in the manager's settings file."
            : null;

        Descriptor = new GameDescriptor
        {
            Id = "se1",
            Name = "Space Engineers",
            Description = "Space Engineers dedicated server",
            IsAvailable = reason == null,
            UnavailableReason = reason,
            SupportsInstall = true,
            SupportsSetupMode = true,
            Settings =
            [
                new()
                {
                    Key = Port, Label = "Game port", Type = SettingType.Port, Required = true,
                    Default = SettingValues.ToElement(27016), Description = "The port players connect to"
                },
                new()
                {
                    Key = UpdateOnStart, Label = "Update the game when the server starts", Type = SettingType.Boolean,
                    Default = SettingValues.ToElement(true), Group = "Updates",
                    Description = "Skipped while another server is running from the same game files"
                },
                new()
                {
                    Key = Branch, Label = "Steam branch", Group = "Updates", Default = SettingValues.ToElement("public"),
                    Description = "Servers on the same branch share one copy of the game"
                },
                new() { Key = BranchPassword, Label = "Branch password", Type = SettingType.Secret, Group = "Updates" }
            ],
            Features = Features.Select(f => f.Descriptor).ToList()
        };
    }

    private string HostPath => ManagerConfig.Resolve(_config.SE1HostPath);

    public Task InstallAsync(ServerContext server, bool update, IProgress<string> progress, CancellationToken ct)
    {
        var folder = InstallFolder(server);
        return _installs.PrepareAsync(folder, server.Id, async usedByOthers =>
        {
            var installed = File.Exists(Path.Combine(folder, "DedicatedServer64", "SpaceEngineersDedicated.exe"));
            if (installed && (usedByOthers || !update || !server.Settings.GetBool(UpdateOnStart)))
                return;

            await _steam.InstallAsync(
                DedicatedServerAppId, folder, server.Settings.GetString(Branch), server.Settings.GetString(BranchPassword),
                progress, server.WriteLog, ct);
        }, ct);
    }

    public LaunchSpec CreateLaunch(ServerContext server, LaunchMode mode)
    {
        var installFolder = InstallFolder(server);
        return new LaunchSpec
        {
            FileName = HostPath,
            WorkingDirectory = Path.GetDirectoryName(HostPath)!,
            InstallDirectory = installFolder,
            UsesLink = true,
            Environment =
            {
                [LinkEnvironment.ServerId] = server.Id,
                [LinkEnvironment.ServerName] = server.Name,
                [LinkEnvironment.DataDirectory] = server.DataDirectory,
                [LinkEnvironment.GameDirectory] = installFolder,
                [LinkEnvironment.Port] = (server.Settings.GetInt(Port) ?? 27016).ToString(),
                [LinkEnvironment.StartGame] = mode == LaunchMode.Normal ? "1" : "0"
            }
        };
    }

    public async Task<bool> RequestStopAsync(ServerContext server, CancellationToken ct)
    {
        if (server.Link == null)
            return false;

        await server.Link.RequestAsync(LinkNames.Stop, null, ct);
        return true;
    }

    private string InstallFolder(ServerContext server)
    {
        var branch = server.Settings.GetString(Branch) ?? "public";
        if (branch.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) || branch.All(c => c == '.'))
            throw new GameOperationException("The Steam branch can only have letters, numbers, dashes, dots and underscores.");
        return Path.Combine(_config.FullDataDirectory, "Games", "se1", branch);
    }
}
