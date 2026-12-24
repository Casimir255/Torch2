using Torch2.API.Machines;

namespace Torch2.Manager.Backups;

/// <summary>Decides which backups are no longer needed. Kept ones are never on the list.</summary>
public static class BackupRetention
{
    /// <summary>The newest ones always stay, whatever their age or size.</summary>
    private const int AlwaysStay = 3;

    private static readonly TimeSpan SafetyLifetime = TimeSpan.FromDays(14);

    /// <summary>Every backup stays for the first hours, then one a day, then one a week.</summary>
    private static (int Hours, int Days, int Weeks) Rule(BackupHistory history) => history switch
    {
        BackupHistory.Light => (24, 3, 0),
        BackupHistory.Long => (48, 30, 12),
        _ => (24, 7, 4)
    };

    public static List<WorldBackup> Expired(IEnumerable<WorldBackup> backups, BackupHistory history, DateTime nowUtc)
    {
        var expired = new List<WorldBackup>();
        foreach (var world in backups.Where(b => !b.Kept).GroupBy(b => b.World, StringComparer.OrdinalIgnoreCase))
        {
            var scheduled = world.Where(b => b.Reason == BackupReason.Scheduled).OrderByDescending(b => b.CreatedUtc).ToList();
            var stay = Needed(scheduled, history, nowUtc);
            expired.AddRange(scheduled.Skip(AlwaysStay).Where(b => !stay.Contains(b)));
            expired.AddRange(world.Where(b => b.Reason != BackupReason.Scheduled && nowUtc - b.CreatedUtc > SafetyLifetime));
        }

        return expired;
    }

    /// <summary>The oldest backups that have to go to stay within the limit.</summary>
    public static List<WorldBackup> OverLimit(IReadOnlyCollection<WorldBackup> backups, long maxBytes)
    {
        var total = backups.Sum(b => b.SizeBytes);
        var newest = backups.OrderByDescending(b => b.CreatedUtc).Take(AlwaysStay).ToHashSet();
        var remove = new List<WorldBackup>();
        foreach (var backup in backups
                     .Where(b => !b.Kept && !newest.Contains(b))
                     .OrderBy(b => b.Reason != BackupReason.Scheduled).ThenBy(b => b.CreatedUtc))
        {
            if (total <= maxBytes)
                break;
            total -= backup.SizeBytes;
            remove.Add(backup);
        }

        return remove;
    }

    /// <param name="scheduled">Newest first, so the last backup of a day or week is the one that stays.</param>
    private static HashSet<WorldBackup> Needed(List<WorldBackup> scheduled, BackupHistory history, DateTime nowUtc)
    {
        var (hours, days, weeks) = Rule(history);
        var today = nowUtc.ToLocalTime().Date;
        var seen = new HashSet<(char, int)>();
        var needed = new HashSet<WorldBackup>();
        foreach (var backup in scheduled)
        {
            var day = backup.CreatedUtc.ToLocalTime().Date;
            var age = (today - day).Days;

            // Weeks are counted in fixed blocks of days. Counting back from today would pick another one every day.
            var week = (day - DateTime.MinValue).Days / 7;
            var weekAge = (today - DateTime.MinValue).Days / 7 - week;

            var stays = nowUtc - backup.CreatedUtc <= TimeSpan.FromHours(hours);
            if (age <= days && seen.Add(('d', age)))
                stays = true;
            if (weekAge <= weeks && weeks > 0 && seen.Add(('w', week)))
                stays = true;
            if (stays)
                needed.Add(backup);
        }

        return needed;
    }
}
