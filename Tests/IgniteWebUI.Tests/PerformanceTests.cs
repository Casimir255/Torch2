using Microsoft.Extensions.DependencyInjection;
using IgniteWebUI.Components;
using Bunit;
using IgniteAPI.Machines;
using IgniteWebUI.Components.Performance;
using Xunit;

namespace IgniteWebUI.Tests;

public sealed class PerformanceTests : IAsyncLifetime
{
    private static readonly DateTime Start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly BunitContext _browser = new();

    public PerformanceTests() => _browser.Services.AddScoped<VisitorTime>();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;
    public ValueTask DisposeAsync() => _browser.DisposeAsync();

    private IRenderedComponent<HistoryGraph> Graph(TimeSpan length, params GraphPoint[] points) => _browser.Render<HistoryGraph>(p => p
        .Add(g => g.Title, "Processor").Add(g => g.Points, [.. points]).Add(g => g.FromUtc, Start).Add(g => g.ToUtc, Start + length)
        .Add(g => g.Format, PerformanceText.Percent).Add(g => g.Top, 100).Add(g => g.Empty, "Off all the time."));

    [Fact]
    public void Graph_LeavesAGapWhereTheServerWasOff()
    {
        var graph = Graph(TimeSpan.FromHours(1),
            new(Start, 10), new(Start.AddMinutes(1), 20, 50), new(Start.AddMinutes(2), null), new(Start.AddMinutes(3), 30), new(Start.AddMinutes(4), 30));

        Assert.Equal(2, graph.FindAll("path.value").Count);
        Assert.Single(graph.FindAll("path.extremes"));
        Assert.Equal(4, graph.FindAll(".graph-moment").Count);
        Assert.Contains("highest 50%", graph.Markup);
    }

    [Fact]
    public void Graph_LeavesAGapWhereTheManagerWasOff()
    {
        Assert.Single(Graph(TimeSpan.FromHours(1), new(Start, 10), new(Start.AddMinutes(10), 20)).FindAll("path.value"));
        Assert.Equal(2, Graph(TimeSpan.FromHours(1), new(Start, 10), new(Start.AddMinutes(30), 20)).FindAll("path.value").Count);
        Assert.Single(Graph(TimeSpan.FromDays(30), new(Start, 10), new(Start.AddHours(12), 20)).FindAll("path.value"));
    }

    [Fact]
    public void Graph_SaysWhyItIsEmpty() =>
        Assert.Contains("Off all the time.", Graph(TimeSpan.FromHours(1), new GraphPoint(Start, null)).Markup);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3.1, 4)]
    [InlineData(4, 4)]
    [InlineData(43, 50)]
    [InlineData(0.6, 1)]
    public void Top_IsARoundNumber(double value, double top) => Assert.Equal(top, PerformanceText.RoundUp(value), 6);

    [Fact]
    public void Sizes_AreReadable()
    {
        Assert.Equal("512 MB", PerformanceText.Size(512 * PerformanceText.Megabyte));
        Assert.Equal("4.5 GB", PerformanceText.Size(4.5 * PerformanceText.Gigabyte));
        Assert.Equal("1.8 TB", PerformanceText.Size(1843 * PerformanceText.Gigabyte));
    }

    [Fact]
    public void DiskParts_AreNamedByWhatTheyAreFor()
    {
        var worlds = Enumerable.Range(1, 10).Select(i => new FolderSize { Name = $"W{i}", Bytes = 100 * i }).ToList();
        var disk = new ServerDiskUse
        {
            Folders =
            [
                new() { Name = "Worlds", Bytes = 5500, Parts = worlds },
                new() { Name = "Plugins", Bytes = 10 }, new() { Name = "PluginData", Bytes = 5 },
                new() { Name = "Config", Bytes = 3 }, new() { Name = "Other files", Bytes = 4 }, new() { Name = "Logs", Bytes = 50 }
            ],
            Backups = 2000,
            Total = 7572
        };

        var parts = PerformanceText.DiskParts(disk);
        Assert.Equal(disk.Total, parts.Sum(p => p.Bytes));
        Assert.Equal(["Backups on this machine", "World: W10"], parts.Take(2).Select(p => p.Name));
        Assert.Equal(300, parts.Single(p => p.Name == "Smaller worlds").Bytes);
        Assert.Equal(15, parts.Single(p => p.Name == "Plugins and their data").Bytes);
        Assert.Equal(7, parts.Single(p => p.Name == "Settings and other files").Bytes);
        Assert.Equal("under 1 MB", PerformanceText.PartSize(15));
    }

    [Fact]
    public void Memory_IsSplitOnlyWhenTheGameReportsIt()
    {
        var server = new ServerPerformance { Now = new() { Memory = 300 << 20 }, ManagedMemory = 100 << 20 };
        var split = _browser.Render<MemoryBreakdown>(p => p.Add(m => m.Server, server));
        Assert.Equal(["100 MB", "200 MB"], split.FindAll(".use-row strong").Select(e => e.TextContent));

        server.ManagedMemory = null;
        Assert.Empty(_browser.Render<MemoryBreakdown>(p => p.Add(m => m.Server, server)).FindAll(".use-row"));
    }
}
