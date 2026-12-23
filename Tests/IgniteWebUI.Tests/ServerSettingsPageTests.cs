using System.Collections.Concurrent;
using System.Text.Json;
using Bunit;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using IgniteManager.Panel;
using IgniteWebUI.Components.Instances;
using IgniteWebUI.Components.Shared;
using IgniteWebUI.Components.WorldSettings;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.Plugins;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>The settings page of a server, with a machine that answers like a manager would.</summary>
public sealed class ServerSettingsPageTests : IAsyncLifetime
{
    private const string Id = "00000000-0000-0000-0000-000000bbbbbb";

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-server-settings-").FullName;
    private readonly BunitContext _browser = new();
    private readonly ConcurrentQueue<ServerConfiguration> _saved = [];
    private readonly ServerConfiguration _configuration = new()
    {
        Name = "One",
        Settings = { ["world"] = SettingValues.ToElement("Old world"), ["banned"] = SettingValues.ToElement("1\n2") },
        SavedSecrets = ["password"],
        Options = { ["world"] = ["Earth", "Mars"] }
    };
    private Microsoft.AspNetCore.Builder.WebApplication _app = default!;
    private HubConnection _machine = default!;

    private static readonly List<SettingField> GameFields =
    [
        new() { Key = "world", Label = "World", Type = SettingType.World, Required = true, Default = SettingValues.ToElement("My World") },
        new() { Key = "template", Label = "Start the world from", Type = SettingType.Text, OnlyWhenCreating = true },
        new() { Key = "port", Label = "Game port", Type = SettingType.Port, Default = SettingValues.ToElement(27016) },
        new() { Key = "network", Label = "Network address", Group = "Advanced" },
        new() { Key = "password", Label = "Server password", Group = "Players and access", Type = SettingType.Secret },
        new() { Key = "banned", Label = "Banned players", Group = "Players and access", Type = SettingType.MultilineText }
    ];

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
        _browser.AddAuthorization().SetAuthorized("Garrison");
        _browser.Services.AddFallbackServiceProvider(_app.Services);

        _machine = PanelConnection.Build(await PanelIdentity.EnrollAsync(_app.Urls.Single(), Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false));
        _machine.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            if (request.Operation == MachineOperations.SaveSettings)
                _saved.Enqueue(request.Payload.Deserialize<ServerConfiguration>(MachineProtocol.JsonOptions)!);

            var result = request.Operation == MachineOperations.GetPlugins
                ? OperationResult.Ok(new List<PluginStatus>
                {
                    new() { Choice = new() { Id = "greeter", Name = "Greeter" }, HasSettings = true, IsKnown = true },
                    new() { Choice = new() { Id = "old", Name = "Old one" }, IsKnown = true }
                })
                : OperationResult.Ok(_configuration);
            result.Id = request.Id;
            _ = _machine.InvokeAsync(MachineProtocol.CompleteOperation, result);
        });
        await _machine.StartAsync();
        await _machine.InvokeAsync(MachineProtocol.Hello, new MachineInfo
        {
            MachineName = "Box",
            Games = [new() { Id = "game", SupportsPlugins = true, Settings = GameFields }],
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

    private IRenderedComponent<InstanceSettings> Open()
    {
        for (var i = 0; i < 100 && Get<InstanceManager>().GetInstanceByID(Id) == null; i++)
            Thread.Sleep(50);
        _browser.Render<MudPopoverProvider>();
        var page = _browser.Render<InstanceSettings>(p => p.Add(c => c.InstanceId, Id));
        // The plugins arrive last. Before that the page can still change between finding something and clicking it.
        page.WaitForAssertion(() => Assert.Contains(page.FindAll(".groups button"), b => b.TextContent.Contains("Plugins") && b.TextContent.Contains('2')));
        return page;
    }

    private static string[] Labels(IRenderedComponent<InstanceSettings> page) => [.. page.FindComponents<SettingRow>().Select(r => r.Instance.Field.Label)];

    private static void Group(IRenderedComponent<InstanceSettings> page, string name)
    {
        AngleSharp.Dom.IElement Button() => page.FindAll(".groups button").Single(b => b.TextContent.Trim().StartsWith(name));
        Button().Click();
        // The click waits its turn when the page is still busy with something else.
        page.WaitForAssertion(() => Assert.Equal("true", Button().GetAttribute("aria-pressed")));
    }

    private static Task ChangeAsync(IRenderedComponent<InstanceSettings> page, string label, JsonElement value) =>
        page.InvokeAsync(() => page.FindComponents<SettingRow>().Single(r => r.Instance.Field.Label == label).Instance.ValueChanged.InvokeAsync(value));

    private ServerConfiguration Save(IRenderedComponent<InstanceSettings> page)
    {
        page.FindAll(".save button").First(b => b.TextContent.Contains("Save")).Click();
        page.WaitForAssertion(() => Assert.DoesNotContain("unsaved change", page.Markup));
        return Assert.Single(_saved);
    }

    [Fact]
    public void Groups_HaveEverySettingOnce()
    {
        var page = Open();
        Assert.Equal(["Server name", "World", "Game port", "Notes"], Labels(page));
        Assert.Contains("The server has no world with this name", page.Markup);

        var groups = page.FindAll(".groups button").Select(b => string.Join(' ', b.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).ToArray();
        Assert.Equal(["General 4", "Starting and restarts 3", "Players and access 2"], groups[1..4]);
        Assert.Equal(["Plugins 2", "Advanced 1", "Delete server"], groups[4..]);

        Group(page, "Starting");
        Assert.Equal(["Start when the machine starts", "Restart after a crash", "Scheduled restarts"], Labels(page));
    }

    [Fact]
    public async Task OnlyChangesOfTheGamesSettingsAreSent()
    {
        var page = Open();
        await ChangeAsync(page, "Server name", SettingValues.ToElement("Two"));
        await ChangeAsync(page, "Game port", SettingValues.ToElement(27020));
        Assert.Contains("2 unsaved changes", page.Markup);

        // Choosing the old value again isn't a change, and neither is typing something and removing it.
        await ChangeAsync(page, "Game port", SettingValues.ToElement(27016.0m));
        Group(page, "Advanced");
        await ChangeAsync(page, "Network address", SettingValues.ToElement("1.2.3.4"));
        await ChangeAsync(page, "Network address", SettingValues.ToElement(""));
        Assert.Contains("1 unsaved change<", page.Markup);

        Group(page, "Players and access");
        await ChangeAsync(page, "Banned players", SettingValues.ToElement("1"));
        var saved = Save(page);
        Assert.Equal("Two", saved.Name);
        Assert.Equal("""{"banned":"1"}""", JsonSerializer.Serialize(saved.Settings));
        Assert.True(saved.RestartOnCrash);
        Assert.Equal(["Server password", "Banned players"], Labels(page)); // Still the same group after saving.
    }

    [Fact]
    public async Task SavedPassword_IsKeptReplacedOrRemoved()
    {
        var page = Open();
        Group(page, "Players and access");
        Assert.Contains("Saved. Type to replace it", page.Markup);

        await ChangeAsync(page, "Server password", SettingValues.ToElement("new"));
        Assert.Contains("1 unsaved change", page.Markup);
        await ChangeAsync(page, "Server password", default);
        Assert.DoesNotContain("unsaved change", page.Markup);

        var remove = page.FindComponents<MudCheckBox<bool>>().Single();
        await page.InvokeAsync(() => remove.Instance.ValueChanged.InvokeAsync(true));
        Assert.Equal("""{"password":""}""", JsonSerializer.Serialize(Save(page).Settings));
    }

    [Fact]
    public async Task Schedule_IsOneSettingAndCanGoBackToItsDefault()
    {
        var page = Open();
        Group(page, "Starting");
        var form = page.FindComponent<RestartScheduleForm>();
        Assert.DoesNotContain(page.FindComponents<MudTextField<string>>(), f => f.Instance.UserAttributes.ContainsValue("Scheduled restarts")); // Only its own editor.
        var mode = form.Instance.Schedule;
        await page.InvokeAsync(() =>
        {
            mode.Times = ["04:00"];
            return form.Instance.Changed.InvokeAsync();
        });
        Assert.Contains("1 unsaved change", page.Markup);

        page.FindAll(".default button").Single().Click();
        Assert.DoesNotContain("unsaved change", page.Markup);
        Assert.Empty(page.FindComponent<RestartScheduleForm>().Instance.Schedule.Times);

        await page.InvokeAsync(() =>
        {
            page.FindComponent<RestartScheduleForm>().Instance.Schedule.EveryMinutes = 60;
            return page.FindComponent<RestartScheduleForm>().Instance.Changed.InvokeAsync();
        });
        Assert.Equal(60, Save(page).Restarts.EveryMinutes);
    }

    [Fact]
    public async Task Plugins_LinkToTheirOwnSettings()
    {
        var page = Open();
        Group(page, "Plugins");
        page.WaitForAssertion(() => Assert.Contains("Greeter", page.Markup));
        Assert.Equal([$"/instances/{Id}/plugins/greeter", $"/instances/{Id}/plugins"], page.FindAll("section a").Select(a => a.GetAttribute("href")));

        var search = page.FindComponents<MudTextField<string>>()[0];
        await page.InvokeAsync(() => search.Instance.ValueChanged.InvokeAsync("greet"));
        Assert.Contains("Greeter", page.Markup);
        Assert.DoesNotContain("No setting matches", page.Markup);
    }
}
