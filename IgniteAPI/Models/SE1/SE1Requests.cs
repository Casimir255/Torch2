namespace IgniteAPI.Models.SE1
{
    /// <summary>Requests that only IgniteSE1 answers, on top of the ones every linked game knows.</summary>
    public static class SE1Requests
    {
        /// <summary>Saves the running world and copies it. Its payload is a <see cref="WorldCopyRequest"/>.</summary>
        public const string CopyWorld = "world.copy";

        /// <summary>Shows a text in the game's chat. The answer is the number of players online.</summary>
        public const string Announce = "announce";
    }

    public class WorldCopyRequest
    {
        public string World { get; set; } = "";

        /// <summary>The folder to copy the world to.</summary>
        public string Destination { get; set; } = "";
    }
}
