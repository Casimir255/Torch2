using Bunit;
using Bunit.TestDoubles;
using IgniteAPI.Machines;
using IgniteWebUI.Components.Pages;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>What the website remembers about the players of all servers, in its real database, and the page that shows it.</summary>
public sealed class PlayerDirectoryTests : IAsyncLifetime
{
    private const string One = "00000000-0000-0000-0000-000000aaaaaa";
    private const string Two = "00000000-0000-0000-0000-000000bbbbbb";
    private static readonly DateTime Now = DateTime.UtcNow;

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-directory-").FullName;
    private WebApplication _app = default!;

    private PlayerDirectory Players => _app.Services.GetRequiredService<PlayerDirectory>();

    private async Task StartAsync()
    {
        var config = new IgniteWebUICfg();
        config.Network.UseHttpsRedirection = false;
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], config, _folder);
    }

    private Task SyncAsync(params ServerSnapshot[] servers) =>
        _app.Services.GetRequiredService<InstanceManager>().SyncServersAsync("machine", "Box", "", servers);

    private static ServerSnapshot Server(string id, string name, ServerState state = ServerState.Running) =>
        new() { Id = id, Name = name, GameId = "game", State = state, StateSince = Now };

    private Task RecordAsync(string server, params ServerPlayer[] players) => Players.RecordAsync(server, "game", new PlayerList { Players = [.. players] }, Now);

    private static ServerPlayer Player(string id, string name, int hoursAgo, bool online = false, bool banned = false, string rank = "Player") => new()
    {
        Id = id, Name = name, IsOnline = online, IsBanned = banned, Rank = rank, SinceUtc = Now.AddHours(-hoursAgo), ProfileUrl = $"https://example.com/{id}"
    };

    public async ValueTask InitializeAsync()
    {
        await StartAsync();
        await SyncAsync(Server(One, "First"), Server(Two, "Second"));
        await RecordAsync(One, Player("1", "Ann", 5, rank: "Admin"), Player("2", "Bob", 50, banned: true));
        await RecordAsync(Two, Player("1", "Annie", 1, online: true), new ServerPlayer { Id = "3", IsBanned = true });
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private async Task<PlayerOverview> FindAsync(string id) => Assert.Single(await Players.GetAsync(_ => true), p => p.Id == id);

    [Fact]
    public async Task OnePersonOnTwoServers_IsOneEntryWithTheLatestServerFirst()
    {
        var ann = await FindAsync("1");
        Assert.Equal(["Second", "First"], ann.Servers.Select(s => s.ServerName));
        Assert.Equal(("Annie", true), (ann.Name, ann.IsOnline));
        Assert.Equal("Admin", ann.Servers[1].Player.Rank);

        // Leaving one server and joining the other moves them.
        await RecordAsync(Two, Player("1", "Annie", 2));
        await RecordAsync(One, Player("1", "Ann", 0, online: true));
        Assert.Equal("First", (await FindAsync("1")).Latest.ServerName);
    }

    [Fact]
    public async Task StoppedServer_KeepsItsPlayersButNobodyIsOnline()
    {
        await SyncAsync(Server(One, "First"), Server(Two, "Second", ServerState.Stopped));
        var ann = await FindAsync("1");
        Assert.False(ann.IsOnline);
        Assert.Equal("Second", ann.Latest.ServerName);
        Assert.Equal(Now, ann.LastSeen);
    }

    [Fact]
    public async Task Restart_KeepsThePlayers()
    {
        await _app.DisposeAsync();
        await StartAsync();
        Assert.Equal(["1", "2", "3"], (await Players.GetAsync(_ => true)).Select(p => p.Id).Order());
        Assert.Equal(1, (await FindAsync("2")).Bans);
    }

    [Fact]
    public async Task AnotherWorld_KeepsTheVisitButNotTheBanAndRank()
    {
        await RecordAsync(One, Player("4", "Dan", 1));
        var bob = (await FindAsync("2")).Latest.Player;
        Assert.Equal((false, "", Now.AddHours(-50)), (bob.IsBanned, bob.Rank, bob.LastSeen));

        // An older visit doesn't replace a newer one.
        await RecordAsync(One, Player("4", "Dan", 90));
        Assert.Equal(Now.AddHours(-1), (await FindAsync("4")).LastSeen);
    }

    [Fact]
    public async Task ShortenedList_SaysNothingAboutTheRest()
    {
        await Players.RecordAsync(One, "game", new PlayerList { IsShortened = true, Players = [Player("4", "Dan", 1)] }, Now);
        Assert.Equal(1, (await FindAsync("2")).Bans);
    }

    [Fact]
    public async Task DeletedServer_TakesItsPlayersAlong()
    {
        await SyncAsync(Server(One, "First"));
        Assert.Equal(["1", "2"], (await Players.GetAsync(_ => true)).Select(p => p.Id).Order());
        Assert.Equal("First", Assert.Single((await FindAsync("1")).Servers).ServerName);
    }

    [Fact]
    public async Task Page_ShowsTheLastServerAndOpensTheOthers()
    {
        await using var browser = new BunitContext();
        browser.JSInterop.Mode = JSRuntimeMode.Loose;
        browser.Services.AddMudServices();
        await browser.SignInAsync(_app);
        browser.Services.AddFallbackServiceProvider(_app.Services);
        browser.Render<MudPopoverProvider>();

        var page = browser.Render<Players>();
        page.WaitForAssertion(() => Assert.Contains("Annie", page.Markup), TimeSpan.FromSeconds(20));
        Assert.Equal(["Annie", "Bob", "Unknown name"], page.FindAll("tbody b").Select(b => b.TextContent));
        Assert.Contains("+1 more", page.Markup);
        Assert.Contains("Never seen", page.Markup);
        Assert.DoesNotContain("Admin", page.Markup);

        await page.InvokeAsync(() => page.Find("tbody tr").ClickAsync());
        page.WaitForAssertion(() => Assert.Contains("Admin", page.Find(".player-servers").TextContent), TimeSpan.FromSeconds(20));
        Assert.Contains("/instances/aaaaaa/players", page.Find(".player-servers").InnerHtml);

        // The arrow does the same as the rest of the row.
        await page.InvokeAsync(() => page.Find("button[aria-label='Servers of Annie']").ClickAsync());
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".player-servers")), TimeSpan.FromSeconds(20));
    }
}
