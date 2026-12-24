using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Manager.Servers;
using Microsoft.Extensions.Logging.Abstractions;
using static Torch2.Manager.Tests.TestEnvironment;

namespace Torch2.Manager.Tests;

public sealed class RestartTests : IAsyncDisposable
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");
    private readonly TestEnvironment _env = new();

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    private static DateTime Utc(string text) => DateTime.Parse(text, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);

    private static DateTime? Next(RestartSchedule schedule, string started, string now) => RestartTimes.NextUtc(schedule, Utc(started), Utc(now), Zone);

    [Fact]
    public void Next_FollowsTheInterval()
    {
        var schedule = new RestartSchedule { EveryMinutes = 120, WarnMinutes = 5 };
        Assert.Equal(Utc("2026-06-01 14:00"), Next(schedule, "2026-06-01 12:00", "2026-06-01 13:00"));
        // Overdue, so players still get their warning.
        Assert.Equal(Utc("2026-06-01 20:05"), Next(schedule, "2026-06-01 12:00", "2026-06-01 20:00"));
        Assert.Null(Next(new RestartSchedule(), "2026-06-01 12:00", "2026-06-01 20:00"));
    }

    [Fact]
    public void Next_FollowsTheClockOfTheMachine()
    {
        var schedule = new RestartSchedule { Times = ["04:00", "16:00"] };
        Assert.Equal(Utc("2026-06-01 21:00"), Next(schedule, "2026-06-01 09:00", "2026-06-01 09:00:01"));
        Assert.Equal(Utc("2026-06-02 09:00"), Next(schedule, "2026-06-01 09:00", "2026-06-01 21:00"));
        Assert.Equal(Utc("2026-12-02 10:00"), Next(schedule, "2026-06-01 09:00", "2026-12-01 23:00"));
        // 02:30 doesn't exist on the day that summer time starts.
        Assert.Equal(Utc("2026-03-08 08:30"), Next(new RestartSchedule { Times = ["02:30"] }, "2026-03-08 06:00", "2026-03-08 07:00"));
    }

    [Fact]
    public void Check_TidiesTimesAndRefusesNonsense()
    {
        Assert.Equal(["04:00", "16:30"], RestartTimes.Check(new RestartSchedule { Times = ["16:30", " 4:00", "04:00"] }).Times);
        Assert.Throws<GameOperationException>(() => RestartTimes.Check(new RestartSchedule { Times = ["25:00"] }));
        Assert.Throws<GameOperationException>(() => RestartTimes.Check(new RestartSchedule { EveryMinutes = 5 }));
        Assert.Throws<GameOperationException>(() => RestartTimes.Check(new RestartSchedule { EveryMinutes = 10, WarnMinutes = 10 }));
    }

    [Fact]
    public async Task ScheduledRestart_WarnsPlayersAndRestarts()
    {
        var server = await RunningServerAsync();
        var started = server.StartedUtc;
        await RestartAsync(server, TimeSpan.FromSeconds(1));
        await WaitForAsync(server, ServerState.Running);
        Assert.NotEqual(started, server.StartedUtc);
        Assert.Equal(1, Announcements());
    }

    [Fact]
    public async Task ScheduledRestart_IsCalledOffWhenTheScheduleChanges()
    {
        var server = await RunningServerAsync();
        var started = server.StartedUtc;
        var restart = RestartAsync(server, TimeSpan.FromSeconds(3));
        await _env.Supervisor.SaveConfigurationAsync(server.Definition.Id, _env.Supervisor.GetConfiguration(server.Definition.Id));
        await restart;
        Assert.Equal(started, server.StartedUtc);
        Assert.Equal(ServerState.Running, server.State);
    }

    private async Task<ManagedServer> RunningServerAsync()
    {
        var server = await _env.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
        return server;
    }

    private Task RestartAsync(ManagedServer server, TimeSpan time) =>
        new RestartScheduler(_env.Supervisor, NullLogger<RestartScheduler>.Instance)
            .RestartAsync(server, server.Definition.Restarts, DateTime.UtcNow + time, time, CancellationToken.None);

    private int Announcements()
    {
        lock (_env.Events)
            return _env.Events.Count(e => e.Name == "announced");
    }
}
