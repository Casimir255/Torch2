using System.Linq;
using Torch2.PluginsAPI;

namespace WelcomePlugin
{
    [Commands("welcome", "Visits of players")]
    public sealed class WelcomeCommands(Visits visits, IChat chat)
    {
        [Command("visits", "How often you were here", Rank = PlayerRank.Player)]
        public string ShowVisits(ICommandCaller caller) => caller.Player == null
            ? $"{visits.All.Count} players were here."
            : $"This is visit {visits.Find(caller.Player.SteamId)}.";

        [Command("top", "Who was here most often", Rank = PlayerRank.Player)]
        public string Top(int count = 5)
        {
            var top = visits.All.Take(count).Select(v => $"{v.Name}: {v.Count}").ToList();
            return top.Count > 0 ? string.Join("\n", top) : "Nobody was here yet.";
        }

        [Command("say", "Says something to everyone")]
        public void Say(string message) => chat.Send(message);
    }
}
