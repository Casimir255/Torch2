using Torch2.API.Attributes;
using Torch2.API.Models.Commands;
using Torch2.SE1.Services;
using Torch2.Utils.Services.Commands.Contexts;
using Sandbox.Engine.Utils;
using System;
using System.Collections;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using VRage.Game;

namespace Torch2.SE1.Commands
{
    /// <summary>For the console. The website changes these settings through the manager.</summary>
    [CommandGroup("config/game", "Commands to manage the game's settings", CommandTypeEnum.Console)]
    public class GameSettingsCommands
    {
        private readonly ICommandContext ctx;
        private readonly WorldManager _worlds;

        public GameSettingsCommands(ICommandContext context, WorldManager worlds)
        {
            ctx = context;
            _worlds = worlds;
        }

        [Command("list", "Shows the game's settings")]
        public async Task List()
        {
            var settings = _worlds.LoadGameSettings();
            foreach (var property in settings.GetType().GetProperties().Where(p => p.CanWrite && p.Name != "SessionSettings").OrderBy(p => p.Name))
            {
                var value = property.GetValue(settings);
                var text = value is IEnumerable list && !(value is string) ? string.Join(", ", list.Cast<object>()) : value;
                ctx.RespondLine($"{property.Name} = {text}");
            }
        }

        [Command("set", "Changes one of the game's settings. It is used from the next start")]
        public async Task Set(
            [Input("name", "The setting's name, as shown by list")] string name,
            [Input("value", "The new value. Separate the entries of a list with commas")] string value)
        {
            var settings = _worlds.LoadGameSettings();
            var property = settings.GetType().GetProperties().FirstOrDefault(p => p.CanWrite && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (property == null || property.Name == "SessionSettings")
            {
                ctx.Fail($"Unknown setting '{name}'.");
                return;
            }

            try
            {
                object json = property.PropertyType == typeof(bool) ? bool.Parse(value)
                    : property.PropertyType.IsGenericType ? value.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0).ToArray()
                    : (object)value;
                _worlds.SetGameSetting(settings, property.Name, JsonSerializer.SerializeToElement(json));
            }
            catch (Exception ex) when (ex is FormatException || ex is JsonException)
            {
                ctx.Fail($"'{value}' can't be used for {property.Name}.");
                return;
            }

            settings.Save(settings.GetFilePath());
            ctx.RespondLine($"Saved {property.Name}.");
        }
    }
}
