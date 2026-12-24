using System.Text.RegularExpressions;
using IgniteAPI.Machines;
using IgniteManager.Panel;
using IgniteWebUI.Configs;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.Plugins;
using IgniteWebUI.Services.SQL;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Screenshots;

// Takes the pictures for the README and the wiki, with the Edge or Chrome that is installed. In the repository's folder:
//
//   dotnet run --project Tests/Screenshots
//
// It starts the real website in a temporary folder and connects two machines that don't exist. Nothing on the pictures
// comes from a real server. MadeUp.cs has everything they show. Add a name, such as "backups", to take only that one.
const string Password = "only for the pictures";

NLog.LogManager.GlobalThreshold = NLog.LogLevel.Warn;
var folder = Directory.CreateTempSubdirectory("torch2-pictures-").FullName;
var output = Path.Combine(FindRepository(), "Wiki", "images");
Directory.CreateDirectory(output);

var config = new IgniteWebUICfg { PanelName = "Torch2" };
config.Network.UseHttpsRedirection = false;
await using var app = await IgniteWebUI.Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI", "--environment=Development"], config, folder);
await app.StartAsync();
var url = app.Urls.Single();

using var playwright = await Playwright.CreateAsync();
await using var browser = await LaunchAsync(playwright);
var context = await browser.NewContextAsync(new()
{
    BaseURL = url, ViewportSize = new() { Width = 1440, Height = 900 }, DeviceScaleFactor = 1.5f, Locale = "en-US", TimezoneId = "UTC",
    ColorScheme = ColorScheme.Dark, ReducedMotion = ReducedMotion.Reduce
});
context.SetDefaultTimeout(10_000);
var page = await context.NewPageAsync();

// A new website.
await page.GotoAsync("/setup");
await SaveAsync(page, "create-account", height: 640);
await page.FillAsync("[name='Form.Code']", app.Services.GetRequiredService<SetupCode>().Value);
await page.FillAsync("[name='Form.Name']", "Alex");
await page.FillAsync("[name='Form.Password']", Password);
await page.FillAsync("[name='Form.Repeat']", Password);
await page.ClickAsync("button[type=submit]");
await page.WaitForURLAsync("**/setup-guide");
await SaveAsync(page, "setup-guide");
await page.WaitForTimeoutAsync(1000); // Clicks only count once the page is connected.
await page.GetByText("Another computer", new() { Exact = true }).ClickAsync();
await page.GetByLabel("Address of this website").FillAsync("http://192.168.1.20:7076");
await SaveAsync(page, "setup-other-computer");

// Two machines with servers.
await AddModListsAsync();
await AddPluginsAsync();
var nova = await ConnectAsync("Nova", MadeUp.Nova);
var orion = await ConnectAsync("Orion", MadeUp.Orion);
RecordHistory();
await AddPeopleAsync();

var server = $"/instances/{MadeUp.Main}";
// Several at a time, because each page needs a moment.
using var places = new SemaphoreSlim(8);
await Task.WhenAll(
    OpenAsync("home", "/"),
    OpenAsync("servers", "/instances", height: 860),
    OpenAsync("server-settings", $"{server}/settings"),
    OpenAsync("worlds", $"{server}/worlds", height: 620),
    OpenAsync("world-settings", $"{server}/worlds/settings?world={Uri.EscapeDataString("Star System")}"),
    OpenAsync("mod-list", "/mods/1"),
    OpenAsync("plugins", $"{server}/plugins"),
    OpenAsync("backups", $"{server}/backups"),
    OpenAsync("players", $"{server}/players"),
    OpenAsync("logs", $"{server}/consoleviewer"),
    OpenAsync("performance", $"{server}/performance"),
    OpenAsync("files", $"{server}/files?folder={Uri.EscapeDataString("Saves/Star System/Storage")}", height: 700),
    OpenAsync("machines", "/machines", height: 560),
    OpenAsync("machine-performance", $"/machines/{nova.MachineId}/performance"),
    OpenAsync("website-settings", "/settings"),
    OpenAsync("dashboard-edit", "/", page => page.GetByRole(AriaRole.Button, new() { Name = "Edit", Exact = true }).ClickAsync()),
    OpenAsync("create-server", "/instances", page => page.GetByRole(AriaRole.Button, new() { Name = "New server" }).ClickAsync()),
    OpenAsync("import-folder", "/instances", async page =>
    {
        await Button("Import from Torch")(page);
        await page.GetByLabel("Torch folder on").FillAsync(@"C:\Torch");
    }, height: 640),
    OpenAsync("import-overview", "/instances", async page =>
    {
        await Button("Import from Torch")(page);
        await page.GetByLabel("Torch folder on").FillAsync(@"C:\Torch");
        await Button("Next")(page);
        await page.GetByText("Settings that come along").WaitForAsync();
    }, height: 1040),
    OpenAsync("add-ons", "/machines", async page =>
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "More for Nova" }).ClickAsync();
        await page.GetByText("Add-ons", new() { Exact = true }).ClickAsync();
    }, height: 560),

    // More of the same pages: groups, dialogs and menus.
    OpenAsync("server-overview", server),
    OpenAsync("settings-restarts", $"{server}/settings", Button("Starting and restarts"), 720),
    OpenAsync("settings-access", $"{server}/settings", Button("Players and access")),
    OpenAsync("settings-updates", $"{server}/settings", Button("Game updates")),
    OpenAsync("new-world", $"{server}/worlds", async page =>
    {
        await Button("New world")(page);
        await page.GetByRole(AriaRole.Dialog).GetByText("Star System", new() { Exact = true }).ClickAsync();
    }, 760),
    OpenAsync("world-mods", $"{server}/worlds", Button("Change"), 700),
    OpenAsync("world-settings-changed", $"{server}/worlds/settings?world=Star%20System", Button("Changed from default"), 720),
    OpenAsync("world-settings-copy", $"{server}/worlds/settings?world=Star%20System", Button("Copy to other worlds"), 720),
    OpenAsync("mod-lists", "/mods", height: 560),
    OpenAsync("add-mods", "/mods/1", Button("Add mods"), 720),
    OpenAsync("use-mod-list", "/mods/2", Button("Use on more servers"), 720),
    OpenAsync("plugin-library", "/plugins", height: 760),
    OpenAsync("add-plugin", $"{server}/plugins", Button("Add plugin"), 700),
    OpenAsync("plugin-settings", $"{server}/plugins/welcome", height: 700),
    OpenAsync("plugin-page", $"{server}/plugins/welcome/page/visits", height: 860),
    OpenAsync("backup-restore", $"{server}/backups", Button("Restore"), 700),
    OpenAsync("backup-menu", $"{server}/backups", page => page.Locator("button[aria-label^='More for']").First.ClickAsync(), 700),
    OpenAsync("backup-options", $"{server}/backups", async page =>
    {
        await page.GetByText("More options").ClickAsync();
        await page.WaitForTimeoutAsync(500); // It opens slowly.
        await page.EvaluateAsync("scrollTo(0, document.body.scrollHeight)");
    }),
    OpenAsync("player-menu", $"{server}/players", Button("Actions for Juniper"), 760),
    OpenAsync("players-all", "/players"),
    OpenAsync("chat", $"{server}/chat", height: 560),
    OpenAsync("logs-all", "/logs"),
    OpenAsync("log-errors", $"{server}/consoleviewer", Button("Warnings and errors"), 700),
    OpenAsync("log-files", $"{server}/consoleviewer", Button("Files"), 700),
    OpenAsync("file-editor", $"{server}/files?file={Uri.EscapeDataString(MadeUp.TextFile)}", height: 760),
    OpenAsync("file-save", $"{server}/files?file={Uri.EscapeDataString(MadeUp.TextFile)}", async page =>
    {
        await page.Locator("textarea").First.FillAsync(MadeUp.Text.Replace("40", "60"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
    }, 760),
    OpenAsync("file-changes", $"{server}/files", Button("Recent changes"), 700),
    OpenAsync("performance-memory", $"{server}/performance", Button("About: Memory"), 700),
    OpenAsync("performance-disk", $"{server}/performance", Button("About: Disk"), 700),
    OpenAsync("machine-settings", $"/machines/{nova.MachineId}/settings"),
    OpenAsync("add-machine", "/machines", Button("Add machine"), 700),
    OpenAsync("users", "/users", height: 560),
    OpenAsync("change-roles", "/users", page => page.Locator("tr", new() { HasText = "Robin" }).GetByText("Change roles").ClickAsync(), 700),
    OpenAsync("roles", "/roles?role=3"),
    OpenAsync("server-access", $"{server}/access?role=3"),
    OpenAsync("history", "/history", height: 700),
    OpenAsync("view-as-role", "/roles?role=2", async page =>
    {
        await Button("View as this role")(page);
        await page.GetByText("You can look around").WaitForAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Frontier Survival" }).First.ClickAsync();
        await page.WaitForTimeoutAsync(1000);
    }),
    OpenAsync("no-role", "/roles?role=1", async page =>
    {
        await Button("View as this role")(page);
        await page.GetByText("You can look around").WaitForAsync();
    }, 560),
    OpenAsync("website-https-backup", "/settings", page => page.EvaluateAsync("scrollTo(0, document.body.scrollHeight)")),
    OpenAsync("hint", $"{server}/backups", Button("About: Backups"), 700),
    OpenAsync("phone", $"{server}/players", Button("Server pages"), 844, 390),
    OpenAsync("home-light", "/", Button("Use light colours")));

await browser.CloseAsync();
await nova.Connection.DisposeAsync();
await orion.Connection.DisposeAsync();
await app.StopAsync();
Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
Directory.Delete(folder, recursive: true);
if (!MadeUp.Missing.IsEmpty)
    throw new InvalidOperationException($"Add this to MadeUp.cs, because a page asked for it: {string.Join(", ", MadeUp.Missing.Distinct())}");
Console.WriteLine($"The pictures are in {output}");
return;

// Role and name are what a person sees, so a picture fails when the button is gone. The start of the name is enough.
static Func<IPage, Task> Button(string name) => page =>
    page.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + Regex.Escape(name)) }).First.ClickAsync();

static async Task<IBrowser> LaunchAsync(IPlaywright playwright)
{
    try
    {
        return await playwright.Chromium.LaunchAsync(new() { Channel = "msedge" });
    }
    catch (PlaywrightException)
    {
        return await playwright.Chromium.LaunchAsync(new() { Channel = "chrome" });
    }
}

async Task OpenAsync(string name, string address, Func<IPage, Task>? prepare = null, int height = 900, int width = 1440)
{
    if (args.Length > 0 && !args.Contains(name))
        return;
    await places.WaitAsync();
    try
    {
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync(address);
        await page.WaitForTimeoutAsync(2000); // The page connects, and then asks the machine.
        if (prepare != null)
            await prepare(page);
        await SaveAsync(page, name, height, width);
        await page.CloseAsync();
    }
    finally
    {
        places.Release();
    }
}

async Task SaveAsync(IPage page, string name, int height = 900, int width = 1440)
{
    if (args.Length > 0 && !args.Contains(name))
        return;
    await page.SetViewportSizeAsync(width, height);
    await page.WaitForTimeoutAsync(1000); // Charts and fonts.
    // A window fades in, which takes longer on a busy computer. Some things, such as a loading bar, never stop moving.
    await page.WaitForFunctionAsync("() => document.getAnimations().every(a => a.playState !== 'running' || a.effect.getComputedTiming().endTime === Infinity)");
    // The website runs on any free port here. On the pictures it has its normal address.
    await page.EvaluateAsync("""
        port => {
            const texts = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
            while (texts.nextNode())
                texts.currentNode.data = texts.currentNode.data.replace(new RegExp('(127\\.0\\.0\\.1|localhost):' + port + '\\b', 'g'), 'localhost:7076');
        }
        """, new Uri(url).Port);
    await page.ScreenshotAsync(new() { Path = Path.Combine(output, name + ".png") });
    Console.WriteLine(name);
}

async Task<(HubConnection Connection, string MachineId)> ConnectAsync(string name, MadeUp.Server[] servers)
{
    var identity = await PanelIdentity.EnrollAsync(url, app.Services.GetRequiredService<MachineKeys>().CreateCode(), name, null, allowHttp: false);
    var connection = PanelConnection.Build(identity);
    connection.On<OperationRequest>(MachineProtocol.Execute, request =>
    {
        var result = MadeUp.Answer(request, name == "Nova");
        result.Id = request.Id;
        _ = connection.InvokeAsync(MachineProtocol.CompleteOperation, result);
    });
    await connection.StartAsync();
    await connection.InvokeAsync(MachineProtocol.Hello, new MachineInfo
    {
        MachineName = name, OperatingSystem = "Windows Server 2025", ManagerVersion = "1.0.0",
        Games = [MadeUp.Game()], Servers = [.. servers.Select(MadeUp.Snapshot)]
    });
    await MadeUp.ReportAsync(connection, servers);
    return (connection, identity.MachineId);
}

async Task AddPluginsAsync()
{
    foreach (var package in MadeUp.PluginPackages())
        await app.Services.GetRequiredService<PluginLibrary>().AddAsync(package);
}

// Some people with roles, and what they did.
async Task AddPeopleAsync()
{
    var accounts = app.Services.GetRequiredService<AccountService>();
    var access = app.Services.GetRequiredService<AccessService>();
    var alex = access.Rules.People.Values.Single();
    var owner = Caller.User(alex.Id, alex.Name);
    var builder = new Role(0, "Builder", "#9b86ec", 1, false, false, [MadeUp.Snapshot(MadeUp.Nova[0]).Id], [Permissions.ViewServer, Permissions.ChangeWorldSettings, Permissions.ChooseMods]);
    await access.SaveRoleAsync(owner, builder);
    foreach (var (name, role) in new[] { ("Sam", "Administrator"), ("Robin", "Moderator"), ("Jules", "Builder"), ("Kim", "") })
    {
        var user = (await accounts.CreateAsync(owner, name, Password)).User!;
        if (role.Length > 0)
            await access.SetRolesAsync(owner, user.Id, [access.Rules.Roles.Single(r => r.Name == role).Id]);
    }

    var id = MadeUp.Snapshot(MadeUp.Nova[0]).Id;
    await access.SaveExceptionAsync(owner, new RoleException(3, id, [Permissions.StartStop, PermissionCatalog.IdOf("ship-market", "remove")], [Permissions.BanPlayers]));
    var history = app.Services.GetRequiredService<HistoryService>();
    foreach (var (name, action) in new[] { ("Robin", "kicked the player Juniper"), ("Sam", "started a backup"), ("Jules", "changed the settings of the world Star System"), ("Robin", "restarted the server") })
        await history.AddAsync(Caller.User(access.Rules.People.Values.Single(p => p.Name == name).Id, name), action, id);
}

async Task AddModListsAsync()
{
    using var scope = app.Services.CreateScope();
    var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    database.ModLists.Add(new ModList
    {
        Name = MadeUp.ModListName, Description = "For all survival servers",
        Mods = [.. MadeUp.ModDetails.Select((mod, i) => new Mod
        {
            ModId = MadeUp.ModId(i), Name = mod.Name, Title = mod.Name, SortOrder = i, FileSize = ((long)(mod.Megabytes * 1024 * 1024)).ToString(),
            TimeUpdated = DateTimeOffset.UtcNow.AddDays(-mod.DaysOld).ToUnixTimeSeconds(), SteamMetadataUpdatedAt = DateTime.UtcNow, Tags = "[]"
        })]
    });
    database.ModLists.Add(new ModList { Name = "Building tools", Description = "For creative worlds", Mods = [new Mod { ModId = "1010", Name = "Symmetry Helper", Title = "Symmetry Helper", FileSize = "2400000", Tags = "[]" }] });
    await database.SaveChangesAsync();
}

// The graphs only know what servers reported since the website started, so an hour of that is made up too.
void RecordHistory()
{
    var metrics = app.Services.GetRequiredService<InstanceMetricsService>();
    foreach (var server in MadeUp.Nova.Concat(MadeUp.Orion).Where(s => s.State == ServerState.Running))
    {
        const int points = 120;
        for (var i = 0; i < points; i++)
        {
            var status = MadeUp.Status(server);
            var wave = Math.Sin(i / 11.0 + server.Port + server.Players);
            status.PlayersOnline = (ushort)Math.Clamp(Math.Round(server.Players * (0.55 + 0.45 * i / (points - 1)) + (i < points - 1 ? wave * 1.4 : 0)), 0, server.MaxPlayers);
            status.SimSpeed = (float)Math.Min(1, server.SimSpeed + 0.03 * wave - 0.01);
            status.TotalGrids = (uint)(server.Grids - (points - 1 - i) / 6);
            metrics.RecordMetrics(server.Id, status);
        }

        var history = metrics.GetMetricsHistory(server.Id);
        for (var i = 0; i < history.Count; i++)
            history[i].Timestamp = MadeUp.Now.AddSeconds((i - history.Count + 1) * 30);
    }
}

static string FindRepository()
{
    for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
    {
        if (File.Exists(Path.Combine(folder.FullName, "IgniteSE1.slnx")))
            return folder.FullName;
    }

    throw new DirectoryNotFoundException("The repository's folder wasn't found.");
}
