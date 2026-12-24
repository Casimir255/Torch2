using System;
using System.Collections.Generic;
using System.Linq;

namespace Torch2.API.Games
{
    /// <summary>
    /// Implemented by a game module when its worlds can have mods. The website keeps the mod lists. A server gets a
    /// copy of the mods in the list it uses, so it still starts when the website can't be reached.
    /// </summary>
    public interface IGameMods
    {
        /// <summary>The mods of every world on the server, including the active one when it doesn't exist yet.</summary>
        List<WorldMods> GetMods(ServerContext server);

        /// <summary>
        /// Remembers the mods chosen for a world. The game may be running, so the world itself only changes at its
        /// next start. Throws <see cref="GameOperationException"/> when the game can't use one of the mods.
        /// </summary>
        void SetMods(ServerContext server, ModSelection selection);
    }

    public static class ModSources
    {
        public const string SteamWorkshop = "SteamWorkshop";
        public const string ModIO = "ModIO";
    }

    public class ModReference
    {
        public string Id { get; set; } = "";
        public string Source { get; set; } = ModSources.SteamWorkshop;
        public string Name { get; set; } = "";

        /// <summary>True when both have the same mods in the same order. The order decides which mod wins.</summary>
        public static bool SameMods(IEnumerable<ModReference> a, IEnumerable<ModReference> b) =>
            a.Select(m => m.Key).SequenceEqual(b.Select(m => m.Key));

        internal (string, string) Key => (Source, Id);

        public bool IsSameAs(ModReference other) => Key == other.Key;
    }

    /// <summary>What a user chose for one world.</summary>
    public class ModSelection
    {
        public string World { get; set; } = "";

        /// <summary>The list on the website, or null for mods that don't come from a list.</summary>
        public int? ModListId { get; set; }

        public string ModListName { get; set; } = "";

        /// <summary>The mods the world gets, in order. Null leaves the world as it is and only forgets its list.</summary>
        public List<ModReference>? Mods { get; set; }
    }

    public class WorldMods
    {
        public string World { get; set; } = "";

        /// <summary>True for the world that loads when the server starts.</summary>
        public bool IsActive { get; set; }

        /// <summary>False for the first world of a new server, which the game creates when it starts.</summary>
        public bool Exists { get; set; } = true;

        public int? ModListId { get; set; }

        /// <summary>The list this world uses, or empty.</summary>
        public string ModListName { get; set; } = "";

        /// <summary>
        /// The mods that were chosen. Null when nothing was chosen, or when the world was only linked to a list by
        /// an older version, which never gave the mods to the game.
        /// </summary>
        public List<ModReference>? Chosen { get; set; }

        /// <summary>True while the chosen mods wait for the server's next start.</summary>
        public bool IsPending { get; set; }

        /// <summary>
        /// The mods in the world's own files, without the ones the game added because others need them. Null when
        /// the files can't be read right now.
        /// </summary>
        public List<ModReference>? Installed { get; set; }
    }
}
