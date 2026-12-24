using System;
using System.IO;
using System.Runtime.CompilerServices;

// The Torch code is built with an older NLog, which still has these classes. Ours are the ones to use.
#pragma warning disable CS0436
#nullable disable

namespace NLog.Fluent
{
    /// <summary>NLog's own class of this name, which newer versions don't have. Plugins get here through OldLogCalls.</summary>
    public static class Log
    {
        public static LogBuilder Level(LogLevel level, [CallerFilePath] string callerFilePath = null) =>
            new LogBuilder(LogManager.GetLogger(string.IsNullOrEmpty(callerFilePath) ? "Plugin" : Path.GetFileNameWithoutExtension(callerFilePath)), level);

        public static LogBuilder Trace([CallerFilePath] string callerFilePath = null) => Level(LogLevel.Trace, callerFilePath);
        public static LogBuilder Debug([CallerFilePath] string callerFilePath = null) => Level(LogLevel.Debug, callerFilePath);
        public static LogBuilder Info([CallerFilePath] string callerFilePath = null) => Level(LogLevel.Info, callerFilePath);
        public static LogBuilder Warn([CallerFilePath] string callerFilePath = null) => Level(LogLevel.Warn, callerFilePath);
        public static LogBuilder Error([CallerFilePath] string callerFilePath = null) => Level(LogLevel.Error, callerFilePath);
        public static LogBuilder Fatal([CallerFilePath] string callerFilePath = null) => Level(LogLevel.Fatal, callerFilePath);
    }

    /// <summary>Collects one line for the log.</summary>
    public class LogBuilder
    {
        private readonly ILogger _logger;

        public LogBuilder(ILogger logger) : this(logger, LogLevel.Debug)
        {
        }

        public LogBuilder(ILogger logger, LogLevel logLevel)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            LogEventInfo = new LogEventInfo { Level = logLevel, LoggerName = logger.Name, TimeStamp = DateTime.Now };
        }

        public LogEventInfo LogEventInfo { get; }

        public LogBuilder Exception(Exception exception) => Change(e => e.Exception = exception);

        public LogBuilder Level(LogLevel logLevel) => Change(e => e.Level = logLevel);

        public LogBuilder LoggerName(string loggerName) => Change(e => e.LoggerName = loggerName);

        public LogBuilder Message(string message) => Change(e => e.Message = message);

        public LogBuilder Message(string format, object arg0) => Message(format, new[] { arg0 });

        public LogBuilder Message(string format, object arg0, object arg1) => Message(format, new[] { arg0, arg1 });

        public LogBuilder Message(string format, object arg0, object arg1, object arg2) => Message(format, new[] { arg0, arg1, arg2 });

        public LogBuilder Message(string format, object arg0, object arg1, object arg2, object arg3) => Message(format, new[] { arg0, arg1, arg2, arg3 });

        public LogBuilder Message(string format, params object[] args) => Change(e =>
        {
            e.Message = format;
            e.Parameters = args;
        });

        public LogBuilder Message(IFormatProvider provider, string format, params object[] args) => Change(e =>
        {
            e.FormatProvider = provider;
            e.Message = format;
            e.Parameters = args;
        });

        public LogBuilder Property(object name, object value) => Change(e => e.Properties[name] = value);

        public LogBuilder Properties(System.Collections.IDictionary properties) => Change(e =>
        {
            foreach (var key in properties.Keys)
                e.Properties[key] = properties[key];
        });

        public LogBuilder TimeStamp(DateTime timeStamp) => Change(e => e.TimeStamp = timeStamp);

#pragma warning disable CS0618 // The plugins pass both.
        public LogBuilder StackTrace(System.Diagnostics.StackTrace stackTrace, int userStackFrame) => Change(e => e.SetStackTrace(stackTrace, userStackFrame));
#pragma warning restore CS0618

        public void Write([CallerMemberName] string callerMemberName = null, [CallerFilePath] string callerFilePath = null, [CallerLineNumber] int callerLineNumber = 0)
        {
            if (_logger.IsEnabled(LogEventInfo.Level))
                _logger.Log(LogEventInfo);
        }

        public void WriteIf(Func<bool> condition, [CallerMemberName] string callerMemberName = null, [CallerFilePath] string callerFilePath = null, [CallerLineNumber] int callerLineNumber = 0)
        {
            if (condition == null || condition())
                Write();
        }

        public void WriteIf(bool condition, [CallerMemberName] string callerMemberName = null, [CallerFilePath] string callerFilePath = null, [CallerLineNumber] int callerLineNumber = 0)
        {
            if (condition)
                Write();
        }

        private LogBuilder Change(Action<LogEventInfo> change)
        {
            change(LogEventInfo);
            return this;
        }
    }
}
