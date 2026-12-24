#nullable enable
using Torch2.Utils.Commands;
using Torch2.Utils.Plugins;
using Torch2.Utils.Services.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NLog;
using Spectre.Console;
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Torch2.API.Attributes;
using Torch2.API.Models.Commands;

namespace Torch2.Utils.Services
{
    /// <summary>
    /// Provides a background service for executing application commands asynchronously.
    /// </summary>
    /// <remarks>Inherit from this class to implement long-running command processing logic that runs in the
    /// background. The service is started automatically when the host starts and stopped when the host shuts down.
    /// Override the ExecuteAsync method to define the command execution behavior.</remarks>
    public class CommandService : ServiceBase
    {

        private IServiceProvider _serviceProvider;
        private PluginHost? _plugins;
        public RootCommand? CLIRoot { get; private set; }

        //TODO: Need a way to merge commands with the same group name
        public Dictionary<string, CommandGroupDescriptor> CommandGroups { get; private set; } = new Dictionary<string, CommandGroupDescriptor>(StringComparer.OrdinalIgnoreCase);

        public CommandService(IServiceProvider sProvider)
        {
            _serviceProvider = sProvider;
        }


        public override async Task<bool> Init()
        {
            CommandGroups.Clear();
            DiscoverCoommands();
            BuildCLICommands();

            return true;
        }


        public void BuildCLICommands()
        {
            CLIRoot = new RootCommand("Torch2.SE1 CLI");

            foreach (var group in CommandGroups.Values)
            {
                Command cmd = group.BuildCLI(CLIAction);

                //Lets not add anything if we dont have any
                if (cmd.Arguments.Count == 0 && cmd.Subcommands.Count == 0)
                    continue;

                CLIRoot.Add(cmd);
            }

        }

        /// <summary>Makes the commands of plugins work in the console as well. Torch2's own commands keep their names.</summary>
        public void AddPluginCommands(PluginHost plugins)
        {
            _plugins = plugins;
            foreach (var (name, description) in plugins.CommandNames)
            {
                if (CLIRoot!.Subcommands.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    AnsiConsole.MarkupLineInterpolated($"[yellow]The plugin command '{name}' only works in the game's chat, because Torch2 has a command with this name.[/]");
                    continue;
                }

                var words = new Argument<string[]>("words") { Arity = ArgumentArity.ZeroOrMore, Description = "What the plugin's command needs" };
                var command = new Command(name, description) { words };
                command.SetAction(async (result, _) =>
                {
                    var text = JoinWords(new[] { name }.Concat(result.GetValue(words) ?? Array.Empty<string>()));
                    result.InvocationConfiguration.Output.WriteLine(await plugins.RunConsoleCommandAsync(text));
                });
                CLIRoot.Add(command);
            }
        }

        private static string JoinWords(IEnumerable<string> words) => string.Join(" ", words.Select(w => w.Any(char.IsWhiteSpace) || w.Length == 0 ? $"\"{w}\"" : w));

        /// <summary>
        /// Executes the command-line action based on the specified parse result and returns the exit code
        /// asynchronously.
        /// </summary>
        /// <param name="parseResult">The result of parsing command-line input, containing the command and arguments to execute.</param>
        /// <param name="cts">A cancellation token that can be used to cancel the operation.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the exit code for the
        /// command-line action.</returns>
        public async Task<int> CLIAction(Command cli, CommandDescriptor cmd, ParseResult parseResult, CancellationToken cts)
        {
            //Prob need to pass in the cancellation token somewhere
            CLIContext ctx = new CLIContext(cli, cmd, parseResult);
            try
            {
                await ctx.RunAsync(_serviceProvider);
            }
            catch (Exception ex)
            {
                LogManager.GetCurrentClassLogger().Error(ex, $"The command '{cmd.Path}' failed");
                ctx.Fail($"The command failed: {ex.Message}");
            }

            return ctx.Failed ? 1 : 0;
        }

        public void DiscoverCoommands()
        {
            var types = AppDomain.CurrentDomain.GetAssemblies()
            .SelectMany(GetTypes)
            .Where(t => !t.IsAbstract && t.IsClass);

            foreach (var type in types)
            {
                var groupAttr = type.GetCustomAttribute<CommandGroupAttribute>(true);
                if (groupAttr == null)
                    continue;

                BuildCommandsFromType(type);
            }
        }

        /// <summary>The types that can be loaded. One that needs a missing DLL doesn't take the others with it.</summary>
        private static IEnumerable<Type> GetTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where(t => t != null);
            }
        }

        public void BuildCommandsFromType(Type type)
        {
            if (type == null) return;

            var groupAttr = type.GetCustomAttribute<CommandGroupAttribute>(true);
            if (groupAttr == null)
                throw new InvalidOperationException($"{type.Name} is missing [CommandGroup]");


            CommandGroupDescriptor? current = null;
            var groupPath = groupAttr.Name.Split('/');

            for (int i = 0; i < groupPath.Length; i++)
            {
                var name = groupPath[i];
                bool isLeaf = i == groupPath.Length - 1;

                //This is the root group. It should be empty
                if (i == 0)
                {

                    // Root group. Add if does not exist
                    if (!CommandGroups.TryGetValue(name, out var root))
                    {
                        root = new CommandGroupDescriptor(name);
                        CommandGroups.Add(name, root);
                    }

                    current = root;
                }
                else
                {
                    var existing = current!.GetSubGroup(name);
                    if (existing == null)
                    {
                        existing = new CommandGroupDescriptor(name);
                        current.AddSubGroup(existing);
                    }

                    current = existing;
                }

                // Only apply attribute metadata to the leaf node
                if (isLeaf)
                {
                    current!.Description = groupAttr.Description;
                    current.CommandTypeOverride = groupAttr.CommandTypeOverride;
                }

            }

            /*
            //TODO: Implement group-level options if needed
            // 1?. Group-level options (properties)
            foreach (var prop in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                var optAttr = prop.GetCustomAttribute<OptionAttribute>(true);
                if (optAttr == null)
                    continue;

                //We create an option of the appropriate type
                var optionType = typeof(Option<>).MakeGenericType(prop.PropertyType);
                var option = (Option)Activator.CreateInstance(optionType, new[] { optAttr.Name });
                option.Description = optAttr.Description;



                //Add any options to the group command
                groupCommand.Options.Add(option);
            }
             

            */



            //2. SubCommands (methods)
            //Not sure if i should do static methods
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            foreach (var method in methods)
            {
                current!.TryBuildCommand(method);
            }
        }

        /// <summary>Runs a line that a user of the website typed.</summary>
        public Task<string> RunLineAsync(string line, string caller)
        {
            var words = System.CommandLine.Parsing.CommandLineParser.SplitCommandLine(line).ToList();
            if (words.Count > 0 && words[0].Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                words.RemoveAt(0);
                words.Add("--help");
            }

            return InvokeCLICommand(words.ToArray(), caller);
        }

        /// <summary>Runs a command that somebody typed, and returns everything it said.</summary>
        public async Task<string> InvokeCLICommand(string[] args, string caller = "The console")
        {
            if (CLIRoot == null)
                return "The server is still loading. Try again in a moment.";

            if (_plugins != null && args.Length > 0 && !args[0].StartsWith("-") && !CLIRoot.Subcommands.Any(c => c.Name == args[0] || c.Aliases.Contains(args[0]))
                && await _plugins.RunLoaderCommandAsync(JoinWords(args)) is { } answer)
            {
                LogManager.GetCurrentClassLogger().Info($"{caller} runs '{args[0]}'");
                return answer;
            }

            CLIRoot.Description = "Remote Torch2.SE1 Command Line Interface";
            var result = CLIRoot.Parse(args);


            StringWriter stringWriter = new StringWriter();
            InvocationConfiguration confg = new CallerConfiguration { Caller = caller };
            confg.Output = stringWriter;
            confg.Error = stringWriter; // optional, if you want stderr combined too

            await result.InvokeAsync(confg);
            return stringWriter.ToString();
        }



        public bool TryGetCommand(string commandpath, out CommandDescriptor cmd)
        {
            cmd = null!;

            if (string.IsNullOrWhiteSpace(commandpath))
                return false;

            var parts = commandpath
                .Split('.');

            if (parts.Length == 0)
                return false;

            // Start at root
            if (!CommandGroups.TryGetValue(parts[0], out var currentGroup))
                return false;

            // Traverse groups until last segment
            for (int i = 1; i < parts.Length - 1; i++)
            {
                if (!currentGroup.SubGroups.TryGetValue(parts[i], out var nextGroup))
                    return false;

                currentGroup = nextGroup;
            }

            // Final segment is the command
            // Avoid using C# 8.0 index-from-end operator for compatibility
            return currentGroup.Commands.TryGetValue(parts[parts.Length - 1], out cmd);
        }
    }
}
