using Bunit;
using IgniteWebUI.Components.NavMenus;
using IgniteWebUI.Configs;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

public sealed class ServerTabsTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-tabs-").FullName;
    private readonly BunitContext _browser = new();
    private WebApplication _app = default!;

    public async ValueTask InitializeAsync()
    {
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], new IgniteWebUICfg(), _folder);
        _browser.Services.AddMudServices();
        _browser.Services.AddSingleton(_app.Services.GetRequiredService<MachineRegistry>());
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private IRenderedComponent<InstanceNavMenu> Open(string address)
    {
        _browser.Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return _browser.Render<InstanceNavMenu>(p => p.Add(m => m.ServerId, "ABC").Add(m => m.Server, new TorchInstance { InstanceID = "ABC", Name = "One" }));
    }

    [Fact]
    public async Task TheListOnAPhoneHasTheSamePagesAndNamesTheCurrentOne()
    {
        await _browser.SignInAsync(_app);
        var tabs = Open("/instances/ABC/settings?group=Chat");

        string[] Links(string where) => [.. tabs.FindAll($"{where} a").Select(a => a.GetAttribute("href")!)];
        Assert.NotEmpty(Links(".server-tabs"));
        Assert.Equal(Links(".server-tabs"), Links("#server-pages"));
        Assert.Equal("Settings", tabs.Find(".server-pages button").TextContent.Trim());

        _browser.Services.GetRequiredService<NavigationManager>().NavigateTo("/instances/ABC");
        tabs.WaitForAssertion(() => Assert.Equal("Overview", tabs.Find(".server-pages button").TextContent.Trim()));
    }

    [Fact]
    public async Task OnlyPagesThatSomebodyMayOpenHaveATab()
    {
        var accounts = _app.Services.GetRequiredService<AccountService>();
        await accounts.CreateAsync(Caller.Website, "Owner", TestLogin.Password);
        var id = await _browser.SignInAsync(_app, "Vic");
        var viewer = _app.Services.GetRequiredService<AccessService>();
        var owner = viewer.Rules.People.Values.First(p => p.IsOwner);
        Assert.Null(await viewer.SetRolesAsync(Caller.User(owner.Id, owner.Name), id, [2]));

        Assert.Equal(["Overview", "Console", "Performance"], Open("/instances/ABC").FindAll(".server-tabs a").Select(a => a.TextContent.Trim()));
    }
}
