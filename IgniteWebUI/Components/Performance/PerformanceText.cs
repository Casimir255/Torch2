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
