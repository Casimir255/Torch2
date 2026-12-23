using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using IgniteAPI.Games;
using IgniteAPI.Models.SE1;

namespace IgniteManager.Games.SE1;

/// <summary>
/// The settings in the game's own SpaceEngineers-Dedicated.cfg. The manager reads that file, but only the game
/// writes it: it also saves bans there while it runs. Changes wait in a file of their own until the next start.
/// </summary>
internal static class SE1Settings
{
    private const string Password = "ServerPassword";
    private const string PasswordHash = "ServerPasswordHash";
    private const string PasswordSalt = "ServerPasswordSalt";

    // Stored as lists, and shown as one entry per line.
    private static readonly string[] TextLists = ["Administrators", "Plugins"];
    private static readonly string[] IdLists = ["Banned", "Reserved"];
    private const string GroupId = "GroupID";

    /// <summary>The keys are the names in the game's file, except for the password.</summary>
    public static List<SettingField> Fields { get; } =
    [
        Field("Server", "ServerDescription", "Server description", SettingType.MultilineText),
        Field("Server", Password, "Server password", SettingType.Secret, "Players need it to join"),
        Field("Server", "MessageOfTheDay", "Message of the day", SettingType.MultilineText, "Shown to players when they join"),
        Field("Server", "MessageOfTheDayUrl", "Message of the day web page", SettingType.Text, "Opened in the player's browser when they join"),
        Field("Server", "PauseGameWhenEmpty", "Pause the game while nobody is playing", false),
        Field("Server", "CrossPlatform", "Allow players from other platforms", false),

        Field("Players", "Administrators", "Administrators", SettingType.MultilineText, "One Steam ID per line"),
        Field("Players", "Reserved", "Reserved players", SettingType.MultilineText, "One Steam ID per line. They can join even when the server is full"),
        Field("Players", "Banned", "Banned players", SettingType.MultilineText, "One Steam ID per line"),
        Field("Players", GroupId, "Steam group ID", SettingType.Text, "Only members of this group can join. Leave empty for everyone"),

        Field("Chat", "SaveChatToLog", "Save chat to the log", false),
        Field("Chat", "ChatAntiSpamEnabled", "Block chat spam", true),
        Field("Chat", "SameMessageTimeout", "Wait before the same message can be sent again (seconds)", 30),
        Field("Chat", "SpamMessagesTime", "Messages closer together than this are spam (seconds)", 0.5),
        Field("Chat", "SpamMessagesTimeout", "How long a spammer can't chat (seconds)", 60),

        Field("Scheduled restarts", "AutoRestartEnabled", "Restart on a schedule", true, "Only works with a time below"),
        Field("Scheduled restarts", "AutoRestatTimeInMin", "Restart after (minutes)", 0, "0 means never"),
        Field("Scheduled restarts", "AutoRestartSave", "Save the world before restarting", true),
        Field("Scheduled restarts", "AutoUpdateEnabled", "Restart when a game update is out", false),
        Field("Scheduled restarts", "AutoUpdateCheckIntervalInMin", "Check for updates every (minutes)", 10),
        Field("Scheduled restarts", "AutoUpdateRestartDelayInMin", "Warn players this long before the restart (minutes)", 15),

        Field("Advanced", "IP", "Listen on this address", SettingType.Text, "0.0.0.0 means every address of the machine", "0.0.0.0"),
        Field("Advanced", "Plugins", "Plugins", SettingType.MultilineText, "One path to a DLL per line"),
        Field("Advanced", "AutodetectDependencies", "Add mods that other mods need", true)
    ];

    public static Dictionary<string, JsonElement> Read(SE1ServerFolder folder)
    {
        var values = new Dictionary<string, JsonElement>();
        try
        {
            if (File.Exists(folder.DedicatedConfig))
            {
                var root = XDocument.Load(folder.DedicatedConfig).Root!;
                foreach (var field in Fields)
                {
                    if (root.Element(field.Key == Password ? PasswordHash : field.Key) is { } element && FromXml(field, element) is { } value)
                        values[field.Key] = value;
                }
            }

            foreach (var (key, value) in folder.ReadPending())
            {
                if (key == PasswordSalt)
                    continue;

                var field = Fields.FirstOrDefault(f => f.Key == (key == PasswordHash ? Password : key));
                if (field == null)
                    continue;
                if (FromPending(field, value) is { } text)
                    values[field.Key] = text;
                else
                    values.Remove(field.Key);
            }
        }
        catch (Exception ex) when (ex is XmlException or JsonException or IOException or UnauthorizedAccessException)
        {
            throw new GameOperationException($"The game's settings file couldn't be read: {ex.Message}", ex);
        }

        return values;
    }

    public static void Check(IReadOnlyDictionary<string, JsonElement> changes)
    {
        foreach (var key in IdLists.Append(GroupId).Where(changes.ContainsKey))
        {
            var wrong = Lines(changes[key]).FirstOrDefault(line => !ulong.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out _));
            if (wrong != null)
                throw new GameOperationException($"{Fields.First(f => f.Key == key).Label}: '{wrong}' isn't a Steam ID. Use the 17 digit number.");
        }
    }

    public static void Save(SE1ServerFolder folder, IReadOnlyDictionary<string, JsonElement> changes)
    {
        // Only what the game hasn't taken over yet. ReadPending would also return what it is taking over right now.
        var pending = File.Exists(folder.PendingSettings)
            ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(folder.PendingSettings))!
            : [];

        foreach (var (key, value) in changes)
        {
            if (key == Password)
                SetPassword(pending, value);
            else if (TextLists.Contains(key) || IdLists.Contains(key))
                pending[key] = SettingValues.ToElement(Lines(value));
            else
                pending[key] = value;
        }

        PrivateFile.Write(folder.PendingSettings, JsonSerializer.Serialize(pending));
    }

    /// <summary>Hashes the password the way the game does, so it is never stored itself.</summary>
    private static void SetPassword(Dictionary<string, JsonElement> pending, JsonElement value)
    {
        var password = value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        var salt = RandomNumberGenerator.GetBytes(16);
        pending[PasswordSalt] = SettingValues.ToElement(Convert.ToBase64String(salt));
        pending[PasswordHash] = password.Length == 0
            ? SettingValues.ToElement<string?>(null)
            : SettingValues.ToElement(Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, 10000, HashAlgorithmName.SHA1, 20)));
    }

    private static JsonElement? FromXml(SettingField field, XElement element)
    {
        if (TextLists.Contains(field.Key) || IdLists.Contains(field.Key))
            return Text(string.Join('\n', element.Elements().Select(e => e.Value.Trim())));

        var text = element.Value;
        return field.Type switch
        {
            SettingType.Boolean => bool.TryParse(text, out var on) ? SettingValues.ToElement(on) : null,
            SettingType.Integer => int.TryParse(text, CultureInfo.InvariantCulture, out var number) ? SettingValues.ToElement(number) : null,
            SettingType.Decimal => double.TryParse(text, CultureInfo.InvariantCulture, out var number) ? SettingValues.ToElement(number) : null,
            _ when field.Key == GroupId && text == "0" => null,
            _ => Text(text)
        };
    }

    private static JsonElement? FromPending(SettingField field, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.Array => Text(string.Join('\n', value.EnumerateArray().Select(e => e.GetString()))),
        _ => value
    };

    private static JsonElement? Text(string text) => string.IsNullOrWhiteSpace(text) ? null : SettingValues.ToElement(text.ReplaceLineEndings("\n"));

    private static string[] Lines(JsonElement value) => value.ValueKind == JsonValueKind.String
        ? value.GetString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        : [];

    private static SettingField Field(
        string group, string key, string label, SettingType type, string description = "", string? standard = null) => new()
    {
        Group = group, Key = key, Label = label, Type = type, Description = description, StoredByGame = true,
        Default = standard == null ? null : SettingValues.ToElement(standard)
    };

    private static SettingField Field(string group, string key, string label, bool standard, string description = "") => new()
    {
        Group = group, Key = key, Label = label, Type = SettingType.Boolean, Description = description, StoredByGame = true,
        Default = SettingValues.ToElement(standard)
    };

    private static SettingField Field(string group, string key, string label, int standard, string description = "") => new()
    {
        Group = group, Key = key, Label = label, Type = SettingType.Integer, Description = description, StoredByGame = true,
        Min = 0, Default = SettingValues.ToElement(standard)
    };

    private static SettingField Field(string group, string key, string label, double standard, string description = "") => new()
    {
        Group = group, Key = key, Label = label, Type = SettingType.Decimal, Description = description, StoredByGame = true,
        Min = 0, Default = SettingValues.ToElement(standard)
    };
}
