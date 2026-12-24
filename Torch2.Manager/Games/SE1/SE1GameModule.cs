using System.Text.Json;
using System.Text.RegularExpressions;
using Torch2.API.Games;
using Torch2.API.Links;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using Torch2.API.Plugins;
using Torch2.Manager.Configs;
using Torch2.Manager.Servers;
using Torch2.Manager.Steam;

namespace Torch2.Manager.Games.SE1;

/// <summary>Space Engineers. Each server is an Torch2.SE1 process, which loads the game and talks back over the link.</summary>
public class SE1GameModule : IGameModule, IGameSettings, IGameDataUpgrade, IGameMods, IWorldBackups, IPlayerMessages, IServerRequests, IWorldSettings, IServerFiles, IGameAddOns
{
    private const int DedicatedServerAppId = 298740;
    private const string World = "world";
    private const string WorldTemplate = "worldTemplate";
    private const string Port = "port";
    private const string Branch = "branch";
    private const string BranchPassword = "branchPassword";
    private const string UpdateOnStart = "updateOnStart";

    // The worlds the game offers on a server, by their folder in Content/CustomWorlds. Listed here because the first
    // server is created before the game is downloaded.
    private static readonly string[] WorldTemplates =
    [
        "Star System", "Earth Planet", "Mars Planet", "Moon Base", "Alien Planet", "Pertam Orbiter", "Empty World",
        "Asteroid Armory", "Crashed Red Ship", "Dead Drop Arena", "Green Station", "Lone Survivor", "Red Ship",
        "Red Ship 2", "Rival Platforms"
    ];

    private readonly ManagerConfig _config;
    private readonly MachineSteamCmd _steam;
    private readonly InstallUsage _installs;
    private readonly SE1ModStore _mods;
    private readonly SE1SettingDescriptions _worldSettings;

    public GameDescriptor Descriptor { get; }
    public IReadOnlyList<IGameFeature> Features { get; }

    public SE1GameModule(ManagerConfig config, MachineSteamCmd steam, InstallUsage installs, SE1ModStore mods)
    {
        _config = config;
        _steam = steam;
        _installs = installs;
        _mods = mods;
        _worldSettings = new SE1SettingDescriptions(HostPath);
        Features = SE1Features.Create();

        var reason = !OperatingSystem.IsWindows() ? "Space Engineers servers only run on Windows."
            : !File.Exists(HostPath) ? $"Torch2.SE1.exe wasn't found at {HostPath}. Set sE1HostPath in the manager's settings file."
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
            SupportsMods = true,
            SupportsWorldSettings = true,
            SupportsPlugins = true,
            SupportsFiles = true,
            SupportsAddOns = true,
            Settings = InOrder(
            [
                new()
                {
                    Key = World, Label = "World", Type = SettingType.World, Required = true, Default = SettingValues.ToElement("My World"),
                    Description = "The world that loads when the server starts"
                },
                new()
                {
                    Key = WorldTemplate, Label = "Start the world from", Type = SettingType.Choice, OnlyWhenCreating = true,
                    Options = [.. WorldTemplates], Default = SettingValues.ToElement(WorldTemplates[0]),
                    Description = "The world is created when the server starts for the first time"
                },
                new()
                {
                    Key = Port, Label = "Game port", Type = SettingType.Port, Required = true,
                    Default = SettingValues.ToElement(27016), Description = "The port players connect to. Every server on a machine needs its own. For players outside your network, open it for UDP in your router and firewall"
                },
                new()
                {
                    Key = UpdateOnStart, Label = "Update the game when the server starts", Type = SettingType.Boolean,
                    Default = SettingValues.ToElement(true), Group = SE1Settings.UpdateGroup,
                    Description = "Skipped while another server is running from the same game files"
                },
                new()
                {
                    Key = Branch, Label = "Steam branch", Group = SE1Settings.UpdateGroup, Default = SettingValues.ToElement("public"),
                    Description = "The version of the game. Keep \"public\" unless you want a test version. Servers on the same branch share one copy of the game"
                },
                new() { Key = BranchPassword, Label = "Branch password", Type = SettingType.Secret, Group = SE1Settings.UpdateGroup, Description = "Only for a branch that asks for one" },
                .. SE1Settings.Fields
            ]),
            Features = Features.Select(f => f.Descriptor).ToList()
        };
    }

    private static List<SettingField> InOrder(List<SettingField> fields) =>
        [.. fields.OrderBy(f => SE1Settings.Groups.ToList().IndexOf(f.Group))];

    public IReadOnlyList<string>? GetOptions(ServerContext server, SettingField field) =>
        field.Key == World ? new SE1ServerFolder(server.DataDirectory).GetWorldNames() : null;

    public Dictionary<string, JsonElement> Read(ServerContext server) => SE1Settings.Read(new SE1ServerFolder(server.DataDirectory));

    public void Check(IReadOnlyDictionary<string, JsonElement> changes) => SE1Settings.Check(changes);

    public void Save(ServerContext server, IReadOnlyDictionary<string, JsonElement> changes) =>
        SE1Settings.Save(new SE1ServerFolder(server.DataDirectory), changes);

    public DataUpgrade Upgrade(ServerContext server) => SE1Upgrade.Create(server, World, Port);

    public List<WorldMods> GetMods(ServerContext server)
    {
        var mods = new SE1WorldMods(new SE1ServerFolder(server.DataDirectory));
        return WorldNames(server).Select(world =>
        {
            var result = mods.Read(world);
            result.IsActive = world.Equals(server.Settings.GetString(World), StringComparison.OrdinalIgnoreCase);
            return result;
        }).ToList();
    }

    public void SetMods(ServerContext server, ModSelection selection)
    {
        selection.World = WorldNames(server).FirstOrDefault(w => w.Equals(selection.World, StringComparison.OrdinalIgnoreCase))
            ?? throw new GameOperationException($"This server has no world called '{selection.World}'.");
        new SE1WorldMods(new SE1ServerFolder(server.DataDirectory)).Choose(selection);
    }

    public async Task<WorldSettings> GetWorldSettingsAsync(ServerContext server, string world, CancellationToken ct)
    {
        var (folder, name) = FindWorld(server, world);
        return new SE1WorldSettings(folder).Read(name, await _worldSettings.GetAsync(InstallFolder(server), ct));
    }

    public async Task SaveWorldSettingsAsync(ServerContext server, WorldSettingsChange change, CancellationToken ct)
    {
        var (folder, name) = FindWorld(server, change.World);
        var settings = await _worldSettings.GetAsync(InstallFolder(server), ct);

        // Only what changed is checked. The world may have other values that the game's own limits don't allow.
        var unknown = change.Settings.Keys.FirstOrDefault(key => settings.All(s => s.Field.Key != key));
        if (unknown != null)
            throw new GameOperationException($"The installed version of the game has no setting called '{unknown}'. Open the page again.");
        var fields = settings.Select(s => s.Field).Where(f => change.Settings.ContainsKey(f.Key)).ToList();
        if (!SettingValues.TryMerge(fields, new Dictionary<string, JsonElement>(), change.Settings, out var values, out var error))
            throw new GameOperationException(error);
        SettingValues.KeepEmptyTexts(fields, values);
        new SE1WorldSettings(folder).Change(name, settings, values);
    }

    public Task<WorldSettingsFile> ExportWorldSettingsAsync(ServerContext server, string world, CancellationToken ct)
    {
        var (folder, name) = FindWorld(server, world);
        return Task.FromResult(new WorldSettingsFile { Name = $"{name} settings.sbc", Data = new SE1WorldSettings(folder).Export(name) });
    }

    public async Task<WorldSettings> ReadWorldSettingsFileAsync(ServerContext server, WorldSettingsFile file, CancellationToken ct) =>
        SE1WorldSettings.ReadFile(file.Data, await _worldSettings.GetAsync(InstallFolder(server), ct));

    private static (SE1ServerFolder Folder, string World) FindWorld(ServerContext server, string world)
    {
        var folder = new SE1ServerFolder(server.DataDirectory);
        var name = folder.GetWorldNames().FirstOrDefault(w => w.Equals(world, StringComparison.OrdinalIgnoreCase))
            ?? throw new GameOperationException(
                $"This server has no world called '{world}'. A new server creates its first world when it starts for the first time.");
        return (folder, name);
    }

    /// <summary>The server's worlds. A new server has none yet, but mods can already be chosen for its first one.</summary>
    private static List<string> WorldNames(ServerContext server)
    {
        var worlds = new SE1ServerFolder(server.DataDirectory).GetWorldNames();
        if (worlds.Count == 0 && server.Settings.GetString(World) is { } first && SettingValues.IsFolderName(first))
            worlds.Add(first);
        return worlds;
    }

    private string HostPath => ManagerConfig.Resolve(_config.SE1HostPath);

    /// <summary>Torch2.SE1 looks for the loaders of other plugin formats here.</summary>
    public string AddOnFolder => Path.Combine(Path.GetDirectoryName(HostPath)!, "Loaders");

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
                [LinkEnvironment.World] = server.Settings.GetString(World) ?? "",
                [LinkEnvironment.WorldTemplate] = server.Settings.GetString(WorldTemplate) ?? "",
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

    public async Task<object?> AnswerAsync(
        ServerContext server, string name, JsonElement payload, IProgress<string> progress, CancellationToken ct) => name switch
    {
        SE1Requests.GetMods => await _mods.GetAsync(
            server.Id, payload.Deserialize<List<ModVersion>>(MachineProtocol.JsonOptions) ?? [], progress, server.WriteLog, ct),
        _ => throw new GameOperationException($"The manager doesn't know the request '{name}'.")
    };

    public ServerFileRules GetFileRules(ServerContext server, string? world, IReadOnlyList<PluginChoice> plugins) => SE1Files.GetRules(server, world, plugins);

    public IReadOnlyList<string> GetWorlds(ServerContext server) => new SE1ServerFolder(server.DataDirectory).GetWorldNames();

    public string GetWorldFolder(ServerContext server, string world) =>
        Path.Combine(new SE1ServerFolder(server.DataDirectory).Worlds, world);

    public IReadOnlyDictionary<string, string> GetCompanionFiles(ServerContext server, string world) => new Dictionary<string, string>
    {
        // The mods chosen for the world, and which choice is already in it. They only make sense together.
        ["mods.json"] = ModsFile(server, world, ".json"),
        ["mods.applied"] = ModsFile(server, world, ".applied"),

        // Changed settings that wait for the world's next start.
        ["settings.json"] = Settings(server).PendingFile(world),
        ["settings.applying.json"] = Settings(server).ApplyingFile(world)
    };

    public bool HasPendingMods(ServerContext server, string world)
    {
        var chosen = ModsFile(server, world, ".json");
        if (!File.Exists(chosen))
            return false;

        using var choice = JsonDocument.Parse(File.ReadAllText(chosen));
        var applied = ModsFile(server, world, ".applied");
        return !File.Exists(applied)
            || !choice.RootElement.TryGetProperty("Revision", out var revision)
            || revision.GetString() != File.ReadAllText(applied);
    }

    public bool IsWorld(string folder) => SE1ServerFolder.IsWorld(folder);

    public void CopyWorld(string worldFolder, string destination) => SE1WorldCopy.Copy(worldFolder, destination);

    public Task CaptureRunningAsync(ServerContext server, string world, string destination, CancellationToken ct) =>
        Link(server).RequestAsync(SE1Requests.CopyWorld, new WorldCopyRequest { World = world, Destination = destination }, ct);

    public async Task<int> AnnounceAsync(ServerContext server, string message, CancellationToken ct) =>
        (await Link(server).RequestAsync(SE1Requests.Announce, message, ct)).GetInt32();

    /// <summary>Steam's build number, from the file in which it keeps track of the installation.</summary>
    public string? GetInstalledVersion(ServerContext server)
    {
        var file = Path.Combine(InstallFolder(server), "steamapps", $"appmanifest_{DedicatedServerAppId}.acf");
        if (!File.Exists(file))
            return null;
        var build = Regex.Match(File.ReadAllText(file), "\"buildid\"\\s+\"(\\d+)\"");
        return build.Success ? build.Groups[1].Value : null;
    }

    public bool UpdatesOnStart(ServerContext server) => server.Settings.GetBool(UpdateOnStart);

    private static string ModsFile(ServerContext server, string world, string extension) =>
        Path.Combine(server.DataDirectory, "WorldMods", world + extension);

    private static SE1WorldSettings Settings(ServerContext server) => new(new SE1ServerFolder(server.DataDirectory));

    private static IServerLink Link(ServerContext server) =>
        server.Link ?? throw new GameOperationException("The server isn't running.");

    private string InstallFolder(ServerContext server)
    {
        var branch = server.Settings.GetString(Branch) ?? "public";
        if (branch.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) || branch.All(c => c == '.'))
            throw new GameOperationException("The Steam branch can only have letters, numbers, dashes, dots and underscores.");
        return Path.Combine(_config.FullDataDirectory, "Games", "se1", branch);
    }
}
