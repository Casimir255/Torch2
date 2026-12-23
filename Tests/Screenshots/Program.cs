using IgniteAPI.Machines;
using IgniteManager.Panel;
using IgniteWebUI.Configs;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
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

// Two machines with servers.
await AddModListAsync();
var nova = await ConnectAsync("Nova", MadeUp.Nova);
var orion = await ConnectAsync("Orion", MadeUp.Orion);
RecordHistory();

var server = $"/instances/{MadeUp.Main}";
// Several at a time, because each page needs a moment.
using var places = new SemaphoreSlim(6);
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
    OpenAsync("add-ons", "/machines", async page =>
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "More for Nova" }).ClickAsync();
        await page.GetByText("Add-ons", new() { Exact = true }).ClickAsync();
    }, height: 560));

await browser.CloseAsync();
await nova.Connection.DisposeAsync();
await orion.Connection.DisposeAsync();
await app.StopAsync();
Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
Directory.Delete(folder, recursive: true);
Console.WriteLine($"The pictures are in {output}");
return;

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

async Task OpenAsync(string name, string address, Func<IPage, Task>? prepare = null, int height = 900)
{
    if (args.Length > 0 && !args.Contains(name))
        return;
    await places.WaitAsync();
    try
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(address);
        await page.WaitForTimeoutAsync(2000); // The page connects, and then asks the machine.
        if (prepare != null)
            await prepare(page);
        await SaveAsync(page, name, height);
        await page.CloseAsync();
    }
    finally
    {
        places.Release();
    }
}

async Task SaveAsync(IPage page, string name, int height = 900)
{
    if (args.Length > 0 && !args.Contains(name))
        return;
    await page.SetViewportSizeAsync(1440, height);
    await page.WaitForTimeoutAsync(1000); // Charts and fonts.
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

async Task AddModListAsync()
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
