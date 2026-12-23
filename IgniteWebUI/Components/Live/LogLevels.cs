namespace IgniteWebUI.Components.Live;

public enum LogSeverity { Debug, Info, Warning, Error }

/// <summary>Games name their log levels differently, so this brings them down to four.</summary>
public static class LogLevels
{
    public static LogSeverity Of(string? level) => level?.ToUpperInvariant() switch
    {
        "TRACE" or "DEBUG" => LogSeverity.Debug,
        "WARN" or "WARNING" => LogSeverity.Warning,
        "ERROR" or "FATAL" or "CRITICAL" => LogSeverity.Error,
        _ => LogSeverity.Info
    };
}
