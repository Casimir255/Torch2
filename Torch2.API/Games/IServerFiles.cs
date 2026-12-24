using System;
using System.Collections.Generic;
using Torch2.API.Machines;
using Torch2.API.Plugins;

namespace Torch2.API.Games
{
    /// <summary>
    /// Implemented by a game module whose servers' files can be looked at and changed on the website. The manager does
    /// the reading, saving and undoing. The game only says what its files are and which ones to leave alone.
    /// </summary>
    public interface IServerFiles
    {
        /// <param name="world">The world the server runs, or will run when it starts.</param>
        ServerFileRules GetFileRules(ServerContext server, string? world, IReadOnlyList<PluginChoice> plugins);
    }

    /// <summary>
    /// Paths are relative to the server's data folder and use slashes. "*" stands for any one name, and a path also
    /// counts for everything inside it, except in <see cref="Fixed"/>.
    /// </summary>
    public class ServerFileRules
    {
        /// <summary>Files that Torch2 looks after itself, or that hold secrets the website never shows.</summary>
        public List<string> Hidden { get; } = new();

        /// <summary>Files and folders that keep their name and place, because something needs them there.</summary>
        public List<string> Fixed { get; } = new();

        /// <summary>Files the game overwrites while the server is on.</summary>
        public List<string> InUse { get; } = new();

        /// <summary>Exceptions to <see cref="InUse"/>.</summary>
        public List<string> NotInUse { get; } = new();

        public List<FileShortcut> Shortcuts { get; } = new();

        /// <summary>What a file or folder belongs to, by its path.</summary>
        public Dictionary<string, string> Labels { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The folders that may have files for a backup. Empty stands for the data folder itself, without its folders.</summary>
        public List<string> BackupFolders { get; } = new();

        /// <summary>Whether a file in one of those folders belongs in a backup of the server's worlds.</summary>
        public Func<string, bool> IsBackedUp { get; set; } = _ => false;
    }
}
