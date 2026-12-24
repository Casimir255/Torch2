using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Torch2.API.Games
{
    /// <summary>Validates and reads setting values against the fields that describe them.</summary>
    public static class SettingValues
    {
        /// <summary>
        /// Combines new values with the current ones and checks the result. Keys that no field describes are
        /// rejected. A secret that is missing or null keeps its current value.
        /// </summary>
        public static bool TryMerge(
            IReadOnlyList<SettingField> fields,
            IReadOnlyDictionary<string, JsonElement> current,
            IReadOnlyDictionary<string, JsonElement> changes,
            out Dictionary<string, JsonElement> merged,
            out string error)
        {
            merged = new Dictionary<string, JsonElement>();
            error = "";

            var unknown = changes.Keys.FirstOrDefault(key => fields.All(f => f.Key != key));
            if (unknown != null)
            {
                error = $"There is no setting called '{unknown}'.";
                return false;
            }

            foreach (var field in fields)
            {
                JsonElement? value = null;
                if (changes.TryGetValue(field.Key, out var changed) && HasValue(changed))
                    value = changed;
                else if ((!changes.ContainsKey(field.Key) || field.Type == SettingType.Secret)
                         && current.TryGetValue(field.Key, out var existing) && HasValue(existing))
                    value = existing;
                else if (field.Default is { } fallback && HasValue(fallback))
                    value = fallback;

                if (value == null || IsBlank(value.Value))
                {
                    if (field.Required)
                    {
                        error = $"{field.Label} is required.";
                        return false;
                    }

                    continue;
                }

                if (!TryValidate(field, value.Value, out error))
                    return false;

                merged[field.Key] = value.Value.Clone();
            }

            return true;
        }

        /// <summary>
        /// Writes down that a text was left empty on purpose. A text that is missing gets its default the next time.
        /// </summary>
        public static void KeepEmptyTexts(IReadOnlyList<SettingField> fields, Dictionary<string, JsonElement> merged)
        {
            foreach (var field in fields.Where(f => f.Type is SettingType.Text or SettingType.MultilineText && f.Default != null && !merged.ContainsKey(f.Key)))
                merged[field.Key] = ToElement("");
        }

        /// <summary>Copies the values without any secrets, so they can be sent to the website.</summary>
        public static Dictionary<string, JsonElement> WithoutSecrets(
            IReadOnlyList<SettingField> fields, IReadOnlyDictionary<string, JsonElement> values)
        {
            return values
                .Where(v => fields.Any(f => f.Key == v.Key && f.Type != SettingType.Secret))
                .ToDictionary(v => v.Key, v => v.Value);
        }

        public static string? GetString(this IReadOnlyDictionary<string, JsonElement> values, string key) =>
            values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        public static int? GetInt(this IReadOnlyDictionary<string, JsonElement> values, string key) =>
            values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
                ? number
                : null;

        public static bool GetBool(this IReadOnlyDictionary<string, JsonElement> values, string key) =>
            values.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.True;

        public static JsonElement ToElement<T>(T value) => JsonSerializer.SerializeToElement(value);

        private static bool HasValue(JsonElement value) =>
            value.ValueKind != JsonValueKind.Null && value.ValueKind != JsonValueKind.Undefined;

        private static bool IsBlank(JsonElement value) =>
            value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString());

        private static bool TryValidate(SettingField field, JsonElement value, out string error)
        {
            error = "";
            switch (field.Type)
            {
                case SettingType.Boolean:
                    if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
                        error = $"{field.Label} must be on or off.";
                    break;

                case SettingType.Integer:
                case SettingType.Port:
                case SettingType.Decimal:
                    if (value.ValueKind != JsonValueKind.Number)
                    {
                        error = $"{field.Label} must be a number.";
                        break;
                    }

                    if (field.Type != SettingType.Decimal && !value.TryGetInt32(out _))
                    {
                        error = $"{field.Label} must be a whole number.";
                        break;
                    }

                    var number = value.GetDouble();
                    var min = field.Min ?? (field.Type == SettingType.Port ? 1 : double.MinValue);
                    var max = field.Max ?? (field.Type == SettingType.Port ? 65535 : double.MaxValue);
                    if (number < min)
                        error = $"{field.Label} must be at least {min.ToString(CultureInfo.InvariantCulture)}.";
                    else if (number > max)
                        error = $"{field.Label} must be at most {max.ToString(CultureInfo.InvariantCulture)}.";
                    break;

                case SettingType.Choice:
                    if (value.ValueKind != JsonValueKind.String || !field.Options.Contains(value.GetString()!))
                        error = $"{field.Label} must be one of: {string.Join(", ", field.Options)}.";
                    break;

                case SettingType.Flags:
                    if (value.ValueKind != JsonValueKind.Array
                        || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String || !field.Options.Contains(v.GetString()!)))
                        error = $"{field.Label} can only have: {string.Join(", ", field.Options)}.";
                    break;

                case SettingType.NumberMap:
                    if (value.ValueKind != JsonValueKind.Object)
                        error = $"{field.Label} must be a list of names with a number.";
                    else if (value.EnumerateObject().FirstOrDefault(v => !IsNumberFor(field, v.Value)) is { Value.ValueKind: not JsonValueKind.Undefined } wrong)
                        error = $"{field.Label}: '{wrong.Name}' needs a whole number"
                            + (field.Min is { } least && field.Max is { } most ? FormattableString.Invariant($" from {least} to {most}.") : ".");
                    break;

                case SettingType.World:
                    if (value.ValueKind != JsonValueKind.String)
                        error = $"{field.Label} must be text.";
                    else if (!IsFolderName(value.GetString()!))
                        error = $"'{value.GetString()}' can't be used as a world name.";
                    break;

                default:
                    if (value.ValueKind != JsonValueKind.String)
                        error = $"{field.Label} must be text.";
                    break;
            }

            return error.Length == 0;
        }

        private static bool IsNumberFor(SettingField field, JsonElement value) =>
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && !(number < field.Min) && !(number > field.Max);

        /// <summary>
        /// False for names such as "..\other", which would end up outside the folder they belong in. The same on
        /// every system, because the website may run on another one than the server.
        /// </summary>
        public static bool IsFolderName(string name) =>
            !string.IsNullOrWhiteSpace(name) && name == name.Trim() && !name.EndsWith(".")
            && !name.Any(c => c < ' ' || "<>:\"/\\|?*".IndexOf(c) >= 0);
    }
}
