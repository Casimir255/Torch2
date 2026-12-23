using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Links;
using IgniteAPI.Machines;
using IgniteManager.Configs;
using IgniteManager.Games;
using IgniteManager.Games.Apps;
using IgniteManager.Games.SE1;
using IgniteManager.Servers;
using Microsoft.Extensions.Logging.Abstractions;

namespace IgniteManager.Tests;

/// <summary>A game with a link, run by the FakeGameHost process.</summary>
internal class FakeGame : IGameModule
{
    public static string HostPath => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "FakeGameHost.exe" : "FakeGameHost");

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
        }, "test")
    ];

    public GameDescriptor Descriptor { get; } = new()
    {
        Id = "fake",
        Name = "Fake game",
        SupportsSetupMode = true,
        Settings =
        [
            new() { Key = "port", Label = "Port", Type = SettingType.Port, Required = true, Default = SettingValues.ToElement(1000) },
            new() { Key = "password", Label = "Password", Type = SettingType.Secret }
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
            ["FAKE_IGNORE_STOP"] = IgnoreStop ? "1" : "0"
        }
    };

    public async Task<bool> RequestStopAsync(ServerContext server, CancellationToken ct)
    {
        await server.Link!.RequestAsync(LinkNames.Stop, null, ct);
        return true;
    }
}

internal sealed class TestEnvironment : IAsyncDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("ignite-manager-").FullName;
    public FakeGame Game { get; } = new();
    public ManagerConfig Config { get; }
    public ServerSupervisor Supervisor { get; private set; }
    public ServerStore Store { get; private set; } = null!;
    public List<ServerEvent> Events { get; } = [];

    public TestEnvironment()
    {
        Config = new ManagerConfig { DataDirectory = Folder, SE1HostPath = FakeGame.HostPath };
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
            [Game, new SE1GameModule(Config, null!, installs), .. apps.Select(a => new AppGameModule(a))],
            Store,
            installs,
            new ServerOptions
            {
                StopTimeout = TimeSpan.FromSeconds(2),
                RestartDelays = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100)]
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
        for (var i = 0; i < 200; i++)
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
        Directory.Delete(Folder, recursive: true);
    }
}
