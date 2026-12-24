using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using IgniteManager.Panel;
using IgniteWebUI.Components.Instances;
using IgniteWebUI.Components.Layout;
using IgniteWebUI.Components.WorldSettings;
using IgniteWebUI.Configs;
using IgniteWebUI.Logging;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Files;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>Where one permission ends and another one is needed, with the real website and a machine that says yes to everything.</summary>
public sealed class AccessLimitsTests : IAsyncLifetime
{
    private const string One = "00000000-0000-0000-0000-000000cccccc";
    private const int Everyone = 1, Moderator = 3, Manager = 4, Administrator = 5;

    private static readonly List<SettingField> Fields =
    [
        new() { Key = "world", Label = "World", Type = SettingType.World },
        new() { Key = "text", Label = "Welcome text" },
        new() { Key = "libraries", Label = "Libraries", LoadsPrograms = true }
    ];

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-limits-").FullName;
    private readonly ConcurrentQueue<string> _asked = [];
    private readonly IgniteWebUICfg _config = new();
    private WebApplication _app = default!;
    private HubConnection _machine = default!;
    private Caller _owner = default!;
    private string _machineId = "";
    private bool _silent;

    private T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();
    private AccessService Access => Get<AccessService>();
    private AccountService Accounts => Get<AccountService>();

    public async ValueTask InitializeAsync()
    {
        _config.Network.UseHttpsRedirection = false;
        _config.Logging.LogDirectory = Path.Combine(_folder, "logs");
        Directory.CreateDirectory(_config.Logging.LogDirectory);
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], _config, Path.Combine(_folder, "site"));
        await _app.StartAsync();
        _owner = await AddAsync("Owner");

        var identity = await PanelIdentity.EnrollAsync(_app.Urls.Single(), Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false);
        _machineId = identity.MachineId;
        _machine = PanelConnection.Build(identity);
        _machine.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            _asked.Enqueue(request.Operation);
            if (_silent)
                return;
            var result = request.Operation switch
            {
                MachineOperations.GetSettings => OperationResult.Ok(new ServerConfiguration { Name = "One" }),
                MachineOperations.ReadFile or MachineOperations.ReadLogFile => OperationResult.Ok(new FilePart { Data = [1, 2], Size = 2 }),
                MachineOperations.GetPlugins => OperationResult.Ok(new List<PluginStatus>()),
                _ => OperationResult.Ok()
            };
            result.Id = request.Id;
            _ = _machine.InvokeAsync(MachineProtocol.CompleteOperation, result);
        });
        await _machine.StartAsync();
        await _machine.InvokeAsync(MachineProtocol.Hello, new MachineInfo
        {
            MachineName = "Box", Games = [new() { Id = "game", Settings = Fields }],
            Servers = [new() { Id = One, Name = "One", GameId = "game", State = ServerState.Stopped, StateSince = DateTime.UtcNow }]
        });
        for (var i = 0; i < 100 && Get<InstanceManager>().GetInstanceByID(One) == null; i++)
            await Task.Delay(50);
    }

    public async ValueTask DisposeAsync()
    {
        await _machine.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private async Task<Caller> AddAsync(string name, params int[] roles)
    {
        var id = (await Accounts.CreateAsync(Caller.Website, name, TestLogin.Password)).User!.Id;
        if (roles.Length > 0)
            Assert.Null(await Access.SetRolesAsync(_owner, id, roles));
        return Caller.User(id, name);
    }

    /// <summary>Somebody with one role of their own that has exactly these permissions.</summary>
    private async Task<Caller> WithAsync(params string[] permissions)
    {
        var name = $"With {Access.Rules.People.Count}";
        Assert.Null(await Access.SaveRoleAsync(_owner, new Role(0, name, "#112233", 0, false, true, [], [.. permissions])));
        return await AddAsync(name, Access.Rules.Roles.Single(r => r.Name == name).Id);
    }

    private Task<OperationResult> AskAsync(Caller caller, string operation, object? payload = null, string serverId = One) =>
        Get<MachineRegistry>().ExecuteAsync(caller, _machineId, operation, serverId, payload);

    private static ServerConfiguration Change(string key) => new() { Name = "One", Settings = { [key] = SettingValues.ToElement("x") } };

    private Task<List<HistoryEntry>> HistoryAsync() => Get<HistoryService>().GetAsync(null, null, 100);

    private async Task<HttpClient> SignInAsync(string name)
    {
        var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(_app.Urls.Single()) };
        await LogInAsync(browser, name, TestLogin.Password);
        return browser;
    }

    private static async Task LogInAsync(HttpClient browser, string name, string password)
    {
        var html = await browser.GetStringAsync("/login");
        var fields = System.Text.RegularExpressions.Regex.Matches(html, """<input type="hidden" name="([^"]+)" value="([^"]*)"\s*/?>""")
            .ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
        (fields["Form.Name"], fields["Form.Password"]) = (name, password);
        await browser.PostAsync("/login", new FormUrlEncodedContent(fields));
    }

    [Theory]
    [InlineData("text", null)]
    [InlineData("libraries", Permissions.ManagePlugins)]
    [InlineData("Plugins", Permissions.ManagePlugins)] // What a manager from before this calls it.
    [InlineData("world", Permissions.ManageWorlds)]
    public async Task ServerSettings_CanNeedAnotherPermissionToo(string key, string? other)
    {
        var some = await WithAsync(Permissions.ViewServer, Permissions.ChangeSettings);
        Assert.Equal(other == null, (await AskAsync(some, MachineOperations.SaveSettings, Change(key))).Success);
        if (other == null)
            return;
        Assert.Empty(_asked);
        var both = await WithAsync(Permissions.ViewServer, Permissions.ChangeSettings, other);
        Assert.True((await AskAsync(both, MachineOperations.SaveSettings, Change(key))).Success);
    }

    [Fact]
    public async Task NewServer_CanNeedThePluginLibraryToo()
    {
        var creator = await WithAsync(Permissions.CreateServers);
        Task<OperationResult> CreateAsync(Caller caller, string key) =>
            AskAsync(caller, MachineOperations.CreateServer, new CreateServerRequest { GameId = "game", Configuration = Change(key) }, "");
        Assert.True((await CreateAsync(creator, "world")).Success);
        Assert.False((await CreateAsync(creator, "libraries")).Success);
        Assert.False((await CreateAsync(creator, "Plugins")).Success);
        Assert.True((await CreateAsync(await WithAsync(Permissions.CreateServers, Permissions.ManagePlugins), "libraries")).Success);
    }

    [Fact]
    public async Task SettingsPage_OnlyShowsWhatCanBeSaved()
    {
        async Task<string[]> LabelsAsync(string name, params string[] permissions)
        {
            Assert.Null(await Access.SaveRoleAsync(_owner, new Role(0, name, "#112233", 0, false, true, [], [Permissions.ViewServer, Permissions.ChangeSettings, .. permissions])));
            await AddAsync(name, Access.Rules.Roles.Single(r => r.Name == name).Id);
            await using var browser = new BunitContext();
            browser.JSInterop.Mode = JSRuntimeMode.Loose;
            browser.Services.AddMudServices();
            browser.Services.AddSingleton(Get<MachineRegistry>());
            browser.Services.AddScoped<InstanceCommandService>();
            await browser.SignInAsync(_app, name);
            browser.Services.AddFallbackServiceProvider(_app.Services);
            browser.Render<MudPopoverProvider>();
            var page = browser.Render<InstanceSettings>(p => p.Add(s => s.InstanceId, One));
            page.WaitForAssertion(() => Assert.NotEmpty(page.FindComponents<SettingsBrowser>()));
            return [.. page.FindComponent<SettingsBrowser>().Instance.Fields.Select(f => f.Label)];
        }

        var few = await LabelsAsync("Few");
        Assert.Contains("Welcome text", few);
        Assert.DoesNotContain("Libraries", few);
        Assert.DoesNotContain("World", few);
        var all = await LabelsAsync("All", Permissions.ManagePlugins, Permissions.ManageWorlds);
        Assert.Contains("Libraries", all);
        Assert.Contains("World", all);
    }

    [Fact]
    public async Task WebsiteLogs_LeaveOutWhatServersSaid()
    {
        foreach (var name in new[] { "webui", "instances", "chat" })
            await File.WriteAllTextAsync(Path.Combine(_config.Logging.LogDirectory, $"{name}-2026-01-01.log"), name);
        var viewer = await WithAsync(Permissions.ViewMachines);
        var files = Get<LogFileService>();
        var place = files.GetPlaces(viewer).Single(p => p.Kind == LogPlaceKind.Website);
        Assert.Equal(["webui-2026-01-01.log"], (await files.ListAsync(viewer, place)).Files.Select(f => f.Name));
        Assert.Equal(3, (await files.ListAsync(_owner, place)).Files.Count);

        using var browser = await SignInAsync(viewer.Name);
        async Task<HttpStatusCode> SaveAsync(string name) => (await browser.GetAsync(place.Link(new LogFileInfo { Name = name }))).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await SaveAsync("webui-2026-01-01.log"));
        Assert.Equal(HttpStatusCode.NotFound, await SaveAsync("instances-2026-01-01.log"));
        Assert.Equal(HttpStatusCode.NotFound, await SaveAsync("chat-2026-01-01.log"));
    }

    [Fact]
    public async Task PluginPermissions_OfMachinesAreChecked()
    {
        var catalog = Get<PermissionCatalog>();
        catalog.Learn(new PluginStatus
        {
            Choice = new() { Id = "greeter", Name = Permissions.WebsiteGroup },
            Permissions = [new() { Id = "wave", Name = "Wave" }, new() { Id = "wave,administrator", Name = "Odd" }, new() { Id = "a/b", Name = "Odd" }, new() { Id = "wave", Name = "Again" }]
        });
        catalog.Learn(new PluginStatus { Choice = new() { Id = "x,administrator", Name = "Odd" }, Permissions = [new() { Id = "wave", Name = "Odd" }] });

        var added = Assert.Single(catalog.All.Skip(Permissions.All.Count));
        Assert.Equal("plugin:greeter/wave", added.Id);
        Assert.NotEqual(Permissions.WebsiteGroup, added.Group);

        // Nothing else gets into a role either, also not after the roles were read again.
        const string Odd = "plugin:greeter/wave,administrator";
        var ann = await WithAsync(Permissions.ViewServer, Odd, added.Id);
        Assert.Null(await Access.SaveExceptionAsync(_owner, new RoleException(Moderator, One, [Odd, Permissions.ReadLogs], ["x,y"])));
        await Access.LoadAsync();
        Assert.False(Access.Can(ann, Permissions.Administrator));
        Assert.True(Access.Can(ann, added.Id, One));
        var exception = Access.Rules.FindException(Moderator, One)!;
        Assert.Equal([Permissions.ReadLogs], exception.Allow);
        Assert.Empty(exception.Deny);
    }

    [Fact]
    public async Task People_CantTakeFromThoseAboveThem()
    {
        var keeper = await WithAsync(Permissions.ViewServer, Permissions.ManageRoles);
        var boss = await AddAsync("Boss", Manager);
        var below = await AddAsync("Below");
        Assert.True(Access.IsBelow(keeper, Access.Rules.Find(Everyone)!));

        var problem = await Access.SaveExceptionAsync(keeper, new RoleException(Everyone, One, [], [Permissions.ViewServer]));
        Assert.Contains("View server", problem);
        Assert.Contains("Boss", problem);
        Assert.True(Access.Can(boss, Permissions.ViewServer, One));

        // What nobody above them loses is still theirs to change, and an administrator may do all of it.
        Assert.Null(await Access.SaveRoleAsync(_owner, Access.Rules.Find(Everyone)! with { Permissions = [Permissions.ViewServer] }));
        Assert.True(Access.Can(below, Permissions.ViewServer, One));
        Assert.Null(await Access.SaveRoleAsync(keeper, Access.Rules.Find(Everyone)! with { Permissions = [] }));
        Assert.False(Access.Can(below, Permissions.ViewServer, One));
        var admin = await AddAsync("Admin", Administrator);
        Assert.Null(await Access.SaveExceptionAsync(admin, new RoleException(Everyone, One, [], [Permissions.ViewServer])));
    }

    [Fact]
    public async Task SecondBackupFolder_NeedsDownloadBackupsToo()
    {
        var deleter = await WithAsync(Permissions.ViewServer, Permissions.DeleteBackups);
        Assert.False((await AskAsync(deleter, MachineOperations.SaveBackupOptions, new BackupOptions { SecondFolder = @"D:\Mine" })).Success);
        Assert.Empty(_asked);
        Assert.True((await AskAsync(deleter, MachineOperations.SaveBackupOptions, new BackupOptions { KeepSecondFolder = true })).Success);
        var both = await WithAsync(Permissions.ViewServer, Permissions.DeleteBackups, Permissions.DownloadBackups);
        Assert.True((await AskAsync(both, MachineOperations.SaveBackupOptions, new BackupOptions { SecondFolder = @"D:\Mine" })).Success);
    }

    [Fact]
    public async Task History_HasActionsWithoutAnAnswer()
    {
        _silent = true;
        Get<MachineRegistry>().OperationTimeout = TimeSpan.FromMilliseconds(300);
        Assert.False((await AskAsync(_owner, MachineOperations.KillServer)).Success);
        Assert.False((await AskAsync(_owner, MachineOperations.GetPlayers)).Success);
        var entry = Assert.Single(await HistoryAsync(), h => h.ServerId == One);
        Assert.StartsWith("force stopped the server, but", entry.Action);
    }

    [Fact]
    public async Task History_KeepsOnlyTheNameOfACommand()
    {
        async Task<string> RunAsync(string text)
        {
            var request = new FeatureRequest { Feature = WellKnownFeatures.Console, Action = "run", Args = JsonSerializer.SerializeToElement(new { text }) };
            Assert.True((await AskAsync(_owner, MachineOperations.InvokeFeature, request)).Success);
            return (await HistoryAsync())[0].Action;
        }

        Assert.Equal("ran the command !setpassword ...", await RunAsync("  !setpassword\thunter2 now"));
        Assert.Equal("ran the command !save", await RunAsync("!save"));
    }

    [Fact]
    public async Task History_HasDownloadsAndSignIns()
    {
        await File.WriteAllTextAsync(Path.Combine(_config.Logging.LogDirectory, "webui-2026-01-01.log"), "x");
        using var browser = await SignInAsync("Owner");
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(FileTransfers.Link(One, "notes.txt"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"/logs/files/Server/{One}/Keen.log")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(LogDownloads.DayLink(new DateOnly(2026, 1, 1), null))).StatusCode);

        // Twice wrong is one entry, and what was typed as an unknown name isn't kept.
        using var stranger = new HttpClient { BaseAddress = browser.BaseAddress };
        await LogInAsync(stranger, "Owner", "wrong password");
        await LogInAsync(stranger, "Owner", "wrong password");
        await LogInAsync(stranger, "my secret password", "x");

        var history = await HistoryAsync();
        Assert.Contains(history, h => h is { Action: "signed in", UserName: "Owner", ServerId: "" });
        Assert.Contains(history, h => h is { Action: "downloaded the file notes.txt", ServerId: One });
        Assert.Contains(history, h => h is { Action: "downloaded the log file Keen.log", ServerId: One });
        Assert.Contains(history, h => h is { Action: "downloaded the logs of 2026-01-01 of Website", ServerId: "" });
        Assert.Single(history, h => h.Action.Contains("wrong password"));
        Assert.DoesNotContain(history, h => h.UserName.Contains("secret") || h.Action.Contains("secret"));
    }

    [Fact]
    public async Task OwnPassword_NeedsTheCurrentOne()
    {
        const string Next = "my own new password";
        var ann = await AddAsync("Ann");
        Assert.NotNull(await Accounts.ChangePasswordAsync(ann, ann.UserId!.Value, Next));
        Assert.NotNull(await Accounts.ChangePasswordAsync(ann, ann.UserId!.Value, Next, "wrong password"));
        Assert.Null(await Accounts.VerifyAsync("Ann", Next));
        Assert.Null(await Accounts.ChangePasswordAsync(ann, ann.UserId!.Value, Next, TestLogin.Password));
        Assert.NotNull(await Accounts.VerifyAsync("Ann", Next));
    }

    [Fact]
    public async Task OpenPages_AreSignedOutAtOnce()
    {
        var ann = await AddAsync("Ann");
        LoginRevalidation Open(Caller caller)
        {
            var page = new LoginRevalidation(NullLoggerFactory.Instance, Accounts);
            var login = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, $"{caller.UserId}")], "test"));
            page.SetAuthenticationState(Task.FromResult(new AuthenticationState(login)));
            return page;
        }

        async Task<bool> SignedInAsync(LoginRevalidation page) => (await page.GetAuthenticationStateAsync()).User.Identity!.IsAuthenticated;
        using var hers = Open(ann);
        using var other = Open(_owner);
        Assert.Null(await Accounts.SignOutEverywhereAsync(_owner, ann.UserId!.Value));
        Assert.False(await SignedInAsync(hers));
        Assert.True(await SignedInAsync(other));

        using var again = Open(ann);
        Assert.Null(await Accounts.ChangePasswordAsync(_owner, ann.UserId!.Value, "another long password"));
        Assert.False(await SignedInAsync(again));
        using var last = Open(ann);
        Assert.Null(await Accounts.DeleteAsync(_owner, ann.UserId!.Value));
        Assert.False(await SignedInAsync(last));
    }

    [Fact]
    public async Task OpenPage_FollowsWhenRightsOrTheLoginGo()
    {
        var name = (await WithAsync(Permissions.ViewServer)).Name;
        await using var browser = new BunitContext();
        browser.JSInterop.Mode = JSRuntimeMode.Loose;
        browser.Services.AddMudServices();
        var id = await browser.SignInAsync(_app, name);
        var login = browser.AddAuthorization();
        login.SetAuthorized(name);
        login.SetClaims(new Claim(ClaimTypes.NameIdentifier, $"{id}"));
        browser.Services.AddScoped<CurrentPage>();
        browser.Services.AddFallbackServiceProvider(_app.Services);
        var layout = browser.Render<CascadingValue<DisplayMode>>(p => p.Add(c => c.Value, new DisplayMode()).AddChildContent<MainLayout>());
        // Not awaited, because it only ends with the answer.
        _ = layout.InvokeAsync(() => browser.Services.GetRequiredService<IDialogService>().ShowMessageBoxAsync("Ban", "Ban this player?"));
        layout.WaitForAssertion(() => Assert.Contains("Ban this player?", layout.Markup));

        Assert.Null(await Access.SetRolesAsync(_owner, id, []));
        layout.WaitForAssertion(() => Assert.DoesNotContain("Ban this player?", layout.Markup));

        // Without a login there is nothing to show, so it goes to the login page.
        login.SetNotAuthorized();
        layout.WaitForAssertion(() => Assert.Contains("/login?returnUrl=", browser.Services.GetRequiredService<NavigationManager>().Uri));
    }
}
