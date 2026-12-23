using System.Text.Json;
using IgniteAPI.Games;
using IgniteManager.Steam;

namespace IgniteManager.Tests;

public class SettingValuesTests
{
    private static readonly SettingField[] Fields =
    [
        new() { Key = "port", Label = "Port", Type = SettingType.Port, Required = true },
        new() { Key = "mode", Label = "Mode", Type = SettingType.Choice, Options = ["a", "b"] },
        new() { Key = "players", Label = "Players", Type = SettingType.Integer, Min = 1, Max = 64 },
        new() { Key = "on", Label = "On", Type = SettingType.Boolean }
    ];

    [Theory]
    [InlineData("""{}""", "Port is required.")]
    [InlineData("""{"port":70000}""", "Port must be at most 65535.")]
    [InlineData("""{"port":"x"}""", "Port must be a number.")]
    [InlineData("""{"port":1.5}""", "Port must be a whole number.")]
    [InlineData("""{"port":1,"mode":"c"}""", "Mode must be one of: a, b.")]
    [InlineData("""{"port":1,"players":0}""", "Players must be at least 1.")]
    [InlineData("""{"port":1,"on":"yes"}""", "On must be on or off.")]
    [InlineData("""{"port":1,"extra":1}""", "There is no setting called 'extra'.")]
    [InlineData("""{"port":1,"mode":"a","players":64,"on":true}""", "")]
    public void TryMerge_ChecksEveryValue(string json, string expected)
    {
        var changes = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        var ok = SettingValues.TryMerge(Fields, new Dictionary<string, JsonElement>(), changes, out _, out var error);
        Assert.Equal(expected, error);
        Assert.Equal(expected == "", ok);
    }

    [Fact]
    public void SteamArguments_KeepValuesSeparate()
    {
        var arguments = SteamCmd.BuildArguments(298740, "/games/with space", "beta & calc", "p w");
        Assert.Contains("/games/with space", arguments);
        Assert.Contains("beta & calc", arguments);
        Assert.Equal("p w", arguments[arguments.IndexOf("-betapassword") + 1]);
        Assert.True(arguments.IndexOf("+force_install_dir") < arguments.IndexOf("+login"));
    }
}
