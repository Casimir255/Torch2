using System.Collections.Concurrent;
using Bunit;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteManager.Panel;
using IgniteWebUI.Components.Dialogs;
using IgniteWebUI.Components.Pages;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>The add-ons in the menu of the Machines page, with a machine that answers like a manager would.</summary>
public sealed class AddOnsDialogTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-add-ons-").FullName;
    private readonly BunitContext _browser = new();
    private readonly ConcurrentQueue<string> _changes = [];
    private readonly AddOnStatus _addOn = new() { GameId = "game", Id = "old", Name = "Old plugins", AvailableVersion = "1.1.0" };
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
        _browser.AddAuthorization().SetAuthorized("Garrison");
        _browser.Services.AddFallbackServiceProvider(_app.Services);

        _machine = PanelConnection.Build(await PanelIdentity.EnrollAsync(_app.Urls.Single(), Get<MachineKeys>().CreateCode(), "Box", null, allowHttp: false));
        _machine.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            if (request.Operation != MachineOperations.GetAddOns)
            {
                _changes.Enqueue(request.Operation);
                _addOn.InstalledVersion = request.Operation == MachineOperations.InstallAddOn ? _addOn.AvailableVersion : null;
                _addOn.HasUpdate = false;
            }

            var result = OperationResult.Ok(new List<AddOnStatus> { _addOn });
            result.Id = request.Id;
            _ = _machine.InvokeAsync(MachineProtocol.CompleteOperation, result);
        });
        await _machine.StartAsync();
        await _machine.InvokeAsync(MachineProtocol.Hello, new MachineInfo { MachineName = "Box", Games = [new() { Id = "game", SupportsAddOns = true }] });
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _machine.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private static async Task ClickAsync(IRenderedComponent<MudDialogProvider> dialogs, string button)
    {
        dialogs.WaitForAssertion(() => Assert.Contains(dialogs.FindAll("button"), b => b.TextContent.Trim() == button && !b.HasAttribute("disabled")));
        await dialogs.FindAll("button").Last(b => b.TextContent.Trim() == button).ClickAsync(new());
    }

    [Fact]
    public async Task AddOn_IsInstalledAndUninstalledFromTheMachinesMenu()
    {
        var popovers = _browser.Render<MudPopoverProvider>();
        var dialogs = _browser.Render<MudDialogProvider>();
        var page = _browser.Render<Machines>();
        page.WaitForElement("button[aria-label='More for Box']").Click();
        popovers.WaitForAssertion(() => Assert.Contains(popovers.FindAll(".mud-menu-item"), i => i.TextContent.Trim() == "Add-ons"));
        await popovers.FindAll(".mud-menu-item").Single(i => i.TextContent.Trim() == "Add-ons").ClickAsync(new());

        await ClickAsync(dialogs, "Install");
        dialogs.WaitForAssertion(() => Assert.Contains("Version 1.1.0", dialogs.Markup));
        var uninstalling = ClickAsync(dialogs, "Uninstall"); // Ends once the question is answered.
        dialogs.WaitForAssertion(() => Assert.Contains("Uninstall Old plugins?", dialogs.Markup));
        Assert.Equal([MachineOperations.InstallAddOn], _changes); // It asks first.
        await ClickAsync(dialogs, "Uninstall");
        await uninstalling;
        dialogs.WaitForAssertion(() => Assert.Contains("Not installed", dialogs.Markup));
        Assert.Equal([MachineOperations.InstallAddOn, MachineOperations.UninstallAddOn], _changes);
    }

    [Fact]
    public async Task AddOnInUse_NamesTheServersAndCantBeChanged()
    {
        (_addOn.InstalledVersion, _addOn.HasUpdate, _addOn.InUseBy) = ("1.0.0", true, ["Alpha"]);
        var dialogs = _browser.Render<MudDialogProvider>();
        var machine = Get<MachineRegistry>().Machines.Single();
        await dialogs.InvokeAsync(() => _browser.Services.GetRequiredService<IDialogService>()
            .ShowAsync<AddOnsDialog>("Add-ons", new DialogParameters<AddOnsDialog> { { d => d.MachineId, machine.Id } }));

        dialogs.WaitForAssertion(() => Assert.Contains("stop this server first: Alpha", dialogs.Markup));
        Assert.All(dialogs.FindAll("button").Where(b => b.TextContent.Trim() is "Update" or "Uninstall"), b => Assert.True(b.HasAttribute("disabled")));
        Assert.Empty(_changes);
    }
}
