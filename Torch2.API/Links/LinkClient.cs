using System;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.API.Links
{
    /// <summary>
    /// The server process's end of the link. It keeps reconnecting, so a server survives a restart of the manager.
    /// </summary>
    public sealed class LinkClient
    {
        private const int MaxQueued = 2000;

        private readonly string _pipeName;
        private readonly string _token;
        private readonly ConcurrentQueue<(string Name, JsonElement Payload)> _queue = new();
        private readonly SemaphoreSlim _queued = new(0);
        private volatile LinkState? _state;
        private volatile LinkConnection? _connection;

        public LinkClient(string pipeName, string token)
        {
            _pipeName = pipeName;
            _token = token;
        }

        /// <summary>Answers requests from the manager. Exceptions become the error the user sees.</summary>
        public Func<string, JsonElement, Task<object?>>? RequestReceived { get; set; }

        /// <summary>Runs after each connect, to send whatever the manager should know from the start.</summary>
        public Action? Connected { get; set; }

        /// <summary>True when this process was started by a manager.</summary>
        public static bool IsManaged => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(LinkEnvironment.Pipe));

        public static LinkClient FromEnvironment() => new(
            Environment.GetEnvironmentVariable(LinkEnvironment.Pipe) ?? throw new InvalidOperationException("A manager didn't start this process."),
            Environment.GetEnvironmentVariable(LinkEnvironment.Token) ?? "");

        /// <summary>Queues an event. The oldest events are dropped when the manager is away for long.</summary>
        public void Send(string name, object? payload)
        {
            // Turned into JSON right away, because the caller may change the object afterwards.
            _queue.Enqueue((name, JsonSerializer.SerializeToElement(payload, MachineProtocol.JsonOptions)));
            if (_queue.Count > MaxQueued)
                _queue.TryDequeue(out _);
            else
                _queued.Release();
        }

        /// <summary>
        /// Asks the manager something and waits for the answer. Fails when the manager is away, or leaves before it
        /// answers, so callers need another way to go on.
        /// </summary>
        public Task<JsonElement> RequestAsync(string name, object? payload, CancellationToken ct = default) =>
            _connection is { } connection
                ? connection.RequestAsync(name, payload, ct)
                : throw new GameOperationException("The manager isn't connected.");

        public void ReportState(ServerState state, string? message = null)
        {
            _state = new LinkState { State = state, Message = message };
            Send(LinkNames.State, _state);
        }

        public async Task RunAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await ConnectOnceAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    // The manager is away. The game keeps running, and this tries again.
                }

                try
                {
                    await Task.Delay(1000, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task ConnectOnceAsync(CancellationToken ct)
        {
            using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(5000, ct).ConfigureAwait(false);
            using var connection = new LinkConnection(pipe) { RequestReceived = RequestReceived };
            await connection.SendEventAsync(LinkNames.Hello, _token, ct).ConfigureAwait(false);

            using var closed = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (_state is { } state)
                await connection.SendEventAsync(LinkNames.State, state, ct).ConfigureAwait(false);
            _connection = connection;
            Connected?.Invoke();

            var sending = SendQueuedAsync(connection, closed.Token);
            try
            {
                await connection.RunAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _connection = null;
                closed.Cancel();
                await sending.ConfigureAwait(false);
            }
        }

        private async Task SendQueuedAsync(LinkConnection connection, CancellationToken ct)
        {
            try
            {
                while (true)
                {
                    await _queued.WaitAsync(ct).ConfigureAwait(false);
                    if (_queue.TryDequeue(out var next))
                        await connection.SendEventAsync(next.Name, next.Payload, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                // The connection broke. Disposing it ends the read loop, which starts a new connection.
                connection.Dispose();
            }
        }
    }
}
