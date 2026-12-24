using System.Text.Json;
using Bunit;
using Torch2.API.Games;
using Torch2.API.Models;
using Torch2.Web.Components.Dashboard;
using Torch2.Web.Configs;
using Torch2.Web.Models;
using Torch2.Web.Models.Contexts;
using Torch2.Web.Services.InstanceServices;
using Torch2.Web.Widgets;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Xunit;

namespace Torch2.Web.Tests;

public sealed class WidgetLayoutTests
{
    private static WidgetPlacement W(int x, int y, int width, int height) => WidgetPlacement.At("w", x, y, width, height);

    private static (int, int)[] Spots(IEnumerable<WidgetPlacement> items) => [.. items.Select(i => (i.X, i.Y))];

    private static void AssertTidy(IReadOnlyList<WidgetPlacement> items)
    {
        foreach (var a in items)
        {
            Assert.InRange(a.X, 0, WidgetLayout.Columns - a.Width);
            Assert.DoesNotContain(items, b => a.Id != b.Id && WidgetLayout.Overlaps(a, b));
            Assert.True(a.Y == 0 || items.Any(b => b.Id != a.Id && WidgetLayout.Overlaps(a with { Y = a.Y - 1 }, b)), "a widget floats");
        }
    }

    [Fact]
    public void MovingDownPastAWidget_TradesPlaces()
    {
        List<WidgetPlacement> items = [W(0, 0, 4, 2), W(0, 2, 4, 2)];
        Assert.Equal([(0, 2), (0, 0)], Spots(WidgetLayout.Change(items, items[0] with { Y = 2 })));
    }

    [Fact]
    public void MovingOntoAWidget_PushesItDown()
    {
        List<WidgetPlacement> items = [W(0, 0, 8, 2), W(8, 0, 4, 2)];
        Assert.Equal([(0, 2), (2, 0)], Spots(WidgetLayout.Change(items, items[1] with { X = 2 })));
    }

    [Fact]
    public void MovingOntoANeighbourOfTheSameSize_TradesPlaces()
    {
        List<WidgetPlacement> items = [W(0, 0, 6, 2), W(6, 0, 6, 2)];
        Assert.Equal([(6, 0), (0, 0)], Spots(WidgetLayout.Change(items, items[1] with { X = 0 })));
    }

    [Fact]
    public void Adding_UsesTheFirstFreePlace()
    {
        var items = WidgetLayout.Add([W(0, 0, 4, 2), W(8, 0, 4, 2)], W(0, 0, 4, 2));
        Assert.Equal((4, 0), Spots(items)[^1]);
    }

    [Fact]
    public void AnyChange_LeavesNoOverlapsOrGaps()
    {
        var random = new Random(1);
        for (var round = 0; round < 300; round++)
        {
            var items = WidgetLayout.Settle([.. Enumerable.Range(0, 10)
                .Select(_ => W(random.Next(-2, 14), random.Next(-2, 12), random.Next(1, 14), random.Next(1, 6)))]);
            AssertTidy(items);
            var changed = items[random.Next(items.Count)] with { X = random.Next(-3, 15), Y = random.Next(-3, 20), Width = random.Next(1, 13) };
            var result = WidgetLayout.Change(items, changed);
            AssertTidy(result);
            Assert.Equal(items.Select(i => i.Id), result.Select(i => i.Id));
        }
    }

    [Fact]
    public void StandardDashboards_AreTidy()
    {
        AssertTidy(DefaultDashboards.Home);
        AssertTidy(DefaultDashboards.Server);
    }
}

public sealed class DashboardTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("torch2-dashboard-").FullName;
    private readonly BunitContext _browser = new();
    private WebApplication _app = default!;

    private T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        var config = new WebsiteConfig();
        config.Network.UseHttpsRedirection = false;
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=Torch2.Web"], config, _folder,
            Path.Combine(AppContext.BaseDirectory, "Plugins"));

        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
        _browser.Services.AddSingleton(Get<Torch2.Web.Services.Machines.MachineRegistry>());
        _browser.Services.AddScoped<InstanceCommandService>();
        _browser.Services.AddScoped<ServerControl>();
        await _browser.SignInAsync(_app);
        _browser.Services.AddFallbackServiceProvider(_app.Services);
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private IRenderedComponent<DashboardGrid> Show(string id, params WidgetPlacement[] widgets) => _browser.Render<DashboardGrid>(p => p
        .Add(d => d.Id, id).Add(d => d.Title, "Test").Add(d => d.Default, widgets));

    private static Task Click(IRenderedComponent<DashboardGrid> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == text).ClickAsync();

    [Fact]
    public void EveryStandardWidget_Exists()
    {
        var catalog = Get<WidgetCatalog>();
        foreach (var widget in DefaultDashboards.Home.Concat(DefaultDashboards.Server))
        {
            var type = catalog.Find(widget.Type);
            Assert.NotNull(type);
            Assert.All(widget.Settings.Keys, name => Assert.Contains(type.Settings, s => s.Name == name));
        }
    }

    [Fact]
    public void Plugin_AddsAWidgetWithItsOwnTargets()
    {
        var type = Get<WidgetCatalog>().Find("fakeplugin.votes");
        Assert.Equal("FakeWebPlugin", type?.Plugin);

        Assert.Contains("12 votes", Show("a", WidgetPlacement.At("fakeplugin.votes", 0, 0, 3, 2, ("Site", "alpha"))).Markup);
        Assert.Contains("Site alpha", Show("a", WidgetPlacement.At("fakeplugin.votes", 0, 0, 3, 2, ("Site", "alpha"))).Markup);
        Assert.Contains("Choose a site", Show("b", WidgetPlacement.At("fakeplugin.votes", 0, 0, 3, 2)).Markup);
    }

    [Fact]
    public void ReadyWidgets_AreGroupedAndCanAllBeShown()
    {
        var groups = Get<WidgetCatalog>().Ready.ToList();
        Assert.Equal([WidgetCategories.OneServer, WidgetCategories.AllServers, WidgetCategories.LogsAndChat, WidgetCategories.Other, "FakeWebPlugin"],
            groups.Select(g => g.Key));
        Assert.Equal(["Alpha votes", "Votes"], groups[^1].Select(r => r.Name));
        Assert.All(groups.SelectMany(g => g), r => Assert.NotEmpty(r.Description));

        Get<InstanceManager>().ActiveInstances["server-1"] = new TorchInstance
        {
            InstanceID = "server-1", Name = "One", ServerStatus = ServerStatusEnum.Running, PlayersOnline = 5
        };
        foreach (var ready in groups.SelectMany(g => g))
        {
            var page = _browser.Render<DashboardGrid>(p => p
                .AddCascadingValue(new InstanceContext { InstanceId = "server-1" })
                .Add(d => d.Id, "ready").Add(d => d.Title, "Test").Add(d => d.Default, [ready.Placement]));
            Assert.Contains(ready.Name, page.Find(".widget h2").TextContent);
            Assert.DoesNotContain("stopped working", page.Markup);
            Assert.DoesNotContain("is gone", page.Markup);
        }
    }

    [Fact]
    public async Task ReadyWidget_KeepsItsSettingsAndTitle()
    {
        var page = Show("a");
        await Click(page, "Edit");
        await page.InvokeAsync(() => page.Instance.Drag("fakeplugin.votes/Alpha votes", 0, 0, false));
        await page.InvokeAsync(() => page.Instance.EndDrag(true));
        Assert.Contains("12 votes", page.Markup);
        Assert.Contains("Alpha votes", page.Find(".widget h2").TextContent);
    }

    [Fact]
    public void BrokenOrMissingWidget_LeavesTheOthersAlone()
    {
        var page = Show("a",
            WidgetPlacement.At("fakeplugin.votes", 0, 0, 3, 2, ("Site", "alpha"), ("Broken", true)),
            WidgetPlacement.At("gone.widget", 3, 0, 3, 2),
            WidgetPlacement.At("core.note", 6, 0, 3, 2, ("Text", "Still here")));
        Assert.Contains("stopped working", page.Markup);
        Assert.Contains("isn't installed", page.Markup);
        Assert.Contains("Still here", page.Markup);
    }

    [Fact]
    public async Task Dragging_IsKeptOnlyAfterSaving()
    {
        var a = WidgetPlacement.At("core.note", 0, 0, 4, 2);
        var b = WidgetPlacement.At("core.note", 4, 0, 4, 2);
        var page = Show("a", a, b);
        var other = Show("a", a, b);

        await page.InvokeAsync(() => page.Instance.Drag(a.Id.ToString(), 8, 0, false));
        Assert.Contains("--x:1;", page.Find($"[data-id='{a.Id}']").GetAttribute("style"));

        await Click(page, "Edit");
        await page.InvokeAsync(() => page.Instance.Drag(a.Id.ToString(), 8, 0, false));
        await page.InvokeAsync(() => page.Instance.EndDrag(true));
        Assert.Contains("--x:9;", page.Find($"[data-id='{a.Id}']").GetAttribute("style"));
        await Click(page, "Cancel");
        Assert.Contains("--x:1;", page.Find($"[data-id='{a.Id}']").GetAttribute("style"));

        await Click(page, "Edit");
        await page.InvokeAsync(() => page.Instance.Drag(a.Id.ToString(), 8, 0, false));
        await page.InvokeAsync(() => page.Instance.EndDrag(true));
        await Click(page, "Save");
        other.WaitForAssertion(() => Assert.Contains("--x:9;", other.Find($"[data-id='{a.Id}']").GetAttribute("style")));
        Assert.Equal(8, new DashboardStore(_folder, NullLogger<DashboardStore>.Instance).Load("a")!.Single(w => w.Id == a.Id).X);
    }

    [Fact]
    public async Task DroppedNewWidget_IsAddedAndACancelledOneIsNot()
    {
        var page = Show("a");
        await Click(page, "Edit");
        await page.InvokeAsync(() => page.Instance.Drag("core.note", 2, 0, false));
        await page.InvokeAsync(() => page.Instance.EndDrag(false));
        Assert.Empty(page.FindAll(".widget"));
        await page.InvokeAsync(() => page.Instance.Drag("core.note", 2, 0, false));
        await page.InvokeAsync(() => page.Instance.EndDrag(true));
        Assert.Single(page.FindAll(".widget"));
    }

    [Fact]
    public async Task Resizing_StopsAtTheSmallestSizeAndTheEdge()
    {
        var log = WidgetPlacement.At("core.log", 6, 0, 6, 4);
        var page = Show("a", log);
        await Click(page, "Edit");
        await page.InvokeAsync(() => page.Instance.Drag(log.Id.ToString(), 1, 1, true));
        Assert.Contains("--x:7;--y:1;--w:3;--h:2;", page.Find(".widget").GetAttribute("style"));
        await page.InvokeAsync(() => page.Instance.Drag(log.Id.ToString(), 20, 5, true));
        Assert.Contains("--x:7;--y:1;--w:6;--h:5;", page.Find(".widget").GetAttribute("style"));
    }

    [Fact]
    public void ServerWidgets_UseThePagesServer()
    {
        Get<InstanceManager>().ActiveInstances["server-1"] = new TorchInstance
        {
            InstanceID = "server-1", Name = "One", TargetWorld = "Red Ship", ServerStatus = ServerStatusEnum.Running
        };
        var widget = WidgetPlacement.At("server.info", 0, 0, 4, 4);
        Assert.Contains("Choose a server", Show("a", widget).Markup);

        var onServerPage = _browser.Render<DashboardGrid>(p => p
            .AddCascadingValue(new InstanceContext { InstanceId = "server-1" })
            .Add(d => d.Id, "b").Add(d => d.Title, "Test").Add(d => d.Default, [widget]));
        Assert.Contains("Red Ship", onServerPage.Markup);
    }

    [Fact]
    public void OldDashboards_AreConvertedAndLeftInPlace()
    {
        var file = Path.Combine(_folder, "layout_dashboard.json");
        File.WriteAllText(file, """
            [
              { "InstanceId": "e3617ae1-9fe8-4a76-9fbf-58abb082f6c0", "WidgetId": "instance.players", "Col": 0, "Row": 1, "ColSpan": 6, "RowSpan": 2, "Visible": true, "Config": { "InstanceId": "server-1", "ShowGraph": true } },
              { "InstanceId": "ff77d6fd-ee5d-4b4f-9bcc-65ad2f93657c", "WidgetId": "core.errors", "Col": 0, "Row": 0, "ColSpan": 6, "RowSpan": 2, "Visible": true, "Config": {} },
              { "InstanceId": "f4fb763b-d5c3-41bd-82e5-3ea3dad28013", "WidgetId": "core.welcome", "Col": 6, "Row": 0, "ColSpan": 6, "RowSpan": 1, "Visible": false, "Config": {} }
            ]
            """);

        var loaded = Get<DashboardStore>().Load(DefaultDashboards.HomeId)!;
        Assert.Equal(["Warnings and errors", "Players"], loaded.OrderBy(w => w.Y).Select(w => w.Title));
        Assert.Equal(["core.log", "server.metric"], loaded.OrderBy(w => w.Y).Select(w => w.Type));
        var metric = Get<WidgetCatalog>().Find("server.metric")!.ReadSettings(loaded.Single(w => w.Type == "server.metric"));
        Assert.Equal("server-1", metric["Server"]);
        Assert.Equal(ServerMetric.Players, metric["Metric"]);
        Assert.Equal(true, metric["ShowGraph"]);
        Assert.False(WidgetLayout.Overlaps(loaded[0], loaded[1]));

        Get<DashboardStore>().Save(DefaultDashboards.HomeId, loaded);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void LogWidget_KeepsItsSourceFromWhenTorch2WasCalledIgnite()
    {
        File.WriteAllText(Path.Combine(_folder, "dashboard_renamed.json"), JsonSerializer.Serialize(
            new[] { WidgetPlacement.At("core.log", 0, 0, 6, 4, ("Source", "Ignite"), ("ShowDebug", true)), WidgetPlacement.At("core.log", 6, 0, 6, 4, ("Source", "Keen")) }));

        var loaded = Get<DashboardStore>().Load("renamed")!;
        Assert.Equal(["Torch2", "Keen"], loaded.OrderBy(w => w.X).Select(w => w.Settings["Source"].GetString()));
        Assert.True(loaded.Single(w => w.X == 0).Settings["ShowDebug"].GetBoolean());
    }
}
