using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Terminal;

/// <summary>What can be typed in the manager's window. Nothing waits for an answer, so "kill" also works during a "stop".</summary>
internal sealed class TerminalCommands(
    ServerSupervisor supervisor,
    TextWriter output,
    ILogger<TerminalCommands> logger,
    TimeProvider time,
    CancellationToken closing = default)
{
    private const string Help = """
        status   Shows the servers and what they are doing
        stop     Stops all servers safely. Worlds are saved, and the manager keeps running
        kill     Ends all servers at once, without saving. Asks first
        help     Shows this list

        Ctrl+C closes the manager itself.
        """;

    // Long enough to read the question, and short enough that a "yes" much later doesn't answer it.
    private static readonly TimeSpan ConfirmWithin = TimeSpan.FromSeconds(30);

    private DateTimeOffset? _askedToKill;
    private int _running;

    /// <summary>The last stop, for tests and to not start a second one.</summary>
    internal Task Stopping { get; private set; } = Task.CompletedTask;

    internal Task Killing { get; private set; } = Task.CompletedTask;

    public void Run(string line)
    {
        var command = string.Join(' ', line.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var asked = _askedToKill;
        _askedToKill = null;

        if (asked != null && command == "yes")
        {
            if (time.GetUtcNow() - asked <= ConfirmWithin)
                Kill();
            else
                output.WriteLine("That took too long, so nothing was ended. Type 'kill' again.");
            return;
        }

        if (asked != null)
            output.WriteLine("Nothing was ended.");

        switch (command)
        {
            case "":
                return;
            case "help" or "?":
                output.WriteLine(Help);
                return;
            case "status":
                ShowStatus();
                return;
            case "stop" or "stop all":
                Stop();
                return;
            case "kill" or "kill all":
                AskToKill();
                return;
            default:
                output.WriteLine($"There is no command '{command}'. Type 'help' for the list.");
                return;
        }
    }

    private void ShowStatus()
    {
        var servers = supervisor.Snapshots();
        if (servers.Count == 0)
            output.WriteLine("This manager has no servers.");
        foreach (var server in servers)
            output.WriteLine($"{server.Name}: {server.State}{(string.IsNullOrEmpty(server.Message) ? "" : $" ({server.Message})")}");
    }

    private void Stop()
    {
        if (!Stopping.IsCompleted)
        {
            output.WriteLine("The servers are already stopping. Type 'kill' to end them without saving.");
            return;
        }

        logger.LogInformation("Stopping all servers, as typed in the manager's window: {Servers}", Names(OnServers()));
        Stopping = FinishAsync(supervisor.StopAllAsync);
    }

    private void AskToKill()
    {
        var servers = OnServers();
        if (servers.Count == 0)
        {
            output.WriteLine("No server is running.");
            return;
        }

        _askedToKill = time.GetUtcNow();
        output.WriteLine($"This ends {Names(servers)} at once. Everything since the last save is lost.");
        output.WriteLine($"Type 'yes' within {ConfirmWithin.TotalSeconds:0} seconds to do it, or anything else to cancel.");
    }

    private void Kill()
    {
        logger.LogWarning("Ending all servers without saving, as typed in the manager's window: {Servers}", Names(OnServers()));
        Killing = FinishAsync(supervisor.KillAllAsync);
    }

    private async Task FinishAsync(Func<Task> work)
    {
        Interlocked.Increment(ref _running);
        await work();

        // A kill during a stop finishes both, and one message is enough. None is needed when the manager is about to exit.
        if (Interlocked.Decrement(ref _running) > 0 || closing.IsCancellationRequested)
            return;

        var left = supervisor.Servers.Where(s => s.IsActive).ToList();
        if (left.Count == 0)
            logger.LogInformation("All servers are off. The manager keeps running, so they can be started from the website. Ctrl+C closes it");
        else
            logger.LogWarning("Still on: {Servers}", Names(left));
    }

    // A crashed server counts, because it may be about to start again.
    private List<ManagedServer> OnServers() => supervisor.Servers.Where(s => s.IsActive || s.State == ServerState.Crashed).ToList();

    private static string Names(List<ManagedServer> servers) =>
        servers.Count == 0 ? "none is running" : string.Join(", ", servers.Select(s => s.Definition.Name).Order());
}
