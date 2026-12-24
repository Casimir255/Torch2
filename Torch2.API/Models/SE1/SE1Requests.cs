namespace Torch2.API.Models.SE1
{
    /// <summary>Requests that only Torch2.SE1 answers, on top of the ones every linked game knows.</summary>
    public static class SE1Requests
    {
        /// <summary>Saves the running world and copies it. Its payload is a <see cref="WorldCopyRequest"/>.</summary>
        public const string CopyWorld = "world.copy";

        /// <summary>Shows a text in the game's chat. The answer is the number of players online.</summary>
        public const string Announce = "announce";

        /// <summary>
        /// Asked by the server: where the files of these Steam mods are. Its payload is a list of
        /// <see cref="ModVersion"/>, and the answer is a list of <see cref="ModFiles"/>. The manager downloads what it
        /// doesn't have, and leaves out mods it can't get.
        /// </summary>
        public const string GetMods = "mods.get";
    }

    public class ModVersion
    {
        public ulong Id { get; set; }

        /// <summary>When its author last changed it, in seconds since 1970.</summary>
        public long Updated { get; set; }
    }

    public class ModFiles
    {
        public ulong Id { get; set; }

        /// <summary>The mod's folder, or its file for old mods that are one packed file.</summary>
        public string Path { get; set; } = "";
    }

    public class WorldCopyRequest
    {
        public string World { get; set; } = "";

        /// <summary>The folder to copy the world to.</summary>
        public string Destination { get; set; } = "";
    }
}
