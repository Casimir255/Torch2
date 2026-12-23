using IgniteAPI.Models;
using IgniteWebUI.Components;
using IgniteWebUI.Services.InstanceServices;
using Xunit;

namespace IgniteWebUI.Tests;

public sealed class DisplayTests
{
    [Theory]
    [InlineData(20, "under 1m")]
    [InlineData(5 * 60, "5m")]
    [InlineData(3 * 3600 + 7 * 60, "3h 7m")]
    [InlineData(53 * 3600, "2d 5h")]
    public void Duration_UsesTheTwoLargestUnits(int seconds, string expected) =>
        Assert.Equal(expected, Display.Duration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Ago_BecomesADateAfterAWeek()
    {
        var now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        var time = new VisitorTime();
        Assert.Equal("just now", time.Ago(now.AddSeconds(5), now));
        Assert.Equal("5m ago", time.Ago(now.AddMinutes(-5), now));
        Assert.Equal(time.Exact(now.AddDays(-8)), time.Ago(now.AddDays(-8), now));
    }

    [Theory]
    [InlineData(ServerStatusEnum.Stopped, true, false, false)]
    [InlineData(ServerStatusEnum.Running, false, true, true)]
    [InlineData(ServerStatusEnum.Idle, true, false, true)]
    [InlineData(ServerStatusEnum.Offline, false, false, false)]
    [InlineData(ServerStatusEnum.Stopping, false, false, false)]
    public void Buttons_FollowTheState(ServerStatusEnum status, bool start, bool restart, bool stop)
    {
        Assert.Equal(start, ServerControl.CanStart(status));
        Assert.Equal(restart, ServerControl.CanRestart(status));
        Assert.Equal(stop, ServerControl.CanStop(status));
    }
}
