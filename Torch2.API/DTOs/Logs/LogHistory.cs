using System.Collections.Generic;
using System.Linq;

namespace Torch2.API.DTOs.Logs
{
    /// <summary>
    /// The newest lines of a log. Each source has its own limit, and so do its debug lines, so a game that logs a lot
    /// can't push out the few lines that matter. Not safe for use by several threads at once.
    /// </summary>
    public sealed class LogHistory
    {
        private readonly int _limit;
        private readonly LinkedList<LogLine> _lines = new();
        private readonly Dictionary<(string Source, bool Debug), Queue<LinkedListNode<LogLine>>> _kinds = new();

        /// <param name="limit">How many lines to keep of each source, and how many of its debug lines.</param>
        public LogHistory(int limit) => _limit = limit;

        public void Add(LogLine line)
        {
            var kind = (LogSources.Of(line), LogSources.IsDebug(line));
            if (!_kinds.TryGetValue(kind, out var lines))
                _kinds[kind] = lines = new Queue<LinkedListNode<LogLine>>();

            lines.Enqueue(_lines.AddLast(line));
            if (lines.Count > _limit)
                _lines.Remove(lines.Dequeue());
        }

        /// <summary>Everything that is kept, in the order it was added.</summary>
        public LogLine[] ToArray() => _lines.ToArray();
    }
}
