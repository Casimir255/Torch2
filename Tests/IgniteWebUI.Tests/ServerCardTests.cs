using Bunit;
using IgniteAPI.Machines;
using IgniteAPI.Models;
using IgniteWebUI.Components;
using IgniteWebUI.Components.Dashboard.Widgets;
using IgniteWebUI.Components.Shared;
using IgniteWebUI.Configs;
using IgniteWebUI.Models;
using IgniteWebUI.Services.InstanceServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>What the cards and the dashboard's list say about each server.</summary>
public sealed class ServerCardTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-cards-").FullName;
    private readonly BunitContext _browser = new();
    private WebApplication _app = default!;

    public async ValueTask InitializeAsync()
    {
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], new IgniteWebUICfg(), _folder);
        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
        _browser.Services.AddSingleton(_app.Services.GetRequiredService<IgniteWebUI.Services.Machines.MachineRegistry>());
        _browser.Services.AddScoped<InstanceCommandService>();
        _browser.Services.AddScoped<ServerControl>();
        await _browser.SignInAsync(_app);
        _browser.Services.AddFallbackServiceProvider(_app.Services);
        _browser.Render<MudBlazor.MudPopoverProvider>();
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private static TorchInstance Server() => new()
    {
        InstanceID = "server-1", Name = "One", GameId = "se1", ServerStatus = ServerStatusEnum.Running, LastUpdate = DateTime.UtcNow,
        PlayersOnline = 5, MaxPlayers = 16, SimSpeed = 0.75f, TotalGrids = 312, LoadedWorld = "Red Ship", TargetWorld = "Red Ship"
    };

    /// <summary>Everything a card shows, by its label.</summary>
    private Dictionary<string, string> Card(TorchInstance server) => _browser.Render<ServerCard>(p => p.Add(c => c.Server, server))
        .FindAll("dl > div").ToDictionary(d => d.QuerySelector("dt")!.TextContent, d => d.QuerySelector("dd")!.TextContent.Trim());

    [Fact]
    public void RunningServer_ShowsHowItIsDoing()
    {
        var card = Card(Server());
        Assert.Equal("5 / 16", card["Players"]);
        Assert.Equal("0.75", card["Sim speed"]);
        Assert.Equal("312", card["Grids"]);
        Assert.Equal("Red Ship", card["World"]);
        Assert.DoesNotContain("World after a restart", card.Keys);
        Assert.DoesNotContain("Since", card.Keys);
    }

    [Fact]
    public void OlderServer_ShowsPlayersWithoutALimit()
    {
        var server = Server();
        server.MaxPlayers = 0;
        Assert.Equal("5", Card(server)["Players"]);
    }

    [Fact]
    public void ChosenWorld_ShowsNextToTheOneThatRuns()
    {
        var server = Server();
        server.TargetWorld = "Star System";
        var card = Card(server);
        Assert.Equal("Red Ship", card["World"]);
        Assert.Equal("Star System", card["World after a restart"]);
    }

    [Fact]
    public void StoppedServer_ShowsSinceWhenInsteadOfNumbers()
    {
        var server = Server();
        server.ServerStatus = ServerStatusEnum.Stopped;
        server.StateSince = DateTime.UtcNow.AddHours(-3);
        var card = Card(server);
        Assert.Equal("3h 0m ago", card["Since"]);
        Assert.DoesNotContain("Players", card.Keys);
    }

    [Theory]
    [InlineData(ServerStatusEnum.Running, false)]
    [InlineData(ServerStatusEnum.Stopping, true)]
    [InlineData(ServerStatusEnum.Stopped, false)]
    public void ForceStop_ShowsOnlyWhileStopping(ServerStatusEnum status, bool shows)
    {
        var server = Server();
        server.ServerStatus = status;
        Assert.Equal(shows, _browser.Render<ServerCard>(p => p.Add(c => c.Server, server)).Markup.Contains("Force stop"));
    }

    [Theory]
    [InlineData(1f, "")]
    [InlineData(0.9f, "")]
    [InlineData(0.89f, "warning")]
    [InlineData(0.59f, "error")]
    public void SlowGame_StandsOut(float simSpeed, string level) =>
        Assert.Equal(level, Display.SimSpeedLevel(new TorchInstance { SimSpeed = simSpeed }));

    [Fact]
    public async Task Widget_ShowsPlayersAndSimSpeedOnlyWhileRunning()
    {
        var servers = _app.Services.GetRequiredService<InstanceManager>();
        var id = Guid.NewGuid().ToString("D");
        var snapshot = new ServerSnapshot { Id = id, Name = "One", GameId = "se1", State = ServerState.Running, StateSince = DateTime.UtcNow };
        await servers.SyncServersAsync("machine", "Box", "127.0.0.1", [snapshot]);
        servers.UpdateStatus(id, Server());
        Assert.Contains("5 / 16 players", _browser.Render<ServersWidget>().Markup);
        Assert.Contains("sim 0.75", _browser.Render<ServersWidget>().Markup);

        snapshot.State = ServerState.Crashed;
        snapshot.Message = "The game stopped by itself";
        await servers.SyncServersAsync("machine", "Box", "127.0.0.1", [snapshot]);
        var widget = _browser.Render<ServersWidget>().Markup;
        Assert.Contains("The game stopped by itself", widget);
        Assert.DoesNotContain("players", widget);
        Assert.Equal(0, servers.ActiveInstances[id].MaxPlayers);
        Assert.NotNull(servers.ActiveInstances[id].StateSince);
    }
}
