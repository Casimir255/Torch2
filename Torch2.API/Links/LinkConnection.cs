using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Torch2.API.Games;
using Torch2.API.Machines;

namespace Torch2.API.Links
{
    /// <summary>
    /// The private line between the manager and one server process on the same machine. Both ends can send events
    /// and requests. Each message is JSON with its length, as four bytes, in front.
    /// </summary>
    public sealed class LinkConnection : IServerLink, IDisposable
    {
        private const int MaxMessageBytes = 16 * 1024 * 1024;

        private readonly Stream _stream;
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _pending = new();
        private volatile bool _closed;

        /// <summary>Handles an event from the other end. Events are handled in the order they were sent.</summary>
        public Action<string, JsonElement>? EventReceived { get; set; }

        /// <summary>Answers a request from the other end.</summary>
        public Func<string, JsonElement, Task<object?>>? RequestReceived { get; set; }

        public LinkConnection(Stream stream) => _stream = stream;

        public Task SendEventAsync(string name, object? payload, CancellationToken ct = default) =>
            SendAsync(new LinkMessage { Kind = LinkMessageKind.Event, Name = name, Payload = ToElement(payload) }, ct);

        public async Task<JsonElement> RequestAsync(string name, object? payload, CancellationToken ct)
        {
            var id = Guid.NewGuid().ToString("N");
            var answer = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = answer;

            try
            {
                if (_closed)
                    throw new GameOperationException("The other end isn't connected.");

                using (ct.Register(() => answer.TrySetCanceled()))
                {
                    await SendAsync(new LinkMessage { Kind = LinkMessageKind.Request, Id = id, Name = name, Payload = ToElement(payload) }, ct)
                        .ConfigureAwait(false);
                    return await answer.Task.ConfigureAwait(false);
                }
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }

        /// <summary>Reads messages until the other end disconnects.</summary>
        public async Task RunAsync(CancellationToken ct)
        {
            try
            {
                while (await ReadAsync(ct).ConfigureAwait(false) is { } message)
                    Handle(message);
            }
            finally
            {
                _closed = true;
                foreach (var waiting in _pending.Values)
                    waiting.TrySetException(new GameOperationException("The connection closed before the answer came."));
            }
        }

        /// <summary>Reads one message, or returns null when the other end has disconnected.</summary>
        public async Task<LinkMessage?> ReadAsync(CancellationToken ct)
        {
            var header = await ReadExactlyAsync(4, ct).ConfigureAwait(false);
            if (header == null)
                return null;

            var length = BitConverter.ToInt32(header, 0);
            if (length <= 0 || length > MaxMessageBytes)
                throw new InvalidDataException($"Received a message with an invalid length ({length}).");

            var body = await ReadExactlyAsync(length, ct).ConfigureAwait(false);
            return body == null ? null : JsonSerializer.Deserialize<LinkMessage>(body, MachineProtocol.JsonOptions);
        }

        public void Dispose()
        {
            _closed = true;
            _stream.Dispose();
        }

        private void Handle(LinkMessage message)
        {
            switch (message.Kind)
            {
                case LinkMessageKind.Event:
                    EventReceived?.Invoke(message.Name, message.Payload);
                    break;

                case LinkMessageKind.Request:
                    // Answered in the background, so a slow request can't hold up the messages behind it.
                    _ = Task.Run(() => AnswerAsync(message));
                    break;

                case LinkMessageKind.Response:
                    if (_pending.TryGetValue(message.Id, out var waiting))
                    {
                        if (message.Error == null)
                            waiting.TrySetResult(message.Payload);
                        else
                            waiting.TrySetException(new GameOperationException(message.Error));
                    }
                    break;
            }
        }

        private async Task AnswerAsync(LinkMessage request)
        {
            var response = new LinkMessage { Kind = LinkMessageKind.Response, Id = request.Id, Name = request.Name };
            try
            {
                if (RequestReceived == null)
                    throw new GameOperationException("Requests aren't accepted here.");

                response.Payload = ToElement(await RequestReceived(request.Name, request.Payload).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                response.Error = ex.Message;
            }

            try
            {
                await SendAsync(response, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                // The other end left while the request was being answered.
            }
        }

        private async Task SendAsync(LinkMessage message, CancellationToken ct)
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(message, MachineProtocol.JsonOptions);
            if (body.Length > MaxMessageBytes)
                throw new InvalidDataException($"The message '{message.Name}' is too large to send.");

            var frame = new byte[body.Length + 4];
            BitConverter.GetBytes(body.Length).CopyTo(frame, 0);
            body.CopyTo(frame, 4);

            await _sendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // Not cancelled part way, because half a message would make the rest unreadable.
                await _stream.WriteAsync(frame, 0, frame.Length, CancellationToken.None).ConfigureAwait(false);
                await _stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private async Task<byte[]?> ReadExactlyAsync(int count, CancellationToken ct)
        {
            var buffer = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                var read = await _stream.ReadAsync(buffer, offset, count - offset, ct).ConfigureAwait(false);
                if (read == 0)
                    return null;
                offset += read;
            }

            return buffer;
        }

        private static JsonElement ToElement(object? value) =>
            value is JsonElement element && element.ValueKind != JsonValueKind.Undefined
                ? element
                : JsonSerializer.SerializeToElement(value is JsonElement ? null : value, MachineProtocol.JsonOptions);
    }
}
