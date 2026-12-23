using IgniteWebUI.Models.Contexts;
using Microsoft.AspNetCore.Components;

namespace IgniteWebUI.Widgets;

/// <summary>The base of every dashboard widget.</summary>
public abstract class WidgetBase : ComponentBase, IDisposable
{
    private static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(250);

    private readonly List<Action> _cleanup = [];
    private int _refreshing;
    private volatile bool _disposed;

    /// <summary>The server whose page this is on, or null on the home page.</summary>
    [CascadingParameter] public InstanceContext? Page { get; set; }

    /// <summary>The chosen server, or the page's own server when none is chosen.</summary>
    protected string ServerOrPage(string chosen) => chosen.Length > 0 ? chosen : Page?.InstanceId ?? "";

    /// <summary>
    /// Draws the widget again soon. Can be called from any thread and as often as needed, because calls close together
    /// become one.
    /// </summary>
    protected void Refresh()
    {
        if (!_disposed && Interlocked.Exchange(ref _refreshing, 1) == 0)
            _ = RefreshSoonAsync();
    }

    private async Task RefreshSoonAsync()
    {
        await Task.Delay(RefreshDelay);
        _refreshing = 0;
        if (_disposed)
            return;

        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
            // The page closed in the meantime.
        }
    }

    /// <summary>Runs when the widget goes away. Use it to stop listening to events.</summary>
    protected void OnRemoved(Action cleanup) => _cleanup.Add(cleanup);

    public void Dispose()
    {
        _disposed = true;
        _cleanup.ForEach(c => c());
        GC.SuppressFinalize(this);
    }
}
