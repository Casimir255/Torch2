using Torch2.PluginsAPI;

namespace WelcomePlugin
{
    /// <summary>Greets players when they join.</summary>
    public sealed class WelcomePlugin : ServerPlugin
    {
        private readonly ISettings<WelcomeSettings> _settings;
        private readonly IChat _chat;
        private readonly Visits _visits;
        private readonly ILog _log;

        public WelcomePlugin(ISettings<WelcomeSettings> settings, IChat chat, IPlayers players, Visits visits, ILog log)
        {
            _settings = settings;
            _chat = chat;
            _visits = visits;
            _log = log;
            players.Joined += Greet;
        }

        protected override void WorldLoaded() => _log.Info($"Knows {_visits.All.Count} players");

        private void Greet(Player player)
        {
            var count = _visits.Add(player);
            var settings = _settings.Value;
            var greeting = count == 1 ? settings.FirstGreeting : settings.Greeting;
            if (greeting.Length > 0)
                _chat.Send(greeting.Replace("{name}", player.Name).Replace("{visits}", count.ToString()), settings.Author, settings.Everyone ? null : player);
        }
    }
}
