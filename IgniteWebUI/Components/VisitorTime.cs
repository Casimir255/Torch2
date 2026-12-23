using System.Text.RegularExpressions;

namespace IgniteWebUI.Components;

/// <summary>
/// Shows times on the clock of whoever is looking. The browser says where it is with a cookie, which can only be read
/// while the page is first loaded. Until then this uses the clock of the website's computer.
/// </summary>
public sealed partial class VisitorTime
{
    public const string Cookie = "Torch2.TimeZone";

    private TimeZoneInfo _zone = TimeZoneInfo.Local;

    /// <param name="name">What the browser calls its time zone, such as "Europe/Berlin".</param>
    public void Use(string? name)
    {
        // Anybody can send any cookie, and on Linux the name is also the name of a file.
        if (name != null && ZoneName().IsMatch(name) && TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone))
            _zone = zone;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_+\-]+(/[A-Za-z0-9_+\-]+)*$")]
    private static partial Regex ZoneName();

    public DateTime Today => Local(DateTime.UtcNow).Date;

    /// <summary>Turns a time into the visitor's own. Times that don't say what they are count as UTC.</summary>
    public DateTime Local(DateTime time) => TimeZoneInfo.ConvertTimeFromUtc(
        time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc), _zone);

    public string Exact(DateTime time) => Local(time).ToString("yyyy-MM-dd HH:mm");

    /// <summary>How long ago something was, such as "5m ago", or the date when that was over a week ago.</summary>
    public string Ago(DateTime utc, DateTime now) => (now - utc) switch
    {
        { TotalDays: >= 7 } => Exact(utc),
        { TotalMinutes: < 1 } => "just now",
        var elapsed => $"{Display.Duration(elapsed)} ago"
    };

    public string Ago(DateTime utc) => Ago(utc, DateTime.UtcNow);
}
