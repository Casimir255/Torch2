using System.Threading.Channels;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Terminal;

/// <summary>
/// Runs the commands typed in the manager's window. Without one, such as in a service, the input ends at once and this
/// does nothing.
/// </summary>
internal sealed class TerminalService(
    ServerSupervisor supervisor,
    IHostApplicationLifetime lifetime,
    ILogger<TerminalCommands> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var lines = Channel.CreateUnbounded<string>();

        // A thread of its own, because waiting for a line can't be cancelled. It doesn't keep the program open.
        new Thread(() => Read(lines.Writer)) { IsBackground = true, Name = "Typed commands" }.Start();

        if (!Console.IsInputRedirected)
        {
            logger.LogInformation("Type 'stop' to stop all servers safely, or 'help' for all commands");
            lifetime.ApplicationStopping.Register(() =>
            {
                if (supervisor.Servers.Any(s => s.IsActive))
                    logger.LogInformation("The manager is closing. Type 'kill' if you don't want to wait for the servers");
            });
        }

        var commands = new TerminalCommands(supervisor, Console.Out, logger, TimeProvider.System, lifetime.ApplicationStopping);
        await foreach (var line in lines.Reader.ReadAllAsync(ct))
        {
            try
            {
                commands.Run(line);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Couldn't run '{Command}'", line);
            }
        }
    }

    private void Read(ChannelWriter<string> lines)
    {
        try
        {
            TerminalInput.ReadLines(line => lines.TryWrite(line));
        }
        catch (Exception ex)
        {
            // Never worth ending the manager for.
            logger.LogDebug(ex, "Typed commands are off");
        }
        finally
        {
            lines.TryComplete();
        }
    }
}
