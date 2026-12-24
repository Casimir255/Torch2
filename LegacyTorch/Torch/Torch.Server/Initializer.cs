// Changed for Torch2: only keeps what plugins patch to notice a crash. The manager starts and restarts the server.
using System;
using System.Runtime.CompilerServices;
using NLog;

namespace Torch.Server
{
    public class Initializer
    {
        private static readonly Logger Log = LogManager.GetLogger(nameof(Initializer));

        public TorchServer Server { get; }

        public Initializer(TorchServer server)
        {
            Server = server;
            AppDomain.CurrentDomain.UnhandledException += HandleException;
        }

        // Plugins find these two by their names.
        private void HandleException(object sender, UnhandledExceptionEventArgs e)
        {
            Server.FatalException = true;
            Log.Fatal(e.ExceptionObject as Exception);
            SendAndDump();
            LogManager.Flush();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SendAndDump()
        {
        }
    }
}
