using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.Manager.Servers;

/// <summary>Tells the players of a server that it is about to restart, and waits until then.</summary>
public sealed class RestartCountdown(ManagedServer server, ILogger logger)
{
    private static readonly TimeSpan[] Reminders =
        [TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10)];

    /// <summary>Added to the message, such as "to go back to an earlier save".</summary>
    public string Why { get; init; } = "";

    /// <summary>Stops waiting as soon as there is nobody to warn.</summary>
    public bool SkipWhenEmpty { get; init; }

    public Func<bool> IsStillWanted { get; init; } = () => true;

    /// <param name="warnFor">How long before the restart the first message is shown.</param>
    /// <returns>False when the server stopped, or the restart isn't wanted any more.</returns>
    public async Task<bool> WaitAsync(DateTime restartUtc, TimeSpan warnFor, CancellationToken ct = default)
    {
        var nextMessage = warnFor;
        while (server.State == ServerState.Running && IsStillWanted())
        {
            var left = restartUtc - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
                return true;

            if (left <= nextMessage)
            {
                if (await AnnounceAsync(left, ct) == 0 && SkipWhenEmpty)
                    return true;
                nextMessage = Reminders.FirstOrDefault(r => r < left - TimeSpan.FromSeconds(2));
            }

            // Short waits, to notice in time when it isn't wanted any more.
            var pause = left - nextMessage;
            await Task.Delay(pause < TimeSpan.FromSeconds(2) ? pause : TimeSpan.FromSeconds(2), ct);
        }

        return false;
    }

    private async Task<int> AnnounceAsync(TimeSpan left, CancellationToken ct)
    {
        if (server.Game is not IPlayerMessages game)
            return 0;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            return await game.AnnounceAsync(server.CreateContext(), $"The server restarts in {Describe(left)} {Why}".TrimEnd() + ".", timeout.Token);
        }
        catch (Exception ex) when (ex is GameOperationException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Couldn't warn the players of {Server}: {Reason}", server.Definition.Name, ex.Message);
            return 0;
        }
    }

    public static string Describe(TimeSpan time) =>
        time.TotalSeconds > 90 ? $"{time.TotalMinutes:0} minutes" : $"{time.TotalSeconds:0} seconds";
}
