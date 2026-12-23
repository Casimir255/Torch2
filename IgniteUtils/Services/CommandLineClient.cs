using InstanceUtils.Services.Networking;
using InstanceUtils.Utils.CommandUtils;
using InstanceUtils.Utils.Identification;
using Spectre.Console;
using System;
using System.Collections.Generic;
using System.CommandLine.Parsing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace InstanceUtils.Services
{
    /// <summary>
    /// Sends commands to a server that is already running, whether the manager or a person started it.
    /// It never starts a server.
    /// </summary>
    public class CommandLineClient
    {
        private const string Usage = @"IgniteSE1                               Starts a server from this folder
IgniteSE1 --servers                     Lists the running servers
IgniteSE1 <command>                     Runs a command on this folder's server
IgniteSE1 --interactive                 Types commands to this folder's server, or to one you pick
IgniteSE1 --server <name or id> ...     Does either of those on another server, for example:
    IgniteSE1 --server ""My server"" server status
    IgniteSE1 --server ""My server"" --interactive";

        private readonly string _baseDirectory;

        // Supports indexed navigation (Up/Down)
        private readonly List<string> _history = new List<string>();

        public CommandLineClient(string baseDirectory)
        {
            _baseDirectory = baseDirectory;
        }

        /// <returns>The process's exit code.</returns>
        public async Task<int> RunAsync(string[] args)
        {
            try
            {
                if (Is(args[0], "--snake"))
                {
                    new SnakeGame().Run();
                    return 0;
                }

                if (Is(args[0], "--servers"))
                {
                    Console.WriteLine(Describe(await FindServersAsync()));
                    return 0;
                }

                string wanted = null;
                if (Is(args[0], "--server"))
                {
                    if (args.Length < 3)
                    {
                        Console.WriteLine(Usage);
                        return 2;
                    }

                    wanted = args[1];
                    args = args.Skip(2).ToArray();
                }

                var interactive = Is(args[0], "--interactive");
                var client = new NamedPipeCommandClient(await ChooseServerAsync(wanted, interactive));
                if (interactive)
                    await RunInteractiveAsync(client);
                else
                    Console.WriteLine(await client.SendCommandAsync(args));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static bool Is(string argument, string option) => argument.Equals(option, StringComparison.OrdinalIgnoreCase);

        private async Task<Guid> ChooseServerAsync(string wanted, bool interactive)
        {
            if (wanted == null)
            {
                if (InstanceIdentification.ReadExisting(_baseDirectory) is Guid own
                    && (ConsoleManager.IsRunning(own) || CommandPipe.FindServers().Contains(own)))
                    return own;

                var running = await FindServersAsync();
                if (interactive && running.Count > 0 && !Console.IsInputRedirected)
                {
                    return AnsiConsole.Prompt(new SelectionPrompt<RunningServer>()
                        .Title("Which server?")
                        .UseConverter(server => Markup.Escape(server.ToString()))
                        .AddChoices(running)).Id;
                }

                // Never guesses, because the command could be the one that stops a server.
                throw new Exception($"No server is running from this folder.\n{Describe(running)}\n\n{Usage}");
            }

            if (Guid.TryParse(wanted, out var id) && CommandPipe.FindServers().Contains(id))
                return id;

            var servers = await FindServersAsync();
            var matches = servers.Where(server => Is(wanted, server.Name ?? "")).ToList();
            if (matches.Count == 1)
                return matches[0].Id;

            throw new Exception(matches.Count == 0
                ? $"No running server is called '{wanted}'.\n{Describe(servers)}"
                : $"More than one server is called '{wanted}'. Use the ID instead.\n{Describe(matches)}");
        }

        private static async Task<List<RunningServer>> FindServersAsync()
        {
            var servers = await Task.WhenAll(CommandPipe.FindServers().Select(async id =>
            {
                try
                {
                    return new RunningServer(id, await new NamedPipeCommandClient(id).GetServerNameAsync(), null);
                }
                catch (Exception ex)
                {
                    return new RunningServer(id, null, ex.Message);
                }
            }));
            return servers.OrderBy(server => server.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string Describe(List<RunningServer> servers) => servers.Count == 0
            ? "No servers are running on this machine."
            : "Running servers:\n" + string.Join("\n", servers.Select(server => $"  {server}"));

        private async Task RunInteractiveAsync(NamedPipeCommandClient client)
        {
            ConsoleManager.TryConsole(() => Console.Title = "IgniteSE1 CLI Mode");
            AnsiConsole.Write(new Panel("[bold green]Interactive mode enabled![/] [grey]Type [yellow]exit[/] to quit.[/]").Border(BoxBorder.Rounded).Header("[white on green] CLI Mode [/]"));

            while (true)
            {
                // use history-aware reader (supports Up/Down)
                var input = ReadLineWithHistory("> ");

                if (string.IsNullOrWhiteSpace(input))
                    continue;

                if (Is(input, "exit") || Is(input, "quit"))
                    return;

                _history.Add(input);

                try
                {
                    Console.WriteLine(await client.SendCommandAsync(CommandLineParser.SplitCommandLine(input).ToArray()));
                }
                catch (Exception ex)
                {
                    // avoid killing interactive mode on a single-bad command
                    AnsiConsole.MarkupLine($"[red]Command failed:[/] {Markup.Escape(ex.Message)}");
                }
            }
        }

        // history-aware console reader: supports Up/Down to navigate previous commands, Backspace, Escape (clear), basic editing.
        private string ReadLineWithHistory(string prompt)
        {
            var buffer = new StringBuilder();
            int historyIndex = _history.Count; // one past the end
            void Render()
            {
                try
                {
                    // Build full line and clear then write
                    var line = prompt + buffer.ToString();
                    int width = Console.WindowWidth;
                    Console.Write("\r" + new string(' ', Math.Max(0, width - 1)) + "\r");
                    Console.Write(line);
                }
                catch
                {
                    // Fallback if Console.WindowWidth isn't available
                    Console.Write("\r" + prompt + buffer.ToString());
                }
            }

            Console.Write(prompt);
            while (true)
            {
                var key = Console.ReadKey(intercept: true);

                if (key.Key == ConsoleKey.Enter)
                {
                    Console.WriteLine();
                    return buffer.ToString();
                }

                if (key.Key == ConsoleKey.Backspace)
                {
                    if (buffer.Length > 0)
                    {
                        buffer.Remove(buffer.Length - 1, 1);
                        Render();
                    }
                    continue;
                }

                if (key.Key == ConsoleKey.Escape)
                {
                    buffer.Clear();
                    Render();
                    continue;
                }

                if (key.Key == ConsoleKey.UpArrow)
                {
                    if (_history.Count > 0 && historyIndex > 0)
                    {
                        historyIndex--;
                        buffer.Clear();
                        buffer.Append(_history[historyIndex]);
                        Render();
                    }
                    continue;
                }

                if (key.Key == ConsoleKey.DownArrow)
                {
                    if (historyIndex < _history.Count - 1)
                    {
                        historyIndex++;
                        buffer.Clear();
                        buffer.Append(_history[historyIndex]);
                    }
                    else
                    {
                        historyIndex = _history.Count;
                        buffer.Clear();
                    }
                    Render();
                    continue;
                }

                // Basic character input
                var c = key.KeyChar;
                if (!char.IsControl(c))
                {
                    buffer.Append(c);
                    Console.Write(c);
                }
            }
        }

        private class RunningServer
        {
            public Guid Id { get; }
            public string Name { get; }
            private readonly string _problem;

            public RunningServer(Guid id, string name, string problem)
            {
                Id = id;
                Name = name;
                _problem = problem;
            }

            public override string ToString() => $"{Id}  {Name ?? $"(name unknown: {_problem ?? "it runs an older version"})"}";
        }
    }
}
