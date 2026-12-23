using Bunit;
using IgniteWebUI.Components.NavMenus;
using IgniteWebUI.Models;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IgniteWebUI.Tests;

public sealed class ServerTabsTests : IAsyncDisposable
{
    private readonly BunitContext _browser = new();

    public ServerTabsTests() => _browser.Services.AddSingleton(new MachineRegistry(null!));

    public ValueTask DisposeAsync() => _browser.DisposeAsync();

    [Fact]
    public void TheListOnAPhoneHasTheSamePagesAndNamesTheCurrentOne()
    {
        var navigation = _browser.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/instances/ABC/settings?group=Chat");
        var tabs = _browser.Render<InstanceNavMenu>(p => p.Add(m => m.ServerId, "ABC").Add(m => m.Server, new TorchInstance { InstanceID = "ABC", Name = "One" }));

        string[] Links(string where) => [.. tabs.FindAll($"{where} a").Select(a => a.GetAttribute("href")!)];
        Assert.NotEmpty(Links(".server-tabs"));
        Assert.Equal(Links(".server-tabs"), Links("#server-pages"));
        Assert.Equal("Settings", tabs.Find(".server-pages button").TextContent.Trim());

        navigation.NavigateTo("/instances/ABC");
        tabs.WaitForAssertion(() => Assert.Equal("Overview", tabs.Find(".server-pages button").TextContent.Trim()));
    }
}
