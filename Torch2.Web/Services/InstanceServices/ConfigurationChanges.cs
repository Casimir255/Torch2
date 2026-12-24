using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.Web.Services.InstanceServices
{
    /// <summary>Compares a server's configuration in a form with the one it was loaded with.</summary>
    public static class ConfigurationChanges
    {
        /// <summary>
        /// A copy for the form to change. It holds the defaults of missing values, because those are what the form
        /// shows, and choosing one again shouldn't count as a change.
        /// </summary>
        public static ServerConfiguration Edit(this ServerConfiguration saved, IReadOnlyList<SettingField> fields)
        {
            var copy = JsonSerializer.Deserialize<ServerConfiguration>(JsonSerializer.Serialize(saved))!;
            foreach (var field in fields.Where(f => f.Type != SettingType.Secret))
            {
                if (field.Default is { } standard)
                    copy.Settings.TryAdd(field.Key, standard);
            }

            return copy;
        }

        public static bool HasChanged(ServerConfiguration before, ServerConfiguration after) =>
            before.Name != after.Name || before.Notes != after.Notes
            || before.AutoStart != after.AutoStart || before.RestartOnCrash != after.RestartOnCrash
            || JsonSerializer.Serialize(before.Restarts) != JsonSerializer.Serialize(after.Restarts)
            || ChangedSettings(before, after).Count > 0;

        public static bool HasChanged(ServerConfiguration before, ServerConfiguration after, SettingField field)
        {
            var (old, value) = (ServerFields.Get(before, field), ServerFields.Get(after, field));
            return old.ValueKind == JsonValueKind.Undefined ? value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)
                : value.ValueKind != JsonValueKind.Undefined && !Same(old, value);
        }

        /// <summary>
        /// Only what was changed here. The rest may have changed on the server meanwhile, for example when the
        /// game banned a player, and saving everything would undo that.
        /// </summary>
        public static Dictionary<string, JsonElement> ChangedSettings(ServerConfiguration before, ServerConfiguration after) =>
            after.Settings
                .Where(s => !(before.Settings.TryGetValue(s.Key, out var old) ? Same(old, s.Value) : s.Value.ValueKind == JsonValueKind.Null))
                .ToDictionary(s => s.Key, s => s.Value);

        private static bool Same(JsonElement a, JsonElement b) =>
            a.ValueKind == JsonValueKind.String && b.ValueKind == JsonValueKind.String
                ? a.GetString()!.ReplaceLineEndings("\n") == b.GetString()!.ReplaceLineEndings("\n")
                : JsonElement.DeepEquals(a, b);
    }
}
