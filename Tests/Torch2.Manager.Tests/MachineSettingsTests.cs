using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Manager.Configs;
using Torch2.Manager.Servers;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Torch2.Manager.Tests;

public sealed class MachineSettingsTests : IDisposable
{
    private const long Gigabyte = 1L << 30;

    private readonly string _folder = Directory.CreateTempSubdirectory("torch2-machine-").FullName;
    private readonly ServerOptions _servers = new();
    private readonly HostOptions _host = new();
    private readonly ManagerConfig _config;
    private readonly MachineSettingsService _service;

    private string File => Path.Combine(_folder, "manager.yml");

    public MachineSettingsTests()
    {
        _config = ManagerConfig.LoadYaml(File);
        _config.DataDirectory = _folder;
        _service = new MachineSettingsService(_config, _servers, Options.Create(_host), NullLogger<MachineSettingsService>.Instance);
    }

    public void Dispose()
    {
        _service.Dispose();
        TestFolder.Delete(_folder);
    }

    [Fact]
    public void Save_IsUsedAtOnce_AndKeepsTheRestOfTheFile()
    {
        // Changed by hand while the manager runs.
        var edited = ManagerConfig.LoadYaml(File);
        edited.SE1HostPath = "Elsewhere/Torch2.SE1.exe";
        edited.Save();

        _service.Save(new MachineSettings { Name = " Box ", KeepServersRunning = true, StopTimeoutSeconds = 600, LowDiskGigabytes = 25 });

        Assert.Equal(TimeSpan.FromMinutes(10), _servers.StopTimeout);
        Assert.True(_host.ShutdownTimeout > _servers.StopTimeout);
        Assert.False(_config.StopServersOnExit);
        Assert.Equal("Box", _service.Report.MachineName);

        var saved = ManagerConfig.LoadYaml(File);
        Assert.Equal(("Box", false, 600, 25), (saved.MachineName, saved.StopServersOnExit, saved.StopTimeoutSeconds, saved.LowDiskGigabytes));
        Assert.Equal("Elsewhere/Torch2.SE1.exe", saved.SE1HostPath);
    }

    [Fact]
    public void OldServerProgram_GetsItsNewName()
    {
        System.IO.File.WriteAllText(File, "sE1HostPath: Hosts/SE1/IgniteSE1.exe\n");
        Assert.Equal("Hosts/SE1/Torch2.SE1.exe", ManagerConfig.LoadYaml(File).SE1HostPath);
    }

    [Fact]
    public void NoLimit_AlsoLetsTheManagerWait()
    {
        _service.Save(new MachineSettings { StopTimeoutSeconds = 0 });
        Assert.Equal(Timeout.InfiniteTimeSpan, _servers.StopTimeout);
        Assert.Equal(Timeout.InfiniteTimeSpan, _host.ShutdownTimeout);
        Assert.Equal(Timeout.InfiniteTimeSpan, ManagerConfig.LoadYaml(File).StopTimeout);
    }

    [Theory]
    [InlineData("Box", 5, 10)]
    [InlineData("Box", 4000, 10)]
    [InlineData("Box", 120, -1)]
    [InlineData("Two\nlines", 120, 10)]
    public void Save_RefusesWrongValues(string name, int seconds, int gigabytes)
    {
        var before = System.IO.File.ReadAllText(File);
        Assert.Throws<GameOperationException>(() =>
            _service.Save(new MachineSettings { Name = name, StopTimeoutSeconds = seconds, LowDiskGigabytes = gigabytes }));
        Assert.Equal(before, System.IO.File.ReadAllText(File));
    }

    [Fact]
    public void Save_ThatCantBeWritten_ChangesNothing()
    {
        System.IO.File.WriteAllText(File, "machineName: [broken");
        Assert.Throws<GameOperationException>(() => _service.Save(new MachineSettings { Name = "Box" }));
        Assert.Equal("", _config.MachineName);
        Assert.Equal("machineName: [broken", System.IO.File.ReadAllText(File));
    }

    [Fact]
    public void LowDisk_IsReportedWithoutComingAndGoing()
    {
        var changes = 0;
        _service.Changed += () => changes++;

        _service.Update(11 * Gigabyte);
        Assert.Null(_service.Report.LowDiskFree);
        _service.Update(9 * Gigabyte);
        Assert.Equal(9 * Gigabyte, _service.Report.LowDiskFree);
        _service.Update(9 * Gigabyte + 1000);
        Assert.Equal(1, changes);

        _service.Update(10 * Gigabyte + 1000); // Barely enough again.
        Assert.NotNull(_service.Report.LowDiskFree);
        _service.Update(null); // The drive can't be read.
        Assert.Null(_service.Report.LowDiskFree);

        _config.LowDiskGigabytes = 0;
        _service.Update(1);
        Assert.Null(_service.Report.LowDiskFree);
    }
}
