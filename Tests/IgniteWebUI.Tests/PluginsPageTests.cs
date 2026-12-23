using Bunit;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using IgniteManager.Panel;
using IgniteWebUI.Components.Instances;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>The plugins page of a server, with a machine that answers like a manager would.</summary>
public sealed class PluginsPageTests : IAsyncLifetime
{
    private const string Id = "00000000-0000-0000-0000-000000bbbbbb";

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-plugins-page-").FullName;
    private readonly BunitContext _browser = new();
    private WebApplication _app = default!;
    private HubConnection _machine = default!;

    public async ValueTask InitializeAsync()
    {
        var config = new IgniteWebUICfg();
        config.Network.UseHttpsRedirection = false;
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], config, _folder);
        await _app.StartAsync();

        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
        _browser.AddAuthorization().SetAuthorized("Garrison");
        _browser.Services.AddFallbackServiceProvider(_app.Services);

        var identity = await PanelIdentity.EnrollAsync(_app.Urls.Single(), _app.Services.GetRequiredService<MachineKeys>().CreateCode(), "Box", null, allowHttp: false);
        _machine = PanelConnection.Build(identity);
        _machine.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            var result = OperationResult.Ok(new[]
            {
                new PluginStatus { Choice = new() { Id = "Votes", Name = "Votes", Version = "1.0" }, State = PluginState.Loaded, Warnings = ["It needs Lost 1.0"] },
                new PluginStatus { Choice = new() { Id = "Shop", Name = "Shop", Version = "1.0" }, State = PluginState.Failed, Problem = "No luck", Warnings = ["Not shown"] }
            });
            result.Id = request.Id;
            _ = _machine.InvokeAsync(MachineProtocol.CompleteOperation, result);
        });
        await _machine.StartAsync();
        await _machine.InvokeAsync(MachineProtocol.Hello, new MachineInfo
        {
            MachineName = "Box",
            Games = [new() { Id = "game", SupportsPlugins = true }],
            Servers = [new() { Id = Id, Name = "One", GameId = "game", State = ServerState.Running, StateSince = DateTime.UtcNow }]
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

    [Fact]
    public async Task Page_ShowsWarningsOfLoadedPlugins_AndProblemsOfTheOthers()
    {
        var instances = _app.Services.GetRequiredService<InstanceManager>();
        for (var i = 0; i < 100 && instances.GetInstanceByID(Id) == null; i++)
            await Task.Delay(50);

        _browser.Render<MudPopoverProvider>();
        var page = _browser.Render<InstancePlugins>(p => p.Add(c => c.InstanceId, Id));
        page.WaitForElement(".mud-alert");
        Assert.Equal(["It needs Lost 1.0", "No luck"], page.FindAll(".mud-alert").Select(a => a.TextContent.Trim()));
    }
}
