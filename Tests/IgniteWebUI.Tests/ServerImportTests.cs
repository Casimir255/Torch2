using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using Bunit;
using IgniteAPI.Games;
using IgniteAPI.Imports;
using IgniteAPI.Machines;
using IgniteAPI.Models;
using IgniteAPI.Plugins;
using IgniteManager.Panel;
using IgniteWebUI.Components.Pages;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Import;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.Plugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>The import on the Servers page, with a machine that answers like a manager would.</summary>
public sealed class ServerImportTests : IAsyncLifetime
{
    private const string NewServer = "00000000-0000-0000-0000-00000000dddd";
    private const string Button = "Import from Torch";

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-import-").FullName;
    private readonly BunitContext _browser = new();
    private readonly ConcurrentQueue<OperationRequest> _asked = [];
    private readonly ImportPreview _preview = new()
    {
        Folder = @"C:\Torch", Name = "My old server", FreeSpace = 1L << 40, GameId = "game", AddOn = "torch",
        Worlds = [new() { Name = "Mars", Size = 5 << 20, IsActive = true }, new() { Name = "Earth", Size = 1 << 20 }],
        Files = [new() { Name = "votes.cfg", Size = 10, NamesOldFolder = true }],
        Plugins = [new() { Id = "votes", Name = "Votes", Version = "1.0.0", IsActive = true }, new() { Id = "unused", Name = "Unused", Version = "1.0.0" }],
        Settings = ["Server password"], Notes = [new() { Text = "The whitelist is on.", OnlyWithoutPlugins = true }]
    };
    private readonly ImportStatus _status = new() { Id = "1", IsRunning = true, Step = "the world Mars", Copied = 1 << 20, Total = 5 << 20 };
    private readonly byte[] _plugin = Package();
    private WebApplication _app = default!;
    private HubConnection _machine = default!;
    private string? _addOnVersion;

    private T Get<T>() where T : notnull => _app.Services.GetRequiredService<T>();

    public async ValueTask InitializeAsync()
    {
        var config = new IgniteWebUICfg();
        config.Network.UseHttpsRedirection = false;
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], config, _folder);
        await _app.StartAsync();
        Get<ServerImports>().Pause = TimeSpan.FromMilliseconds(20);

        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
        _browser.Services.AddSingleton(Get<MachineRegistry>());
        _browser.Services.AddScoped<Services.InstanceServices.InstanceCommandService>();
        _browser.Services.AddScoped<Services.InstanceServices.ServerControl>();
        await _browser.SignInAsync(_app);
        _browser.Services.AddFallbackServiceProvider(_app.Services);

        _machine = PanelConnection.Build(await PanelIdentity.EnrollAsync(_app.Urls.Single(), Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false));
        _machine.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            _asked.Enqueue(request);
            if (request.Operation == MachineOperations.InstallAddOn)
                _addOnVersion = "1.0.0";
            var result = request.Operation switch
            {
                ImportOperations.Look => OperationResult.Ok(new ImportLook { Preview = _preview }),
                ImportOperations.Start or ImportOperations.GetStatus => OperationResult.Ok(_status),
                ImportOperations.ReadPlugin => OperationResult.Ok(new FilePart { Data = _plugin, Size = _plugin.Length }),
                MachineOperations.GetAddOns => OperationResult.Ok(new List<AddOnStatus> { new() { GameId = "game", Id = "torch", Name = "Old Torch plugins", InstalledVersion = _addOnVersion } }),
                _ => OperationResult.Ok()
            };
            result.Id = request.Id;
            _ = _machine.InvokeAsync(MachineProtocol.CompleteOperation, result);
        });
        await _machine.StartAsync();
        await HelloAsync(new ImporterInfo { Id = "torch", Name = "Torch", FolderHint = "The one with Torch.Server.exe" });
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _machine.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private Task HelloAsync(params ImporterInfo[] importers) => _machine.InvokeAsync(MachineProtocol.Hello, new MachineInfo
    {
        MachineName = "Box", Games = [new() { Id = "game", IsAvailable = true, SupportsAddOns = true, Imports = [.. importers] }]
    });

    private static byte[] Package()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var manifest = zip.CreateEntry(PluginPackage.ManifestFile).Open())
                JsonSerializer.Serialize(manifest, new PluginManifest { Id = "votes", Name = "Votes", Version = "1.0.0", Game = "game", Server = "votes.dll" });
            zip.CreateEntry("server/votes.dll").Open().Dispose();
        }

        return stream.ToArray();
    }

    private Task FinishAsync()
    {
        (_status.IsRunning, _status.ServerId, _status.Notes) = (false, NewServer, ["Port 27016 was taken."]);
        return _machine.InvokeAsync(MachineProtocol.ReportServers, new List<ServerSnapshot>
        {
            new() { Id = NewServer, Name = "My old server", GameId = "game", State = ServerState.Stopped, StateSince = DateTime.UtcNow }
        });
    }

    private static async Task ClickAsync(IRenderedComponent<MudDialogProvider> dialogs, string button)
    {
        dialogs.WaitForAssertion(() => Assert.Contains(dialogs.FindAll("button"), b => b.TextContent.Trim() == button && !b.HasAttribute("disabled")));
        await dialogs.FindAll("button").Last(b => b.TextContent.Trim() == button).ClickAsync(new());
    }

    private T Asked<T>(string operation) => _asked.Last(r => r.Operation == operation).Payload.Deserialize<T>(MachineProtocol.JsonOptions)!;

    private async Task<IRenderedComponent<MudDialogProvider>> OpenAsync()
    {
        _browser.Render<MudPopoverProvider>();
        var dialogs = _browser.Render<MudDialogProvider>();
        var page = _browser.Render<Instances>();
        page.WaitForAssertion(() => Assert.Contains(page.FindAll("button"), b => b.TextContent.Trim() == Button));
        _ = page.FindAll("button").Single(b => b.TextContent.Trim() == Button).ClickAsync(new());
        dialogs.WaitForElement("input[placeholder='C:\\\\Torch']").Input(@"C:\Torch");
        await ClickAsync(dialogs, "Next");
        dialogs.WaitForAssertion(() => Assert.Contains("Settings that come along", dialogs.Markup));
        return dialogs;
    }

    [Fact]
    public async Task Server_IsImportedWithItsPlugins()
    {
        var dialogs = await OpenAsync();
        Assert.Contains("path in the old folder", dialogs.Markup);
        Assert.Contains("can miss things", dialogs.Markup);
        Assert.DoesNotContain("The whitelist is on.", dialogs.Markup); // It has a plugin.
        dialogs.FindAll("input[type=checkbox]")[1].Change(false); // Earth
        await ClickAsync(dialogs, "Import");
        dialogs.WaitForAssertion(() => Assert.Contains("Copying the world Mars", dialogs.Markup));
        await FinishAsync();
        dialogs.WaitForAssertion(() => Assert.Contains("My old server was imported", dialogs.Markup), TimeSpan.FromSeconds(10));

        Assert.Contains("Port 27016 was taken.", dialogs.Markup);
        Assert.Contains("can miss things", dialogs.Markup);
        var start = Asked<StartImportRequest>(ImportOperations.Start);
        Assert.Equal(("My old server", @"C:\Torch"), (start.Name, start.Folder));
        Assert.Equal(["Mars"], start.Worlds);
        Assert.Equal(["votes.cfg"], start.Files);
        Assert.NotNull(Get<PluginLibrary>().Find("votes", "1.0.0"));
        Assert.Equal("1.0.0", _addOnVersion);
        Assert.Equal(("votes", false), (Asked<PluginChoice>(MachineOperations.SetPlugin).Id, Asked<PluginChoice>(MachineOperations.SetPlugin).AutoUpdate));
        Assert.Single(_asked, r => r.Operation == MachineOperations.SetPlugin);

        var history = await Get<HistoryService>().GetAsync(null, null, 100);
        Assert.Contains(history, h => h.Action.StartsWith(@"started importing the server My old server from C:\Torch"));
        Assert.Contains(history, h => h.Action.StartsWith("added the plugin Votes"));
    }

    [Fact]
    public async Task ClosedWindow_ShowsTheImportAgain()
    {
        var dialogs = await OpenAsync();
        await ClickAsync(dialogs, "Import");
        await ClickAsync(dialogs, "Close");
        dialogs.WaitForAssertion(() => Assert.DoesNotContain("Copying", dialogs.Markup));

        var page = _browser.Render<Instances>();
        _ = page.FindAll("button").Single(b => b.TextContent.Trim() == Button).ClickAsync(new());
        dialogs.WaitForAssertion(() => Assert.Contains("Copying the world Mars", dialogs.Markup));

        (_status.Problem, _status.IsRunning) = ("The drive is full.", false);
        dialogs.WaitForAssertion(() => Assert.Contains("The drive is full.", dialogs.Markup), TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(_asked, r => r.Operation == MachineOperations.SetPlugin);
    }

    [Fact]
    public async Task RunningServer_CantBeImported()
    {
        _preview.Problem = "It is running.";
        var dialogs = await OpenAsync();
        Assert.Contains("It is running.", dialogs.Markup);
        Assert.DoesNotContain(dialogs.FindAll("button"), b => b.TextContent.Trim() == "Import");

        _preview.Problem = null;
        await ClickAsync(dialogs, "Check again");
        dialogs.WaitForAssertion(() => Assert.Contains(dialogs.FindAll("button"), b => b.TextContent.Trim() == "Import"));
    }

    [Fact]
    public async Task Button_NeedsAnImporter()
    {
        await HelloAsync();
        var page = _browser.Render<Instances>();
        page.WaitForAssertion(() => Assert.Contains("New server", page.Markup));
        Assert.DoesNotContain(Button, page.Markup);
    }

    [Fact]
    public void Import_NeedsBothPermissions()
    {
        foreach (var operation in new[] { ImportOperations.Look, ImportOperations.ReadPlugin, ImportOperations.Start, ImportOperations.GetStatus, ImportOperations.Cancel })
            Assert.Equal([Permissions.CreateServers, Permissions.ManagePlugins], OperationRules.Of(operation, "", null, null).Permissions);
    }
}
