using System.Reflection;
using Bunit;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using IgniteWebUI.Components.Instances;
using IgniteWebUI.Components.Layout;
using IgniteWebUI.Components.Pages;
using IgniteWebUI.Configs;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.ModServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>What people with different roles see, and the pages where roles are changed.</summary>
public sealed class AccessPagesTests : IAsyncLifetime
{
    private const string One = "00000000-0000-0000-0000-000000aaaaaa";
    private const int Everyone = 1, Viewer = 2, Moderator = 3;

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-access-pages-").FullName;
    private readonly BunitContext _browser = new();
    private WebApplication _app = default!;
    private Caller _owner = default!;

    private AccessService Store => _app.Services.GetRequiredService<AccessService>();
    private MyAccess Mine => _browser.Services.GetRequiredService<MyAccess>();

    public async ValueTask InitializeAsync()
    {
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], new IgniteWebUICfg(), _folder);
        await _app.Services.GetRequiredService<InstanceManager>().SyncServersAsync("machine", "Box", "", [new ServerSnapshot { Id = One, Name = "One", GameId = "game" }]);
        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private async Task SignInAsOwnerAsync()
    {
        _owner = Caller.User(await _browser.SignInAsync(_app, "Owner"), "Owner");
        Finish();
    }

    private async Task<int> SignInAsAsync(string name, params int[] roles)
    {
        var owner = (await _app.Services.GetRequiredService<AccountService>().CreateAsync(Caller.Website, "Owner", TestLogin.Password)).User!;
        _owner = Caller.User(owner.Id, owner.Name);
        var id = await _browser.SignInAsync(_app, name);
        Assert.Null(await Store.SetRolesAsync(_owner, id, roles));
        Finish();
        return id;
    }

    private void Finish()
    {
        _browser.Services.AddScoped<CurrentPage>();
        _browser.Services.AddFallbackServiceProvider(_app.Services);
        _browser.Render<MudBlazor.MudPopoverProvider>();
    }

    private Task<List<Models.Database.HistoryEntry>> HistoryAsync() => _app.Services.GetRequiredService<HistoryService>().GetAsync(null, null, 100);

    [Fact]
    public void EveryPage_SaysWhoMayOpenIt() => Assert.All(
        typeof(Program).Assembly.GetTypes().Where(t => t.GetCustomAttributes<RouteAttribute>().Any()),
        page => Assert.True(page.GetCustomAttribute<NeedsAttribute>() != null || page.GetCustomAttribute<AllowAnonymousAttribute>() != null, $"{page.Name} has no [Needs]"));

    [Fact]
    public async Task WithoutARole_ThereIsOnlyAHomePageThatSaysWhomToAsk()
    {
        var id = await SignInAsAsync("Vic");
        var menu = _browser.Render<NavMenu>();
        Assert.DoesNotContain("/users", menu.Markup);
        Assert.DoesNotContain("/instances", menu.Markup);

        var home = _browser.Render<Home>();
        Assert.Contains("Welcome, Vic", home.Markup);
        Assert.Contains("Ask Owner for one", home.Markup);

        // The layout draws the page again when this changes.
        var version = Mine.Version;
        Assert.Null(await Store.SetRolesAsync(_owner, id, [Viewer]));
        Assert.NotEqual(version, Mine.Version);
        Assert.True(Mine.HasAnything);
        Assert.False(Mine.MayOpen(typeof(Users)));
        Assert.True(Mine.MayOpen(typeof(ConsoleViewer), Mine.Servers.Single()));
        Assert.False(Mine.MayOpen(typeof(InstanceFiles), Mine.Servers.Single()));
    }

    [Fact]
    public async Task PageGate_HidesPagesThatSomebodyMayNotOpen()
    {
        await SignInAsAsync("Vic", Viewer);
        var page = _browser.Services.GetRequiredService<CurrentPage>();
        IRenderedComponent<PageGate> Open(Type type)
        {
            (page.Type, page.IsOnServer) = (type, false);
            return _browser.Render<PageGate>(p => p.AddChildContent("<b>secret</b>"));
        }

        Assert.DoesNotContain("secret", Open(typeof(Users)).Markup);
        Assert.Contains("secret", Open(typeof(Home)).Markup);
        Assert.DoesNotContain("secret", Open(typeof(string)).Markup); // Says nothing about who may see it.
    }

    [Fact]
    public async Task Roles_CanBeAddedAndChanged()
    {
        await SignInAsOwnerAsync();
        _browser.Services.GetRequiredService<NavigationManager>().NavigateTo("/roles?role=0");
        var page = _browser.Render<Roles>();
        page.Find(".role-editor input[type=text]").Input("Night shift");
        page.Find("input[aria-label='Start and stop']").Change(true);
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click();
        page.WaitForAssertion(() => Assert.Contains(Store.Rules.Roles, r => r.Name == "Night shift"));

        var role = Store.Rules.Roles.Single(r => r.Name == "Night shift");
        Assert.Equal([Permissions.StartStop, Permissions.ViewServer], role.Permissions.Order());
        page.WaitForAssertion(() => Assert.EndsWith($"/roles?role={role.Id}", _browser.Services.GetRequiredService<NavigationManager>().Uri));
        await page.InvokeAsync(() => Store.SaveRoleAsync(_owner, role with { Permissions = [Permissions.ViewServer, Permissions.ReadLogs] }));
        Assert.Contains(await HistoryAsync(), h => h.Action == "changed the role Night shift (allows Read logs; no longer allows Start and stop)");
    }

    [Fact]
    public async Task Exceptions_ShowWhatFollowsBeforeTheyAreSaved()
    {
        await SignInAsOwnerAsync();
        var navigation = _browser.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo($"/instances/{One}/access?role={Viewer}");
        var page = _browser.Render<InstanceAccess>(p => p.Add(a => a.InstanceId, One));
        string Result(string name) => page.FindAll(".permission-row").Single(r => r.QuerySelector("b")!.TextContent == name).QuerySelector(".result")!.TextContent;
        Assert.Contains("From the role Viewer", Result("Read logs"));
        Assert.Contains("Not in the role", Result("Start and stop"));

        page.Find("[aria-label='Read logs'] .deny").Click();
        page.Find("[aria-label='Start and stop'] .allow").Click();
        Assert.StartsWith("Not allowed", Result("Read logs").Trim());
        Assert.Contains("Exception here", Result("Start and stop"));
        Assert.Empty(Store.Rules.Exceptions);

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Save").Click();
        page.WaitForAssertion(() => Assert.Single(Store.Rules.Exceptions));
        page.WaitForAssertion(() => Assert.Contains(HistoryAsync().Result, h => h.ServerId == One && h.Action == "changed the exceptions of the role Viewer (allowed Start and stop; denied Read logs)"));

        page.Find("[aria-label='View server'] .deny").Click();
        Assert.Contains("Needs View server", Result("Start and stop"));
    }

    [Fact]
    public async Task Users_OnlyOffersWhatThePersonMayDo()
    {
        var id = await SignInAsAsync("Vic", Moderator);
        Assert.Null(await Store.SaveRoleAsync(_owner, Store.Rules.Find(Moderator)! with { Permissions = [Permissions.ManageRoles] }));
        await _app.Services.GetRequiredService<AccountService>().CreateAsync(_owner, "Zoe", TestLogin.Password);

        var page = _browser.Render<Users>();
        var rows = page.FindAll("tbody tr");
        Assert.Equal(["Owner", "Vic", "Zoe"], rows.Select(r => r.QuerySelector("b")!.TextContent));
        Assert.DoesNotContain("Change roles", rows[0].TextContent);
        Assert.Contains("Change roles", rows[2].TextContent);
        Assert.Contains("No role yet", rows[2].TextContent);
        Assert.DoesNotContain("Add user", page.Markup);

        // The history says what changed for whom.
        Assert.Contains(await HistoryAsync(), h => h.Action == "gave Vic the role Moderator" && h.UserName == "Owner");
        Assert.Equal(id, Mine.Caller.UserId);
    }

    [Fact]
    public async Task Preview_ShowsWhatARoleAllowsAndChangesNothing()
    {
        await SignInAsOwnerAsync();
        var banner = _browser.Render<IgniteWebUI.Components.Shared.PreviewBanner>();
        Assert.DoesNotContain("Viewer", banner.Markup);
        Mine.Show(new Preview("Viewer", null, Viewer));
        banner.WaitForAssertion(() => Assert.Contains("This is what <b>Viewer</b> allows", banner.Markup));
        Assert.False(Mine.MayOpen(typeof(Users)));
        Assert.True(Mine.CanView(Mine.Servers.Single()));
        Assert.Equal(AccessService.OnlyLooking, await Store.DeleteRoleAsync(Mine.Caller, Moderator));
        Mine.Show(null);
        Assert.True(Mine.MayOpen(typeof(Users)));
    }

    [Fact]
    public async Task ModLists_NeedAPermissionToChange()
    {
        var id = await SignInAsAsync("Vic", Viewer);
        using var scope = _app.Services.CreateScope();
        IModsService lists = new GuardedModsService(scope.ServiceProvider.GetRequiredService<ModsService>(), Mine);
        await Assert.ThrowsAnyAsync<Exception>(() => lists.CreateFromModsAsync("Mine", []));
        Assert.Empty(await lists.GetAllModListsAsync());

        Assert.Null(await Store.SaveRoleAsync(_owner, Store.Rules.Find(Viewer)! with { Permissions = [Permissions.ManageModLists] }));
        await lists.CreateFromModsAsync("Mine", []);
        Assert.Single(await lists.GetAllModListsAsync());
        Assert.Contains(await HistoryAsync(), h => h.UserId == id && h.Action.Contains("Mine"));
    }

    [Fact]
    public async Task PluginPermissions_AreAddedToTheOthers()
    {
        var id = await SignInAsAsync("Vic", Viewer);
        var catalog = _app.Services.GetRequiredService<PermissionCatalog>();
        catalog.Learn(new PluginStatus { Choice = new() { Id = "votes", Name = "Votes" }, Permissions = [new() { Id = "reset", Name = "Reset votes", Careful = "Gone for good" }] });
        var reset = Assert.Single(catalog.All, p => p.Group == "Plugin: Votes");
        Assert.True(reset.OnServers);

        var vic = Caller.User(id, "Vic");
        Assert.False(Store.DescribeForPlugin(vic, "votes", One).Can("reset"));
        Assert.Null(await Store.SaveRoleAsync(_owner, Store.Rules.Find(Viewer)! with { Permissions = [Permissions.ViewServer, reset.Id, "plugin:votesmore/other"] }));
        var user = Store.DescribeForPlugin(vic, "votes", One);
        Assert.Equal("Vic", user.Name);
        Assert.Equal(["reset"], user.Permissions);
        Assert.False(user.Can(""));
        Assert.True(Mine.CanInPlugin("votes", "reset", Mine.Servers.Single()));
        Assert.False(Mine.CanInPlugin("votes", "", Mine.Servers.Single()));
        Assert.True(Store.DescribeForPlugin(_owner, "votes", One).MayDoEverything);
    }
}
