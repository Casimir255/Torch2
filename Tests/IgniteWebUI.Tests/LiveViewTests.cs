using Bunit;
using IgniteAPI.DTOs.Chat;
using IgniteAPI.DTOs.Logs;
using IgniteAPI.Machines;
using IgniteWebUI.Components;
using IgniteWebUI.Components.Live;
using IgniteWebUI.Configs;
using IgniteWebUI.Services;
using IgniteWebUI.Services.InstanceServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using MudBlazor.Services;
using System.Text.Json;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>Tests for the lists on the log and chat pages.</summary>
public sealed class LiveViewTests : IAsyncLifetime
{
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-live-").FullName;
    private readonly BunitContext _browser = new();
    private WebApplication _app = default!;
    private readonly InstanceLogService _logs;
    private readonly InstanceChatService _chat;
    private int _count;

    public LiveViewTests()
    {
        var config = new IgniteWebUICfg();
        config.Logging.EnableInstanceLogging = false;
        config.Logging.InstanceLogViewerMaxEntries = 700;
        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
        var servers = new InstanceManager(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<InstanceManager>.Instance);
        _logs = new InstanceLogService(config, servers);
        _chat = new InstanceChatService(config);
        _browser.Services.AddSingleton(servers).AddSingleton(_logs).AddSingleton(_chat).AddScoped<VisitorTime>();
    }

    public async ValueTask InitializeAsync()
    {
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], new IgniteWebUICfg(), _folder);
        await _browser.SignInAsync(_app);
        _browser.Render<MudPopoverProvider>();
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private void Log(string message, string level = "Info", string server = "One", string logger = "Game.Core") =>
        _logs.Append(server, new LogLine { LoggerName = logger, Level = level, Message = message, Timestamp = Start.AddSeconds(_count++) }, server);

    private static List<string> Rows(IRenderedComponent<LogView> view) => [.. view.FindAll(".live-row .live-text").Select(r => r.TextContent.Trim())];

    private static Task Press(IRenderedComponent<LogView> view, string label) =>
        view.FindAll("button").First(b => b.TextContent.Trim().StartsWith(label)).ClickAsync();

    [Fact]
    public async Task Levels_IncludeEverythingWorseWhateverTheGameCallsThem()
    {
        foreach (var level in new[] { "Trace", "Information", "Warning", "Error", "Critical" })
            Log(level, level);
        var view = _browser.Render<LogView>();
        Assert.Equal(["Information", "Warning", "Error", "Critical"], Rows(view));
        await Press(view, "All levels");
        Assert.Equal(5, Rows(view).Count);

        await Press(view, "Warnings and errors");
        Assert.Equal(["Warning", "Error", "Critical"], Rows(view));
        await Press(view, "Errors");
        Assert.Equal(["Error", "Critical"], Rows(view));
    }

    [Fact]
    public async Task Sources_CanBeChosenTogetherAndCountWithTheLevel()
    {
        Log("game", logger: "Keen");
        Log("game detail", "Debug", logger: "Keen");
        Log("ignite", logger: "IgniteSE1.Services.GameService");
        Log("plugin", "Warn", logger: "Welcome");
        var view = _browser.Render<LogView>();
        List<string> Sources() => [.. view.FindAll("[aria-label=From] button").Select(b => b.TextContent.Trim())];
        Assert.Equal(["Ignite 1", "Keen 1", "Plugins 1"], Sources());

        await Press(view, "Keen");
        Assert.Equal(["game"], Rows(view));
        await Press(view, "All levels");
        Assert.Equal(["game", "game detail"], Rows(view));
        Assert.Equal(["Ignite 1", "Keen 2", "Plugins 1"], Sources());

        await Press(view, "Ignite");
        Assert.Equal(["game", "game detail", "ignite"], Rows(view));
        await Press(view, "Keen");
        Assert.Equal(["ignite"], Rows(view));

        // New lines from elsewhere don't count as new while reading.
        await view.InvokeAsync(() => view.FindComponent<LiveList<LogLine>>().Instance.Scrolled(false));
        Log("hidden", logger: "Keen");
        Log("shown", logger: "IgniteSE1.X");
        view.WaitForAssertion(() => Assert.Contains("1 new", view.Markup));
    }

    [Fact]
    public async Task LongMessages_OpenWhenAsked()
    {
        Log("It broke\r\n   at One()\r\n   at Two()", "Error");
        var view = _browser.Render<LogView>();
        Assert.DoesNotContain("Two()", view.Markup);

        await Press(view, "2 more lines");
        Assert.Contains("Two()", view.Markup);
        await Press(view, "Show less");
        Assert.DoesNotContain("Two()", view.Markup);
    }

    [Fact]
    public void Search_ShowsAMatchInTheHiddenPartOfAMessage()
    {
        Log("Fine");
        Log("It broke\n   at Two()", "Error");
        var view = _browser.Render<LogView>();

        view.Find("input").Input("two()");
        view.WaitForAssertion(() => Assert.Contains("at Two()", Assert.Single(Rows(view))));
    }

    [Fact]
    public async Task Reading_StandsStillAndCountsWhatIsNew()
    {
        Log("first");
        var view = _browser.Render<LogView>();
        var list = view.FindComponent<LiveList<LogLine>>();
        await view.InvokeAsync(() => list.Instance.Scrolled(false));

        Log("second");
        Log("third");
        view.WaitForAssertion(() => Assert.Contains("2 new", view.Markup));
        Assert.Equal(["first"], Rows(view));

        await Press(view, "2 new");
        view.WaitForAssertion(() => Assert.Equal(["first", "second", "third"], Rows(view)));

        await Press(view, "Pause");
        Log("fourth");
        view.WaitForAssertion(() => Assert.Contains("1 new", view.Markup));
        await Press(view, "Resume");
        view.WaitForAssertion(() => Assert.Equal(4, Rows(view).Count));
    }

    [Fact]
    public async Task OlderLines_AreDrawnWhenAsked()
    {
        for (var i = 0; i < 650; i++)
            Log($"line {i}");
        var view = _browser.Render<LogView>();
        Assert.Equal(500, Rows(view).Count);
        Assert.Equal("line 649", Rows(view)[^1]);

        await Press(view, "Show older lines");
        Assert.Equal(650, Rows(view).Count);
    }

    [Fact]
    public async Task Clear_OnlyEmptiesThePage()
    {
        Log("old");
        var view = _browser.Render<LogView>();
        await Press(view, "Clear");
        view.WaitForAssertion(() => Assert.Empty(Rows(view)));
        Assert.Single(_logs.GetHistory("One"));

        Log("new");
        view.WaitForAssertion(() => Assert.Equal(["new"], Rows(view)));
        await Press(view, "Show cleared lines");
        view.WaitForAssertion(() => Assert.Equal(["old", "new"], Rows(view)));
    }

    [Fact]
    public void OneServer_OnlyShowsItsOwnLines()
    {
        Log("mine");
        Log("other", server: "Two");
        var view = _browser.Render<LogView>(p => p.Add(v => v.ServerId, "One"));
        Log("other again", server: "Two");
        Log("mine again");
        view.WaitForAssertion(() => Assert.Equal(["mine", "mine again"], Rows(view)));
    }

    [Fact]
    public async Task Chat_HasAButtonForEachChannelInUse()
    {
        foreach (var (channel, text) in new[] { ("Global", "hello"), ("GlobalScripted", "restarting"), ("SomethingNew", "hm") })
            _chat.Append("One", new ChatMessage { DisplayName = "Mara", Channel = channel, Message = text, Timestamp = Start.AddSeconds(_count++) }, "One");
        var view = _browser.Render<ChatView>();
        Assert.Equal(["All 3", "Global 1", "Server 1", "SomethingNew 1"], view.FindAll(".live-filters button").Select(b => b.TextContent.Trim()));

        await view.FindAll(".live-filters button")[2].ClickAsync();
        Assert.Equal("Mara: restarting", view.Find(".live-text").TextContent.Trim());
    }

    [Fact]
    public void History_NamesTheServerAndTheLogger()
    {
        // Game servers put the logger's name where the server's name goes.
        var line = new LogLine { InstanceName = "Keen", Level = "Info", Message = "hi", Timestamp = Start };
        _logs.Handle("One", new ServerEvent { Name = ServerEvents.LogHistory, Payload = JsonSerializer.SerializeToElement(new[] { line }, MachineProtocol.JsonOptions) });
        var saved = Assert.Single(_logs.GetHistory("One"));
        Assert.Equal(("One", "Keen"), (saved.InstanceName, saved.LoggerName));
    }
}
