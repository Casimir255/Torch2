using Torch2.PluginsAPI;

namespace WelcomePlugin
{
    public sealed class WelcomeSettings
    {
        [Setting("Greeting for new players", Description = "{name} becomes the player's name. Empty for no greeting")]
        public string FirstGreeting { get; set; } = "Welcome to the server, {name}!";

        [Setting("Greeting for players who were here before", Description = "{name} becomes the player's name, and {visits} the number of visits")]
        public string Greeting { get; set; } = "Welcome back, {name}! This is visit {visits}.";

        [Setting("Who says it", Required = true)]
        public string Author { get; set; } = "Server";

        [Setting("Show it to everyone")]
        public bool Everyone { get; set; }
    }
}
