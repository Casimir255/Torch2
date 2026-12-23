namespace IgniteWebUI.Models.Database
{
    /// <summary>What one server last said about one player. Someone who played on three servers has three of these.</summary>
    public class KnownPlayer
    {
        public string ServerId { get; set; } = "";

        /// <summary>The game's own id, such as a Steam ID.</summary>
        public string PlayerId { get; set; } = "";

        public string GameId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Rank { get; set; } = "";
        public bool IsBanned { get; set; }
        public string? ProfileUrl { get; set; }

        /// <summary>In UTC. Null for someone who was banned without ever being on the server.</summary>
        public DateTime? LastSeen { get; set; }
    }
}
