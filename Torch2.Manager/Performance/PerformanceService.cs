using System.Collections.Concurrent;
using System.Text.Json;
using Torch2.API.DTOs.Instances;
using Torch2.API.Machines;
using Torch2.Manager.Backups;
using Torch2.Manager.Configs;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Performance;

/// <summary>
/// Measures what this machine and each of its servers use, whatever game they run. It goes on while the website
/// can't be reached, because the history is kept here.
/// </summary>
public sealed class PerformanceService(
    ServerSupervisor supervisor, ServerStore store, BackupStore backups, ManagerConfig config, ILogger<PerformanceService> logger) : BackgroundService
{
    private const string Machine = "machine";

    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(10);

    // Reading the size of every file can keep a disk busy for a while.
    private static readonly TimeSpan DiskInterval = TimeSpan.FromHours(1);

    /// <summary>What the machine's servers share: these folders of the manager's data, and their names for people.</summary>
    private static readonly (string Folder, string Name)[] SharedFolders =
        [("Games", "Game files"), ("Mods", "Mods"), ("Plugins", "Plugins"), ("SteamCMD", "SteamCMD")];

    private readonly ConcurrentDictionary<string, PerformanceHistory> _histories = new();
    private readonly ConcurrentDictionary<string, ProcessUsage> _processes = new();
    private readonly ConcurrentDictionary<string, ServerDiskUse> _disks = new();
    private readonly ConcurrentDictionary<string, (DateTime Utc, double SimSpeed, long ManagedMemory)> _reported = new();
    private volatile List<FolderSize> _shared = [];
    private volatile MachineUsage? _machine;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        supervisor.EventRaised += OnEvent;
        try
        {
            await Task.WhenAll(
                RepeatAsync(SampleInterval, () => Sample(DateTime.UtcNow), ct),
                Task.Factory.StartNew(() => WatchDisk(ct), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        }
        finally
        {
            supervisor.EventRaised -= OnEvent;
        }
    }

    private async Task RepeatAsync(TimeSpan interval, Action work, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            do
                Try(work);
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void WatchDisk(CancellationToken ct)
    {
        // This thread is its own, and the servers go first.
        Thread.CurrentThread.Priority = ThreadPriority.Lowest;
        var next = DateTime.UtcNow;
        while (!ct.WaitHandle.WaitOne(TimeSpan.FromMinutes(1)))
        {
            var all = DateTime.UtcNow >= next;
            Try(() => MeasureDisk(all, ct));
            if (all)
                next = DateTime.UtcNow + DiskInterval;
        }
    }

    private void Try(Action work)
    {
        try
        {
            work();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't measure the performance");
        }
    }

    private void OnEvent(ServerEvent e)
    {
        if (e.Name != ServerEvents.Status)
            return;

        try
        {
            if (e.Payload.Deserialize<TorchInstanceBase>(MachineProtocol.JsonOptions) is { ServerStatus: Torch2.API.Models.ServerStatusEnum.Running } status)
                _reported[e.ServerId] = (DateTime.UtcNow, status.SimSpeed, status.ManagedMemory);
        }
        catch (JsonException)
        {
            // Another game's own idea of a status.
        }
    }

    internal void Sample(DateTime utc)
    {
        var earlier = _machine;
        var machine = _machine = MachineUsage.Read();
        var drive = Drive(config.FullDataDirectory);
        Add(Machine, new PerformancePoint
        {
            TimeUtc = utc,
            Cpu = machine?.CpuSince(earlier),
            Memory = machine?.UsedMemory,
            Disk = drive?.TotalSize - drive?.TotalFreeSpace
        });

        var servers = supervisor.Servers.ToList();
        var children = new Lazy<ILookup<int, int>>(ProcessUsage.Children);
        foreach (var server in servers)
        {
            var id = server.Definition.Id;
            var point = new PerformancePoint { TimeUtc = utc, Disk = _disks.GetValueOrDefault(id)?.Total };
            if (server.ProcessId is { } process)
            {
                (point.Cpu, point.Memory) = _processes.GetOrAdd(id, _ => new()).Measure(process, children.Value, machine?.Cores ?? Environment.ProcessorCount);
                if (Reported(server, utc) is { } reported)
                    point.SimSpeed = Math.Round(reported.SimSpeed, 2);
            }

            Add(id, point);
        }

        // Only servers that were deleted while this runs. One that couldn't be loaded may come back.
        foreach (var id in _histories.Keys.Where(id => id != Machine).Except(servers.Select(s => s.Definition.Id)).ToList())
        {
            _processes.TryRemove(id, out _);
            _disks.TryRemove(id, out _);
            _reported.TryRemove(id, out _);
            if (_histories.TryRemove(id, out var history))
                history.Delete();
        }
    }

    /// <summary>What the game said about itself, unless that is too old.</summary>
    private (DateTime Utc, double SimSpeed, long ManagedMemory)? Reported(ManagedServer server, DateTime utc) =>
        server.State == ServerState.Running && _reported.TryGetValue(server.Definition.Id, out var reported) && utc - reported.Utc < TimeSpan.FromMinutes(1)
            ? reported : null;

    internal void MeasureDisk(bool all, CancellationToken ct)
    {
        foreach (var id in supervisor.Servers.Select(s => s.Definition.Id).Where(id => all || !_disks.ContainsKey(id)).ToList())
        {
            var folders = FolderSizes.Parts(store.DataDirectory(id), ct, detailed: "Worlds");
            var backup = FolderSizes.Of(backups.Folder(id), ct);
            _disks[id] = new ServerDiskUse
            {
                MeasuredUtc = DateTime.UtcNow,
                Folders = folders,
                Backups = backup,
                Total = folders.Sum(f => f.Bytes) + backup
            };
        }

        if (all)
        {
            _shared = [.. SharedFolders
                .Select(s => new FolderSize { Name = s.Name, Bytes = FolderSizes.Of(Path.Combine(config.FullDataDirectory, s.Folder), ct) })
                .Where(s => s.Bytes > 0)];
        }
    }

    public PerformanceReport Report(string serverId, PerformanceRequest request)
    {
        if (serverId.Length > 0)
            supervisor.Get(serverId);

        var to = DateTime.UtcNow;
        var from = to - TimeSpan.FromMinutes(Math.Clamp(request.Minutes, 10, (int)PerformanceHistory.Longest.TotalMinutes));
        var drive = Drive(config.FullDataDirectory);
        var report = new PerformanceReport
        {
            FromUtc = from,
            ToUtc = to,
            Cores = _machine?.Cores ?? Environment.ProcessorCount,
            TotalMemory = _machine?.TotalMemory ?? 0,
            TotalDisk = drive?.TotalSize ?? 0,
            FreeDisk = drive?.AvailableFreeSpace ?? 0,
            Now = History(Machine).Latest ?? new(),
            Shared = _shared
        };

        foreach (var server in supervisor.Servers.OrderBy(s => s.Definition.Name, StringComparer.OrdinalIgnoreCase))
        {
            var id = server.Definition.Id;
            var history = History(id);
            var points = history.Read(from, to);
            if (id == serverId)
                report.History = points;
            report.Servers.Add(new ServerPerformance
            {
                ServerId = id,
                Name = server.Definition.Name,
                IsOn = server.ProcessId != null,
                Now = history.Latest ?? new(),
                Average = PerformanceHistory.Combine(points, from),
                ManagedMemory = Reported(server, to) is { ManagedMemory: > 0 } reported ? reported.ManagedMemory : null,
                Disk = _disks.GetValueOrDefault(id)
            });
        }

        if (serverId.Length == 0)
            report.History = History(Machine).Read(from, to);
        return report;
    }

    private void Add(string id, PerformancePoint point)
    {
        try
        {
            History(id).Add(point);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Shown until the next one, but not kept.
            logger.LogWarning("Couldn't save the performance of {Id}: {Reason}", id, ex.Message);
        }
    }

    private PerformanceHistory History(string id) =>
        _histories.GetOrAdd(id, _ => new PerformanceHistory(Path.Combine(config.FullDataDirectory, "Performance", id + ".jsonl")));

    /// <summary>The drive with the manager's data, or null for a network folder.</summary>
    internal static DriveInfo? Drive(string dataDirectory)
    {
        try
        {
            var drive = new DriveInfo(dataDirectory);
            return drive.IsReady ? drive : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
