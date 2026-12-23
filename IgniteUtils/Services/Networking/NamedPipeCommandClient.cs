using System;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;

namespace InstanceUtils.Services.Networking
{
    public class NamedPipeCommandClient
    {
        private readonly string _pipeName;

        public NamedPipeCommandClient(Guid instanceId)
        {
            _pipeName = CommandPipe.NameFor(instanceId);
        }

        public async Task<string> SendCommandAsync(string[] command) => (await SendAsync(command, 5000)).Result;

        /// <summary>Asks the server for its name, without running anything on it.</summary>
        public async Task<string> GetServerNameAsync() => (await SendAsync(Array.Empty<string>(), 1000)).ServerName;

        private async Task<CliMessage> SendAsync(string[] command, int connectTimeoutMs)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut))
                {
                    await client.ConnectAsync(connectTimeoutMs);

                    await new CliMessage { Command = command }.WriteAsync(client);
                    return await CliMessage.ReadAsync(client);
                }
            }
            catch (TimeoutException)
            {
                throw new Exception("Failed to connect to the server. It may have stopped, or be busy with another command.");
            }
            catch (UnauthorizedAccessException)
            {
                throw new Exception("Windows didn't allow the connection. If the server belongs to another user or a service, run this as administrator.");
            }
            catch (IOException ex)
            {
                throw new Exception($"Communication error with the server: {ex.Message}");
            }
        }
    }
}
