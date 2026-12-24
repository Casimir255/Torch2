#nullable enable
using Torch2.API.Games;
using Torch2.API.Machines;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Torch2.PluginsAPI;

namespace Torch2.Utils.Plugins
{
    /// <summary>Turns a class with <see cref="SettingAttribute"/> properties into fields for the website, and values back into an object.</summary>
    public sealed class SettingsClass
    {
        private readonly Type _type;
        private readonly List<(PropertyInfo Property, SettingAttribute Setting, SettingField Field)> _settings;

        public SettingsClass(Type type)
        {
            _type = type;
            var defaults = Activator.CreateInstance(type)!;
            _settings = GetProperties(type)
                .Select(p => (p, p.GetCustomAttribute<SettingAttribute>()!))
                .Select(p => (p.p, p.Item2, CreateField(p.p, p.Item2, defaults)))
                .ToList();
        }

        public List<SettingField> Fields => _settings.Select(s => s.Field).ToList();

        public static bool HasSettings(Type type) => GetProperties(type).Any();

        public bool NeedsRestart(string key) => _settings.Any(s => s.Field.Key == key && s.Setting.NeedsRestart);

        public Dictionary<string, JsonElement> Read(object settings) => _settings
            .Select(s => (s.Field.Key, Value: s.Property.GetValue(settings)))
            .Where(s => s.Value != null)
            .ToDictionary(s => s.Key, s => ToJson(s.Value!));

        public object Create(IReadOnlyDictionary<string, JsonElement> values)
        {
            var settings = Activator.CreateInstance(_type)!;
            foreach (var (property, _, field) in _settings)
            {
                if (values.TryGetValue(field.Key, out var value))
                    property.SetValue(settings, value.Deserialize(property.PropertyType, MachineProtocol.JsonOptions));
                else if (property.PropertyType == typeof(string))
                    property.SetValue(settings, ""); // Left empty on purpose, so not the default.
                else if (Nullable.GetUnderlyingType(property.PropertyType) != null)
                    property.SetValue(settings, null);
            }

            return settings;
        }

        private static IEnumerable<PropertyInfo> GetProperties(Type type) =>
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetCustomAttribute<SettingAttribute>() != null);

        private static JsonElement ToJson(object value) => JsonSerializer.SerializeToElement(value, value.GetType(), MachineProtocol.JsonOptions);

        private static SettingField CreateField(PropertyInfo property, SettingAttribute setting, object defaults)
        {
            if (property.GetSetMethod() == null || property.GetGetMethod() == null)
                throw new PluginException($"The setting {property.Name} needs a public get and set.");

            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var field = new SettingField
            {
                Key = JsonNamingPolicy.CamelCase.ConvertName(property.Name),
                Label = setting.Label,
                Description = setting.Description + (setting.NeedsRestart ? (setting.Description.Length > 0 ? ". " : "") + "Needs a restart" : ""),
                Group = setting.Group,
                Required = setting.Required,
                Min = double.IsNaN(setting.Min) ? (double?)null : setting.Min,
                Max = double.IsNaN(setting.Max) ? (double?)null : setting.Max,
                Type = type == typeof(string) ? setting.Secret ? SettingType.Secret : setting.Multiline ? SettingType.MultilineText : SettingType.Text
                    : type == typeof(bool) ? SettingType.Boolean
                    : type == typeof(int) ? SettingType.Integer
                    : type == typeof(float) || type == typeof(double) || type == typeof(decimal) ? SettingType.Decimal
                    : type.IsEnum ? SettingType.Choice
                    : throw new PluginException($"The setting {property.Name} has the type {type.Name}, which can't be a setting.")
            };
            if (type.IsEnum)
                field.Options = Enum.GetNames(type).ToList();
            if (!setting.Secret && property.GetValue(defaults) is { } value)
                field.Default = ToJson(value);
            return field;
        }
    }
}
