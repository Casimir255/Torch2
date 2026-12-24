using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Torch2.Manager.Terminal;

/// <summary>Reads what is typed in the manager's window, a line at a time. Also works with input from a pipe.</summary>
internal static class TerminalInput
{
    private const int StandardInput = 0;
    private const short DataToRead = 1; // POLLIN

    // Windows ends the current read when Ctrl+C is pressed, which looks just like the end of the input.
    private const int MaxEmptyReads = 5;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(500);

    /// <summary>Calls <paramref name="onLine"/> for each line, and returns when no more input can come.</summary>
    public static void ReadLines(Action<string> onLine)
    {
        if (OperatingSystem.IsWindows())
            ReadWindows(onLine);
        else
            ReadUnix(onLine);
    }

    private static void ReadWindows(Action<string> onLine)
    {
        var emptyReads = 0;
        while (emptyReads < MaxEmptyReads)
        {
            if (Console.ReadLine() is { } line)
            {
                emptyReads = 0;
                onLine(line);
            }
            else if (Console.IsInputRedirected)
            {
                return; // A service, a container without a terminal, or the end of a pipe.
            }
            else
            {
                emptyReads++;
                Thread.Sleep(Pause);
            }
        }
    }

    /// <summary>
    /// Doesn't use Console, because Linux suspends a program in the background that reads from its terminal. That would
    /// freeze a manager started with "&amp;". This one only reads while it is in the foreground.
    /// </summary>
    private static void ReadUnix(Action<string> onLine)
    {
        using var input = new FileStream(new SafeFileHandle(StandardInput, ownsHandle: false), FileAccess.Read, bufferSize: 0);
        var lines = new LineBuffer(onLine);
        var buffer = new byte[1024];
        while (true)
        {
            var poll = new PollRequest { File = StandardInput, Events = DataToRead };
            if (Poll(ref poll, 1, (int)Pause.TotalMilliseconds) <= 0)
                continue;

            if ((poll.Results & DataToRead) != 0 && !Console.IsInputRedirected && GetForegroundGroup(StandardInput) != GetProcessGroup())
            {
                Thread.Sleep(Pause);
                continue;
            }

            var count = input.Read(buffer);
            if (count == 0)
                return;
            lines.Add(buffer.AsSpan(0, count));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollRequest
    {
        public int File;
        public short Events;
        public short Results;
    }

    // The count is an unsigned long on Linux and an unsigned int on macOS. A register holds either.
    [DllImport("libc", EntryPoint = "poll")]
    private static extern int Poll(ref PollRequest requests, nuint count, int timeoutMilliseconds);

    [DllImport("libc", EntryPoint = "tcgetpgrp")]
    private static extern int GetForegroundGroup(int file);

    [DllImport("libc", EntryPoint = "getpgrp")]
    private static extern int GetProcessGroup();
}
