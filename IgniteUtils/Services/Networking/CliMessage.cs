using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using InstanceUtils.Utils;

namespace InstanceUtils.Services.Networking
{
    public class CliMessage
    {
        private const int MaxLength = 16 * 1024 * 1024;

        /// <summary>The command to run. When it is empty, the server only answers with its name.</summary>
        public string[] Command { get; set; }
        public string Result { get; set; }
        public string ServerName { get; set; }

        /// <summary>Writes the length in 4 bytes, and then the message.</summary>
        public async Task WriteAsync(Stream stream, CancellationToken ct = default)
        {
            var data = SerializationUtils.ToJson(this);
            await stream.WriteAsync(BitConverter.GetBytes(data.Length), 0, 4, ct);
            await stream.WriteAsync(data, 0, data.Length, ct);
            await stream.FlushAsync(ct);
        }

        /// <exception cref="IOException">The other side left, or it isn't a message.</exception>
        public static async Task<CliMessage> ReadAsync(Stream stream, CancellationToken ct = default)
        {
            var length = BitConverter.ToInt32(await ReadAsync(stream, 4, ct), 0);
            if (length <= 0 || length > MaxLength)
                throw new IOException("That isn't a message.");
            return SerializationUtils.FromJson<CliMessage>(await ReadAsync(stream, length, ct));
        }

        // Long messages arrive in several pieces.
        private static async Task<byte[]> ReadAsync(Stream stream, int length, CancellationToken ct)
        {
            var data = new byte[length];
            for (var done = 0; done < length;)
            {
                var read = await stream.ReadAsync(data, done, length - done, ct);
                if (read == 0)
                    throw new EndOfStreamException("The connection closed too early.");
                done += read;
            }

            return data;
        }
    }
}
