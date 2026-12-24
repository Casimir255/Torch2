using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Torch2.API.Games
{
    /// <summary>
    /// Implemented by a game module whose worlds have settings of their own, such as the number of players. They stay
    /// with the world, so a backup or a copy has them too. Settings of the server itself belong in
    /// <see cref="GameDescriptor.Settings"/>.
    /// </summary>
    public interface IWorldSettings
    {
        /// <summary>
        /// The settings of one world. The installed version of the game decides which ones there are, so two servers of
        /// the same game can have different ones.
        /// </summary>
        Task<WorldSettings> GetWorldSettingsAsync(ServerContext server, string world, CancellationToken ct);

        /// <summary>
        /// Saves the settings that changed. The game may be running, so the world itself only changes the next time it
        /// loads. Throws <see cref="GameOperationException"/> when a value can't be used.
        /// </summary>
        Task SaveWorldSettingsAsync(ServerContext server, WorldSettingsChange change, CancellationToken ct);

        /// <summary>The settings of a world as a file that <see cref="ReadWorldSettingsFileAsync"/> can read.</summary>
        Task<WorldSettingsFile> ExportWorldSettingsAsync(ServerContext server, string world, CancellationToken ct);

        /// <summary>
        /// The settings in a file, which can also be one of the game's own files. Nothing is saved. Settings that the
        /// file doesn't mention aren't in the values.
        /// </summary>
        Task<WorldSettings> ReadWorldSettingsFileAsync(ServerContext server, WorldSettingsFile file, CancellationToken ct);
    }

    public class WorldSettings
    {
        public string World { get; set; } = "";

        /// <summary>Made from what the installed game says about its settings.</summary>
        public List<SettingField> Fields { get; set; } = new();

        /// <summary>What the world has, including changes that still wait. Settings it doesn't mention have their default.</summary>
        public Dictionary<string, JsonElement> Values { get; set; } = new();

        /// <summary>The keys of settings that were changed and wait until the world loads again.</summary>
        public List<string> Pending { get; set; } = new();

        /// <summary>The value of a setting, or its default when the world doesn't mention it.</summary>
        public JsonElement? Get(SettingField field) => Values.TryGetValue(field.Key, out var value) ? value : field.Default;
    }

    public class WorldSettingsFile
    {
        public string Name { get; set; } = "";
        public byte[] Data { get; set; } = System.Array.Empty<byte>();
    }

    public class WorldSettingsRequest
    {
        public string World { get; set; } = "";
    }

    public class WorldSettingsChange
    {
        public string World { get; set; } = "";

        /// <summary>Only the settings that change. Null brings back the default.</summary>
        public Dictionary<string, JsonElement> Settings { get; set; } = new();
    }
}
