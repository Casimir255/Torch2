using IgniteWebUI.Widgets;
using Microsoft.Extensions.DependencyInjection;

namespace FakeWebPlugin;

/// <summary>A small website plugin for the tests. It is also an example of how to write one.</summary>
public sealed class Plugin : IWebPlugin
{
    public void ConfigureServices(IServiceCollection services) => services.AddSingleton<VoteSites>();
}

public sealed class VoteSites
{
    public Dictionary<string, int> Votes { get; } = new() { ["alpha"] = 12, ["beta"] = 7 };
}

/// <summary>What the widget can be about. The website shows these as choices.</summary>
public sealed class VoteSiteOptions(VoteSites sites) : IWidgetOptions
{
    public IEnumerable<WidgetOption> GetOptions() => sites.Votes.Keys.Select(name => new WidgetOption(name, $"Site {name}"));
}
