using System;
using IgniteAPI.DTOs.Logs;

namespace InstanceUtils.Logging
{
    /// <summary>
    /// Thread-safe buffer that captures NLog entries and broadcasts them to live subscribers.
    /// Static singleton so NLog targets can reach it without DI.
    /// </summary>
    public sealed class LogBuffer
    {
        public static readonly LogBuffer Instance = new LogBuffer();

        private const int MaxCapacity = 1000;
        private readonly LogHistory _history = new LogHistory(MaxCapacity);
        private readonly object _lock = new object();

        public event Action<LogLine> OnLog;

        private LogBuffer() { }

        public void Add(LogLine entry)
        {
            Action<LogLine> listeners;
            lock (_lock)
            {
                listeners = OnLog;
                _history.Add(entry);
            }

            listeners?.Invoke(entry);
        }

        /// <summary>Gives the listener every line that is kept, and then each new one, without missing or repeating any.</summary>
        public void Listen(Action<LogLine> listener)
        {
            lock (_lock)
            {
                foreach (var line in _history.ToArray())
                    listener(line);
                OnLog += listener;
            }
        }

        public LogLine[] GetHistory()
        {
            lock (_lock)
                return _history.ToArray();
        }
    }
}
