using System.Text.Json;
using IgniteAPI.Machines;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Components;

namespace IgniteWebUI.Components.Performance;

/// <summary>Asks a machine for its measurements, again and again while the page is open.</summary>
public abstract class PerformancePage : ComponentBase, IDisposable
{
    // As often as the manager measures.
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _closed = new();
    private int _asked;

    [Inject] protected MyAccess Access { get; set; } = default!;
    [Inject] private MachineRegistry Registry { get; set; } = default!;

    protected int Minutes { get; private set; } = 60;
    protected PerformanceReport? Report { get; private set; }

    /// <summary>Why there is nothing new.</summary>
    protected string? Problem { get; private set; }

    /// <summary>The machine, and the server when it is about only one.</summary>
    protected abstract (string? MachineId, string ServerId) Target { get; }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
            return;

        // Not while the page is prepared, so that shows at once and a slow machine is only asked by the open page.
        try
        {
            using var timer = new PeriodicTimer(RefreshInterval);
            do
                await LoadAsync();
            while (await timer.WaitForNextTickAsync(_closed.Token));
        }
        catch (OperationCanceledException)
        {
        }
    }

    protected async Task ShowAsync(int minutes)
    {
        Minutes = minutes;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var question = ++_asked;
        var (machine, server) = Target;
        var result = await Registry.ExecuteAsync(Access.Caller, machine, MachineOperations.GetPerformance, server, new PerformanceRequest { Minutes = Minutes });

        // Another range was chosen in the meantime, or the page was closed.
        if (question != _asked || _closed.IsCancellationRequested)
            return;

        Problem = result.Success ? null : result.Message;
        if (result.Success)
            Report = result.Data!.Value.Deserialize<PerformanceReport>(MachineProtocol.JsonOptions);
        StateHasChanged();
    }

    public void Dispose()
    {
        _closed.Cancel();
        GC.SuppressFinalize(this);
    }
}
