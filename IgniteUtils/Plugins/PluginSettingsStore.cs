#nullable enable
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Torch2.PluginsAPI;

namespace InstanceUtils.Plugins
{
    /// <summary>Keeps a plugin's settings in settings.json in its data folder.</summary>
    public abstract class PluginSettingsStore
    {
        private static readonly JsonSerializerOptions FileOptions = new(MachineProtocol.JsonOptions) { WriteIndented = true };

        private readonly object _sync = new();
        private readonly string _file;
        private readonly SettingsClass _class;
        private Dictionary<string, JsonElement> _values;

        protected PluginSettingsStore(Type type, string dataFolder, ILog log)
        {
            Log = log;
            _file = Path.Combine(dataFolder, PluginDescription.SettingsFile);
            _class = new SettingsClass(type);
            _values = Load();
        }

        protected ILog Log { get; }

        public List<SettingField> Fields => _class.Fields;

        /// <summary>True when a change waits for a restart.</summary>
        public bool NeedsRestart { get; private set; }

        public static PluginSettingsStore Create(Type type, string dataFolder, ILog log)
        {
            try
            {
                return (PluginSettingsStore)Activator.CreateInstance(typeof(PluginSettingsStore<>).MakeGenericType(type), dataFolder, log)!;
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        /// <summary>Applies what someone changed on the website.</summary>
        public void Change(IReadOnlyDictionary<string, JsonElement> changes)
        {
            object settings;
            lock (_sync)
            {
                if (!SettingValues.TryMerge(Fields, _values, changes, out var merged, out var error))
                    throw new PluginException(error);
                SettingValues.KeepEmptyTexts(Fields, merged);

                settings = _class.Create(merged);
                NeedsRestart |= merged.Keys.Union(_values.Keys).Any(key => _class.NeedsRestart(key)
                    && !(merged.TryGetValue(key, out var after) && _values.TryGetValue(key, out var before) && JsonElement.DeepEquals(after, before)));
                Write(merged);
                _values = merged;
            }

            Replace(settings);
        }

        protected object CreateObject() => _class.Create(_values);

        protected void Save(object settings)
        {
            lock (_sync)
            {
                var values = _class.Read(settings);
                Write(values);
                _values = values;
            }
        }

        protected abstract void Replace(object settings);

        private Dictionary<string, JsonElement> Load()
        {
            var saved = new Dictionary<string, JsonElement>();
            if (File.Exists(_file))
            {
                try
                {
                    saved = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(_file), MachineProtocol.JsonOptions) ?? saved;
                }
                catch (JsonException ex)
                {
                    // Starting with the defaults would overwrite whatever someone was editing by hand.
                    throw new PluginException($"Its settings file {_file} has a mistake in it: {ex.Message}");
                }
            }

            var values = new Dictionary<string, JsonElement>();
            foreach (var field in Fields)
            {
                var own = saved.Where(s => s.Key == field.Key).ToDictionary(s => s.Key, s => s.Value);
                var alone = new[] { field };
                if (!SettingValues.TryMerge(alone, own, new Dictionary<string, JsonElement>(), out var checkedValue, out var error))
                {
                    if (own.Count > 0)
                        Log.Warn($"Used the default for a setting. {error}");
                    if (field.Default is { } standard)
                        checkedValue[field.Key] = standard;
                }

                SettingValues.KeepEmptyTexts(alone, checkedValue);
                foreach (var value in checkedValue)
                    values[value.Key] = value.Value;
            }

            Write(values);
            return values;
        }

        private void Write(Dictionary<string, JsonElement> values)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temporary = _file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(values, FileOptions));

            // Replacing keeps the rights that the manager gave the file.
            if (File.Exists(_file))
                File.Replace(temporary, _file, null);
            else
                File.Move(temporary, _file);
        }
    }

    public sealed class PluginSettingsStore<T> : PluginSettingsStore, ISettings<T> where T : class, new()
    {
        private volatile T _value;

        public PluginSettingsStore(string dataFolder, ILog log) : base(typeof(T), dataFolder, log) => _value = (T)CreateObject();

        public T Value => _value;

        public event Action<T>? Changed;

        public void Save() => Save(_value);

        protected override void Replace(object settings)
        {
            _value = (T)settings;
            Changed.RaiseEach(Log, handler => handler(_value));
        }
    }
}
