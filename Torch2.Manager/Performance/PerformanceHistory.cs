using System.Text.Json;
using System.Text.Json.Serialization;
using Torch2.API.Machines;

namespace Torch2.Manager.Performance;

/// <summary>
/// The measurements of one server or machine: every one of the last hour, and before that an average per five
/// minutes for 30 days. The averages are kept in a file, which stops growing after those 30 days.
/// </summary>
public sealed class PerformanceHistory
{
    public static readonly TimeSpan Longest = TimeSpan.FromDays(30);

    private static readonly TimeSpan Detailed = TimeSpan.FromMinutes(65);
    private static readonly TimeSpan Part = TimeSpan.FromMinutes(5);

    // A day of old lines is left in the file, so it isn't written again for every new one.
    private static readonly int MaxLines = (int)((Longest + TimeSpan.FromDays(1)) / Part);

    /// <summary>How many points a graph gets at most.</summary>
    private const int Points = 120;

    private static readonly JsonSerializerOptions Options =
        new(MachineProtocol.JsonOptions) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly Lock _sync = new();
    private readonly string _path;
    private readonly Queue<PerformancePoint> _detailed = new();
    private readonly Queue<PerformancePoint> _averages = new();
    private List<PerformancePoint> _part = [];
    private int _lines;

    public PerformanceHistory(string path)
    {
        _path = path;
        if (!File.Exists(path))
            return;

        foreach (var line in File.ReadLines(path))
        {
            _lines++;
            try
            {
                if (JsonSerializer.Deserialize<PerformancePoint>(line, Options) is { } point)
                    _averages.Enqueue(point);
            }
            catch (JsonException)
            {
                // A line that was cut off when the computer lost power.
            }
        }
    }

    public PerformancePoint? Latest
    {
        get { lock (_sync) return _detailed.LastOrDefault(); }
    }

    public void Add(PerformancePoint point)
    {
        lock (_sync)
        {
            _detailed.Enqueue(point);
            while (_detailed.Peek().TimeUtc < point.TimeUtc - Detailed)
                _detailed.Dequeue();

            List<PerformancePoint>? done = null;
            if (_part.Count > 0 && Floor(_part[0].TimeUtc, Part) != Floor(point.TimeUtc, Part))
            {
                done = _part;
                _part = [];
            }

            _part.Add(point);
            if (done != null)
                Save(Combine(done, Floor(done[0].TimeUtc, Part)));
        }
    }

    /// <summary>
    /// The measurements since then, combined into parts of equal length. Parts without any are left out, and those
    /// in which a server was off have no processor and memory use.
    /// </summary>
    public List<PerformancePoint> Read(DateTime fromUtc, DateTime toUtc)
    {
        List<PerformancePoint> all;
        lock (_sync)
        {
            var detailedFrom = _detailed.Count > 0 ? _detailed.Peek().TimeUtc : DateTime.MaxValue;
            all = [.. _averages.Where(p => p.TimeUtc < detailedFrom), .. _detailed];
        }

        var length = (toUtc - fromUtc) / Points;
        return [.. all.Where(p => p.TimeUtc >= fromUtc && p.TimeUtc <= toUtc)
            .GroupBy(p => Floor(p.TimeUtc, length))
            .OrderBy(g => g.Key)
            .Select(g => Combine([.. g], g.Key))];
    }

    public static PerformancePoint Combine(IReadOnlyCollection<PerformancePoint> points, DateTime timeUtc) => new()
    {
        TimeUtc = timeUtc,
        Cpu = Round(points.Average(p => p.Cpu)),
        CpuPeak = Round(points.Max(p => p.CpuPeak ?? p.Cpu)),
        Memory = (long?)points.Average(p => p.Memory),
        MemoryPeak = points.Max(p => p.MemoryPeak ?? p.Memory),
        Disk = points.LastOrDefault(p => p.Disk != null)?.Disk,
        SimSpeed = Round(points.Average(p => p.SimSpeed)),
        SimSpeedLow = Round(points.Min(p => p.SimSpeedLow ?? p.SimSpeed))
    };

    public void Delete()
    {
        lock (_sync)
            File.Delete(_path);
    }

    private void Save(PerformancePoint average)
    {
        _averages.Enqueue(average);
        while (_averages.Peek().TimeUtc < average.TimeUtc - Longest)
            _averages.Dequeue();

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (_lines < MaxLines)
        {
            File.AppendAllLines(_path, [JsonSerializer.Serialize(average, Options)]);
            _lines++;
            return;
        }

        var temporary = _path + ".new";
        File.WriteAllLines(temporary, _averages.Select(p => JsonSerializer.Serialize(p, Options)));
        File.Move(temporary, _path, overwrite: true);
        _lines = _averages.Count;
    }

    private static DateTime Floor(DateTime time, TimeSpan length) => new(time.Ticks - time.Ticks % length.Ticks, DateTimeKind.Utc);

    private static double? Round(double? value) => value is { } number ? Math.Round(number, 2) : null;
}
