using Bunit;
using IgniteAPI.Models;
using IgniteWebUI.Components.Shared;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace IgniteWebUI.Tests;

public sealed class HintTests : IAsyncDisposable
{
    private readonly BunitContext _browser = new();

    public HintTests()
    {
        _browser.JSInterop.Mode = JSRuntimeMode.Loose;
        _browser.Services.AddMudServices();
        _browser.Services.AddSingleton(new IgniteWebUICfg());
        _browser.Services.AddSingleton<InstanceManager>();
    }

    public ValueTask DisposeAsync() => _browser.DisposeAsync();

    [Fact]
    public void ItsButtonOpensItsOwnExplanation()
    {
        var first = _browser.Render<Hint>(p => p.Add(h => h.About, "Sim speed").Add(h => h.Text, "One.\nTwo."));
        var second = _browser.Render<Hint>(p => p.Add(h => h.About, "Grids").Add(h => h.Text, "Three."));

        var button = first.Find("button");
        Assert.Equal("button", button.GetAttribute("type"));
        Assert.Equal("About: Sim speed", button.GetAttribute("aria-label"));
        Assert.Equal(first.Find("[popover]").Id, button.GetAttribute("popovertarget"));
        Assert.NotEqual(first.Find("[popover]").Id, second.Find("[popover]").Id);
        Assert.Equal(["One.", "Two."], first.FindAll("p").Select(p => p.TextContent));
    }

    [Fact]
    public void APageHeaderHasOneOnlyWhenThereIsSomethingToExplain()
    {
        Assert.Empty(_browser.Render<PageHeader>(p => p.Add(h => h.Title, "Files")).FindAll(".info-button"));
        Assert.Single(_browser.Render<PageHeader>(p => p.Add(h => h.Title, "Files").Add(h => h.Help, "Help.")).FindAll(".info-button"));
    }

    [Fact]
    public void EveryStatusHasAnExplanation() =>
        Assert.All(Enum.GetValues<ServerStatusEnum>(), status => Assert.NotEmpty(HelpTexts.Status(status)));
}
