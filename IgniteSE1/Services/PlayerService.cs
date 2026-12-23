using IgniteAPI.Machines;
using IgniteAPI.Models.SE1;
using NLog;
using Sandbox;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using VRage.Game.ModAPI;

namespace IgniteSE1.Services
{
    /// <summary>
    /// The players of the running world, and what the owner can do about them. Methods with a player take a Steam ID or
    /// a name, and return a sentence about what they did.
    /// </summary>
    public class PlayerService
    {
        private static readonly Logger _logger = LogManager.GetCurrentClassLogger();
        private readonly SE1PluginGame _game;

        public PlayerService(SE1PluginGame game) => _game = game;

        public Task<PlayerList> GetPlayersAsync() => _game.RunOnGameThreadAsync(() => new PlayerList { Players = ReadPlayers() });

        public Task<string> KickAsync(string player, string caller) => ActAsync(player, caller, found =>
        {
            if (!found.IsOnline)
                throw new InvalidOperationException($"{NameOf(found)} isn't online.");
            MyMultiplayer.Static.KickClient(SteamId(found));
            return $"{NameOf(found)} was kicked.";
        });

        public Task<string> BanAsync(string player, string caller) => ActAsync(player, caller, found =>
        {
            // Also writes the game's settings file, and disconnects the player.
            MyMultiplayer.Static.BanClient(SteamId(found), true);
            return $"{NameOf(found)} was banned.";
        });

        public Task<string> UnbanAsync(string player, string caller) => ActAsync(player, caller, found =>
        {
            if (!found.IsBanned)
                throw new InvalidOperationException($"{NameOf(found)} isn't banned.");
            MyMultiplayer.Static.BanClient(SteamId(found), false);
            return $"{NameOf(found)} can join again.";
        });

        public Task<string> SetRankAsync(string player, string rank, string caller)
        {
            var index = SE1Players.FindRank(rank);
            if (index < 0)
                throw new InvalidOperationException($"There is no rank called '{rank}'.");

            var level = (MyPromoteLevel)index;
            return ActAsync(player, caller, found =>
            {
                if (level == MyPromoteLevel.Scripter && !MySession.Static.EnableScripterRole)
                    throw new InvalidOperationException("The scripter rank is turned off in this world.");
                if (found.Rank == SE1Players.Owner)
                    throw new InvalidOperationException($"{NameOf(found)} is an owner, because they are one of the administrators in the server's settings. Change it there.");
                // The game only saves the ranks of players it has met.
                if (found.Name.Length == 0)
                    throw new InvalidOperationException("Only players who have been in this world can have a rank.");
                MySession.Static.SetUserPromoteLevel(SteamId(found), level);
                return $"{NameOf(found)} now has the rank {SE1Players.Ranks[index]}.";
            });
        }

        private Task<string> ActAsync(string player, string caller, Func<ServerPlayer, string> action) => _game.RunOnGameThreadAsync(() =>
        {
            var found = SE1Players.Find(ReadPlayers(), player);
            var done = action(found);
            _logger.Info($"{done} (Steam ID {found.Id}, by {caller})");
            return done;
        });

        private static string RankName(MyPromoteLevel level) => level == MyPromoteLevel.Owner ? SE1Players.Owner : SE1Players.Ranks[(int)level];

        private static ulong SteamId(ServerPlayer player) => ulong.Parse(player.Id, CultureInfo.InvariantCulture);

        private static string NameOf(ServerPlayer player) => player.Name.Length > 0 ? player.Name : player.Id;

        /// <summary>Has to run on the game's thread.</summary>
        private static List<ServerPlayer> ReadPlayers()
        {
            var session = MySession.Static;
            var banned = new HashSet<ulong>(MySandboxGame.ConfigDedicated.Banned.Concat(MyMultiplayer.Static.BannedClients));
            var players = new List<ServerPlayer>();
            foreach (var id in session.Players.GetAllPlayers())
            {
                // Animals and other characters that the game controls have a higher number.
                if (id.SerialId != 0 || id.SteamId == 0 || id.SteamId == Sync.ServerId)
                    continue;
                if (!(session.Players.TryGetPlayerIdentity(id) is { } identity) || session.Players.IdentityIsNpc(identity.IdentityId))
                    continue;

                // The game's own worlds come with the player who made them, who was never on this server.
                var player = Describe(id, identity, banned.Remove(id.SteamId));
                if (player.IsOnline || player.IsBanned || player.SinceUtc != null)
                    players.Add(player);
            }

            // Banned before they ever played in this world.
            players.AddRange(banned.Select(id => SE1Players.Complete(new ServerPlayer { Id = id.ToString(CultureInfo.InvariantCulture), IsBanned = true })));
            return players;
        }

        private static ServerPlayer Describe(MyPlayer.PlayerId id, MyIdentity identity, bool isBanned)
        {
            var session = MySession.Static;
            var online = session.Players.GetPlayerById(id);
            var player = new ServerPlayer
            {
                Id = id.SteamId.ToString(CultureInfo.InvariantCulture),
                Name = online?.DisplayName ?? identity.DisplayName ?? "",
                IsOnline = online != null,
                IsBanned = isBanned,
                Rank = RankName(session.GetUserPromoteLevel(id.SteamId)),
                SinceUtc = ToUtc(online != null ? identity.LastLoginTime : identity.LastLogoutTime)
            };
            if (session.Factions.TryGetPlayerFaction(identity.IdentityId) is { } faction)
                player.Details["Faction"] = $"[{faction.Tag}] {faction.Name}";
            return SE1Players.Complete(player);
        }

        /// <summary>The game keeps these in the machine's own time.</summary>
        private static DateTime? ToUtc(DateTime local) => local.Year < 2000 ? null : local.ToUniversalTime();
    }
}
