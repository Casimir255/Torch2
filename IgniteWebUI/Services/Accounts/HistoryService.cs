using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.SQL;
using Microsoft.EntityFrameworkCore;

namespace IgniteWebUI.Services.Accounts;

/// <summary>Remembers who did what for three months.</summary>
public class HistoryService(IServiceScopeFactory scopes, InstanceManager servers, TimeProvider clock, ILogger<HistoryService> logger)
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);

    private readonly SemaphoreSlim _writing = new(1, 1);
    private DateTime _cleaned;

    public event Action? Changed;

    /// <summary>Adds something that somebody did. What the website does by itself isn't kept. It never fails, because the thing itself is done already.</summary>
    /// <param name="serverName">Only needed when the server is gone by now.</param>
    /// <param name="player">The id of a player in the text. Their name goes there instead when it is known.</param>
    public async Task AddAsync(Caller caller, string action, string serverId = "", string? serverName = null, string? player = null)
    {
        if (caller.UserId is not { } user)
            return;

        await _writing.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = clock.GetUtcNow().UtcDateTime;
            if (now - _cleaned > TimeSpan.FromHours(1))
            {
                await database.History.Where(h => h.Time < now - KeepFor).ExecuteDeleteAsync();
                _cleaned = now;
            }

            if (player != null && await database.KnownPlayers.AsNoTracking().FirstOrDefaultAsync(p => p.ServerId == serverId && p.PlayerId == player) is { Name.Length: > 0 } known)
                action = action.Replace(player, known.Name);
            action = string.Concat(action.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
            database.History.Add(new HistoryEntry
            {
                Time = now, UserId = user, UserName = caller.Name, Action = action.Length > 500 ? action[..500] + "..." : action,
                ServerId = serverId, ServerName = serverId.Length == 0 ? "" : serverName ?? servers.GetInstanceName(serverId)
            });
            await database.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't add to the history that {User} {Action}", caller.Name, action);
            return;
        }
        finally
        {
            _writing.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>The newest entries first.</summary>
    /// <param name="serverIds">Only these servers, or null for everything.</param>
    /// <param name="search">A part of the person's name or of what they did.</param>
    public async Task<List<HistoryEntry>> GetAsync(IReadOnlyCollection<string>? serverIds, string? search, int count)
    {
        using var scope = scopes.CreateScope();
        IQueryable<HistoryEntry> found = scope.ServiceProvider.GetRequiredService<AppDbContext>().History.AsNoTracking();
        if (serverIds != null)
            found = found.Where(h => serverIds.Contains(h.ServerId));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLowerInvariant();
            found = found.Where(h => h.UserName.ToLower().Contains(text) || h.Action.ToLower().Contains(text));
        }

        return await found.OrderByDescending(h => h.Id).Take(count).ToListAsync();
    }
}
