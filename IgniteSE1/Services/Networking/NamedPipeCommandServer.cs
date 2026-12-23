using InstanceUtils.Services;
using InstanceUtils.Services.Networking;
using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace IgniteSE1.Services.Networking
{
    public class NamedPipeCommandServer
    {
        private readonly CommandService _commandService;
        private readonly string _pipeName;
        private readonly string _serverName;
        private CancellationTokenSource _cancellationTokenSource;

        public NamedPipeCommandServer(CommandService commandService, Guid instanceId, string serverName)
        {
            _commandService = commandService;
            _pipeName = CommandPipe.NameFor(instanceId);
            _serverName = serverName;
        }

        public void Start()
        {
            _cancellationTokenSource = new CancellationTokenSource();
            Task.Run(() => ListenForConnectionsAsync(_cancellationTokenSource.Token), _cancellationTokenSource.Token);
        }

        public void Stop()
        {
            _cancellationTokenSource?.Cancel();
        }

        private async Task ListenForConnectionsAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                NamedPipeServerStream server = null;
                try
                {
                    server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut);
                    await server.WaitForConnectionAsync(cancellationToken);

                    try
                    {
                        var request = await CliMessage.ReadAsync(server, cancellationToken);

                        // Execute command. Without one, the client only wants to know which server this is.
                        string result = null;
                        if (request.Command?.Length > 0)
                            result = await _commandService.InvokeCLICommand(request.Command);

                        await new CliMessage { Result = result, ServerName = _serverName }.WriteAsync(server, cancellationToken);
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested) // Once stopped, answering would wait forever.
                    {
                        Console.WriteLine($"[Named Pipe Handler Error] {ex.Message}");
                        try
                        {
                            await new CliMessage { Result = $"Error: {ex.Message}" }.WriteAsync(server);
                        }
                        catch { }
                    }

                    try
                    {
                        server.Disconnect();
                    }
                    catch (ObjectDisposedException) { }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Named Pipe Server Error] {ex}");
                }
                finally
                {
                    server?.Dispose();
                }
            }
        }
    }
}
