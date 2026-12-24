using System.Diagnostics;
using System.Text;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Manager.Servers;
using Torch2.Manager.Terminal;
using Microsoft.Extensions.Logging.Abstractions;
using static Torch2.Manager.Tests.TestEnvironment;

namespace Torch2.Manager.Tests;

/// <summary>What is typed in the manager's window, with real processes behind it.</summary>
public sealed class TerminalTests : IAsyncDisposable
{
    private readonly TestEnvironment _env = new();
    private readonly StringWriter _output = new();
    private readonly TestTime _time = new();
    private readonly TerminalCommands _terminal;

    public TerminalTests() =>
        _terminal = new TerminalCommands(_env.Supervisor, _output, NullLogger<TerminalCommands>.Instance, _time);

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    private async Task<ManagedServer> StartAsync(string game = "fake", int? port = null, string name = "Server")
    {
        var server = await _env.CreateAsync(game, port, restartOnCrash: true, name: name);
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
        return server;
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("  STOP   all ")]
    public async Task Stop_StopsEveryServerAndTheyStayOff(string line)
    {
        var server = await StartAsync();
        var app = await StartAsync("app:echo", 1003, "Echo");

        _terminal.Run(line);
        await _terminal.Stopping;

        Assert.Equal(ServerState.Stopped, server.State);
        Assert.Equal(ServerState.Stopped, app.State);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.False(server.IsActive || app.IsActive);
    }

    [Fact]
    public async Task Stop_CancelsARestartAfterACrash()
    {
        var app = await _env.CreateAsync("app:crash", restartOnCrash: true);
        await app.StartAsync(LaunchMode.Normal);
        await WaitForAsync(app, ServerState.Crashed);

        _terminal.Run("stop");
        await _terminal.Stopping;
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(ServerState.Stopped, app.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopOrKill_DuringARestart_KeepsTheServerOff(bool kill)
    {
        _env.Game.IgnoreStop = true; // Keeps the restart waiting for the server.
        var server = await StartAsync();
        var restart = server.RestartAsync();
        await WaitForAsync(server, ServerState.Stopping);

        await (kill ? _env.Supervisor.KillAllAsync() : _env.Supervisor.StopAllAsync());
        await restart;
        Assert.Equal(ServerState.Stopped, server.State);
    }

    [Fact]
    public async Task Kill_AsksFirst()
    {
        var server = await StartAsync(name: "Alpha");

        _terminal.Run("kill");
        Assert.Contains("ends Alpha at once", _output.ToString());
        _terminal.Run("status");
        Assert.Contains("Nothing was ended.", _output.ToString());

        _terminal.Run("yes"); // The question was already dropped.
        _terminal.Run("kill");
        _terminal.Run("");
        _terminal.Run("yes");
        _terminal.Run("kill");
        _time.Now += TimeSpan.FromSeconds(31);
        _terminal.Run("yes");
        Assert.Contains("took too long", _output.ToString());

        Assert.True(_terminal.Killing.IsCompleted);
        Assert.Equal(ServerState.Running, server.State);
    }

    [Fact]
    public async Task Kill_WorksWhileAStopIsWaiting()
    {
        _env.Game.IgnoreStop = true;
        var server = await StartAsync();
        var app = await StartAsync("app:echo", 1003, "Echo");

        _terminal.Run("stop");
        await WaitForAsync(server, ServerState.Stopping);
        _terminal.Run("stop");
        Assert.Contains("already stopping", _output.ToString());

        var watch = Stopwatch.StartNew();
        _terminal.Run("kill");
        _terminal.Run("yes");
        await _terminal.Killing;
        await _terminal.Stopping;
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), "It waited for the stop."); // StopTimeout
        Assert.Equal(ServerState.Stopped, server.State);
        Assert.Equal(ServerState.Stopped, app.State);
    }

    [Fact]
    public async Task Kill_LeavesOtherProcessesAlone()
    {
        using var other = Process.Start(new ProcessStartInfo(FakeGame.HostPath) { RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            await StartAsync();
            await _env.Supervisor.KillAllAsync();
            Assert.False(other.HasExited);
        }
        finally
        {
            other.Kill();
        }
    }

    [Fact]
    public void LineBuffer_JoinsPiecesAndSplitsLines()
    {
        var lines = new List<string>();
        var buffer = new LineBuffer(lines.Add);
        foreach (var piece in new[] { "st", "op\r\nki", "ll\n\nunfinished" })
            buffer.Add(Encoding.UTF8.GetBytes(piece));
        Assert.Equal(["stop", "kill", ""], lines);
    }

    private sealed class TestTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
