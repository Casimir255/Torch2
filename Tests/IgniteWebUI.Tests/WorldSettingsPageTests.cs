using System.Collections.Concurrent;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteManager.Panel;
using IgniteWebUI.Components.Instances;
using IgniteWebUI.Components.WorldSettings;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.Worlds;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>The settings page of a world, with a machine that answers like a manager would.</summary>
public sealed class WorldSettingsPageTests : IAsyncLifetime
{
    private const string Id = "00000000-0000-0000-0000-000000aaaaaa";

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-world-settings-").FullName;
    private readonly BunitContext _browser = new();
    private readonly ConcurrentQueue<WorldSettingsChange> _saved = [];
    private readonly WorldSettings _world = new()
    {
        World = "Earth & Moon",
        Fields =
        [
            new() { Key = "MaxPlayers", Label = "Max Players", Description = "How many can join", Group = "Players", Type = SettingType.Integer, Min = 2, Max = 64, Default = SettingValues.ToElement(4) },
            new() { Key = "Oxygen", Label = "Enable Oxygen", Group = "Environment", Type = SettingType.Boolean, Default = SettingValues.ToElement(true) },
            new() { Key = "Limits", Label = "Block limits", Group = "Environment", Type = SettingType.NumberMap, Default = SettingValues.ToElement(new { Drill = 30 }) },
            new() { Key = "Seed", Label = "Seed", Group = "Environment", Type = SettingType.Integer, ShapesWorld = true, Default = SettingValues.ToElement(0) }
        ],
        Values = { ["MaxPlayers"] = SettingValues.ToElement(16) }
    };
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
        _browser.Services.AddSingleton(Get<WorldSettingsCopier>());
        await _browser.SignInAsync(_app);
        _browser.Services.AddFallbackServiceProvider(_app.Services);

        _machine = PanelConnection.Build(await PanelIdentity.EnrollAsync(_app.Urls.Single(), Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false));
        _machine.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            if (request.Operation == MachineOperations.SaveWorldSettings)
            {
                var change = request.Payload.Deserialize<WorldSettingsChange>(MachineProtocol.JsonOptions)!;
                _saved.Enqueue(change);
                foreach (var (key, value) in change.Settings)
                    _world.Values[key] = value;
            }

            var result = OperationResult.Ok(request.Operation switch
            {
                MachineOperations.GetWorlds => new List<string> { "Earth & Moon", "Mars" },
                MachineOperations.ExportWorldSettings => new WorldSettingsFile { Name = "Earth & Moon settings.sbc", Data = [1, 2] },
                MachineOperations.ReadWorldSettingsFile => new WorldSettings { Values = { ["Oxygen"] = SettingValues.ToElement(false), ["Seed"] = SettingValues.ToElement(5) } },
                MachineOperations.GetWorldSettings when request.Payload.Deserialize<WorldSettingsRequest>(MachineProtocol.JsonOptions)!.World == "Mars" =>
                    new WorldSettings { World = "Mars", Fields = _world.Fields, Values = { ["Oxygen"] = SettingValues.ToElement(false), ["Seed"] = SettingValues.ToElement(7) } },
                _ => (object)_world
            });
            result.Id = request.Id;
            _ = _machine.InvokeAsync(MachineProtocol.CompleteOperation, result);
        });
        await _machine.StartAsync();
        await _machine.InvokeAsync(MachineProtocol.Hello, new MachineInfo
        {
            MachineName = "Box",
            Games = [new() { Id = "game", SupportsWorldSettings = true, Settings = [new() { Key = "world", Type = SettingType.World }] }],
            Servers = [new() { Id = Id, Name = "One", GameId = "game", State = ServerState.Stopped, StateSince = DateTime.UtcNow }]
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

    private IRenderedComponent<InstanceWorldSettings> Open()
    {
        for (var i = 0; i < 100 && Get<InstanceManager>().GetInstanceByID(Id) == null; i++)
            Thread.Sleep(50);
        _browser.Render<MudPopoverProvider>();
        _browser.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/instances/{Id}/worlds/settings?world={Uri.EscapeDataString(_world.World)}");
        var page = _browser.Render<InstanceWorldSettings>(p => p.Add(c => c.InstanceId, Id));
        page.WaitForElement(".setting-row");
        return page;
    }

    private static string[] Labels(IRenderedComponent<InstanceWorldSettings> page) =>
        [.. page.FindComponents<SettingRow>().Select(r => r.Instance.Field.Label)];

    private static Task Group(IRenderedComponent<InstanceWorldSettings> page, string name) =>
        Click(page, () => page.FindAll(".groups button").Single(b => b.TextContent.Trim().StartsWith(name)));

    /// <summary>Finds and clicks in one go, so the page can't redraw in between, and returns once the click was handled.</summary>
    private static Task Click(IRenderedComponent<InstanceWorldSettings> page, Func<IElement> button) =>
        page.InvokeAsync(() => button().Click());

    [Fact]
    public async Task Page_ShowsGroupsSearchesAndSavesOnlyChanges()
    {
        var page = Open();
        page.WaitForAssertion(() => Assert.Equal(["Enable Oxygen", "Block limits", "Seed"], Labels(page)));

        await Group(page, "Changed from default");
        page.WaitForAssertion(() => Assert.Equal(["Max Players"], Labels(page)));
        page.WaitForAssertion(() => Assert.Contains("Default: 4", page.Markup));
        page.WaitForAssertion(() => Assert.Contains("2 to 64", page.Markup));

        var search = page.FindComponents<MudTextField<string>>()[0];
        await page.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("OXY enable"));
        page.WaitForAssertion(() => Assert.Equal(["Enable Oxygen"], Labels(page)));

        // Choosing the old value again isn't a change.
        var row = page.FindComponent<SettingRow>().Instance;
        await page.InvokeAsync(() => row.ValueChanged.InvokeAsync(SettingValues.ToElement(false)));
        page.WaitForAssertion(() => Assert.Contains("1 unsaved change", page.Markup));
        await page.InvokeAsync(() => row.ValueChanged.InvokeAsync(SettingValues.ToElement(true)));
        page.WaitForAssertion(() => Assert.DoesNotContain("unsaved change", page.Markup));

        await Group(page, "Changed from default");
        await Click(page, () => page.Find(".default button"));
        page.WaitForAssertion(() => Assert.Equal(["Max Players"], Labels(page)));
        await Click(page, () => page.FindAll(".save button").First(b => b.TextContent.Contains("Save")));
        page.WaitForAssertion(() => Assert.DoesNotContain("unsaved change", page.Markup));
        var change = Assert.Single(_saved);
        Assert.Equal(("Earth & Moon", """{"MaxPlayers":4}"""), (change.World, JsonSerializer.Serialize(change.Settings)));
    }

    [Fact]
    public async Task ImportedSettings_WaitForSaveAndLeaveTheTerrain()
    {
        var page = Open();
        var upload = page.FindComponent<MudFileUpload<IBrowserFile>>();
        await page.InvokeAsync(() => upload.Instance.FilesChanged.InvokeAsync(new TextFile()));
        page.WaitForAssertion(() => Assert.Equal(["Enable Oxygen"], Labels(page)));
        page.WaitForAssertion(() => Assert.Contains("1 unsaved change", page.Markup));
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task Copy_ChangesOnlyWhatDiffersInTheOtherWorld()
    {
        Open();
        var copier = Get<WorldSettingsCopier>();
        var (places, problems) = await copier.FindOthersAsync(Caller.Website, Get<InstanceManager>().GetInstanceByID(Id)!, "earth & moon");
        Assert.Empty(problems);
        Assert.Equal("Mars", Assert.Single(places).World);

        var result = Assert.Single(await copier.CopyAsync(Caller.Website, _world, places));
        Assert.Equal((true, "2 settings changed."), (result.Success, result.Message));
        var change = Assert.Single(_saved);
        Assert.Equal(("Mars", """{"MaxPlayers":16,"Oxygen":true}"""), (change.World, JsonSerializer.Serialize(change.Settings)));
    }

    private sealed class TextFile : IBrowserFile
    {
        public string Name => "Sandbox_config.sbc";
        public DateTimeOffset LastModified => default;
        public long Size => 3;
        public string ContentType => "";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream([1, 2, 3]);
    }

    [Fact]
    public async Task NumberMap_KeepsAnEmptyRowUntilItHasAName()
    {
        var page = Open();
        var editor = page.FindComponent<NumberMapEditor>();
        await Click(page, () => editor.FindAll("button").Last());
        page.WaitForAssertion(() => Assert.Equal(2, editor.FindComponents<MudTextField<string>>().Count));
        page.WaitForAssertion(() => Assert.DoesNotContain("unsaved change", page.Markup));

        await page.InvokeAsync(() => editor.FindComponents<MudTextField<string>>()[1].Instance.ValueChanged.InvokeAsync("Welder"));
        await page.InvokeAsync(() => editor.FindComponents<MudNumericField<int?>>()[1].Instance.ValueChanged.InvokeAsync(9));
        page.WaitForAssertion(() => Assert.Contains("1 unsaved change", page.Markup));
        page.WaitForAssertion(() => Assert.Equal("""{"Drill":30,"Welder":9}""", editor.Instance.Value.ToString()));
    }

    [Theory]
    [InlineData("PER_FACTION", "Per faction")]
    [InlineData("SAFE", "Safe")]
    [InlineData("BlockPairName", "Block pair name")]
    [InlineData("RevertCloseToNPCGrids", "Revert close to NPC grids")]
    public void OptionNames_ReadLikeWords(string name, string expected) => Assert.Equal(expected, SettingText.Option(name));
}
