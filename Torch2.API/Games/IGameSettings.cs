using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Torch2.API.Games
{
    /// <summary>
    /// Implemented by a game module when some of its settings live in the game's own files, or when their choices
    /// differ per server. The other settings are kept by the manager and need nothing from the module.
    /// </summary>
    public interface IGameSettings
    {
        /// <summary>
        /// The choices a field has on this server, such as the worlds it has. Null when the field's own description
        /// already says everything.
        /// </summary>
        IReadOnlyList<string>? GetOptions(ServerContext server, SettingField field);

        /// <summary>
        /// The current values of the fields with <see cref="SettingField.StoredByGame"/>. Leave out what has no
        /// value yet. A secret only needs some value when it is set, because it is never sent to the website.
        /// </summary>
        Dictionary<string, JsonElement> Read(ServerContext server);

        /// <summary>
        /// Throws <see cref="GameOperationException"/> when a value can't be used, for reasons that the field's
        /// description can't express. Runs before anything is saved.
        /// </summary>
        void Check(IReadOnlyDictionary<string, JsonElement> changes);

        /// <summary>
        /// Saves the fields that changed. A null value clears the field. The game may be running, in which case the
        /// values must survive until its next start.
        /// </summary>
        void Save(ServerContext server, IReadOnlyDictionary<string, JsonElement> changes);
    }

    /// <summary>
    /// Implemented by a game module when the files of existing servers have to be converted. The manager converts a
    /// server once, while it isn't running, and before anything reads its settings.
    /// </summary>
    public interface IGameDataUpgrade
    {
        /// <summary>
        /// Prepares the conversion. It runs again after a failure, so it must be repeatable, and it may not remove
        /// or change anything the server had. That is what <see cref="DataUpgrade.Finish"/> is for.
        /// </summary>
        DataUpgrade Upgrade(ServerContext server);
    }

    public class DataUpgrade
    {
        /// <summary>Settings to change on the server.</summary>
        public Dictionary<string, JsonElement> Settings { get; set; } = new();

        /// <summary>Extra setups the server had. Each one becomes a server of its own.</summary>
        public List<SplitServer> NewServers { get; set; } = new();

        public string Notes { get; set; } = "";

        /// <summary>Puts the old files away. Runs once the new settings are saved.</summary>
        public Action? Finish { get; set; }
    }

    public class SplitServer
    {
        /// <summary>Tells the setups of one server apart, and stays the same when the conversion runs again.</summary>
        public string Key { get; set; } = "";

        public string Name { get; set; } = "";
        public string Notes { get; set; } = "";

        /// <summary>Changes to the original server's settings. A port that is taken is replaced by a free one.</summary>
        public Dictionary<string, JsonElement> Settings { get; set; } = new();

        /// <summary>Fills the new server's own folder.</summary>
        public Action<ServerContext> Prepare { get; set; } = _ => { };
    }
}
