using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Links;
using Torch2.API.Machines;
using Torch2.Manager.Backups;
using Torch2.Manager.Configs;
using Torch2.Manager.Files;
using Torch2.Manager.Games;
using Torch2.Manager.Games.Apps;
using Torch2.Manager.Games.SE1;
using Torch2.Manager.Plugins;
using Torch2.Manager.Servers;
using Microsoft.Extensions.Logging.Abstractions;

namespace Torch2.Manager.Tests;

/// <summary>A game with a link, run by the FakeGameHost process.</summary>
internal class FakeGame : IGameModule, IWorldBackups, IPlayerMessages, IServerRequests, IServerFiles, IGameAddOns
{
    public ServerFileRules GetFileRules(ServerContext server, string? world, IReadOnlyList<Torch2.API.Plugins.PluginChoice> plugins) => new()
    {
        Hidden = { "secret.json", "Data/*/hidden.txt" },
        Fixed = { "Worlds", "Worlds/*" },
        InUse = { $"Worlds/{world}" },
        NotInUse = { $"Worlds/{world}/Storage" },
        BackupFolders = { "", "Config/Storage" },
        IsBackedUp = path => path.EndsWith(".cfg")
    };

    public string? Version { get; set; }
    public bool HasNewMods { get; set; }
    public bool FailCopy { get; set; }
    public bool FailStoppedCopy { get; set; }

    public static string HostPath => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "FakeGameHost.exe" : "FakeGameHost");

    public string AddOnFolder { get; set; } = "";
    public bool IgnoreStop { get; set; }
    public Func<CancellationToken, Task> Install { get; set; } = _ => Task.CompletedTask;
    public string[] InstallOutput { get; set; } = [];

    public IReadOnlyList<IGameFeature> Features { get; } =
    [
        new LinkCommandFeature(new FeatureDescriptor
        {
            Id = "test",
            Name = "Test",
            Actions =
            [
                new() { Id = "echo", Name = "Echo", Inputs = [new() { Key = "text", Label = "Text", Required = true }] },
                new() { Id = "crash", Name = "Crash" },
                new() { Id = "fail", Name = "Fail" },
                new() { Id = "slow", Name = "Slow" }
            ]
        }, "test"),
        new LinkPlayersFeature(new ActionDescriptor { Id = "kick", Name = "Kick" })
    ];

    public GameDescriptor Descriptor { get; } = new()
    {
        Id = "fake",
        Name = "Fake game",
        SupportsSetupMode = true,
        SupportsPlugins = true,
        Settings =
        [
            new() { Key = "port", Label = "Port", Type = SettingType.Port, Required = true, Default = SettingValues.ToElement(1000) },
            new() { Key = "password", Label = "Password", Type = SettingType.Secret },
            new() { Key = "world", Label = "World", Type = SettingType.World, Default = SettingValues.ToElement("Home") },
            new() { Key = "motd", Label = "Message" }
        ]
    };

    public Task InstallAsync(ServerContext server, bool update, IProgress<string> progress, CancellationToken ct)
    {
        foreach (var line in InstallOutput)
            server.WriteLog?.Invoke(line);
        return Install(ct);
    }

    public LaunchSpec CreateLaunch(ServerContext server, LaunchMode mode) => new()
    {
        FileName = HostPath,
        UsesLink = true,
        Environment =
        {
            [LinkEnvironment.StartGame] = mode == LaunchMode.Normal ? "1" : "0",
            ["FAKE_IGNORE_STOP"] = IgnoreStop ? "1" : "0",
            ["FAKE_FAIL_COPY"] = FailCopy ? "1" : "0"
        }
    };

    public async Task<bool> RequestStopAsync(ServerContext server, CancellationToken ct)
    {
        await server.Link!.RequestAsync(LinkNames.Stop, null, ct);
        return true;
    }

    private static string Worlds(ServerContext server) => Path.Combine(server.DataDirectory, "Worlds");

    public IReadOnlyList<string> GetWorlds(ServerContext server) =>
        Directory.Exists(Worlds(server)) ? [.. Directory.GetDirectories(Worlds(server)).Select(w => Path.GetFileName(w))] : [];

    public string GetWorldFolder(ServerContext server, string world) => Path.Combine(Worlds(server), world);

    public IReadOnlyDictionary<string, string> GetCompanionFiles(ServerContext server, string world) =>
        new Dictionary<string, string> { ["mods.json"] = Path.Combine(server.DataDirectory, "Mods", world + ".json") };

    public bool HasPendingMods(ServerContext server, string world) => HasNewMods;

    public bool IsWorld(string folder) => File.Exists(Path.Combine(folder, "world.txt"));

    public void CopyWorld(string worldFolder, string destination)
    {
        if (FailStoppedCopy)
            throw new IOException("No.");
        Torch2.API.Models.SE1.SE1WorldCopy.Copy(worldFolder, destination);
    }

    public Task CaptureRunningAsync(ServerContext server, string world, string destination, CancellationToken ct) =>
        server.Link!.RequestAsync("copy", new { world = GetWorldFolder(server, world), destination }, ct);

    public async Task<int> AnnounceAsync(ServerContext server, string message, CancellationToken ct) =>
        (await server.Link!.RequestAsync("announce", message, ct)).GetInt32();

    public string? GetInstalledVersion(ServerContext server) => Version;

    public bool UpdatesOnStart(ServerContext server) => true;

    public async Task<object?> AnswerAsync(
        ServerContext server, string name, JsonElement payload, IProgress<string> progress, CancellationToken ct)
    {
        progress.Report("Working on it");
        await Task.Yield();
        return name == "double" ? payload.GetInt32() * 2 : throw new GameOperationException("No.");
    }
}

internal sealed class TestEnvironment : IAsyncDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("torch2-manager-").FullName;
    public FakeGame Game { get; } = new();
    public ManagerConfig Config { get; }
    public FakePluginSource Plugins { get; } = new();
    public ServerSupervisor Supervisor { get; private set; }
    public ServerStore Store { get; private set; } = null!;
    public ServerOptions Options { get; private set; } = null!;
    public ServerPlugins PluginService { get; private set; } = null!;
    public ServerFiles Files { get; private set; } = null!;
    public List<ServerEvent> Events { get; } = [];

    public TestEnvironment()
    {
        Config = new ManagerConfig { DataDirectory = Folder, SE1HostPath = FakeGame.HostPath };
        Game.AddOnFolder = Path.Combine(Folder, "Host", "Loaders");
        Supervisor = CreateSupervisor();
    }

    public ServerSupervisor CreateSupervisor()
    {
        var apps = new[]
        {
            new AppDefinition { Id = "echo", Name = "Echo", Executable = FakeGame.HostPath, Arguments = ["--port", "{port}", "{name}"], StopCommand = "quit" },
            new AppDefinition { Id = "crash", Name = "Crasher", Executable = FakeGame.HostPath, Arguments = ["--crash"] }
        };
        var installs = new InstallUsage();
        Store = new ServerStore(Config, NullLogger<ServerStore>.Instance);
        var supervisor = new ServerSupervisor(
            [Game, new SE1GameModule(Config, null!, installs, null!), .. apps.Select(a => new AppGameModule(a))],
            Store,
            installs,
            PluginService = new ServerPlugins(new PluginStore(Config, Plugins, Store, NullLogger<PluginStore>.Instance), NullLogger<ServerPlugins>.Instance),
            Files = new ServerFiles(new FileHistory(Config), Store, NullLogger<ServerFiles>.Instance),
            Options = new ServerOptions
            {
                PlayerWarning = TimeSpan.FromMilliseconds(100),
                StopTimeout = TimeSpan.FromSeconds(2),
                FrozenAfter = TimeSpan.FromMilliseconds(600),
                RestartDelays = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100)],
                StartRetryDelays = [TimeSpan.FromMilliseconds(100)]
            },
            Config,
            NullLogger<ServerSupervisor>.Instance);
        supervisor.EventRaised += e =>
        {
            lock (Events)
                Events.Add(e);
        };
        return Supervisor = supervisor;
    }

    /// <summary>Not started, so nothing is scheduled, but it does protect worlds before changes.</summary>
    public BackupService CreateBackups()
    {
        BackupStore = new BackupStore(Config, NullLogger<BackupStore>.Instance);
        var options = new ServerOptions { PlayerWarning = TimeSpan.FromMilliseconds(100) };
        var backups = new BackupService(Supervisor, BackupStore, Files, options, NullLogger<BackupService>.Instance);
        Supervisor.Hooks = backups;
        return backups;
    }

    public BackupStore BackupStore { get; private set; } = null!;

    public Task<ManagedServer> CreateAsync(string game = "fake", int? port = null, bool restartOnCrash = false, string name = "Server") =>
        Supervisor.CreateAsync(new CreateServerRequest
        {
            GameId = game,
            Configuration = new ServerConfiguration
            {
                Name = name,
                RestartOnCrash = restartOnCrash,
                Settings = port == null ? [] : new() { ["port"] = SettingValues.ToElement(port.Value) }
            }
        });

    public static async Task WaitAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 600; i++)
        {
            if (condition())
                return;
            await Task.Delay(50);
        }

        Assert.Fail($"Timed out waiting for {what}");
    }

    public static Task WaitForAsync(ManagedServer server, ServerState state) =>
        WaitAsync(() => server.State == state, $"{state}, but the server is {server.State}: {server.Snapshot().Message}");

    public static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value);

    public async ValueTask DisposeAsync()
    {
        Config.StopServersOnExit = true;
        await Supervisor.StopAsync(CancellationToken.None);
        TestFolder.Delete(Folder);
    }
}
