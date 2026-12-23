using IgniteAPI.DTOs.Logs;
using IgniteWebUI.Services.InstanceServices;

namespace IgniteWebUI.Widgets;

public sealed record WidgetOption(string Value, string Label);

/// <summary>Lists the targets a widget can be about. Its constructor can ask for any service of the website.</summary>
public interface IWidgetOptions
{
    IEnumerable<WidgetOption> GetOptions();
}

/// <summary>Where log lines can come from.</summary>
public sealed class LogSourceOptions : IWidgetOptions
{
    public IEnumerable<WidgetOption> GetOptions() => LogSources.All.Select(s => new WidgetOption(s, s));
}

/// <summary>The servers. On a server's own page, no choice means that server.</summary>
public sealed class ServerOptions(InstanceManager servers) : IWidgetOptions
{
    public IEnumerable<WidgetOption> GetOptions() => servers.ActiveInstances.Values
        .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
        .Select(s => new WidgetOption(s.InstanceID, s.Name));
}
