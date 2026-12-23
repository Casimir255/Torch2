using IgniteWebUI.Configs;
using IgniteWebUI.Logging;
using NLog;
using Xunit;

namespace IgniteWebUI.Tests;

public sealed class LogFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-logs-").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void OldLogFiles_AreDeleted()
    {
        var old = CreateLog("webui", daysAgo: 8);
        var recent = CreateLog("webui", daysAgo: 6);
        var other = CreateLog("notes", daysAgo: 8);

        LogFiles.Configure(Path.Combine(AppContext.BaseDirectory, "nlog.config"), new LoggingConfig { LogDirectory = _folder, MaxLogAgeDays = 7 });
        LogManager.GetLogger("test").Info("hello");
        LogManager.Configuration = null; // Writes what is waiting and closes the files.

        Assert.Contains("hello", File.ReadAllText(Path.Combine(_folder, $"webui-{DateTime.Now:yyyy-MM-dd}.log")));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other));
    }

    private string CreateLog(string name, int daysAgo)
    {
        var day = DateTime.Now.AddDays(-daysAgo);
        var path = Path.Combine(_folder, $"{name}-{day:yyyy-MM-dd}.log");
        File.WriteAllText(path, "old");
        File.SetCreationTime(path, day);
        File.SetLastWriteTime(path, day);
        return path;
    }
}
