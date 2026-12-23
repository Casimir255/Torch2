using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteManager.Configs;
using IgniteManager.Performance;
using IgniteManager.Servers;
using Microsoft.Extensions.Options;

namespace IgniteManager;

/// <summary>The settings of this machine that the website can change, and the watch on its free disk space.</summary>
public sealed class MachineSettingsService(
    ManagerConfig config, ServerOptions servers, IOptions<HostOptions> host, ILogger<MachineSettingsService> logger) : BackgroundService
{
    public const int ShortestStop = 30;
    public const int LongestStop = 3600;

    private const long Gigabyte = 1L << 30;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private readonly Lock _sync = new();
    private MachineReport _report = new() { MachineName = config.DisplayName };

    /// <summary>What the website should know about the machine right now.</summary>
    public MachineReport Report
    {
        get { lock (_sync) return _report; }
    }

    /// <summary>Raised when <see cref="Report"/> changed.</summary>
    public event Action? Changed;

    public override Task StartAsync(CancellationToken ct)
    {
        // Before the website is told about this machine for the first time.
        CheckDisk();
        return base.StartAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                CheckDisk();
        }
        catch (OperationCanceledException)
        {
        }
    }

    public MachineSettings Get() => new()
    {
        Name = config.MachineName,
        ComputerName = Environment.MachineName,
        IsNameFixed = ManagerConfig.IsNameFixed,
        KeepServersRunning = !config.StopServersOnExit,
        StopTimeoutSeconds = config.StopTimeoutSeconds,
        LowDiskGigabytes = config.LowDiskGigabytes
    };

    /// <summary>Saves the settings and uses them at once.</summary>
    public void Save(MachineSettings settings)
    {
        var name = (settings.Name ?? "").Trim();
        if (name.Length > 100 || name.Any(char.IsControl))
            throw new GameOperationException("The name can have up to 100 characters, on one line.");
        if (settings.StopTimeoutSeconds is < ShortestStop or > LongestStop)
            throw new GameOperationException("The time to shut down has to be between 30 seconds and 1 hour.");
        if (settings.LowDiskGigabytes is < 0 or > 100_000)
            throw new GameOperationException("The free disk space to warn at has to be between 0 and 100,000 GB.");

        void Apply(ManagerConfig target)
        {
            if (!ManagerConfig.IsNameFixed)
                target.MachineName = name;
            target.StopServersOnExit = !settings.KeepServersRunning;
            target.StopTimeoutSeconds = settings.StopTimeoutSeconds;
            target.LowDiskGigabytes = settings.LowDiskGigabytes;
        }

        lock (_sync)
        {
            try
            {
                // Read again, so changes made to the file while the manager runs aren't lost.
                var file = ManagerConfig.LoadYaml(config.filePath!);
                Apply(file);
                file.Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or YamlDotNet.Core.YamlException)
            {
                logger.LogError(ex, "Couldn't save the settings");
                throw new GameOperationException($"The manager's settings file couldn't be changed: {ex.Message}");
            }

            Apply(config);
            UseStopTimeout(servers, host.Value, config);
        }

        logger.LogInformation("The machine's settings were changed on the website");
        CheckDisk();
    }

    /// <summary>The manager itself has to wait longer than its servers get.</summary>
    internal static void UseStopTimeout(ServerOptions servers, HostOptions host, ManagerConfig config)
    {
        servers.StopTimeout = TimeSpan.FromSeconds(config.StopTimeoutSeconds);
        host.ShutdownTimeout = servers.StopTimeout + TimeSpan.FromSeconds(30);
    }

    private void CheckDisk()
    {
        long? free = null;
        try
        {
            free = PerformanceService.Drive(config.FullDataDirectory)?.AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Couldn't read the free disk space");
        }

        Update(free);
    }

    internal void Update(long? free)
    {
        lock (_sync)
        {
            var before = _report.LowDiskFree;
            var limit = config.LowDiskGigabytes * Gigabyte;

            // Once low, it takes a little more space to be fine again. Otherwise the warning would come and go.
            var isLow = limit > 0 && free < (before == null ? limit : limit + limit / 10);
            var report = new MachineReport { MachineName = config.DisplayName, LowDiskFree = isLow ? free : null };
            if (isLow && before is { } last && Math.Abs(last - free!.Value) < Gigabyte / 10)
                report.LowDiskFree = last; // Not worth telling.
            if (report.MachineName == _report.MachineName && report.LowDiskFree == before)
                return;

            _report = report;
            if (isLow && before == null)
                logger.LogWarning("Only {Free:0.0} GB is free on the drive with the servers", (double)free!.Value / Gigabyte);
        }

        Changed?.Invoke();
    }
}
