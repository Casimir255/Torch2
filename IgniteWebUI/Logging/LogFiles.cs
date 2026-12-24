using IgniteWebUI.Configs;
using NLog;
using NLog.Targets;
using NLog.Targets.Wrappers;

namespace IgniteWebUI.Logging
{
    /// <summary>Sets up logging from nlog.config and the website's own settings.</summary>
    public static class LogFiles
    {
        public static void Configure(string nlogConfigPath, LoggingConfig settings)
        {
            LogManager.Setup()
                .SetupExtensions(extensions => extensions.RegisterTarget<LogViewerTarget>("LogViewer"))
                .LoadConfigurationFromFile(nlogConfigPath, optional: false);
            LogManager.Configuration!.Variables["logDirectory"] = settings.LogDirectory;
            foreach (var target in LogManager.Configuration.AllTargets.Select(t => t is WrapperTargetBase wrapper ? wrapper.WrappedTarget : t).OfType<FileTarget>())
                target.MaxArchiveDays = settings.MaxLogAgeDays;
            LogManager.ReconfigExistingLoggers();

            var level = settings.LogLevel;
            LogManager.GlobalThreshold = NLog.LogLevel.FromString(level.Equals("Critical", StringComparison.OrdinalIgnoreCase) ? "Fatal" : level);
        }
    }
}
