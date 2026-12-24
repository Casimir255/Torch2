using Torch2.API.Games;
using Torch2.API.Links;
using Torch2.API.Machines;
using Torch2.Manager.Servers;
using static Torch2.Manager.Tests.TestEnvironment;

namespace Torch2.Manager.Tests;

/// <summary>Runs real processes through the supervisor.</summary>
public sealed class ServerTests : IAsyncDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly TestEnvironment _env = new();

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    [Fact]
    public async Task RunsSeveralServersOfDifferentGamesAtOnce()
    {
        var first = await _env.CreateAsync(port: 1001, name: "One");
        var second = await _env.CreateAsync(port: 1002, name: "Two");
        var app = await _env.CreateAsync("app:echo", port: 1003, name: "Three");

        await Task.WhenAll(new[] { first, second, app }.Select(s => s.StartAsync(LaunchMode.Normal)));

        await WaitForAsync(first, ServerState.Running);
        await WaitForAsync(second, ServerState.Running);
        await WaitForAsync(app, ServerState.Running);

        await first.StopAsync();
        Assert.Equal(ServerState.Stopped, first.State);
        Assert.Equal(ServerState.Running, second.State);
        Assert.Equal(ServerState.Running, app.State);
    }

    [Fact]
    public async Task App_GetsItsArgumentsAndConsole()
    {
        var app = await _env.CreateAsync("app:echo", port: 1003, name: "Three");
        await app.StartAsync(LaunchMode.Normal);
        await WaitAsync(() => app.LogHistory().Any(l => l.Message == "ready --port 1003 Three"), "the first line");

        await _env.Supervisor.InvokeFeatureAsync(
            app.Definition.Id, new FeatureRequest { Feature = "console", Action = "send", Args = Args(new { text = "hi" }) }, Ct);
        await WaitAsync(() => app.LogHistory().Any(l => l.Message == "echo hi"), "the echo");

        await app.StopAsync();
        Assert.Equal(ServerState.Stopped, app.State);
    }

    [Fact]
    public async Task Server_CanAskTheManager()
    {
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        var link = server.CreateContext().Link!;
        Assert.Equal(42, (await link.RequestAsync("ask", "double", Ct)).GetInt32());
        var error = await Assert.ThrowsAsync<GameOperationException>(() => link.RequestAsync("ask", "nonsense", Ct));
        Assert.Equal("No.", error.Message);
    }

    [Fact]
    public async Task SetupMode_OpensThenStartsTheGameInTheSameProcess()
    {
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Setup);
        await WaitForAsync(server, ServerState.Ready);

        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
    }

    [Fact]
    public async Task Feature_ReturnsTheAnswerAndTheError()
    {
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        Task<string?> Run(string action, object args) => _env.Supervisor.InvokeFeatureAsync(
            server.Definition.Id, new FeatureRequest { Feature = "test", Action = action, Args = Args(args) }, Ct);

        // The slow one is asked first and must not hold up the other.
        var slow = Run("slow", new { });
        Assert.Equal("test.echo {\"text\":\"hi\"}", await Run("echo", new { text = "hi" }));
        Assert.False(slow.IsCompleted);
        await slow;

        Assert.Equal("It broke.", (await Assert.ThrowsAsync<GameOperationException>(() => Run("fail", new { }))).Message);
        Assert.Equal("Text is required.", (await Assert.ThrowsAsync<GameOperationException>(() => Run("echo", new { }))).Message);
        await Assert.ThrowsAsync<GameOperationException>(() => Run("undeclared", new { }));
    }

    [Fact]
    public async Task UnknownEvents_ArePassedOn()
    {
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitAsync(() => { lock (_env.Events) return _env.Events.Any(e => e.Name == "custom"); }, "the custom event");
    }

    [Fact]
    public async Task Players_ComeFromTheServerAndCanBeKicked()
    {
        var server = await _env.CreateAsync();
        var id = server.Definition.Id;
        Assert.Contains("isn't running", (await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.GetPlayersAsync(id, Ct))).Message);

        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
        var player = Assert.Single((await _env.Supervisor.GetPlayersAsync(id, Ct)).Players);
        Assert.Equal(("7", "Ann", true), (player.Id, player.Name, player.IsOnline));

        Task<string?> Kick(object args) => _env.Supervisor.InvokeFeatureAsync(
            id, new FeatureRequest { Feature = WellKnownFeatures.Players, Action = "kick", Args = Args(args) }, Ct);
        Assert.Equal("players.kick {\"player\":\"7\"}", await Kick(new { player = "7" }));
        Assert.Equal("Player is required.", (await Assert.ThrowsAsync<GameOperationException>(() => Kick(new { }))).Message);

        var app = await _env.CreateAsync("app:echo", port: 1009);
        await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.GetPlayersAsync(app.Definition.Id, Ct));
    }

    [Fact]
    public async Task Crash_RestartsTheServer()
    {
        var server = await _env.CreateAsync(restartOnCrash: true);
        var crashed = false;
        server.Changed += s => crashed |= s.State == ServerState.Crashed;
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        await _env.Supervisor.InvokeFeatureAsync(server.Definition.Id, new FeatureRequest { Feature = "test", Action = "crash" }, Ct);
        await WaitAsync(() => crashed, "the crash");
        await WaitForAsync(server, ServerState.Running);
    }

    private async Task<ManagedServer> StartAliveAsync(bool restartOnCrash)
    {
        var server = await _env.CreateAsync(restartOnCrash: restartOnCrash);
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
        await AliveAsync(server, true);
        return server;
    }

    private static Task AliveAsync(ManagedServer server, bool watch) =>
        server.CreateContext().Link!.RequestAsync(LinkNames.Alive, watch, Ct);

    [Fact]
    public async Task FrozenServer_IsRestarted()
    {
        string? reason = null;
        var server = await StartAliveAsync(restartOnCrash: true);
        server.Changed += s => reason = s.State == ServerState.Crashed ? s.Snapshot().Message : reason;
        var started = server.StartedUtc;
        await WaitAsync(() => server.State == ServerState.Running && server.StartedUtc > started, "the restart");
        Assert.Contains("stopped responding", reason);

        // The new one never said that it is alive, so its silence means nothing.
        await Task.Delay(1000, Ct);
        Assert.Equal(ServerState.Running, server.State);
        Assert.Null(server.Snapshot().Message);
    }

    [Fact]
    public async Task FrozenServer_IsOnlyReportedWhenRestartsAreOff()
    {
        var server = await StartAliveAsync(restartOnCrash: false);
        await WaitAsync(() => server.Snapshot().Message?.Contains("stopped responding") == true, "the warning");
        Assert.Equal(ServerState.Running, server.State);

        await AliveAsync(server, true);
        await WaitAsync(() => server.Snapshot().Message == null, "the warning to go");
    }

    [Fact]
    public async Task ServerWithADebugger_MayBeSilent()
    {
        var server = await StartAliveAsync(restartOnCrash: true);
        await AliveAsync(server, false);
        var started = server.StartedUtc;
        await Task.Delay(1500, Ct);
        Assert.Equal(ServerState.Running, server.State);
        Assert.Equal(started, server.StartedUtc);
    }

    [Fact]
    public async Task RepeatedCrashes_GiveUp()
    {
        var app = await _env.CreateAsync("app:crash", restartOnCrash: true);
        await app.StartAsync(LaunchMode.Normal);
        await WaitAsync(() => app.Snapshot().Message?.Contains("kept crashing") == true, "the manager to give up");
        Assert.Equal(ServerState.Crashed, app.State);
        Assert.False(app.IsActive);
    }

    [Fact]
    public async Task Crash_StaysDownWhenRestartIsOff()
    {
        var app = await _env.CreateAsync("app:crash");
        await app.StartAsync(LaunchMode.Normal);
        await WaitForAsync(app, ServerState.Crashed);
        Assert.Contains("exit code 3", app.Snapshot().Message);
    }

    [Fact]
    public async Task Stop_EndsAServerThatIgnoresIt()
    {
        _env.Game.IgnoreStop = true;
        var server = await _env.CreateAsync(restartOnCrash: true);
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        await server.StopAsync();
        Assert.Equal(ServerState.Stopped, server.State);
    }

    [Fact]
    public async Task Stop_WithoutALimit_WaitsUntilTheServerIsKilled()
    {
        _env.Options.StopTimeout = Timeout.InfiniteTimeSpan;
        _env.Game.IgnoreStop = true;
        var server = await _env.CreateAsync(restartOnCrash: true);
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        var stop = server.StopAsync();
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken); // Longer than the tests' usual limit.
        Assert.Equal(ServerState.Stopping, server.State);
        Assert.False(stop.IsCompleted);

        server.Kill();
        await stop.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Equal(ServerState.Stopped, server.State);
    }

    [Fact]
    public async Task Kill_DoesNotCountAsACrash()
    {
        var server = await _env.CreateAsync(restartOnCrash: true);
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
        server.Kill();
        await WaitForAsync(server, ServerState.Stopped);
    }

    [Fact]
    public async Task Stop_CancelsAnInstall()
    {
        _env.Game.Install = ct => Task.Delay(Timeout.Infinite, ct);
        var server = await _env.CreateAsync();
        var starting = server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Installing);
        await server.StopAsync();
        await starting;
        Assert.Equal(ServerState.Stopped, server.State);
    }

    [Fact]
    public async Task InstallOutput_GoesToTheServersLogWhileInstalling()
    {
        _env.Game.InstallOutput = ["Loading Steam API...", "ERROR! No connection"];
        _env.Game.Install = ct => Task.Delay(Timeout.Infinite, ct);
        var server = await _env.CreateAsync();
        var starting = server.StartAsync(LaunchMode.Normal);
        await WaitAsync(() => server.LogHistory().Length == 2, "the install's lines");

        Assert.Equal(ServerState.Installing, server.State);
        Assert.Equal(["Info", "Error"], server.LogHistory().Select(l => l.Level));
        lock (_env.Events)
            Assert.Equal(2, _env.Events.Count(e => e.Name == ServerEvents.Log));

        await server.StopAsync();
        await starting;
    }

    [Fact]
    public async Task FailedInstall_ShowsWhy()
    {
        _env.Game.Install = _ => throw new GameOperationException("Steam is down.");
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        Assert.Equal(ServerState.Failed, server.State);
        Assert.Equal("Steam is down.", server.Snapshot().Message);
    }

    [Fact]
    public async Task FailedStartThatNobodyWatches_IsTriedAgain()
    {
        var tries = 0;
        _env.Game.Install = _ => ++tries < 3 ? throw new GameOperationException("Steam is down.") : Task.CompletedTask;
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal, keepTrying: true);
        await WaitForAsync(server, ServerState.Running);
        Assert.Equal(3, tries);
    }

    [Fact]
    public async Task Stop_EndsTheWaitForAnotherTry()
    {
        var tries = 0;
        _env.Game.Install = _ => ++tries > 0 ? throw new GameOperationException("Steam is down.") : Task.CompletedTask;
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal, keepTrying: true);
        await server.StopAsync();
        var before = tries;
        await Task.Delay(400);
        Assert.Equal(before, tries);
        Assert.Equal(ServerState.Stopped, server.State);
    }

    [Fact]
    public async Task Stop_WorksWhileTheProcessFileIsLocked()
    {
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        var file = Path.Combine(_env.Folder, "Servers", server.Definition.Id, "process.json");
        await using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await server.StopAsync();
            Assert.Equal(ServerState.Stopped, server.State);
        }
    }

    [Fact]
    public async Task RestartedManager_FindsItsServerAgain()
    {
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        _env.Config.StopServersOnExit = false;
        await _env.Supervisor.StopAsync(Ct);

        var next = _env.CreateSupervisor();
        await next.StartAsync(Ct);
        var found = next.Get(server.Definition.Id);
        await WaitForAsync(found, ServerState.Running);
        Assert.StartsWith("test.echo", await next.InvokeFeatureAsync(
            found.Definition.Id, new FeatureRequest { Feature = "test", Action = "echo", Args = Args(new { text = "x" }) }, Ct));

        await found.StopAsync();
        Assert.Equal(ServerState.Stopped, found.State);
    }

    [Fact]
    public async Task Create_RefusesAPortThatIsTaken()
    {
        await _env.CreateAsync(port: 1001, name: "One");
        var error = await Assert.ThrowsAsync<GameOperationException>(() => _env.CreateAsync("app:echo", port: 1001));
        Assert.Contains("One already uses port 1001", error.Message);
    }

    [Fact]
    public async Task Settings_NeverReturnSecretsAndKeepThemWhenLeftOut()
    {
        var server = await _env.CreateAsync();
        var id = server.Definition.Id;
        var configuration = _env.Supervisor.GetConfiguration(id);
        configuration.Settings["password"] = SettingValues.ToElement("hunter2");
        await _env.Supervisor.SaveConfigurationAsync(id, configuration);

        configuration = _env.Supervisor.GetConfiguration(id);
        Assert.DoesNotContain("password", configuration.Settings.Keys);
        Assert.Equal(["password"], configuration.SavedSecrets);

        await _env.Supervisor.SaveConfigurationAsync(id, configuration);
        Assert.Equal("hunter2", server.Definition.Settings.GetString("password"));

        configuration.Settings["password"] = SettingValues.ToElement("");
        await _env.Supervisor.SaveConfigurationAsync(id, configuration);
        Assert.Null(server.Definition.Settings.GetString("password"));
    }

    [Fact]
    public async Task Delete_NeedsAStoppedServerAndRemovesOnlyItsFiles()
    {
        var server = await _env.CreateAsync(port: 1001);
        var other = await _env.CreateAsync(port: 1002);
        await server.StartAsync(LaunchMode.Normal);
        await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.DeleteAsync(server.Definition.Id));

        await server.StopAsync();
        await _env.Supervisor.DeleteAsync(server.Definition.Id);
        Assert.False(Directory.Exists(Path.Combine(_env.Folder, "Servers", server.Definition.Id)));
        Assert.True(Directory.Exists(Path.Combine(_env.Folder, "Servers", other.Definition.Id)));
    }

    [Fact]
    public async Task InstallUsage_KnowsWhenOthersRunFromTheSameFiles()
    {
        var installs = new InstallUsage();
        var seen = new List<bool>();
        Task Prepare(string server) => installs.PrepareAsync(_env.Folder, server, used => { seen.Add(used); return Task.CompletedTask; }, Ct);

        await Prepare("a");
        await Prepare("a");
        await Prepare("b");
        installs.Release("a");
        installs.Release("b");
        await Prepare("c");
        Assert.Equal([false, false, true, false], seen);
    }
}
