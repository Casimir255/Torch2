using Torch2.API.DTOs.Instances;
using Torch2.API.Models;
using Xunit;

namespace Torch2.API.Tests;

/// <summary>
/// Tests for <see cref="ConfiguredInstance"/> and <see cref="TorchInstanceBase"/>.
/// </summary>
public class InstanceDtoTests
{
    private readonly ITestOutputHelper _output;

    public InstanceDtoTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Verifies that GetShortId returns the last 6 characters of the InstanceID in upper case.
    /// </summary>
    [Fact]
    public void GetShortId_ReturnsLast6Chars_UpperCase()
    {
        var instance = new ConfiguredInstance { InstanceID = "a1b2c3d4-e5f6-7890-abcd-ef1234567890" };
        var shortId = instance.GetShortId();

        _output.WriteLine($"InstanceID: {instance.InstanceID} → ShortId: {shortId}");

        Assert.Equal("567890", shortId);
        Assert.Equal(6, shortId.Length);
    }

    /// <summary>
    /// Verifies that GetShortId returns the full ID when it's 6 or fewer characters.
    /// </summary>
    [Fact]
    public void GetShortId_ShortId_ReturnsAsIs()
    {
        var instance = new ConfiguredInstance { InstanceID = "abc" };
        var shortId = instance.GetShortId();

        _output.WriteLine($"InstanceID: \"{instance.InstanceID}\" → ShortId: \"{shortId}\"");

        Assert.Equal("abc", shortId);
    }

    /// <summary>
    /// Verifies that GetShortId returns empty for null or empty InstanceID.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GetShortId_NullOrEmpty_ReturnsEmpty(string? id)
    {
        var instance = new ConfiguredInstance { InstanceID = id! };
        var shortId = instance.GetShortId();

        _output.WriteLine($"InstanceID: \"{id ?? "(null)"}\" → ShortId: \"{shortId}\"");

        Assert.Equal(string.Empty, shortId);
    }

    /// <summary>
    /// Verifies that GetFormattedGameUptime formats correctly with zero-padded segments.
    /// </summary>
    [Fact]
    public void GetFormattedGameUptime_FormatsCorrectly()
    {
        var instance = new TorchInstanceBase
        {
            GameUpTime = new TimeSpan(1, 2, 30, 5)
        };

        var formatted = instance.GetFormattedGameUptime();

        _output.WriteLine($"GameUpTime: {instance.GameUpTime} → Formatted: {formatted}");

        Assert.Equal("01:02:30:05", formatted);
    }

    /// <summary>
    /// Verifies that negative uptime is clamped to zero in the formatted output.
    /// </summary>
    [Fact]
    public void GetFormattedGameUptime_NegativeUptime_ClampsToZero()
    {
        var instance = new TorchInstanceBase
        {
            GameUpTime = TimeSpan.FromSeconds(-30)
        };

        var formatted = instance.GetFormattedGameUptime();

        _output.WriteLine($"Negative GameUpTime → Formatted: {formatted}");

        Assert.Equal("00:00:00:00", formatted);
    }
}
