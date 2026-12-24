#nullable enable
using Torch2.API.Utils;
using Torch2.API.Games;
using Torch2.API.Models.Configs;
using Torch2.API.Models.SE1;
using Torch2.Utils.Services;
using Torch2.Utils.Services.WebPanel;
using NLog;
using Sandbox.Engine.Networking;
using Sandbox.Engine.Utils;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using VRage;
using VRage.Game;
using VRage.ObjectBuilders.Private;
using VRage.Utils;

namespace Torch2.SE1.Services
{
    /// <summary>The server's worlds, and the game settings it runs them with.</summary>
    public class WorldManager : ServiceBase
    {
        private readonly Logger _logger = LogManager.GetCurrentClassLogger();
        private readonly ConfigService _configs;
        private List<WorldInfo> _worlds = new List<WorldInfo>();

        public event Action<List<WorldInfo>>? WorldsChanged;

        public WorldManager(ConfigService configs)
        {
            _configs = configs;
            LoadAllWorlds();
        }

        /// <summary>The world the game has loaded, or is loading.</summary>
        public string LoadedWorld { get; private set; } = "";

        public override Task<bool> Init()
        {
            if (string.IsNullOrWhiteSpace(_configs.ActiveWorld))
            {
                _logger.Error("No world was chosen for this server. If Torch2.Manager started it, that is an older version. Update it as well.");
                return Task.FromResult(false);
            }

            return Task.FromResult(true);
        }

        #region Game settings

        /// <summary>Loads the game's own settings file, or creates it.</summary>
        public MyConfigDedicated<MyObjectBuilder_SessionSettings> LoadGameSettings()
        {
            var path = _configs.Folder.DedicatedConfig;
            var settings = new MyConfigDedicated<MyObjectBuilder_SessionSettings>(path);
            settings.SessionSettings = null!; //Since the game actually doesnt even use these and the ignore last session doesnt work haha

            if (File.Exists(path))
            {
                // Keen's Load silently starts over with an unreadable file, and the next save would replace it.
                var error = FindError(path);
                if (error != null)
                    throw new InvalidOperationException($"The game's settings file {path} can't be read: {error}");
                settings.Load(path);
            }
            else
            {
                // Without a path the game asks MyFileSystem, which isn't set up yet this early.
                Directory.CreateDirectory(_configs.Folder.Config);
                settings.Save(path);
            }

            return settings;
        }

        /// <summary>Gets everything ready to start the game: the settings from the website, and the world.</summary>
        public bool TryPrepareStart(out MyConfigDedicated<MyObjectBuilder_SessionSettings> settings)
        {
            settings = LoadGameSettings();
            TakeOverPendingSettings(settings);

            var world = _configs.ActiveWorld!; // Init stops the server without one.
            if (!SE1ServerFolder.IsWorld(WorldPath(world)) && !TryCreateFirstWorld(world))
                return false;

            if (!TryApplyMods(world) || !TryApplyWorldSettings(world))
                return false;

            settings.ServerName = _configs.GetGameServerName(settings.ServerName);
            settings.WorldName = world;
            settings.LoadWorld = WorldPath(world);
            settings.IgnoreLastSession = true; // The game would prefer the world it had last time.
            LoadedWorld = world;
            return true;
        }

        /// <summary>
        /// Applies what was changed on the website since the last start. The file is moved aside first, so changes
        /// that arrive meanwhile aren't lost, and an interrupted attempt is repeated.
        /// </summary>
        private void TakeOverPendingSettings(MyConfigDedicated<MyObjectBuilder_SessionSettings> settings)
        {
            var folder = _configs.Folder;
            var pending = folder.ReadPending();
            if (File.Exists(folder.PendingSettings))
            {
                if (File.Exists(folder.ApplyingSettings))
                {
                    // Both are in the values already. Keep them together in case this is interrupted as well.
                    File.WriteAllText(folder.ApplyingSettings, JsonSerializer.Serialize(pending));
                    File.Delete(folder.PendingSettings);
                }
                else
                {
                    File.Move(folder.PendingSettings, folder.ApplyingSettings);
                }
            }

            if (pending.Count == 0)
                return;

            foreach (var value in pending)
                SetGameSetting(settings, value.Key, value.Value);

            settings.Save(folder.DedicatedConfig);
            File.Delete(folder.ApplyingSettings);
            _logger.Info($"Applied {pending.Count} changed game setting(s).");
        }

        public void SetGameSetting(MyConfigDedicated<MyObjectBuilder_SessionSettings> settings, string name, JsonElement value)
        {
            var property = settings.GetType().GetProperty(name);
            if (property == null || !property.CanWrite)
            {
                _logger.Warn($"The game has no setting called '{name}'. It was skipped.");
                return;
            }

            var type = property.PropertyType;
            object? converted = value.ValueKind == JsonValueKind.Null
                ? type.IsValueType || type.IsGenericType ? Activator.CreateInstance(type) : null
                : value.Deserialize(type, NumbersFromText);
            property.SetValue(settings, converted);
        }

        // Steam ids don't fit in the numbers that browsers use, so they come as text.
        private static readonly JsonSerializerOptions NumbersFromText = new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowReadingFromString };

        private static string? FindError(string path)
        {
            try
            {
                System.Xml.Linq.XDocument.Load(path);
                return null;
            }
            catch (System.Xml.XmlException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// Puts the mods chosen on the website into the world. When that fails the server doesn't start, because
        /// loading a world without its mods removes everything that was built with them.
        /// </summary>
        private bool TryApplyMods(string world)
        {
            try
            {
                if (new SE1WorldMods(_configs.Folder).Apply(world) is int count)
                    _logger.Info($"The world '{world}' now uses the {count} mod(s) that were chosen for it.");
                return true;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, $"The mods chosen for '{world}' couldn't be put into the world, so the server doesn't start: {ex.Message}");
                return false;
            }
        }

        /// <summary>Puts the settings that were changed on the website into the world.</summary>
        private bool TryApplyWorldSettings(string world)
        {
            try
            {
                if (new SE1WorldSettings(_configs.Folder).Apply(world) is > 0 and var count)
                    _logger.Info($"Changed {count} setting(s) of the world '{world}'.");
                return true;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, $"The changed settings of '{world}' couldn't be put into the world, so the server doesn't start: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Worlds

        private string WorldPath(string world) => Path.Combine(_configs.Folder.Worlds, world);

        /// <summary>
        /// Creates the active world on a server that has none. When it has other worlds, one is missing or was
        /// renamed, and starting with an empty one instead would look like everything was lost.
        /// </summary>
        private bool TryCreateFirstWorld(string world)
        {
            if (_configs.Folder.GetWorldNames().Count > 0)
            {
                _logger.Error($"The world '{world}' doesn't exist. Choose another world in the server's settings.");
                return false;
            }

            var template = ManagedEnvironment.WorldTemplate ?? "";
            _logger.Info($"This server has no worlds yet. Creating '{world}'.");
            if (TryCreateWorld(world, template, out var reason))
                return true;

            _logger.Error($"The world '{world}' couldn't be created: {reason}");
            return false;
        }

        public List<WorldInfo> GetAllWorlds() => _worlds;

        public void LoadAllWorlds()
        {
            var worlds = new List<WorldInfo>();
            foreach (var worldPath in Directory.GetDirectories(_configs.Folder.Worlds).Where(SE1ServerFolder.IsWorld))
            {
                var di = new DirectoryInfo(worldPath);

                worlds.Add(new WorldInfo
                {
                    Name = di.Name,
                    CreatedUtc = di.CreationTimeUtc,
                    LastUpdatedUtc = di.LastWriteTimeUtc,
                    SessionDirectoryPath = worldPath
                });
            }

            _worlds = worlds;
        }

        /// <param name="template">The name or folder of one of the game's own worlds. Empty takes the first one.</param>
        public bool TryCreateWorld(string worldname, string template, out string reason)
        {
            reason = "";
            var name = worldname?.Trim() ?? "";
            var created = "";

            try
            {
                if (!SettingValues.IsFolderName(name))
                {
                    reason = $"'{worldname}' can't be used as a name.";
                    return false;
                }

                string dir = WorldPath(name);
                if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    reason = $"World {name} already Exists. Please try a different name";
                    return false;
                }

                var templates = MyLocalCache.GetAllWorldInfos();
                var source = string.IsNullOrEmpty(template) ? templates.FirstOrDefault() : templates.Find(t => IsTemplate(t, template));
                if (source == null)
                {
                    reason = $"Unable to find a specified template of {template}";
                    return false;
                }

                var templatepath = string.IsNullOrEmpty(source.SessionPath) ? source.SessionDirectoryPath : source.SessionPath;
                var checkpoint = ReadCheckpoint(templatepath);
                if (checkpoint == null)
                {
                    reason = $"Failed to load template checkpoint at {templatepath}";
                    return false;
                }

                created = dir;
                FileTools.CopyFolder(templatepath, dir);

                //Default to public online
                checkpoint.OnlineMode = MyOnlineModeEnum.PUBLIC;
                checkpoint.SessionName = name;

                if (!MyLocalCache.SaveCheckpoint(checkpoint, dir))
                {
                    reason = $"Failed to save new world checkpoint";
                    return false;
                }

                created = "";
                LoadAllWorlds();
                WorldsChanged?.Invoke(_worlds);
                return true;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, $"Failed to create world '{name}'");
                reason = ex.Message;
                return false;
            }
            finally
            {
                // Half a world would be in the way of the next try.
                if (created.Length > 0 && Directory.Exists(created))
                    Directory.Delete(created, true);
            }
        }

        /// <summary>
        /// The game's own LoadCheckpoint reads MySandboxGame.Config, which is still missing until the game starts.
        /// </summary>
        private static MyObjectBuilder_Checkpoint? ReadCheckpoint(string folder)
        {
            if (!MyObjectBuilderSerializerKeen.DeserializeXML(Path.Combine(folder, "Sandbox.sbc"), out MyObjectBuilder_Checkpoint checkpoint))
                return null;

            // These replace what the checkpoint says, the same as when the game loads a world.
            var configuration = MyLocalCache.LoadWorldConfiguration(folder, out _);
            if (configuration != null)
            {
                checkpoint.Settings = configuration.Settings;
                checkpoint.Mods = configuration.Mods;
            }

            return checkpoint;
        }

        private static bool IsTemplate(MyWorldInfo world, string template) =>
            new[] { TemplateName(world), TemplateFolder(world) }.Contains(template, StringComparer.OrdinalIgnoreCase);

        /// <summary>What the game calls one of its own worlds. Its texts are only loaded once the game starts.</summary>
        public static string TemplateName(MyWorldInfo world)
        {
            var id = MyStringId.GetOrCompute(world.SessionName ?? "");
            return MyTexts.Exists(id) ? MyTexts.GetString(id) : TemplateFolder(world) ?? world.SessionName ?? "";
        }

        /// <summary>The folder in the game's CustomWorlds, or null for worlds from somewhere else.</summary>
        private static string? TemplateFolder(MyWorldInfo world) =>
            (string.IsNullOrEmpty(world.SessionPath) ? world.SessionDirectoryPath ?? "" : world.SessionPath).Split('\\', '/')
                .SkipWhile(part => part != MyLocalCache.CustomWorlds).Skip(1).FirstOrDefault();

        public bool TryDeleteWorld(string worldname, out string reason)
        {
            reason = "";

            try
            {
                if (string.IsNullOrWhiteSpace(worldname))
                {
                    reason = "World name is required.";
                    return false;
                }

                // Find the world in the in-memory list
                var world = _worlds.FirstOrDefault(w => string.Equals(w.Name, worldname, StringComparison.OrdinalIgnoreCase));
                if (world == null)
                {
                    reason = $"World '{worldname}' does not exist.";
                    return false;
                }

                if (IsInUse(world.Name))
                {
                    reason = $"'{world.Name}' is the world this server uses. Choose another one before you delete it.";
                    return false;
                }

                // Build the world directory path
                string dir = WorldPath(world.Name);

                if (!Directory.Exists(dir))
                {
                    reason = $"World directory '{dir}' does not exist.";
                    return false;
                }

                // Delete the directory and all contents
                Directory.Delete(dir, true);
                new SE1WorldMods(_configs.Folder).Forget(world.Name);
                new SE1WorldSettings(_configs.Folder).Forget(world.Name);

                // Remove from in-memory list
                _worlds.Remove(world);

                // Notify subscribers
                WorldsChanged?.Invoke(_worlds);

                return true;
            }
            catch (Exception ex)
            {
                reason = $"Failed to delete world '{worldname}': {ex.Message}";
                _logger.Error(ex, reason);
                return false;
            }
        }

        private bool IsInUse(string world) => new[] { _configs.ActiveWorld, LoadedWorld }.Contains(world, StringComparer.OrdinalIgnoreCase);

        #endregion
    }
}
