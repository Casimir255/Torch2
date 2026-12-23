#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading.Tasks;
using Torch2.PluginsAPI;

namespace InstanceUtils.Plugins
{
    /// <summary>Finds the commands of the plugins by what someone typed, and runs them.</summary>
    internal sealed class PluginCommands
    {
        private readonly Dictionary<string, Group> _groups = new(StringComparer.OrdinalIgnoreCase);
        private readonly IPluginGame _game;

        public PluginCommands(IPluginGame game) => _game = game;

        public IEnumerable<(string Name, string Description)> Groups => _groups.Values.Select(g => (g.Name, g.Description));

        /// <param name="create">Makes the object that has the commands.</param>
        public void Add(Type type, Func<Type, object> create)
        {
            var attribute = type.GetCustomAttribute<CommandsAttribute>()!;
            if (!IsWord(attribute.Name))
                throw new PluginException($"'{attribute.Name}' can't be the name of commands. Use one word that starts with a letter.");
            if (attribute.Name.Equals("help", StringComparison.OrdinalIgnoreCase) || _groups.ContainsKey(attribute.Name))
                throw new PluginException($"There already are commands called '{attribute.Name}'.");

            var commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.GetCustomAttribute<CommandAttribute>() is not { } command)
                    continue;
                if (command.Name.Length > 0 && !IsWord(command.Name))
                    throw new PluginException($"'{command.Name}' can't be the name of a command. Use one word that starts with a letter.");
                if (commands.ContainsKey(command.Name))
                    throw new PluginException($"The command '{attribute.Name} {command.Name}' is there twice.");
                foreach (var parameter in method.GetParameters().Where(p => !IsSupported(p.ParameterType)))
                    throw new PluginException($"The command '{attribute.Name} {command.Name}' can't take a {parameter.ParameterType.Name}.");
                commands.Add(command.Name, new Command(attribute.Name, command, method, () => create(type)));
            }

            _groups.Add(attribute.Name, new Group(attribute.Name, attribute.Description, commands));
        }

        /// <summary>True for text such as "votes top", but not for "!!!" or "...".</summary>
        public static bool LooksLikeCommand(string text) => text.Length > 0 && char.IsLetter(text[0]);

        public bool Knows(string text) => Split(text).FirstOrDefault() is { } first
            && (_groups.ContainsKey(first) || (_groups.Count > 0 && IsHelp(text)));

        public static bool IsHelp(string text) => "help".Equals(Split(text).FirstOrDefault(), StringComparison.OrdinalIgnoreCase);

        /// <summary>Runs a command that <see cref="Knows"/> accepted. Has to start on the game's thread.</summary>
        /// <exception cref="PluginException">It can't be run. The message is for the caller.</exception>
        public async Task RunAsync(string text, ICommandCaller caller)
        {
            var words = Split(text);
            if (words[0].Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                caller.Respond(Help(words.Count > 1 && _groups.TryGetValue(words[1], out var asked) ? new[] { asked } : _groups.Values.ToArray(), caller));
                return;
            }

            var group = _groups[words[0]];
            Command command;
            List<string> arguments;
            if (words.Count > 1 && group.Commands.TryGetValue(words[1], out var named))
                (command, arguments) = (named, words.Skip(2).ToList());
            else if (group.Commands.TryGetValue("", out var alone))
                (command, arguments) = (alone, words.Skip(1).ToList());
            else
            {
                if (words.Count > 1)
                    throw new PluginException($"There is no command '{words[0]} {words[1]}'.\n{Help(new[] { group }, caller)}");
                caller.Respond(Help(new[] { group }, caller));
                return;
            }

            if (!command.IsAllowed(caller))
                throw new PluginException("You aren't allowed to use this command.");

            var values = Parse(command, arguments, caller);
            object? result;
            try
            {
                result = command.Method.Invoke(command.Create(), values);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            if (result is Task task)
            {
                await task;
                result = task is Task<string> answer ? answer.Result : null;
            }

            if (result is string response && response.Length > 0)
                caller.Respond(response);
        }

        private static string Help(IEnumerable<Group> groups, ICommandCaller caller)
        {
            var prefix = caller.Player == null ? "" : "!";
            var lines = groups
                .SelectMany(g => g.Commands.Values.Where(c => c.IsAllowed(caller)))
                .OrderBy(c => c.Usage, StringComparer.OrdinalIgnoreCase)
                .Select(c => prefix + c.Usage + (c.Attribute.Description.Length > 0 ? $" - {c.Attribute.Description}" : ""))
                .ToList();
            return lines.Count > 0 ? string.Join("\n", lines) : "There are no commands that you can use.";
        }

        private object?[] Parse(Command command, List<string> words, ICommandCaller caller)
        {
            var values = new List<object?>();
            var next = 0;
            var parameters = command.Method.GetParameters();
            var last = parameters.LastOrDefault(p => p.ParameterType != typeof(ICommandCaller));
            foreach (var parameter in parameters)
            {
                if (parameter.ParameterType == typeof(ICommandCaller))
                    values.Add(caller);
                else if (next >= words.Count)
                    values.Add(parameter.HasDefaultValue ? parameter.DefaultValue : throw new PluginException($"Something is missing. Use it like this: {command.Usage}"));
                else if (parameter == last && parameter.ParameterType == typeof(string))
                {
                    values.Add(string.Join(" ", words.Skip(next)));
                    next = words.Count;
                }
                else
                    values.Add(Convert(words[next++], parameter));
            }

            return next == words.Count ? values.ToArray() : throw new PluginException($"That is too much. Use it like this: {command.Usage}");
        }

        private object Convert(string word, ParameterInfo parameter)
        {
            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            if (type == typeof(string))
                return word;

            if (type == typeof(Player))
            {
                var players = _game.OnlinePlayers;
                var found = players.Where(p => p.Name.Equals(word, StringComparison.OrdinalIgnoreCase) || p.SteamId.ToString() == word).ToList();
                if (found.Count == 0)
                    found = players.Where(p => p.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase)).ToList();
                return found.Count == 1 ? found[0]
                    : throw new PluginException(found.Count == 0 ? $"There is no player called '{word}' online." : $"More than one player is called '{word}'.");
            }

            if (type == typeof(bool))
            {
                switch (word.ToLowerInvariant())
                {
                    case "true": case "yes": case "on": case "1": return true;
                    case "false": case "no": case "off": case "0": return false;
                }

                throw new PluginException($"'{word}' has to be yes or no.");
            }

            if (type.IsEnum)
            {
                var name = Enum.GetNames(type).FirstOrDefault(n => n.Equals(word, StringComparison.OrdinalIgnoreCase));
                return name != null ? Enum.Parse(type, name) : throw new PluginException($"'{word}' has to be one of: {string.Join(", ", Enum.GetNames(type))}.");
            }

            try
            {
                return System.Convert.ChangeType(word, type, CultureInfo.InvariantCulture);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new PluginException($"'{word}' isn't a number that can be used for {parameter.Name}.");
            }
        }

        private static bool IsSupported(Type parameter)
        {
            var type = Nullable.GetUnderlyingType(parameter) ?? parameter;
            return type == typeof(string) || type == typeof(Player) || type == typeof(ICommandCaller) || type == typeof(bool) || type.IsEnum
                || type == typeof(int) || type == typeof(long) || type == typeof(ulong) || type == typeof(float) || type == typeof(double);
        }

        private static bool IsWord(string name) => name.Length > 0 && char.IsLetter(name[0]) && name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_');

        /// <summary>Splits at spaces, but keeps text in quotes together.</summary>
        internal static List<string> Split(string text)
        {
            var words = new List<string>();
            var word = new StringBuilder();
            var quoted = false;
            var started = false;
            foreach (var c in text)
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    started = true;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (started)
                        words.Add(word.ToString());
                    word.Clear();
                    started = false;
                }
                else
                {
                    word.Append(c);
                    started = true;
                }
            }

            if (started)
                words.Add(word.ToString());
            return words;
        }

        private sealed class Group
        {
            public Group(string name, string description, Dictionary<string, Command> commands)
            {
                Name = name;
                Description = description;
                Commands = commands;
            }

            public string Name { get; }
            public string Description { get; }
            public Dictionary<string, Command> Commands { get; }
        }

        private sealed class Command
        {
            public Command(string group, CommandAttribute attribute, MethodInfo method, Func<object> create)
            {
                Attribute = attribute;
                Method = method;
                Create = create;
                var parameters = method.GetParameters().Where(p => p.ParameterType != typeof(ICommandCaller))
                    .Select(p => p.HasDefaultValue ? $"[{p.Name}]" : $"<{p.Name}>");
                Usage = string.Join(" ", new[] { group, attribute.Name }.Concat(parameters).Where(p => p.Length > 0));
            }

            public CommandAttribute Attribute { get; }
            public MethodInfo Method { get; }
            public Func<object> Create { get; }
            public string Usage { get; }

            // Whoever can use the console can already do everything.
            public bool IsAllowed(ICommandCaller caller) => caller.Player == null || caller.Player.Rank >= Attribute.Rank;
        }
    }
}
