using System;
using System.Collections.Generic;
using IgniteAPI.DTOs.Logs;

namespace InstanceUtils.Logging
{
    /// <summary>
    /// Thread-safe circular buffer that captures NLog entries and broadcasts them to live subscribers.
    /// Static singleton so NLog targets can reach it without DI.
    /// </summary>
    public sealed class LogBuffer
    {
        public static readonly LogBuffer Instance = new LogBuffer();

        private const int MaxCapacity = 1000;
        private readonly Queue<LogLine> _ring = new Queue<LogLine>(MaxCapacity);
        private readonly object _lock = new object();

        public event Action<LogLine> OnLog;

        private LogBuffer() { }

        public void Add(LogLine entry)
        {
            Action<LogLine> listeners;
            lock (_lock)
            {
                listeners = OnLog;
                _ring.Enqueue(entry);
                if (_ring.Count > MaxCapacity)
                    _ring.Dequeue();
            }

            listeners?.Invoke(entry);
        }

        /// <summary>Gives the listener every line that is kept, and then each new one, without missing or repeating any.</summary>
        public void Listen(Action<LogLine> listener)
        {
            lock (_lock)
            {
                foreach (var line in _ring)
                    listener(line);
                OnLog += listener;
            }
        }

        public LogLine[] GetHistory()
        {
            lock (_lock)
                return _ring.ToArray();
        }
    }
}
