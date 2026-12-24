using Torch2.API.DTOs.Instances;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Models;
using Torch2.Manager.Backups;
using Torch2.Manager.Performance;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace Torch2.Manager.Tests;

public sealed class PerformanceTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _folder = Directory.CreateTempSubdirectory("torch2-performance-").FullName;

    private string FilePath => Path.Combine(_folder, "Performance", "one.jsonl");

    public void Dispose() => TestFolder.Delete(_folder);

    private static PerformancePoint Point(DateTime time, double? cpu, long? memory = null) => new() { TimeUtc = time, Cpu = cpu, Memory = memory };

    [Fact]
    public void History_SurvivesARestartAsAverages()
    {
        var history = new PerformanceHistory(FilePath);
        for (var i = 0; i <= 60; i++)
            history.Add(Point(Start.AddSeconds(10 * i), i % 2 == 0 ? 10 : 30, 1000 + i));

        var saved = new PerformanceHistory(FilePath).Read(Start, Start.AddHours(1));
        Assert.Equal(2, saved.Count);
        Assert.Equal(20, saved[0].Cpu);
        Assert.Equal(30, saved[0].CpuPeak);
        Assert.Equal(1029, saved[0].MemoryPeak);
    }

    [Fact]
    public void History_KeepsATimeTheServerWasOff()
    {
        var history = new PerformanceHistory(FilePath);
        history.Add(Point(Start, 10));
        history.Add(Point(Start.AddMinutes(10), null));
        history.Add(Point(Start.AddMinutes(20), 30));

        Assert.Equal([10d, null, 30d], history.Read(Start, Start.AddHours(1)).Select(p => p.Cpu));
    }

    [Fact]
    public void History_StopsGrowing()
    {
        var history = new PerformanceHistory(FilePath);
        for (var time = Start; time < Start.AddDays(45); time += TimeSpan.FromMinutes(5))
            history.Add(Point(time, 10));

        Assert.InRange(File.ReadLines(FilePath).Count(), 30 * 288, 31 * 288);
        var all = history.Read(Start, Start.AddDays(45));
        Assert.InRange(all[0].TimeUtc, Start.AddDays(14), Start.AddDays(15.1));
        Assert.True(history.Read(Start.AddDays(15), Start.AddDays(45)).Count <= 121);
    }

    [Fact]
    public void History_SkipsALineThatWasCutOff()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{\"timeUtc\":\"2026-01-01T00:00:00Z\",\"cpu\":5}\n{\"timeUtc\":\"2026-01-");
        Assert.Equal(5, Assert.Single(new PerformanceHistory(FilePath).Read(Start, Start.AddDays(1))).Cpu);
    }

    [Fact]
    public void Linux_IsReadFromItsOwnFiles()
    {
        string[] memory = ["MemTotal:       1000 kB", "MemFree:         100 kB", "MemAvailable:    400 kB"];
        var before = MachineUsage.ParseLinux(["cpu  100 0 100 700 100 0 0 0 50 0", "cpu0 1 2", "cpu1 1 2", "intr 5"], memory);
        var after = MachineUsage.ParseLinux(["cpu  130 0 120 740 110 0 0 0 70 0", "cpu0 1 2", "cpu1 1 2", "intr 5"], memory);

        Assert.Equal((2, 600 * 1024, 1000 * 1024), (after.Cores, after.UsedMemory, after.TotalMemory));
        Assert.Equal(50, after.CpuSince(before));
        Assert.Equal(12, ProcessUsage.ParseParent("77 (a (strange) name) S 12 77 77 0"));
    }

    [Fact]
    public void ThisMachine_CanBeMeasured()
    {
        var usage = MachineUsage.Read()!;
        Assert.InRange(usage.UsedMemory, 1, usage.TotalMemory);
        Assert.True(usage.TotalTime > usage.BusyTime);
        Assert.Contains(ProcessUsage.Children(), p => p.Contains(Environment.ProcessId));
    }

    [Fact]
    public void FolderSizes_DontFollowLinks()
    {
        var own = Path.Combine(_folder, "own");
        var elsewhere = Path.Combine(_folder, "elsewhere");
        Directory.CreateDirectory(Path.Combine(own, "Worlds", "A"));
        Directory.CreateDirectory(elsewhere);
        File.WriteAllBytes(Path.Combine(own, "Worlds", "A", "save"), new byte[300]);
        File.WriteAllBytes(Path.Combine(own, "settings"), new byte[20]);
        File.WriteAllBytes(Path.Combine(elsewhere, "mod"), new byte[5000]);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(own, "Mods"), elsewhere);
        }
        catch (IOException)
        {
            // Windows only lets administrators and developers do this.
        }

        Assert.Equal([("Worlds", 300L), ("Other files", 20L)], FolderSizes.Parts(own, default).Select(p => (p.Name, p.Bytes)));
        Assert.Equal(("A", 300L), FolderSizes.Parts(own, default, "Worlds")[0].Parts!.Select(p => (p.Name, p.Bytes)).Single());
        Assert.Equal(0, FolderSizes.Of(Path.Combine(_folder, "missing"), default));
    }

    [Fact]
    public async Task Service_MeasuresServersWhileTheyRunAndForgetsDeletedOnes()
    {
        await using var test = new TestEnvironment();
        test.CreateBackups();
        using var service = new PerformanceService(test.Supervisor, test.Store, test.BackupStore, test.Config, NullLogger<PerformanceService>.Instance);
        var on = await test.CreateAsync(name: "On", port: 1001);
        var off = await test.CreateAsync(name: "Off", port: 1002);
        File.WriteAllBytes(Path.Combine(test.Store.DataDirectory(on.Definition.Id), "save"), new byte[1234]);
        Directory.CreateDirectory(Path.Combine(test.Folder, "Games"));
        File.WriteAllBytes(Path.Combine(test.Folder, "Games", "game"), new byte[99]);
        await on.StartAsync(LaunchMode.Normal);
        await TestEnvironment.WaitForAsync(on, ServerState.Running);

        service.MeasureDisk(all: true, default);
        service.Sample(DateTime.UtcNow);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        service.Sample(DateTime.UtcNow);

        var report = service.Report(on.Definition.Id, new PerformanceRequest());
        Assert.Equal(["Off", "On"], report.Servers.Select(s => s.Name));
        var running = report.Servers[1];
        Assert.True(running.IsOn);
        Assert.InRange(running.Now.Cpu!.Value, 0, 100);
        Assert.True(running.Now.Memory > 1_000_000);
        Assert.InRange(running.Disk!.Total, 1234, 1300); // With the list of its plugins, which is a few bytes.
        Assert.NotEmpty(report.History);
        Assert.Null(report.Servers[0].Now.Memory);
        Assert.Equal(99, Assert.Single(report.Shared).Bytes);
        Assert.True(report.FreeDisk > 0 && report.TotalMemory > 0 && report.Now.Cpu != null);

        // Files that are written in the meantime don't come back for a deleted server.
        service.Sample(DateTime.UtcNow.AddMinutes(6));
        var file = Path.Combine(test.Folder, "Performance", off.Definition.Id + ".jsonl");
        Assert.True(File.Exists(file));
        await test.Supervisor.DeleteAsync(off.Definition.Id);
        service.Sample(DateTime.UtcNow.AddMinutes(12));
        Assert.False(File.Exists(file));
        Assert.Throws<GameOperationException>(() => service.Report(off.Definition.Id, new PerformanceRequest()));
    }

    [Fact]
    public async Task Service_KeepsWhatAGameReports()
    {
        await using var test = new TestEnvironment();
        test.CreateBackups();
        using var service = new PerformanceService(test.Supervisor, test.Store, test.BackupStore, test.Config, NullLogger<PerformanceService>.Instance);
        await service.StartAsync(default);
        var server = await test.CreateAsync();
        await server.StartAsync(LaunchMode.Normal);
        await TestEnvironment.WaitForAsync(server, ServerState.Running);

        // The service starts listening on its own thread.
        await TestEnvironment.WaitAsync(() =>
        {
            test.Supervisor.RaiseEvent(new ServerEvent
            {
                ServerId = server.Definition.Id,
                Name = ServerEvents.Status,
                Payload = JsonSerializer.SerializeToElement(new TorchInstanceBase { ServerStatus = ServerStatusEnum.Running, SimSpeed = 0.75f, ManagedMemory = 5000 }, MachineProtocol.JsonOptions)
            });
            service.Sample(DateTime.UtcNow);
            var measured = service.Report("", new PerformanceRequest()).Servers.Single();
            return measured.Now.SimSpeed == 0.75 && measured.ManagedMemory == 5000;
        }, "the game's numbers");
        await service.StopAsync(default);
    }
}
