using System.Collections.Concurrent;
using Torch2.API.Machines;

namespace Torch2.Manager.Servers;

/// <summary>Restarts servers at the times in their settings, after warning the players.</summary>
public sealed class RestartScheduler(ServerSupervisor supervisor, ILogger<RestartScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(20);

    // The servers whose restart is so close that it is being waited for.
    private readonly ConcurrentDictionary<string, bool> _soon = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        try
        {
            do
            {
                foreach (var server in supervisor.Servers)
                    Check(server, ct);
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Check(ManagedServer server, CancellationToken ct)
    {
        var schedule = server.Definition.Restarts;
        var now = DateTime.UtcNow;
        if (server.State != ServerState.Running || RestartTimes.NextUtc(schedule, server.StartedUtc, now, TimeZoneInfo.Local) is not { } next)
            return;

        // Early enough that the first message, or the restart itself, doesn't fall between two checks.
        if (next - now <= TimeSpan.FromMinutes(schedule.WarnMinutes) + 2 * CheckInterval && _soon.TryAdd(server.Definition.Id, true))
            _ = RestartAsync(server, schedule, next, TimeSpan.FromMinutes(schedule.WarnMinutes), ct);
    }

    internal async Task RestartAsync(ManagedServer server, RestartSchedule schedule, DateTime restartUtc, TimeSpan warnFor, CancellationToken ct)
    {
        try
        {
            var started = server.StartedUtc;
            var countdown = new RestartCountdown(server, logger)
            {
                IsStillWanted = () => server.StartedUtc == started && server.Definition.Restarts == schedule
            };
            if (!await countdown.WaitAsync(restartUtc, warnFor, ct))
                return;

            logger.LogInformation("Restarting {Server}, as scheduled", server.Definition.Name);
            await server.RestartAsync(keepTrying: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The scheduled restart of {Server} didn't work", server.Definition.Name);
        }
        finally
        {
            _soon.TryRemove(server.Definition.Id, out _);
        }
    }
}
