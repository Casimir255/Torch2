using System.Collections.Concurrent;
using System.Text.Json;
using IgniteAPI.DTOs.Instances;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Models;
using IgniteWebUI.Models;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.SQL;
using Microsoft.EntityFrameworkCore;

namespace IgniteWebUI.Services.InstanceServices
{
    /// <summary>
    /// Remembers the players of every server, so they can be found while a server is stopped. Running servers are asked
    /// when somebody comes or goes, and once a minute for what else can change, such as ranks and bans.
    /// </summary>
    public class PlayerDirectory(InstanceManager instances, MachineRegistry machines, IServiceScopeFactory scopes, ILogger<PlayerDirectory> logger)
        : BackgroundService
    {
        private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan AskAtLeastEvery = TimeSpan.FromMinutes(1);

        // One writer at a time, because SQLite allows no more.
        private readonly SemaphoreSlim _writing = new(1, 1);
        private readonly ConcurrentDictionary<string, Asked> _asked = new();
        private readonly ConcurrentDictionary<string, HashSet<string>> _online = new();
        private HashSet<string> _servers = [];

        /// <summary>Raised when something about a player changed.</summary>
        public event Action? Changed;

        /// <summary>Asks a server again soon, because something was done with one of its players.</summary>
        public void AskAgain(string serverId) => _asked.TryRemove(serverId, out _);

        /// <summary>Everyone who was ever seen on these servers, with the ones they were on. The latest server comes first.</summary>
        public async Task<List<PlayerOverview>> GetAsync(Func<string, bool> includes)
        {
            using var scope = scopes.CreateScope();
            var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().KnownPlayers.AsNoTracking().ToListAsync();
            var online = _online.Where(o => IsRunning(o.Key)).ToDictionary(o => o.Key, o => o.Value);

            return rows
                .Where(r => instances.ActiveInstances.ContainsKey(r.ServerId) && includes(r.ServerId))
                .Select(r => new PlayerOnServer(r, instances.ActiveInstances.GetValueOrDefault(r.ServerId)?.Name ?? "", online.TryGetValue(r.ServerId, out var ids) && ids.Contains(r.PlayerId)))
                // The same person can play different games. Only a shared profile says that it is the same person.
                .GroupBy(p => p.Player.ProfileUrl ?? $"{p.Player.GameId}/{p.Player.PlayerId}")
                .Select(g => new PlayerOverview(g.OrderByDescending(p => p.IsOnline).ThenByDescending(p => p.Player.LastSeen).ToList()))
                .ToList();
        }

        /// <summary>Saves what a server says about its players.</summary>
        public async Task RecordAsync(string serverId, string gameId, PlayerList list, DateTime now)
        {
            var changed = false;
            await _writing.WaitAsync();
            try
            {
                using var scope = scopes.CreateScope();
                var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var known = await database.KnownPlayers.Where(p => p.ServerId == serverId).ToDictionaryAsync(p => p.PlayerId);

                foreach (var player in list.Players.DistinctBy(p => p.Id))
                {
                    if (!known.Remove(player.Id, out var row))
                    {
                        row = new KnownPlayer { ServerId = serverId, PlayerId = player.Id };
                        database.KnownPlayers.Add(row);
                    }

                    row.GameId = gameId;
                    row.Rank = player.Rank;
                    row.IsBanned = player.IsBanned;
                    row.ProfileUrl = player.ProfileUrl;
                    if (player.Name.Length > 0)
                        row.Name = player.Name;

                    // Another world can know an older visit than the one that is already saved.
                    var seen = player.IsOnline ? now : player.SinceUtc;
                    if (seen != null && (row.LastSeen == null || seen > row.LastSeen))
                        row.LastSeen = seen;
                }

                // They played in another world of this server. A list that was cut short says nothing about the rest.
                foreach (var row in known.Values.Where(_ => !list.IsShortened))
                {
                    row.IsBanned = false;
                    row.Rank = "";
                }

                var online = list.Players.Where(p => p.IsOnline).Select(p => p.Id).ToHashSet();
                changed = await database.SaveChangesAsync() > 0;
                changed |= !_online.TryGetValue(serverId, out var before) || !before.SetEquals(online);
                _online[serverId] = online;
            }
            finally
            {
                _writing.Release();
            }

            if (changed)
                Changed?.Invoke();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(CheckEvery);
            try
            {
                while (await timer.WaitForNextTickAsync(stoppingToken))
                {
                    try
                    {
                        await ForgetDeletedServersAsync();
                        await Task.WhenAll(instances.ActiveInstances.Values.Where(ShouldAsk).Select(AskAsync));
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Couldn't update the list of players");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The website is closing.
            }
        }

        private bool IsRunning(string serverId) =>
            instances.ActiveInstances.TryGetValue(serverId, out var server) && server.ServerStatus == ServerStatusEnum.Running;

        private bool ShouldAsk(TorchInstance server)
        {
            if (server.ServerStatus != ServerStatusEnum.Running)
            {
                // Asked at once when it runs again.
                _asked.TryRemove(server.InstanceID, out _);
                return false;
            }

            if (machines.FindGame(server.MachineId, server.GameId)?.Features.Any(f => f.Id == WellKnownFeatures.Players) != true)
                return false;
            return !_asked.TryGetValue(server.InstanceID, out var asked)
                || asked.PlayersOnline != server.PlayersOnline || DateTime.UtcNow - asked.At >= AskAtLeastEvery;
        }

        private async Task AskAsync(TorchInstance server)
        {
            var asked = new Asked(DateTime.UtcNow, server.PlayersOnline);
            var result = await machines.ExecuteAsync(Caller.Website, server.MachineId, MachineOperations.GetPlayers, server.InstanceID);
            if (!result.Success)
            {
                // Such as a world that is still loading. The next check asks again.
                logger.LogDebug("{Server} didn't list its players: {Reason}", server.Name, result.Message);
                return;
            }

            await RecordAsync(server.InstanceID, server.GameId ?? "", result.Data!.Value.Deserialize<PlayerList>(MachineProtocol.JsonOptions)!, asked.At);
            _asked[server.InstanceID] = asked;
        }

        private async Task ForgetDeletedServersAsync()
        {
            var current = instances.ActiveInstances.Keys.ToHashSet();
            if (current.SetEquals(_servers))
                return;

            await _writing.WaitAsync();
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().KnownPlayers.Where(p => !current.Contains(p.ServerId)).ExecuteDeleteAsync();
                foreach (var gone in _online.Keys.Except(current))
                    _online.TryRemove(gone, out _);
                _servers = current;
            }
            finally
            {
                _writing.Release();
            }
        }

        private sealed record Asked(DateTime At, int PlayersOnline);
    }

    /// <summary>One player on one server.</summary>
    public sealed record PlayerOnServer(KnownPlayer Player, string ServerName, bool IsOnline);

    /// <summary>One player on every server they were on, the latest first.</summary>
    public sealed record PlayerOverview(List<PlayerOnServer> Servers)
    {
        public PlayerOnServer Latest => Servers[0];
        public string Id => Latest.Player.PlayerId;
        public string Name { get; } = Servers.Select(s => s.Player.Name).FirstOrDefault(n => n.Length > 0) ?? "";
        public string? ProfileUrl => Latest.Player.ProfileUrl;
        public bool IsOnline => Latest.IsOnline;
        public DateTime? LastSeen => Latest.Player.LastSeen;
        public int Bans { get; } = Servers.Count(s => s.Player.IsBanned);
    }
}
