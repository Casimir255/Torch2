using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Torch2.API.Machines;

namespace Torch2.API.Models.SE1
{
    /// <summary>What Space Engineers calls the ranks of its players, and what can be done with each player.</summary>
    public static class SE1Players
    {
        /// <summary>The ranks that can be given, in the order of the game's MyPromoteLevel.</summary>
        public static readonly string[] Ranks = { "Player", "Scripter", "Moderator", "Space Master", "Admin" };

        /// <summary>Can't be given, because the game takes its owners from the administrators in its settings.</summary>
        public const string Owner = "Owner";

        /// <returns>The place in <see cref="Ranks"/>, or -1 when there is no such rank.</returns>
        public static int FindRank(string? text)
        {
            var name = (text ?? "").Replace(" ", "");
            return Array.FindIndex(Ranks, r => r.Replace(" ", "").Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Finds a player by id or name. An id that the world doesn't know is fine, because it can be banned.</summary>
        public static ServerPlayer Find(IReadOnlyCollection<ServerPlayer> players, string? text)
        {
            var wanted = (text ?? "").Trim();
            if (players.FirstOrDefault(p => p.Id == wanted) is { } byId)
                return byId;
            if (IsSteamId(wanted))
                return new ServerPlayer { Id = wanted };

            var named = players.Where(p => p.Name.Length > 0 && p.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            return named.Count switch
            {
                1 => named[0],
                0 => throw new InvalidOperationException($"There is no player called '{wanted}'."),
                _ => throw new InvalidOperationException($"More than one player is called '{wanted}'. Use the Steam ID instead.")
            };
        }

        /// <summary>Fills in what follows from the rest: the profile, and the actions that make sense.</summary>
        public static ServerPlayer Complete(ServerPlayer player)
        {
            if (IsSteamId(player.Id))
                player.ProfileUrl = $"https://steamcommunity.com/profiles/{player.Id}";
            if (player.Name.Length > 0 && player.Rank != Owner)
                player.Actions.Add("rank");
            if (player.IsOnline)
                player.Actions.Add("kick");
            player.Actions.Add(player.IsBanned ? "unban" : "ban");
            return player;
        }

        // Players from other platforms have ids too, but those start differently and have no Steam profile.
        private static bool IsSteamId(string id) =>
            id.Length == 17 && id.StartsWith("7656119", StringComparison.Ordinal) && ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out _);
    }
}
