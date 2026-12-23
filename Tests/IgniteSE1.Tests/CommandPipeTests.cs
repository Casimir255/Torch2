using IgniteSE1.Services.Networking;
using InstanceUtils.Services;
using InstanceUtils.Services.Networking;
using InstanceUtils.Utils.Identification;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace IgniteSE1.Tests
{
    public class CommandPipeTests
    {
        /// <summary>Gives one byte at a time, like a pipe that is still being filled.</summary>
        private sealed class SlowStream : MemoryStream
        {
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
                base.ReadAsync(buffer, offset, Math.Min(count, 1), ct);
        }

        [Fact]
        public async Task Message_IsReadWhole_WhenItArrivesInPieces()
        {
            var stream = new SlowStream();
            await new CliMessage { Result = new string('x', 5000) }.WriteAsync(stream);
            stream.Position = 0;
            Assert.Equal(5000, (await CliMessage.ReadAsync(stream)).Result.Length);

            stream.SetLength(stream.Length - 1);
            stream.Position = 0;
            await Assert.ThrowsAsync<EndOfStreamException>(() => CliMessage.ReadAsync(stream));
        }

        /// <summary>Verifies that a running server can be found, and says its name without a command being run.</summary>
        [Fact]
        public async Task RunningServer_IsFound_AndTellsItsName()
        {
            var id = Guid.NewGuid();
            Assert.DoesNotContain(id, CommandPipe.FindServers());

            // Without a command service, running any command would fail.
            var server = new NamedPipeCommandServer(null, id, "My [test] server");
            server.Start();
            try
            {
                Assert.True(SpinWait.SpinUntil(() => CommandPipe.FindServers().Contains(id), 5000));
                Assert.Equal("My [test] server", await new NamedPipeCommandClient(id).GetServerNameAsync());
            }
            finally
            {
                server.Stop();
            }
        }

        /// <summary>Verifies that commands for a server that isn't running fail, and leave nothing behind.</summary>
        [Fact]
        public async Task CommandForUnknownServer_Fails_AndCreatesNothing()
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "IgniteTests_" + Guid.NewGuid().ToString("N")));
            try
            {
                var client = new CommandLineClient(folder.FullName);
                Assert.Equal(1, await client.RunAsync(new[] { "server", "status" }));
                Assert.Equal(1, await client.RunAsync(new[] { "--server", Guid.NewGuid().ToString(), "server", "status" }));
                Assert.Equal(2, await client.RunAsync(new[] { "--server", "server" }));
                Assert.Empty(folder.GetFileSystemInfos());
            }
            finally
            {
                TestFolder.Delete(folder.FullName);
            }
        }

        /// <summary>Verifies that looking for an ID doesn't create one, unlike starting a server.</summary>
        [Fact]
        public void ReadExisting_ReturnsNull_WithoutCreatingAnId()
        {
            var folder = Path.Combine(Path.GetTempPath(), "IgniteTests_" + Guid.NewGuid().ToString("N"));
            Assert.Null(InstanceIdentification.ReadExisting(folder));
            Assert.False(Directory.Exists(folder));
        }
    }
}
