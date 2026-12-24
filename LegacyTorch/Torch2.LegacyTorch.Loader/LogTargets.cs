using System.Linq;
using NLog;
using NLog.Targets;
using NLog.Targets.Wrappers;

namespace Torch2.LegacyTorch
{
    /// <summary>
    /// Some plugins look for Torch's log targets by their names, and don't start without them. These names lead to the
    /// server's own targets.
    /// </summary>
    internal static class LogTargets
    {
        public static void Add()
        {
            var config = LogManager.Configuration;
            if (config == null)
                return;

            // Torch's window showed what the website and the console show now.
            var shown = new[] { "webSocket", "ColoredConsole" }.Select(config.FindTargetByName).Where(t => t != null).ToArray();
            if (config.FindTargetByName("wpf") == null)
                config.AddTarget(new SplitGroupTarget(shown) { Name = "wpf" });
            if (config.FindTargetByName("console") == null && config.FindTargetByName("ColoredConsole") is { } console)
                config.AddTarget(new SplitGroupTarget(console) { Name = "console" });

            // Nexus expects a file in an asynchronous wrapper here.
            if (config.FindTargetByName("main") == null && Unwrap(config.FindTargetByName("file")) is FileTarget file)
                config.AddTarget(new AsyncTargetWrapper(file) { Name = "main" });
            LogManager.ReconfigExistingLoggers();
        }

        private static Target Unwrap(Target target) => target is WrapperTargetBase wrapper ? wrapper.WrappedTarget : target;
    }
}
