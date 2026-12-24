using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Models;
using IgniteAPI.Plugins;
using IgniteManager.Backups;
using IgniteManager.Configs;
using IgniteManager.Panel;
using IgniteManager.Servers;
using IgniteWebUI.Configs;
using IgniteWebUI.Logging;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Files;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.ModServices;
using IgniteWebUI.Services.Plugins;
using IgniteWebUI.Services.Setup;
using IgniteWebUI.Models.DTOs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>Runs the real website, and for some tests a real manager that connects to it.</summary>
public sealed partial class WebsiteTests : IAsyncLifetime
{
    private const string Password = "correct horse battery";

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-website-").FullName;
    private WebApplication _app = default!;
    private string _url = "";

    private T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        var config = new IgniteWebUICfg();
        config.Network.UseHttpsRedirection = false;
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], config, Path.Combine(_folder, "site"));
        await _app.StartAsync();
        _url = _app.Urls.Single();
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            TestFolder.Delete(_folder);
        }
        catch (UnauthorizedAccessException)
        {
            // Windows keeps a plugin's loaded libraries until the tests end.
        }
    }

    private HttpClient Browser() => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(_url) };

    /// <summary>Loads a page and sends its form back with the given values.</summary>
    private static async Task<HttpResponseMessage> SubmitAsync(HttpClient browser, string page, params (string Name, string Value)[] values)
    {
        var html = await browser.GetStringAsync(page);
        var fields = HiddenInput().Matches(html).ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
        foreach (var (name, value) in values)
            fields[name] = value;
        return await browser.PostAsync(page, new FormUrlEncodedContent(fields));
    }

    [GeneratedRegex("""<input type="hidden" name="([^"]+)" value="([^"]*)"\s*/?>""")]
    private static partial Regex HiddenInput();

    private static Task<HttpResponseMessage> SignInAsync(HttpClient browser, string password, string page = "/login") =>
        SubmitAsync(browser, page, ("Form.Name", "garrison"), ("Form.Password", password));

    private async Task<int> CreateUserAsync()
    {
        var (user, error) = await Get<AccountService>().CreateAsync(Caller.Website, "Garrison", Password);
        Assert.Null(error);
        return user!.Id;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/instances")]
    [InlineData("/machines")]
    [InlineData("/does-not-exist")]
    public async Task Pages_NeedALogin(string page)
    {
        using var browser = Browser();
        var response = await browser.GetAsync(page);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith($"{_url}/login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Port_IsUsedUnlessTheAddressIsSetAnotherWay()
    {
        async Task<string?> AddressAsync(params string[] args)
        {
            await using var app = await Program.CreateAppAsync(
                ["--applicationName=IgniteWebUI", .. args], new IgniteWebUICfg { Port = 7199 }, Path.Combine(_folder, "other"));
            return app.Configuration["urls"];
        }

        Assert.Equal("http://*:7199", await AddressAsync());
        Assert.Equal("http://127.0.0.1:7200", await AddressAsync("--urls=http://127.0.0.1:7200"));
        Assert.Null(await AddressAsync("--http_ports=7201"));
    }

    [Fact]
    public async Task ResetPassword_GivesANewOne()
    {
        var accounts = Get<AccountService>();
        var output = new StringWriter();
        Assert.Equal(1, await PasswordReset.RunAsync(accounts, ["Garrison"], output));
        Assert.Contains("no users yet", output.ToString());

        await CreateUserAsync();
        Assert.Equal(1, await PasswordReset.RunAsync(accounts, [], output));
        Assert.Contains("Users: Garrison", output.ToString());

        output = new StringWriter();
        Assert.Equal(0, await PasswordReset.RunAsync(accounts, ["garrison"], output));
        var password = output.ToString().Split("New password for Garrison: ")[1].Split(Environment.NewLine)[0];
        Assert.NotNull(await accounts.VerifyAsync("Garrison", password));
        Assert.Null(await accounts.VerifyAsync("Garrison", Password));
    }

    [Fact]
    public async Task WrongAddress_ShowsAPage()
    {
        await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, Password);

        var page = await browser.GetAsync("/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.Contains("This page doesn", await page.Content.ReadAsStringAsync());

        var api = await browser.GetAsync("/api/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Empty(await api.Content.ReadAsStringAsync());

        var server = await browser.GetStringAsync("/instances/ZZZZZZ");
        Assert.Contains("This server doesn", server);
    }

    [Theory]
    [InlineData("/hubs/machine/negotiate")]
    [InlineData("/api/instance/update")]
    public async Task Apis_AnswerUnauthorized(string path)
    {
        using var browser = Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync(path, null)).StatusCode);
    }

    [Fact]
    public async Task BlazorConnection_NeedsALogin()
    {
        using var browser = Browser();
        var response = await browser.PostAsync("/_blazor/negotiate?negotiateVersion=1", null);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Setup_NeedsTheCodeAndWorksOnce()
    {
        using var browser = Browser();
        (string, string)[] Values(string code) =>
            [("Form.Code", code), ("Form.Name", "Garrison"), ("Form.Password", Password), ("Form.Repeat", Password)];

        var wrong = await SubmitAsync(browser, "/setup", Values("WRONG"));
        Assert.Contains("setup code", await wrong.Content.ReadAsStringAsync());
        Assert.False(await Get<AccountService>().AnyAsync());

        var created = await SubmitAsync(browser, "/setup", Values(Get<SetupCode>().Value));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/instances")).StatusCode);

        using var other = Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await other.GetAsync("/setup")).StatusCode);
    }

    [Fact]
    public async Task SetupGuide_LeadsFromTheFirstUserToARunningServer()
    {
        using var browser = Browser();
        var created = await SubmitAsync(browser, "/setup",
            ("Form.Code", Get<SetupCode>().Value), ("Form.Name", "Garrison"), ("Form.Password", Password), ("Form.Repeat", Password));
        Assert.EndsWith("/setup-guide", created.Headers.Location!.ToString());
        Assert.Contains("Waiting for the manager", await browser.GetStringAsync("/setup-guide"));
        Assert.Contains("href=\"/setup-guide\"", await browser.GetStringAsync("/"));

        using var manager = await StartManagerAsync();
        await WaitAsync(() => Get<MachineRegistry>().Machines.Count == 1, "the machine");
        Assert.Contains("Create server", await browser.GetStringAsync("/setup-guide"));

        var machine = Get<MachineRegistry>().Machines.Single();
        var result = await Get<MachineRegistry>().ExecuteAsync(Caller.Website, machine.Id, MachineOperations.CreateServer, payload: new CreateServerRequest
        {
            GameId = "app:echo",
            Configuration = new() { Name = "First", Settings = new() { ["port"] = JsonSerializer.SerializeToElement(27016) } }
        });
        Assert.True(result.Success, result.Message);
        await WaitAsync(() => !Get<InstanceManager>().ActiveInstances.IsEmpty, "the server");
        Assert.Contains("Start server", await browser.GetStringAsync("/setup-guide"));

        var server = Get<InstanceManager>().ActiveInstances.Values.Single();
        await Get<MachineRegistry>().ExecuteAsync(Caller.Website, machine.Id, MachineOperations.StartServer, server.InstanceID);
        await WaitAsync(() => !Get<SetupGuide>().IsUnfinished, "the guide to end");
        Assert.Contains("Your server is running", await browser.GetStringAsync("/setup-guide"));
        Assert.DoesNotContain("href=\"/setup-guide\"", await browser.GetStringAsync("/"));
        await manager.StopAsync();
    }

    [Fact]
    public async Task SetupGuide_DoesNotShowOnAWebsiteFromBeforeIt()
    {
        await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, Password);
        Assert.DoesNotContain("href=\"/setup-guide\"", await browser.GetStringAsync("/"));
    }

    [Fact]
    public async Task Login_ChecksThePasswordAndEndsWhenItChanges()
    {
        var id = await CreateUserAsync();
        using var browser = Browser();

        var wrong = await SignInAsync(browser, "wrong password");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/instances")).StatusCode);

        await SignInAsync(browser, Password);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/instances")).StatusCode);

        await Get<AccountService>().ChangePasswordAsync(Caller.Website, id, "another long password");
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/instances")).StatusCode);
    }

    [Fact]
    public async Task Logout_SignsOut()
    {
        await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, Password);

        // Without the page's token this could come from any other website.
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/logout", new FormUrlEncodedContent([]))).StatusCode);

        var html = await browser.GetStringAsync("/machines");
        var token = HiddenInput().Matches(html).First(m => m.Groups[1].Value == "__RequestVerificationToken").Groups[2].Value;
        await browser.PostAsync("/logout", new FormUrlEncodedContent([new("__RequestVerificationToken", token)]));
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/machines")).StatusCode);
    }

    [Theory]
    [InlineData("/machines", "/machines")]
    [InlineData("https://evil.example", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/\t/evil.example", "/")]
    public async Task Login_OnlyReturnsToThisWebsite(string returnUrl, string expected)
    {
        await CreateUserAsync();
        using var browser = Browser();
        var response = await SignInAsync(browser, Password, "/login?ReturnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expected, new Uri(new Uri(_url), response.Headers.Location!).PathAndQuery);
        Assert.Equal(new Uri(_url).Authority, new Uri(new Uri(_url), response.Headers.Location!).Authority);
    }

    [Fact]
    public async Task Login_LimitsGuessing()
    {
        await CreateUserAsync();
        using var browser = Browser();
        for (var i = 0; i < 10; i++)
            await SignInAsync(browser, "wrong password");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(browser, Password)).StatusCode);
    }

    [Fact]
    public async Task Owner_CannotBeRemoved()
    {
        var id = await CreateUserAsync();
        Assert.NotNull(await Get<AccountService>().DeleteAsync(Caller.Website, id));
        var second = (await Get<AccountService>().CreateAsync(Caller.Website, "Second", Password)).User!.Id;
        Assert.NotNull(await Get<AccountService>().DeleteAsync(Caller.Website, id));

        // Once somebody else is the owner, it is an account like any other.
        Assert.Null(await Get<AccessService>().HandOverAsync(Caller.Website, second));
        Assert.Null(await Get<AccountService>().DeleteAsync(Caller.Website, id));
    }

    [Fact]
    public async Task EnrollmentCode_WorksOnce()
    {
        var code = Get<MachineKeys>().CreateCode();
        var identity = await PanelIdentity.EnrollAsync(_url, code.ToLowerInvariant(), "Box", null, allowHttp: false);
        Assert.NotNull(await Get<MachineKeys>().VerifyAsync($"{identity.MachineId}.{identity.Key}"));
        Assert.Null(await Get<MachineKeys>().VerifyAsync($"{identity.MachineId}.wrong"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => PanelIdentity.EnrollAsync(_url, code, "Box", null, allowHttp: false));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PanelIdentity.EnrollAsync(_url, "ABCD-EFGH-JKMN", "Box", null, allowHttp: false));
    }

    [Fact]
    public async Task Enrollment_RefusesUnencryptedAddresses()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => PanelIdentity.EnrollAsync("http://panel.example", "code", "Box", null, allowHttp: false));
        Assert.Contains("--allow-http", error.Message);
    }

    [Fact]
    public async Task MachineKey_DoesNotOpenTheWebsite()
    {
        var identity = await PanelIdentity.EnrollAsync(_url, Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false);
        using var browser = Browser();
        browser.DefaultRequestHeaders.Authorization = new("Bearer", $"{identity.MachineId}.{identity.Key}");
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/machines")).StatusCode);
    }

    [Fact]
    public async Task Machine_CannotSpeakForAnotherMachinesServers()
    {
        var id = Guid.NewGuid().ToString("D");
        var victim = await ConnectAsync("Victim", new ServerSnapshot { Id = id, Name = "Mine", GameId = "x" });
        var attacker = await ConnectAsync("Attacker");

        await attacker.InvokeAsync(MachineProtocol.ReportServers, new List<ServerSnapshot> { new() { Id = id, Name = "Stolen" } });
        await attacker.InvokeAsync(MachineProtocol.ReportEvents, new List<ServerEvent>
        {
            new() { ServerId = id, Name = ServerEvents.Log, Payload = JsonSerializer.SerializeToElement(new { message = "fake" }) }
        });

        Assert.Equal("Mine", Get<InstanceManager>().GetInstanceName(id));
        Assert.Empty(Get<InstanceLogService>().GetHistory(id));
        await victim.DisposeAsync();
        await attacker.DisposeAsync();
    }

    [Fact]
    public async Task Menus_OnlyLinkToPagesThatExist()
    {
        await CreateUserAsync();
        var identity = await PanelIdentity.EnrollAsync(_url, Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false);
        await using var connection = PanelConnection.Build(identity);

        // The settings page asks the machine before it shows anything.
        connection.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            _ = connection.InvokeAsync(MachineProtocol.CompleteOperation, new OperationResult { Id = request.Id, Message = "Not in this test" });
        });
        await connection.StartAsync();
        await connection.InvokeAsync(MachineProtocol.Hello, new MachineInfo
        {
            MachineName = "Box",
            Games = [Game("full", WellKnownFeatures.Worlds, WellKnownFeatures.Chat, WellKnownFeatures.Players, WellKnownFeatures.Backups, "jobs"), Game("plain")],
            Servers =
            [
                new() { Id = "00000000-0000-0000-0000-000000aaaaaa", Name = "Full", GameId = "full" },
                new() { Id = "00000000-0000-0000-0000-000000bbbbbb", Name = "Plain", GameId = "plain" }
            ]
        });

        using var browser = Browser();
        await SignInAsync(browser, Password);
        var links = new HashSet<string>();
        foreach (var page in new[] { "/", "/instances/AAAAAA", "/instances/BBBBBB" })
            links.UnionWith(NavLinks(await browser.GetStringAsync(page)));

        Assert.Contains("/instances/AAAAAA/worlds", links);
        Assert.Contains("/instances/AAAAAA/backups", links);
        Assert.Contains("/instances/AAAAAA/players", links);
        Assert.DoesNotContain("/instances/BBBBBB/players", links);
        Assert.Contains("/instances/AAAAAA/plugins", links);
        Assert.DoesNotContain("/instances/BBBBBB/plugins", links);
        Assert.Contains("/instances/AAAAAA/features/jobs", links);
        Assert.DoesNotContain("/instances/BBBBBB/worlds", links);
        foreach (var link in links)
            Assert.True((await browser.GetAsync(link)).StatusCode == HttpStatusCode.OK, $"{link} doesn't open");

        // Another server opens on the same page, or on its overview when it has no such page.
        Assert.Contains("/instances/BBBBBB/consoleviewer", NavLinks(await browser.GetStringAsync("/instances/AAAAAA/consoleviewer")));
        var onWorlds = NavLinks(await browser.GetStringAsync("/instances/AAAAAA/worlds"));
        Assert.Contains("/instances/BBBBBB", onWorlds);
        Assert.DoesNotContain("/instances/BBBBBB/worlds", onWorlds);

        static GameDescriptor Game(string id, params string[] features) =>
            new() { Id = id, Name = id, SupportsPlugins = id == "full", Features = [.. features.Select(f => new FeatureDescriptor { Id = f, Name = f })] };
    }

    private static List<string> NavLinks(string html) =>
        [.. NavElement().Matches(html).SelectMany(nav => Link().Matches(nav.Value)).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];

    [GeneratedRegex("<nav.*?</nav>", RegexOptions.Singleline)]
    private static partial Regex NavElement();

    [GeneratedRegex("""<a\b[^>]*?\shref="([^"]*)""")]
    private static partial Regex Link();

    private async Task<HubConnection> ConnectAsync(string name, params ServerSnapshot[] servers)
    {
        var identity = await PanelIdentity.EnrollAsync(_url, Get<MachineKeys>().CreateCode(), name, null, allowHttp: false);
        var connection = PanelConnection.Build(identity);
        await connection.StartAsync();
        await connection.InvokeAsync(MachineProtocol.Hello, new MachineInfo { MachineName = name, Servers = [.. servers] });
        return connection;
    }

    [Fact]
    public async Task Manager_RunsServersForTheWebsite()
    {
        using var manager = await StartManagerAsync();
        var registry = Get<MachineRegistry>();
        var instances = Get<InstanceManager>();
        await WaitAsync(() => registry.Machines.Count == 1, "the manager to connect");
        var machine = registry.Machines.Single();
        Assert.Contains(machine.Info.Games, g => g is { Id: "se1", IsAvailable: false } || OperatingSystem.IsWindows());

        async Task<OperationResult> Run(string operation, string server = "", object? payload = null)
        {
            var result = await registry.ExecuteAsync(Caller.Website, machine.Id, operation, server, payload);
            Assert.True(result.Success, result.Message);
            return result;
        }

        var ids = new List<string>();
        foreach (var port in new[] { 1001, 1002 })
        {
            var created = await Run(MachineOperations.CreateServer, payload: new CreateServerRequest
            {
                GameId = "app:echo",
                Configuration = new() { Name = $"Server {port}", Settings = { ["port"] = SettingValues.ToElement(port) } }
            });
            ids.Add(created.Data!.Value.Deserialize<ServerSnapshot>(MachineProtocol.JsonOptions)!.Id);
        }

        foreach (var id in ids)
            await Run(MachineOperations.StartServer, id);
        await WaitAsync(() => ids.All(id => instances.GetInstanceByID(id)?.ServerStatus == ServerStatusEnum.Running), "both servers to run");

        await Run(MachineOperations.InvokeFeature, ids[0], new FeatureRequest
        {
            Feature = "console", Action = "send", Args = JsonSerializer.SerializeToElement(new { text = "hi" })
        });
        var logs = Get<InstanceLogService>();
        await WaitAsync(() => logs.GetHistory(ids[0]).Any(l => l.Message == "echo hi"), "the log line");
        Assert.DoesNotContain(logs.GetHistory(ids[1]), l => l.Message == "echo hi");

        var performance = await Run(MachineOperations.GetPerformance, ids[0], new PerformanceRequest());
        Assert.Equal(ids.Order(), performance.Data!.Value.Deserialize<PerformanceReport>(MachineProtocol.JsonOptions)!.Servers.Select(s => s.ServerId).Order());

        await Run(MachineOperations.StopServer, ids[0]);
        await WaitAsync(() => instances.GetInstanceByID(ids[0])?.ServerStatus == ServerStatusEnum.Stopped, "the first server to stop");
        Assert.Equal(ServerStatusEnum.Running, instances.GetInstanceByID(ids[1])!.ServerStatus);
        await Run(MachineOperations.DeleteServer, ids[0]);
        await WaitAsync(() => instances.GetInstanceByID(ids[0]) == null, "the first server to go");

        // Failures come back as text for the user.
        var refused = await registry.ExecuteAsync(Caller.Website, machine.Id, MachineOperations.DeleteServer, ids[1]);
        Assert.False(refused.Success);
        Assert.Contains("Stop the server", refused.Message);

        // Removing the machine closes its connection, and its key stops working.
        await Get<MachineKeys>().RemoveAsync(machine.Id);
        registry.Drop(machine.Id);
        await instances.RemoveMachineAsync(machine.Id);
        await Task.Delay(2500);
        Assert.Empty(registry.Machines);
        Assert.Empty(instances.ActiveInstances);
        Assert.Equal(ServerState.Running, manager.Services.GetRequiredService<ServerSupervisor>().Get(ids[1]).State);

        await manager.StopAsync();
    }

    [Fact]
    public async Task MachineSettings_AreChangedFromTheWebsite()
    {
        using var manager = await StartManagerAsync();
        var registry = Get<MachineRegistry>();
        await WaitAsync(() => registry.Machines.Count == 1, "the manager to connect");
        var machine = registry.Machines.Single().Id;
        var server = await manager.Services.GetRequiredService<ServerSupervisor>().CreateAsync(new CreateServerRequest
        {
            GameId = "app:echo",
            Configuration = new() { Name = "One", Settings = { ["port"] = SettingValues.ToElement(1004) } }
        });

        // No drive has this much space, so this also turns the warning on.
        var changed = new MachineSettings { Name = "Basement", KeepServersRunning = false, StopTimeoutSeconds = 300, LowDiskGigabytes = 100_000 };
        var result = await registry.ExecuteAsync(Caller.Website, machine, MachineOperations.SaveMachineSettings, payload: changed);
        Assert.True(result.Success, result.Message);
        await WaitAsync(() => registry.Find(machine)!.Info is { MachineName: "Basement", LowDiskFree: > 0 }, "the new name and the warning");
        await WaitAsync(() => Get<InstanceManager>().GetInstanceByID(server.Definition.Id)?.MachineName == "Basement", "the server's machine");
        Assert.Equal("Basement", (await Get<MachineKeys>().ListAsync()).Single().Name);

        await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, Password);
        foreach (var page in new[] { "/", "/instances", "/machines" })
            Assert.Contains("Basement is low on disk space.", await browser.GetStringAsync(page));
        var settings = await browser.GetStringAsync($"/machines/{machine}/settings");
        Assert.Contains("Settings of Basement", settings);
        Assert.Contains("Manager version", settings);

        await registry.ExecuteAsync(Caller.Website, machine, MachineOperations.SaveMachineSettings, payload: new MachineSettings { LowDiskGigabytes = 0 });
        await WaitAsync(() => registry.Find(machine)!.Info is { LowDiskFree: null } info && info.MachineName == Environment.MachineName, "the warning to end");
        await manager.StopAsync();
    }

    [Fact]
    public async Task LogFiles_AreSavedFromEveryMachine()
    {
        using var manager = await StartManagerAsync();
        await WaitAsync(() => Get<MachineRegistry>().Machines.Count == 1, "the manager to connect");
        var server = await manager.Services.GetRequiredService<ServerSupervisor>().CreateAsync(new CreateServerRequest
        {
            GameId = "app:echo",
            Configuration = new() { Name = "Echo: one", Settings = { ["port"] = SettingValues.ToElement(1003) } }
        });
        var id = server.Definition.Id;
        await WaitAsync(() => Get<InstanceManager>().GetInstanceByID(id) != null, "the server");

        var files = Get<LogFileService>();
        var place = files.FindServer(Caller.Website, id)!;
        Assert.Empty((await files.ListAsync(Caller.Website, place)).Files);

        // Big enough to need several parts.
        var content = new byte[FilePart.MaxSize * 2 + 12345];
        new Random(1).NextBytes(content);
        var data = Path.Combine(_folder, "manager", "Servers", id, "data");
        Directory.CreateDirectory(Path.Combine(data, "Logs"));
        await File.WriteAllBytesAsync(Path.Combine(data, "Logs", "Keen-2026-01-01.log"), content);
        await File.WriteAllTextAsync(Path.Combine(data, "secret.log"), "secret");
        var file = Assert.Single((await files.ListAsync(Caller.Website, place)).Files);
        Assert.Equal(content.Length, file.Size);

        await CreateUserAsync();
        using var browser = Browser();
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(place.Link(file))).StatusCode);

        await SignInAsync(browser, Password);
        var response = await browser.GetAsync(place.Link(file));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(content, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);

        foreach (var name in new[] { "secret.log", "../secret.log", "..\\\\secret.log" })
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(place.Link(new LogFileInfo { Name = name }))).StatusCode);

        // A day's files come together, whenever they were last written, and only those.
        await File.WriteAllTextAsync(Path.Combine(data, "Logs", "ignite-2026-01-01.log"), "hello");
        await File.WriteAllTextAsync(Path.Combine(data, "Logs", "ignite-2026-01-02.log"), "other day");
        var day = new DateOnly(2026, 1, 1);
        foreach (var link in new[] { LogDownloads.DayLink(day, id), LogDownloads.DayLink(day, null) })
        {
            using var zip = new ZipArchive(new MemoryStream(await browser.GetByteArrayAsync(link)));
            Assert.Equal(["Echo_ one/Keen-2026-01-01.log", "Echo_ one/ignite-2026-01-01.log"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
            var copy = new MemoryStream();
            await using (var entry = zip.GetEntry("Echo_ one/Keen-2026-01-01.log")!.Open())
                await entry.CopyToAsync(copy);
            Assert.Equal(content, copy.ToArray());
        }

        using (var stranger = Browser())
            Assert.Equal(HttpStatusCode.Redirect, (await stranger.GetAsync(LogDownloads.DayLink(day, id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(LogDownloads.DayLink(day.AddDays(5), id))).StatusCode);

        // The machine's own files and the website's can be asked for too.
        Assert.Equal([LogPlaceKind.Server, LogPlaceKind.Machine, LogPlaceKind.Website], files.GetPlaces(Caller.Website).Select(p => p.Kind));
        foreach (var other in files.GetPlaces(Caller.Website))
            Assert.Null((await files.ListAsync(Caller.Website, other)).Problem);

        await manager.StopAsync();
        await WaitAsync(() => Get<MachineRegistry>().Machines.Count == 0, "the manager to go");
        Assert.StartsWith("The machine isn't connected.", (await files.ListAsync(Caller.Website, place)).Problem);
    }

    [Fact]
    public async Task Backups_AreSavedFromTheirMachine()
    {
        using var manager = await StartManagerAsync();
        await WaitAsync(() => Get<MachineRegistry>().Machines.Count == 1, "the manager to connect");
        var server = await manager.Services.GetRequiredService<ServerSupervisor>().CreateAsync(new CreateServerRequest
        {
            GameId = "se1",
            Configuration = new() { Name = "Space: one", Settings = { ["port"] = SettingValues.ToElement(1004) } }
        });
        var id = server.Definition.Id;
        await WaitAsync(() => Get<InstanceManager>().GetInstanceByID(id) != null, "the server");

        // Doesn't get smaller in a zip, so it needs several parts.
        var content = new byte[FilePart.MaxSize * 2 + 12345];
        new Random(1).NextBytes(content);
        var world = Path.Combine(_folder, "source");
        Directory.CreateDirectory(Path.Combine(world, BackupArchive.WorldFolder));
        await File.WriteAllBytesAsync(Path.Combine(world, BackupArchive.WorldFolder, "Sandbox.sbc"), content);
        var store = manager.Services.GetRequiredService<BackupStore>();
        var backup = new WorldBackup { Id = BackupStore.NewId(DateTime.UtcNow), World = "Home", CreatedUtc = DateTime.UtcNow };
        await store.AddAsync(id, world, new BackupManifest { Backup = backup }, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(store.Folder(id), "..", "secret.zip"), "secret");

        await CreateUserAsync();
        using var browser = Browser();
        var link = BackupDownloads.Link(id, backup);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(link)).StatusCode);

        await SignInAsync(browser, Password);
        var response = await browser.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"Space_ one {backup.Id}.zip", response.Content.Headers.ContentDisposition!.FileNameStar);
        var saved = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(await File.ReadAllBytesAsync(store.ZipPath(id, backup)), saved);
        using (var zip = new ZipArchive(new MemoryStream(saved)))
        {
            var copy = new MemoryStream();
            await using (var entry = zip.GetEntry("World/Sandbox.sbc")!.Open())
                await entry.CopyToAsync(copy);
            Assert.Equal(content, copy.ToArray());
        }

        foreach (var name in new[] { "gone", "../secret", "..\\secret" })
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(BackupDownloads.Link(id, new WorldBackup { Id = name }))).StatusCode);

        await manager.StopAsync();
        await WaitAsync(() => Get<MachineRegistry>().Machines.Count == 0, "the manager to go");
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(link)).StatusCode);
    }

    [Fact]
    public async Task ServerFiles_GoBothWays()
    {
        using var manager = await StartManagerAsync();
        await WaitAsync(() => Get<MachineRegistry>().Machines.Count == 1, "the manager to connect");
        var created = await manager.Services.GetRequiredService<ServerSupervisor>().CreateAsync(new CreateServerRequest
        {
            GameId = "se1",
            Configuration = new() { Name = "Space", Settings = { ["port"] = SettingValues.ToElement(1005) } }
        });
        var id = created.Definition.Id;
        await WaitAsync(() => Get<InstanceManager>().GetInstanceByID(id) != null, "the server");
        var server = Get<InstanceManager>().GetInstanceByID(id)!;
        var data = Path.Combine(_folder, "manager", "Servers", id, "data");
        Directory.CreateDirectory(data);

        // One needs several parts, one ends exactly with a part and one is empty.
        foreach (var size in new[] { FilePart.MaxSize * 2 + 12345, FilePart.MaxSize, 0 })
        {
            var content = new byte[size];
            new Random(1).NextBytes(content);
            var request = new PlaceFileRequest { Path = $"my file & {size}.dat" };
            Assert.Null(await Get<MachineRegistry>().UploadAsync(Caller.Website, server, new MemoryStream(content), request));
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(data, request.Path)));
        }

        Assert.Contains("Programs", await Get<MachineRegistry>().UploadAsync(Caller.Website, server, new MemoryStream([1]), new PlaceFileRequest { Path = "bad.dll" }));

        // The most text that can be edited, with letters that need more room on the way.
        var text = new string('é', FileText.MaxBytes / 2);
        await File.WriteAllTextAsync(Path.Combine(data, "big.txt"), "x");
        var saved = await Get<MachineRegistry>().ExecuteAsync(Caller.Website, server.MachineId, MachineOperations.SaveFile, id, new SaveFileRequest { Path = "big.txt", Text = text });
        Assert.True(saved.Success, saved.Message);
        var opened = await Get<MachineRegistry>().ExecuteAsync(Caller.Website, server.MachineId, MachineOperations.OpenFile, id, new FileRequest { Path = "big.txt" });
        Assert.Equal(text, opened.Data!.Value.Deserialize<FileText>(MachineProtocol.JsonOptions)!.Text);

        await CreateUserAsync();
        using var browser = Browser();
        var link = FileTransfers.Link(id, $"my file & {FilePart.MaxSize * 2 + 12345}.dat");
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(link)).StatusCode);
        await SignInAsync(browser, Password);
        Assert.Equal(FilePart.MaxSize * 2 + 12345, (await browser.GetByteArrayAsync(link)).Length);
        Assert.Empty(await browser.GetByteArrayAsync(FileTransfers.Link(id, "my file & 0.dat")));
        // The way back from a folder deep down, and the page of a file.
        Directory.CreateDirectory(Path.Combine(data, "one", "two & 2", "three"));
        var page = await browser.GetStringAsync($"/instances/{id}/files?folder={Uri.EscapeDataString("one/two & 2/three")}");
        Assert.Contains($"href=\"/instances/{id}/files?folder=one\"", page);
        Assert.Contains($"href=\"/instances/{id}/files?folder={Uri.EscapeDataString("one/two & 2")}\"", page);
        Assert.Contains("This folder is empty", page);
        Assert.Contains("big.txt", await browser.GetStringAsync($"/instances/{id}/files?file=big.txt"));

        foreach (var name in new[] { "gone.txt", "cfg.yml", "../server.json", "" })
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(FileTransfers.Link(id, name))).StatusCode);

        await manager.StopAsync();
    }

    [Fact]
    public async Task Manager_ReconnectsAfterItsConnectionDrops()
    {
        using var manager = await StartManagerAsync();
        var registry = Get<MachineRegistry>();
        await WaitAsync(() => registry.Machines.Count == 1, "the manager to connect");
        var first = registry.Machines.Single();

        first.Abort();
        await WaitAsync(() => registry.Machines.SingleOrDefault() is { } now && now.ConnectionId != first.ConnectionId, "the manager to come back");
        Assert.Equal(first.Id, registry.Machines.Single().Id);
        await manager.StopAsync();
    }

    [Fact]
    public async Task ModLists_WorkOnTheRealDatabase()
    {
        using var scope = _app.Services.CreateScope();
        var lists = scope.ServiceProvider.GetRequiredService<ModsService>();
        var list = await lists.CreateFromModsAsync("With & mods", [new() { Id = "abc", Source = ModSources.ModIO }, new() { Id = "7", Source = ModSources.ModIO }]);
        Assert.Equal("7", Assert.Single(list.Mods).ModId);

        await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, Password);
        foreach (var page in new[] { "/mods", $"/mods/{list.Id}", "/mods/With%20%26%20mods" })
            Assert.Contains("With &amp; mods", await browser.GetStringAsync(page));

        Assert.True(await lists.DeleteModListAsync(list.Id));
        Assert.Empty(await lists.GetAllModListsAsync());
    }

    [Fact]
    public async Task ModList_ReachesTheWorldOfAServer()
    {
        using var manager = await StartManagerAsync();
        var registry = Get<MachineRegistry>();
        var instances = Get<InstanceManager>();
        var worlds = Get<WorldModsService>();
        await WaitAsync(() => registry.Machines.Count == 1, "the manager to connect");
        await manager.Services.GetRequiredService<ServerSupervisor>().CreateAsync(new CreateServerRequest
        {
            GameId = "se1",
            Configuration = new() { Name = "Space", Settings = { ["port"] = SettingValues.ToElement(27999), ["world"] = SettingValues.ToElement("Earth") } }
        });
        await WaitAsync(() => instances.ActiveInstances.Count == 1, "the server");

        var world = Assert.Single((await worlds.LoadAllAsync(Caller.Website)).Worlds);
        Assert.Equal(("Earth", false, WorldModState.None), (world.Mods.World, world.Mods.Exists, WorldModsService.GetState(world.Mods, null)));

        var list = new ModListDto { Id = 4, Name = "Shared", Mods = [new() { ModId = "5", Source = ModSources.SteamWorkshop, Name = "Five" }] };
        var result = await worlds.UseListAsync(Caller.Website, world, list);
        Assert.True(result.Success, result.Message);
        world = Assert.Single((await worlds.LoadAllAsync(Caller.Website)).Worlds);
        Assert.True(world.Uses(list));
        Assert.Equal(WorldModState.Waiting, WorldModsService.GetState(world.Mods, list));

        list.Mods.Add(new() { ModId = "6", Source = ModSources.SteamWorkshop });
        Assert.Equal(WorldModState.ListChanged, WorldModsService.GetState(world.Mods, list));
        Assert.Equal(WorldModState.ListDeleted, WorldModsService.GetState(world.Mods, null));

        Assert.True((await worlds.UseNoListAsync(Caller.Website, world, removeMods: false)).Success);
        Assert.False(Assert.Single((await worlds.LoadAllAsync(Caller.Website)).Worlds).Uses(list));
        await manager.StopAsync();
    }

    [Fact]
    public async Task Plugins_ReachServersAndUpdateThere()
    {
        var library = Get<PluginLibrary>();
        await library.AddAsync(PluginZip("Base", "1.0.0"));
        var votes = await library.AddAsync(PluginZip("Votes", "1.0.0", "Base"));

        using var manager = await StartManagerAsync();
        var instances = Get<InstanceManager>();
        await WaitAsync(() => Get<MachineRegistry>().Machines.Count == 1, "the manager to connect");
        var supervisor = manager.Services.GetRequiredService<ServerSupervisor>();
        var created = await supervisor.CreateAsync(new CreateServerRequest
        {
            GameId = "se1",
            Configuration = new() { Name = "Space", Settings = { ["port"] = SettingValues.ToElement(27998), ["world"] = SettingValues.ToElement("Earth") } }
        });
        await WaitAsync(() => instances.ActiveInstances.Count == 1, "the server");
        var server = instances.ActiveInstances.Values.Single();

        // What it depends on comes along, and the machine has both packages now.
        var plugins = Get<ServerPluginService>();
        var result = await plugins.UseAsync(Caller.Website, server, votes, required: true, autoUpdate: true);
        Assert.True(result.Success, result.Message);
        Assert.Equal(["Base", "Votes"], created.Definition.Plugins.Select(p => p.Id));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "manager", "Plugins"), "*.dll", SearchOption.AllDirectories).Length);
        await WaitAsync(() => server.Plugins.Count == 2, "the report");
        Assert.Equal(["Votes"], plugins.FindDependents(server, "Base"));

        await library.AddAsync(PluginZip("Votes", "1.10.0", "Base"));
        await WaitAsync(() => created.Definition.Plugins.Any(p => p is { Id: "Votes", Version: "1.10.0", Required: true }), "the automatic update");

        await WaitAsync(() => server.Plugins.Any(p => p.Version == "1.10.0"), "the report of the update");
        Assert.True((await plugins.ChangeAsync(Caller.Website, server, new() { Id = "Votes", Name = "Votes", Version = "1.10.0", Hash = library.Newest("Votes")!.Hash })).Success);
        await WaitAsync(() => !server.Plugins.Single(p => p.Id == "Votes").AutoUpdate, "the change");
        await library.AddAsync(PluginZip("Votes", "2.0.0", "Base"));
        await plugins.UpdateAutomaticallyAsync();
        Assert.Equal("1.10.0", created.Definition.Plugins.Single(p => p.Id == "Votes").Version);
        await manager.StopAsync();
    }

    [Fact]
    public async Task PluginPackages_AreOnlyForMachines()
    {
        await Get<PluginLibrary>().AddAsync(PluginZip("Votes", "1.0.0"));
        await CreateUserAsync();
        using var browser = Browser();
        var path = MachineProtocol.PluginPath("Votes", "1.0.0");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(path)).StatusCode);
        await SignInAsync(browser, Password);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(path)).StatusCode);

        var identity = await PanelIdentity.EnrollAsync(_url, Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false);
        using var machine = Browser();
        machine.DefaultRequestHeaders.Authorization = new("Bearer", $"{identity.MachineId}.{identity.Key}");
        Assert.Equal(HttpStatusCode.OK, (await machine.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await machine.GetAsync(MachineProtocol.PluginPath("Votes", "9.0.0"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await machine.GetAsync(MachineProtocol.PluginPath("..%2F..", "1.0.0"))).StatusCode);
    }

    [Fact]
    public async Task WebsitePartOfAPlugin_OnlyRunsAfterSomeoneTurnedItOn()
    {
        var site = Path.Combine(_folder, "site");
        var library = Get<PluginLibrary>();
        StoredPlugin plugin;
        await using (var package = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "welcome.zip")))
            plugin = await library.AddAsync(package);
        Assert.Empty(new WebParts(site).Load(new ServiceCollection()));

        var parts = Get<WebParts>();
        parts.TurnOn(plugin, library.FindFile(plugin.Id, plugin.Version)!);
        Assert.True(parts.NeedsRestart(plugin.Id));
        Assert.Empty(parts.Pages(plugin.Id));

        var restarted = new WebParts(site);
        Assert.Single(restarted.Load(new ServiceCollection()));
        Assert.False(restarted.NeedsRestart(plugin.Id));
        var page = Assert.Single(restarted.Pages(plugin.Id));
        Assert.Equal("Live", page.Title);
        Assert.True(page.Component.IsAssignableTo(typeof(IgniteWebUI.PluginPages.PluginPageBase)));

        // It keeps running until the next start.
        restarted.TurnOff(plugin.Id);
        Assert.True(restarted.NeedsRestart(plugin.Id));
        Assert.Single(restarted.Pages(plugin.Id));
        Assert.Empty(new WebParts(site).Load(new ServiceCollection()));

        await library.AddAsync(PluginZip("Votes", "1.0.0"));
        Assert.Throws<GameOperationException>(() => parts.TurnOn(library.Newest("Votes")!, library.FindFile("Votes", "1.0.0")!));
    }

    [Fact]
    public void WebsitePartNextToTheWebsite_ShowsItsPagesWithoutAPackage()
    {
        // The folder has the name of the DLL, as for widgets.
        var package = Path.Combine(_folder, "unpacked");
        PluginPackage.Unpack(Path.Combine(AppContext.BaseDirectory, "welcome.zip"), package);
        var folder = Path.Combine(_folder, "by-hand", "WelcomePlugin.Web");
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(Path.Combine(package, "web")).Append(Path.Combine(package, "plugin.json")))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));

        var parts = new WebParts(Path.Combine(_folder, "other-site"));
        IgniteWebUI.Widgets.WebPlugins.Load(Path.GetDirectoryName(folder)!, new ServiceCollection()).ForEach(parts.AddFromFolder);
        Assert.Equal("Live", Assert.Single(parts.Pages("welcome")).Title);
        Assert.Null(parts.FindApproved("welcome"));
    }

    [Fact]
    public async Task PluginLibrary_KeepsVersionsApartAndSurvivesARestart()
    {
        var library = Get<PluginLibrary>();
        var first = await library.AddAsync(PluginZip("Votes", "1.9.0"));
        await library.AddAsync(PluginZip("Votes", "1.10.0"));
        Assert.Equal("1.10.0", library.Newest("Votes")!.Version);

        // The same version with other content would mean that servers with one version run different code.
        await Assert.ThrowsAsync<GameOperationException>(() => library.AddAsync(PluginZip("Votes", "1.9.0", "Base")));
        await Assert.ThrowsAsync<GameOperationException>(() => library.AddAsync(PluginZip("votes", "3.0.0")));

        var again = new PluginLibrary(Path.Combine(_folder, "site"), Microsoft.Extensions.Logging.Abstractions.NullLogger<PluginLibrary>.Instance);
        Assert.Equal(["1.10.0", "1.9.0"], again.All.Select(p => p.Version));
        Assert.Equal(first.Hash, again.Find("Votes", "1.9.0")!.Hash);

        await library.DeleteAsync(library.Newest("Votes")!);
        Assert.Equal("1.9.0", library.Newest("Votes")!.Version);
    }

    private static MemoryStream PluginZip(string id, string version, params string[] dependencies)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var manifest = zip.CreateEntry(PluginPackage.ManifestFile).Open())
            {
                JsonSerializer.Serialize(manifest, new PluginManifest
                {
                    Id = id, Name = id, Version = version, Server = id + ".dll", Dependencies = [.. dependencies.Select(d => new PluginDependency { Id = d })]
                });
            }

            zip.CreateEntry($"server/{id}.dll").Open().Dispose();
        }

        stream.Position = 0;
        return stream;
    }

    private async Task<IHost> StartManagerAsync()
    {
        var host = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "FakeGameHost.exe" : "FakeGameHost");
        var config = new ManagerConfig
        {
            DataDirectory = Path.Combine(_folder, "manager"),
            MachineName = "Box",
            filePath = Path.Combine(_folder, "manager.yml"),
            StopServersOnExit = true,
            SE1HostPath = host,
            Apps = [new() { Id = "echo", Name = "Echo", Executable = host, Arguments = ["{port}"], StopCommand = "quit" }]
        };
        var identity = await PanelIdentity.EnrollAsync(_url, Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false);
        var manager = IgniteManager.Program.BuildHost(config, identity);
        await manager.StartAsync();
        return manager;
    }

    private static async Task WaitAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 600; i++)
        {
            if (condition())
                return;
            await Task.Delay(50);
        }

        Assert.Fail($"Timed out waiting for {what}");
    }
}
