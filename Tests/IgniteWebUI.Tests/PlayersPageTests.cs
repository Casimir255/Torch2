using System.Collections.Concurrent;
using System.Text.Json;
using Bunit;
using Bunit.TestDoubles;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteManager.Panel;
using IgniteWebUI.Components.Instances;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>The Players page of a server, with a machine that answers like a manager would.</summary>
public sealed class PlayersPageTests : IAsyncLifetime
{
    private const string Id = "00000000-0000-0000-0000-000000aaaaaa";

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-players-").FullName;
    private readonly BunitContext _browser = new();
    private readonly ConcurrentQueue<FeatureRequest> _asked = [];
    private List<ServerPlayer> _players =
    [
        new() { Id = "1", Name = "Ann", IsOnline = true, Rank = "Admin", SinceUtc = DateTime.UtcNow.AddHours(-2), Details = { ["Faction"] = "[RED] Red" }, Actions = ["rank", "kick", "unknown"] },
        new() { Id = "2", Name = "Bob", Rank = "Player", SinceUtc = DateTime.UtcNow.AddDays(-3), ProfileUrl = "https://example.com/2", Actions = ["rank"] },
        new() { Id = "3", IsBanned = true, ProfileUrl = "javascript:alert(1)", Actions = ["unban"] }
    ];
    private WebApplication _app = default!;
    private HubConnection _machine = default!;

    private T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        var config = new IgniteWebUICfg();
        config.Network.UseHttpsRedirection = false;
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], config, _folder);
        await _app.StartAsync();

        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
        _browser.Services.AddSingleton(Get<MachineRegistry>());
        _browser.Services.AddScoped<InstanceCommandService>();
        _browser.AddAuthorization().SetAuthorized("Garrison");
        _browser.Services.AddFallbackServiceProvider(_app.Services);

        _machine = PanelConnection.Build(await PanelIdentity.EnrollAsync(_app.Urls.Single(), Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false));
        _machine.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            var result = OperationResult.Ok(new PlayerList { Players = _players });
            if (request.Operation == MachineOperations.InvokeFeature)
            {
                _asked.Enqueue(request.Payload.Deserialize<FeatureRequest>(MachineProtocol.JsonOptions)!);
                result = OperationResult.Ok("It worked.");
            }

            result.Id = request.Id;
            _ = _machine.InvokeAsync(MachineProtocol.CompleteOperation, result);
        });
        await _machine.StartAsync();
        await _machine.InvokeAsync(MachineProtocol.Hello, new MachineInfo
        {
            MachineName = "Box",
            Games =
            [
                new()
                {
                    Id = "game",
                    Features =
                    [
                        new()
                        {
                            Id = WellKnownFeatures.Players,
                            Actions =
                            [
                                new()
                                {
                                    Id = "rank", Name = "Change rank",
                                    Inputs = [new() { Key = PlayerInput.Player }, new() { Key = PlayerInput.Rank, Label = "Rank", Type = SettingType.Choice, Options = ["Player", "Admin"] }]
                                },
                                new() { Id = "kick", Name = "Kick", IsDestructive = true, Inputs = [new() { Key = PlayerInput.Player }] },
                                new() { Id = "unban", Name = "Unban", Inputs = [new() { Key = PlayerInput.Player }] }
                            ]
                        }
                    ]
                }
            ],
            Servers = [new() { Id = Id, Name = "One", GameId = "game", State = ServerState.Running, StateSince = DateTime.UtcNow }]
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _machine.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private IRenderedComponent<MudPopoverProvider> _popups = default!;
    private IRenderedComponent<MudDialogProvider> _dialogs = default!;

    private IRenderedComponent<InstancePlayers> Open()
    {
        _popups = _browser.Render<MudPopoverProvider>();
        _dialogs = _browser.Render<MudDialogProvider>();
        var page = _browser.Render<InstancePlayers>(p => p.Add(i => i.InstanceId, "AAAAAA"));
        page.WaitForAssertion(() => Assert.Contains("Ann", page.Markup), WaitTimeout);
        return page;
    }

    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);

    private static string[] Names(IRenderedComponent<InstancePlayers> page) => [.. page.FindAll("tbody b").Select(b => b.TextContent)];

    private static Task Show(IRenderedComponent<InstancePlayers> page, string filter)
    {
        // bUnit's copy of the page can miss that MudBlazor gave the buttons new click handlers. Drawing the page again corrects it.
        page.Render();
        return page.InvokeAsync(() => page.FindAll(".mud-toggle-item").Single(b => b.TextContent.Trim().StartsWith(filter)).ClickAsync());
    }

    private async Task ChooseAsync(IRenderedComponent<InstancePlayers> page, string player, string action)
    {
        await page.InvokeAsync(() => page.Find($"button[aria-label='Actions for {player}']").ClickAsync());
        _popups.WaitForAssertion(() => Assert.Contains(action, _popups.Markup), WaitTimeout);
        _ = _popups.FindAll(".mud-menu-item").Single(i => i.TextContent.Trim() == action).ClickAsync();
    }

    private async Task AnswerAsync(string button)
    {
        _dialogs.WaitForAssertion(() => Assert.Contains(_dialogs.FindAll(".mud-dialog-actions button"), b => b.TextContent.Trim() == button), WaitTimeout);
        await _dialogs.FindAll(".mud-dialog-actions button").Single(b => b.TextContent.Trim() == button).ClickAsync();
    }

    [Fact]
    public async Task List_ShowsWhoIsOnlineFirstAndCanBeFiltered()
    {
        var page = Open();
        Assert.Equal(["Ann"], Names(page));
        Assert.Contains("[RED] Red", page.Markup);
        Assert.Contains("for 2h 0m", page.Markup);

        await Show(page, "Everyone (3)");
        Assert.Equal(["Ann", "Bob", "Unknown name"], Names(page));
        Assert.Contains("Last seen 3d 0h ago", page.Markup);
        Assert.Contains("https://example.com/2", page.Markup);
        Assert.DoesNotContain("javascript:", page.Markup);

        await Show(page, "Banned (1)");
        Assert.Equal(["Unknown name"], Names(page));

        await Show(page, "Everyone");
        await page.InvokeAsync(() => page.Find("input[aria-label='Search players']").Input("BO"));
        Assert.Equal(["Bob"], Names(page));
    }

    [Fact]
    public async Task Kick_AsksFirstAndSaysWhoDidIt()
    {
        var page = Open();
        await ChooseAsync(page, "Ann", "Kick");
        await AnswerAsync("Cancel");
        Assert.Empty(_asked);

        // An action that the game never described isn't offered.
        Assert.DoesNotContain("unknown", _popups.Markup);

        await ChooseAsync(page, "Ann", "Kick");
        _players = [];
        await AnswerAsync("Kick");
        page.WaitForAssertion(() => Assert.Contains("Nobody is online", page.Markup), WaitTimeout);
        var asked = Assert.Single(_asked);
        Assert.Equal((WellKnownFeatures.Players, "kick", "Garrison"), (asked.Feature, asked.Action, asked.User));
        Assert.Equal("1", asked.Args.GetProperty(PlayerInput.Player).GetString());
    }

    [Fact]
    public async Task RunningServer_IsAskedForThePageOfAllServers()
    {
        var directory = Get<PlayerDirectory>();
        for (var i = 0; i < 200 && (await directory.GetAsync()).Count == 0; i++)
            await Task.Delay(100);
        var players = await directory.GetAsync();
        Assert.Equal(["1", "2", "3"], players.Select(p => p.Id).Order());
        Assert.Equal("Ann", Assert.Single(players, p => p.IsOnline).Name);
    }

    [Fact]
    public async Task Rank_StartsWithTheCurrentOne()
    {
        var page = Open();
        await ChooseAsync(page, "Ann", "Change rank");
        await AnswerAsync("Change rank");
        page.WaitForAssertion(() => Assert.Single(_asked), WaitTimeout);
        Assert.Equal("Admin", _asked.Single().Args.GetProperty(PlayerInput.Rank).GetString());
    }

    [Fact]
    public async Task StoppedServer_SaysSo()
    {
        var page = Open();
        await _machine.InvokeAsync(MachineProtocol.ReportServers, new List<ServerSnapshot> { new() { Id = Id, Name = "One", GameId = "game" } });
        page.WaitForAssertion(() => Assert.Contains("The server isn't running", page.Markup), WaitTimeout);
        Assert.DoesNotContain("Ann", page.Markup);
    }
}
