using Torch2.API.Attributes;
using Torch2.API.Models.Commands;
using Torch2.SE1.Services;
using System.Linq;
using System.Threading.Tasks;

namespace Torch2.SE1.Commands
{
    /// <summary>Also the actions on the website's Players page.</summary>
    [CommandGroup("players", "Commands for the players on the server", CommandTypeEnum.AdminOnly)]
    public class PlayerCommands
    {
        private readonly ICommandContext _ctx;
        private readonly PlayerService _players;

        public PlayerCommands(ICommandContext ctx, PlayerService players)
        {
            _ctx = ctx;
            _players = players;
        }

        [Command("list", "Shows who is online")]
        public async Task List()
        {
            var online = (await _players.GetPlayersAsync()).Players.Where(p => p.IsOnline).ToList();
            _ctx.RespondLine(online.Count == 0 ? "Nobody is online." : $"{online.Count} online:");
            foreach (var player in online)
                _ctx.RespondLine($"{player.Name} ({player.Id}), {player.Rank}");
        }

        [Command("kick", "Disconnects a player. They can join again after 5 minutes")]
        public async Task Kick([Input("player", "Steam ID or name")] string player) =>
            _ctx.RespondLine(await _players.KickAsync(player, _ctx.Caller));

        [Command("ban", "Disconnects a player and keeps them out")]
        public async Task Ban([Input("player", "Steam ID or name")] string player) =>
            _ctx.RespondLine(await _players.BanAsync(player, _ctx.Caller));

        [Command("unban", "Lets a banned player join again")]
        public async Task Unban([Input("player", "Steam ID or name")] string player) =>
            _ctx.RespondLine(await _players.UnbanAsync(player, _ctx.Caller));

        [Command("rank", "Changes what a player may do in the game")]
        public async Task Rank(
            [Input("player", "Steam ID or name")] string player,
            [Input("rank", "Player, Scripter, Moderator, Space Master or Admin")] string rank) =>
            _ctx.RespondLine(await _players.SetRankAsync(player, rank, _ctx.Caller));
    }
}
