using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Links;

namespace Torch2.Manager.Servers;

/// <summary>
/// The manager's end of the link to one server process. The process may disconnect and connect again, for example
/// when the manager restarts.
/// </summary>
public sealed class ServerLinkHost(
    string pipeName,
    string token,
    Action<string, JsonElement> onEvent,
    Func<string, JsonElement, CancellationToken, Task<object?>> onRequest,
    ILogger logger) : IServerLink, IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private volatile LinkConnection? _connection;

    public void Start() => _ = Task.Run(ListenAsync);

    public Task<JsonElement> RequestAsync(string name, object? payload, CancellationToken ct) =>
        _connection is { } connection
            ? connection.RequestAsync(name, payload, ct)
            : throw new GameOperationException("The server isn't ready yet. Try again in a moment.");

    public void Dispose()
    {
        _stop.Cancel();
        _connection?.Dispose();
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);

                using var connection = new LinkConnection(pipe)
                {
                    EventReceived = onEvent,
                    RequestReceived = (name, payload) => onRequest(name, payload, _stop.Token)
                };
                if (!await IsOurServerAsync(connection))
                {
                    logger.LogWarning("Refused a link connection that didn't have the right token");
                    continue;
                }

                _connection = connection;
                await connection.RunAsync(_stop.Token);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "The link to a server closed");
                await Task.Delay(500);
            }
            finally
            {
                _connection = null;
            }
        }
    }

    private async Task<bool> IsOurServerAsync(LinkConnection connection)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var hello = await connection.ReadAsync(timeout.Token);
            return hello is { Name: LinkNames.Hello, Payload.ValueKind: JsonValueKind.String }
                && CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(hello.Payload.GetString()!), Encoding.UTF8.GetBytes(token));
        }
        catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
        {
            return false;
        }
    }
}
