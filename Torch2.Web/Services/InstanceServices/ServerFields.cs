using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.Web.Services.InstanceServices
{
    /// <summary>
    /// The settings every server has, whatever its game, described like the game's own. That way a page can list,
    /// search and compare all of them together.
    /// </summary>
    public static class ServerFields
    {
        public const string General = "General";
        public const string Restarts = "Starting and restarts";

        // No game's setting has such a key.
        private const string Prefix = ":";

        public static SettingField Name { get; } = new() { Key = Prefix + "name", Group = General, Label = "Server name", Description = "What players see in the game's server list. Up to 100 characters", Required = true };

        public static SettingField Notes { get; } = new()
        {
            Key = Prefix + "notes", Group = General, Label = "Notes", Type = SettingType.MultilineText, Description = "Only shown here. Players don't see them"
        };

        public static SettingField AutoStart { get; } = new()
        {
            Key = Prefix + "autostart", Group = Restarts, Label = "Start when the machine starts", Type = SettingType.Boolean, Default = SettingValues.ToElement(false),
            Description = "As soon as the Torch2 Manager runs on it"
        };

        public static SettingField RestartOnCrash { get; } = new()
        {
            Key = Prefix + "crash", Group = Restarts, Label = "Restart after a crash", Type = SettingType.Boolean, Default = SettingValues.ToElement(true),
            Description = "Also when the game stops responding"
        };

        /// <summary>Its value is a whole schedule, so it needs an editor of its own.</summary>
        public static SettingField Schedule { get; } = new()
        {
            Key = Prefix + "restarts", Group = Restarts, Label = "Scheduled restarts", Default = SettingValues.ToElement(new RestartSchedule()),
            Description = "Restart by itself, after a warning to the players"
        };

        /// <summary>
        /// Everything that can be set on this server. The game's settings without a group are general ones, and its
        /// worlds are choices here.
        /// </summary>
        public static List<SettingField> All(IEnumerable<SettingField> game, ServerConfiguration configuration)
        {
            var own = game.Where(f => !f.OnlyWhenCreating).Select(f => Describe(f, configuration)).ToList();
            return [Name, .. own.Where(f => f.Group == General), Notes, AutoStart, RestartOnCrash, Schedule, .. own.Where(f => f.Group != General)];
        }

        public static JsonElement Get(ServerConfiguration configuration, SettingField field) =>
            field == Name ? SettingValues.ToElement(configuration.Name)
            : field == Notes ? SettingValues.ToElement(configuration.Notes)
            : field == AutoStart ? SettingValues.ToElement(configuration.AutoStart)
            : field == RestartOnCrash ? SettingValues.ToElement(configuration.RestartOnCrash)
            : field == Schedule ? SettingValues.ToElement(configuration.Restarts)
            : configuration.Settings.GetValueOrDefault(field.Key);

        /// <summary>An undefined value takes a change back, which is how a secret is kept as it was.</summary>
        public static void Set(ServerConfiguration configuration, SettingField field, JsonElement value)
        {
            if (field == Name)
                configuration.Name = value.GetString()!;
            else if (field == Notes)
                configuration.Notes = value.GetString()!;
            else if (field == AutoStart)
                configuration.AutoStart = value.GetBoolean();
            else if (field == RestartOnCrash)
                configuration.RestartOnCrash = value.GetBoolean();
            else if (field == Schedule)
                configuration.Restarts = value.Deserialize<RestartSchedule>()!;
            else if (value.ValueKind == JsonValueKind.Undefined)
                configuration.Settings.Remove(field.Key);
            else
                configuration.Settings[field.Key] = value;
        }

        private static SettingField Describe(SettingField field, ServerConfiguration configuration)
        {
            var isWorld = field.Type == SettingType.World;
            var worlds = isWorld ? configuration.Options.GetValueOrDefault(field.Key) ?? [] : field.Options;
            return new SettingField
            {
                Key = field.Key, Label = field.Label, Type = field.Type, Required = field.Required, Min = field.Min, Max = field.Max, StoredByGame = field.StoredByGame,
                Group = field.Group.Length == 0 ? General : field.Group,
                Options = worlds,
                // The default is only a name for the first world, and the server may have no world with that name.
                Default = isWorld ? null : field.Default,
                Description = isWorld && worlds.Count == 0 ? "The name of the first world. It is created when the server starts" : field.Description
            };
        }
    }
}
