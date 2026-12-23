using Microsoft.AspNetCore.Components;

namespace IgniteWebUI.Components.Shared;

/// <summary>A component that shows things that can change many times a second.</summary>
public abstract class RefreshingComponent : ComponentBase, IDisposable
{
    private static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(250);

    private readonly List<Action> _cleanup = [];
    private int _refreshing;
    private volatile bool _disposed;

    /// <summary>
    /// Draws the component again soon. Can be called from any thread and as often as needed, because calls close
    /// together become one.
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

    /// <summary>Runs when the component goes away. Use it to stop listening to events.</summary>
    protected void OnRemoved(Action cleanup) => _cleanup.Add(cleanup);

    public void Dispose()
    {
        _disposed = true;
        _cleanup.ForEach(c => c());
        GC.SuppressFinalize(this);
    }
}
