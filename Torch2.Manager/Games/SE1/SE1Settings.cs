using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Torch2.API.Games;
using Torch2.API.Models.SE1;

namespace Torch2.Manager.Games.SE1;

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

    public const string UpdateGroup = "Game updates";

    /// <summary>The order in which the groups are shown. Settings without a group come first.</summary>
    public static IReadOnlyList<string> Groups { get; } = ["", "Players and access", "Welcome message", UpdateGroup, "Chat", "Advanced"];

    /// <summary>
    /// The keys are the names in the game's file, except for the password. CrossPlatform isn't here, because the game
    /// only reads it when it creates a world itself, and it never does.
    /// </summary>
    public static List<SettingField> Fields { get; } =
    [
        Field("", "ServerDescription", "Server description", SettingType.MultilineText, "Shown with the server's details in the game's server list, up to 128 characters"),
        Field("", "PauseGameWhenEmpty", "Pause while nobody is playing", false, "The world stands still until a player joins"),

        Field("Players and access", Password, "Server password", SettingType.Secret, "Players need it to join"),
        Field("Players and access", "Administrators", "Administrators", SettingType.MultilineText, "They can do almost everything in the game. One Steam ID per line, which is the 17 digit number of a Steam account"),
        Field("Players and access", "Reserved", "Reserved players", SettingType.MultilineText, "One Steam ID per line. They can join even when the server is full"),
        Field("Players and access", "Banned", "Banned players", SettingType.MultilineText, "They can't join. One Steam ID per line. The Players page is an easier way to ban somebody"),
        Field("Players and access", GroupId, "Steam group ID", SettingType.Text, "Only members of this group can join. Leave empty for everyone"),

        Field("Welcome message", "MessageOfTheDay", "Message", SettingType.MultilineText, "Shown to players when they join"),
        Field("Welcome message", "MessageOfTheDayUrl", "Web page", SettingType.Text, "Opened in the player's browser when they join"),

        Field(UpdateGroup, "AutoUpdateEnabled", "Restart when a game update is out", false,
            "Needs \"Update the game when the server starts\". Leave it off when several servers share the game files, because those only update once all of them are stopped"),
        Field(UpdateGroup, "AutoUpdateCheckIntervalInMin", "Minutes between checks for updates", 10, "Only used with \"Restart when a game update is out\""),
        Field(UpdateGroup, "AutoUpdateRestartDelayInMin", "Minutes of warning before the update restart", 15, "Only used with \"Restart when a game update is out\""),

        Field("Chat", "SaveChatToLog", "Save chat to the log", false),
        Field("Chat", "ChatAntiSpamEnabled", "Block chat spam", true, "The three settings below only count while this is on"),
        Field("Chat", "SameMessageTimeout", "Seconds before the same message can be sent again", 30),
        Field("Chat", "SpamMessagesTime", "Seconds between messages", 0.5, "Messages that follow each other faster than this are spam"),
        Field("Chat", "SpamMessagesTimeout", "Seconds a spammer can't chat", 60),

        Field("Advanced", "IP", "Network address", SettingType.Text, "The address of the machine that the server listens on. 0.0.0.0 means all of them", "0.0.0.0"),
        Field("Advanced", "AutodetectDependencies", "Add mods that other mods need", true),
        LoadsPrograms(Field("Advanced", "Plugins", "The game's own plugins", SettingType.MultilineText, "One path to a DLL per line. Torch2 plugins don't go here, they are on the Plugins page"))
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

    private static SettingField LoadsPrograms(SettingField field)
    {
        field.LoadsPrograms = true;
        return field;
    }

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
