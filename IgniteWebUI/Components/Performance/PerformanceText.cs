using System.Globalization;
using IgniteAPI.Machines;

namespace IgniteWebUI.Components.Performance;

/// <summary>Turns measurements into text for people.</summary>
public static class PerformanceText
{
    public const double Gigabyte = 1L << 30;
    public const double Megabyte = 1L << 20;

    public static string Size(double bytes) => bytes switch
    {
        >= 1000 * Gigabyte => $"{(bytes / (1024 * Gigabyte)).ToString("0.0", CultureInfo.InvariantCulture)} TB",
        >= 100 * Gigabyte => $"{(bytes / Gigabyte).ToString("0", CultureInfo.InvariantCulture)} GB",
        >= Gigabyte => $"{(bytes / Gigabyte).ToString("0.0", CultureInfo.InvariantCulture)} GB",
        _ => $"{(bytes / Megabyte).ToString("0", CultureInfo.InvariantCulture)} MB"
    };

    /// <summary>For a part of something, which can be too small for a whole megabyte.</summary>
    public static string PartSize(double bytes) => bytes is > 0 and < Megabyte ? "under 1 MB" : Size(bytes);

    private const int MostWorlds = 8;

    /// <summary>A server's files by what they are for, largest first, with a part for each of its largest worlds.</summary>
    public static List<FolderSize> DiskParts(ServerDiskUse disk)
    {
        var worlds = disk.Folders.Where(f => f.Parts != null).SelectMany(f => f.Parts!).OrderByDescending(w => w.Bytes).ToList();
        return [.. disk.Folders.Where(f => f.Parts == null).Select(f => (Name: Purpose(f.Name), Bytes: f.Bytes))
            .Concat(worlds.Select((w, i) => (Name: i < MostWorlds ? $"World: {w.Name}" : "Smaller worlds", Bytes: w.Bytes)))
            .Append((Name: "Backups on this machine", Bytes: disk.Backups))
            .GroupBy(p => p.Name)
            .Select(g => new FolderSize { Name = g.Key, Bytes = g.Sum(p => p.Bytes) })
            .Where(p => p.Bytes > 0)
            .OrderByDescending(p => p.Bytes)];

        static string Purpose(string folder) => folder switch
        {
            "Plugins" or "PluginFiles" or "PluginData" => "Plugins and their data",
            // Backups here are copies of old settings. Those of worlds are kept outside the server's folder.
            "Config" or "Profiles" or "Backups" or "Other files" => "Settings and other files",
            _ => folder
        };
    }

    public static string Percent(double value) => value.ToString(value is > 0 and < 9.95 ? "0.0" : "0", CultureInfo.InvariantCulture) + "%";

    public static string Speed(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>A round number a little above the highest value, for the top of a graph.</summary>
    public static double RoundUp(double value)
    {
        if (value <= 0)
            return 1;
        var size = Math.Pow(10, Math.Floor(Math.Log10(value)));
        return new[] { 1, 2, 4, 5, 10 }.First(step => step * size >= value * 0.9999) * size;
    }

    public static double RoundUpBytes(double bytes)
    {
        var unit = bytes >= Gigabyte ? Gigabyte : Megabyte;
        return RoundUp(bytes / unit) * unit;
    }

    public static double RoundUpPercent(double percent) => Math.Min(100, RoundUp(Math.Max(percent, 4)));

    /// <summary>The average and the highest value of a graph, or nothing when it is empty.</summary>
    public static string Summary(
        List<PerformancePoint> history, Func<PerformancePoint, double?> value, Func<PerformancePoint, double?> highest, Func<double, string> format) =>
        history.Average(value) is { } average && history.Max(highest) is { } most ? $"average {format(average)}, highest {format(most)}" : "";

    /// <summary>The same share as a width for a style.</summary>
    public static string Width(double part, double whole) =>
        (whole > 0 ? Math.Clamp(100 * part / whole, 0, 100) : 0).ToString("0.##", CultureInfo.InvariantCulture) + "%";
}

/// <summary>One moment in a graph. <paramref name="Extreme"/> is the highest or lowest value around then.</summary>
public sealed record GraphPoint(DateTime TimeUtc, double? Value, double? Extreme = null);

public static class PerformanceGraphs
{
    public static List<GraphPoint> Graph(this PerformanceReport report, Func<PerformancePoint, double?> value, Func<PerformancePoint, double?>? extreme = null) =>
        [.. report.History.Select(p => new GraphPoint(p.TimeUtc, value(p), extreme?.Invoke(p)))];
}
