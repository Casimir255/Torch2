using Torch2.API.DTOs.Logs;
using Torch2.API.Machines;
using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Torch2.API.Tests;

public sealed class LogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("torch2-logfiles-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static LogLine Line(string logger, string message = "", string level = "Info") => new() { LoggerName = logger, Level = level, Message = message };

    [Theory]
    [InlineData("Keen", LogSources.Keen)]
    [InlineData("Torch2.SE1.Services.GameService", LogSources.Torch2)]
    [InlineData("Torch2.Utils.Plugins.PluginHost", LogSources.Torch2)]
    [InlineData("Install", LogSources.Torch2)]
    [InlineData("Torch", LogSources.Torch)]
    [InlineData("Torch.Managers.PluginManager", LogSources.Torch)]
    [InlineData("InstanceManager", LogSources.Torch)]
    [InlineData("PlanetsLive.PlanetsLivePlugin", LogSources.Plugins)]
    [InlineData("Welcome", LogSources.Plugins)]
    [InlineData("KeenHelper", LogSources.Plugins)]
    [InlineData("Console", LogSources.Console)]
    [InlineData("Torch2.Web.Program", LogSources.Website)]
    [InlineData("Torch2.WebThing", LogSources.Torch2)]
    [InlineData("Torch2.LegacyTorch.TorchLoader", LogSources.Torch)]
    [InlineData("IgniteSE1.Services.GameService", LogSources.Torch2)]
    public void Source_ComesFromTheLogger(string logger, string source)
    {
        Assert.Equal(source, LogSources.Of(Line(logger)));
        Assert.Equal(source, LogSources.Of(new LogLine { InstanceName = logger }));
    }

    [Fact]
    public void History_KeepsRareLinesWhenTheGameLogsALot()
    {
        var history = new LogHistory(3);
        history.Add(Line("Torch2.SE1.X", "started"));
        history.Add(Line("Keen", "loaded"));
        for (var i = 0; i < 10; i++)
            history.Add(Line("Keen", $"detail {i}", "Debug"));
        history.Add(Line("Keen", "saved"));

        Assert.Equal(["started", "loaded", "detail 7", "detail 8", "detail 9", "saved"], history.ToArray().Select(l => l.Message));
    }

    [Fact]
    public void Folder_GivesWholeFilesInParts()
    {
        var path = Path.Combine(_folder, "Keen-2026-01-01.log");
        var content = string.Concat(Enumerable.Range(0, 200_000).Select(i => $"line {i}\n"));

        // Still open for writing, like the log of a running server.
        using var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        writer.Write(Encoding.UTF8.GetBytes(content));
        writer.Flush();

        var copy = new MemoryStream();
        while (LogFolder.Read(_folder, "Keen-2026-01-01.log", copy.Length) is { Data.Length: > 0 } part)
        {
            Assert.True(part.Data.Length <= FilePart.MaxSize);
            Assert.Equal(content.Length, part.Size);
            copy.Write(part.Data);
        }

        Assert.Equal(content, Encoding.UTF8.GetString(copy.ToArray()));
        Assert.Equal(content.Length, Assert.Single(LogFolder.List(_folder)).Size);
    }

    [Fact]
    public void Folder_OnlyGivesItsOwnLogFiles()
    {
        var logs = Directory.CreateDirectory(Path.Combine(_folder, "Logs")).FullName;
        File.WriteAllText(Path.Combine(_folder, "secret.log"), "secret");
        File.WriteAllText(Path.Combine(logs, "settings.yml"), "secret");

        Assert.Empty(LogFolder.List(logs));
        foreach (var name in new[] { "../secret.log", "..\\secret.log", Path.Combine(_folder, "secret.log"), "settings.yml", "", "*.log" })
            Assert.Null(LogFolder.Read(logs, name, 0));
        Assert.Empty(LogFolder.List(Path.Combine(_folder, "missing")));
        Assert.NotNull(LogFolder.Read(_folder, "secret.log", 0));
        Assert.Null(LogFolder.Read(_folder, "secret.log", -1));
    }
}
