using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Torch2.API.Games;

namespace Torch2.Web.Components.WorldSettings;

/// <summary>Turns the values of settings into text for people.</summary>
public static partial class SettingText
{
    /// <summary>Games name their options in code, such as PER_FACTION or BlockPairName. This shows them as normal words.</summary>
    public static string Option(string name)
    {
        // In a name with small letters, a word in capitals is an abbreviation such as NPC.
        var hasSmallLetters = name.Any(char.IsLower);
        var words = WordStart().Replace(name.Replace('_', ' '), " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => hasSmallLetters && w.Length > 1 && w.All(char.IsUpper) ? w : w.ToLowerInvariant());
        var text = string.Join(' ', words);
        return text.Length == 0 ? name : char.ToUpperInvariant(text[0]) + text[1..];
    }

    public static string Value(SettingField field, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => "On",
        JsonValueKind.False => "Off",
        JsonValueKind.Number when field.Type == SettingType.Port => value.GetRawText(), // A port has no thousands.
        JsonValueKind.Number => value.GetDecimal().ToString("#,0.############", CultureInfo.InvariantCulture),
        JsonValueKind.Array => value.GetArrayLength() == 0 ? "None" : string.Join(", ", value.EnumerateArray().Select(v => Option(v.GetString()!))),
        JsonValueKind.Object => value.EnumerateObject().Any() ? string.Join(", ", value.EnumerateObject().Select(v => $"{v.Name} {v.Value}")) : "None",
        JsonValueKind.String when value.GetString()!.Length == 0 => "Empty",
        JsonValueKind.String => field.Type == SettingType.Choice ? Option(value.GetString()!) : value.GetString()!,
        _ => "None"
    };

    /// <summary>The numbers a field accepts, or nothing when it accepts any.</summary>
    public static string Limits(SettingField field)
    {
        if (field.Type is not (SettingType.Integer or SettingType.Decimal))
            return "";

        static string Text(double number) => number.ToString("#,0.############", CultureInfo.InvariantCulture);
        return (field.Min, field.Max) switch
        {
            ({ } min, { } max) => $"{Text(min)} to {Text(max)}",
            ({ } min, null) => $"{Text(min)} or more",
            (null, { } max) => $"{Text(max)} or less",
            _ => ""
        };
    }

    /// <summary>True when every word of the search is somewhere in the setting's texts.</summary>
    public static bool Matches(SettingField field, string search) =>
        Matches(string.Join('\n', field.Label, field.Description, field.Key, field.Group), search);

    public static bool Matches(string text, string search) => search
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordStart();
}
