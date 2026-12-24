using System.Globalization;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.Manager.Servers;

/// <summary>Works out when a server's schedule restarts it.</summary>
public static class RestartTimes
{
    /// <summary>A tidy copy of what someone entered. Throws when it makes no sense.</summary>
    public static RestartSchedule Check(RestartSchedule schedule)
    {
        if (schedule.EveryMinutes is < 0 or > 30 * 24 * 60 or (> 0 and < 10))
            throw new GameOperationException("Choose between 10 minutes and 30 days for the restarts.");
        if (schedule.WarnMinutes is < 0 or > 60)
            throw new GameOperationException("Players can be warned up to 60 minutes before a restart.");
        if (schedule.EveryMinutes > 0 && schedule.WarnMinutes >= schedule.EveryMinutes)
            throw new GameOperationException("The time between restarts has to be longer than the warning.");

        return new RestartSchedule
        {
            EveryMinutes = schedule.EveryMinutes,
            WarnMinutes = schedule.WarnMinutes,
            Times = schedule.Times
                .Select(text => TimeOnly.TryParseExact(text.Trim(), "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                    ? time
                    : throw new GameOperationException($"'{text}' isn't a time. Use times like 04:00 or 16:30."))
                .Distinct()
                .Order()
                .Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture))
                .ToList()
        };
    }

    /// <summary>
    /// The next restart, or null when there is none. One that is overdue, for example because the manager was off,
    /// still leaves time to warn the players.
    /// </summary>
    public static DateTime? NextUtc(RestartSchedule schedule, DateTime startedUtc, DateTime nowUtc, TimeZoneInfo zone)
    {
        DateTime? next = null;
        if (schedule.EveryMinutes > 0)
        {
            var due = startedUtc.AddMinutes(schedule.EveryMinutes);
            next = due > nowUtc ? due : nowUtc.AddMinutes(schedule.WarnMinutes);
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
        foreach (var text in schedule.Times)
        {
            var time = TimeOnly.ParseExact(text, "HH:mm", CultureInfo.InvariantCulture);
            var at = ToUtc(today, time, zone);
            if (at <= nowUtc)
                at = ToUtc(today.AddDays(1), time, zone);
            if (next == null || at < next)
                next = at;
        }

        return next;
    }

    private static DateTime ToUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time);
        if (zone.IsInvalidTime(local))
            local = local.AddHours(1); // The clock skips this time today.
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
