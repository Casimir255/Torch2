using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using NLog;
using IgniteAPI.DTOs.Logs;
using IgniteAPI.Machines;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.InstanceServices
{
    /// <summary>
    /// Panel-side log store. Keeps a rolling history per instance and notifies
    /// Blazor components via <see cref="OnLog"/> when new entries arrive.
    /// </summary>
    public class InstanceLogService : IServerEventHandler
    {

        private readonly ConcurrentDictionary<string, LogHistory> _histories = new();
        private readonly object _lock = new();
        private readonly IgniteWebUICfg _webConfig;
        private readonly InstanceManager _instanceManager;
        private readonly Logger _logger = LogManager.GetCurrentClassLogger();

        public int MaxPerInstance => _webConfig.Logging.InstanceLogViewerMaxEntries;

        public IReadOnlyList<string> HandledEvents { get; } = [ServerEvents.Log, ServerEvents.LogHistory];

        /// <summary>Raised on the thread that appended the entry: (instanceId, entry).</summary>
        public event Action<string, LogLine>? OnLog;


        public InstanceLogService(IgniteWebUICfg webConfig, InstanceManager instanceManager)
        {
            _webConfig = webConfig;
            _instanceManager = instanceManager;
        }

        public void Append(string instanceId, LogLine entry, string? instanceName = null)
        {
            SetNames(entry, instanceName);

            lock (_lock)
            {
                var q = _histories.GetOrAdd(instanceId, _ => new LogHistory(MaxPerInstance));
                q.Add(entry);
            }

            // Write to NLog file if enabled in config
            if (_webConfig.Logging.EnableInstanceLogging && instanceName is not null)
            {
                var logLevel = NLog.LogLevel.FromString(entry.Level ?? "Information");
                _logger.Log(logLevel, $"[{instanceName}] {entry.LoggerName}: {entry.Message}");
            }

            OnLog?.Invoke(instanceId, entry);
        }

        /// <summary>Game servers don't know their own name. Older ones send the logger's name in its place.</summary>
        private static void SetNames(LogLine entry, string? instanceName)
        {
            if (string.IsNullOrEmpty(entry.LoggerName))
                entry.LoggerName = entry.InstanceName;

            if (instanceName is not null)
                entry.InstanceName = instanceName;
        }

        public void AppendHistory(string instanceId, IEnumerable<LogLine> entries)
        {
            lock (_lock)
            {
                var q = _histories.GetOrAdd(instanceId, _ => new LogHistory(MaxPerInstance));
                foreach (var entry in entries)
                    q.Add(entry);
            }
        }

        /// <summary>Machines send their whole history each time they connect, so it takes the place of the old one.</summary>
        public void ReplaceHistory(string instanceId, IEnumerable<LogLine> entries)
        {
            var history = new LogHistory(MaxPerInstance);
            foreach (var entry in entries)
                history.Add(entry);
            lock (_lock)
                _histories[instanceId] = history;
        }

        public LogLine[] GetHistory(string instanceId)
        {
            lock (_lock)
            {
                return _histories.TryGetValue(instanceId, out var q)
                    ? q.ToArray()
                    : Array.Empty<LogLine>();
            }
        }

        public LogLine[] GetAllHistory(Func<string, bool> includes)
        {
            lock (_lock)
            {
                var allLogs = new List<LogLine>();
                foreach (var (_, queue) in _histories.Where(h => includes(h.Key)))
                {
                    allLogs.AddRange(queue.ToArray());
                }
                // Sort by timestamp to maintain chronological order
                return allLogs.OrderBy(l => l.Timestamp).ToArray();
            }
        }

        public void Handle(string instanceId, ServerEvent serverEvent)
        {
            switch (serverEvent.Name)
            {
                case ServerEvents.Log:
                    var entry = serverEvent.Payload.Deserialize<LogLine>(MachineProtocol.JsonOptions);
                    if (entry is not null)
                        Append(instanceId, entry, _instanceManager.GetInstanceName(instanceId));
                    break;

                case ServerEvents.LogHistory:
                    var history = serverEvent.Payload.Deserialize<LogLine[]>(MachineProtocol.JsonOptions);
                    if (history is not null)
                    {
                        var name = _instanceManager.GetInstanceName(instanceId);
                        foreach (var line in history)
                            SetNames(line, name);
                        ReplaceHistory(instanceId, history);
                    }
                    break;
            }
        }
    }
}
