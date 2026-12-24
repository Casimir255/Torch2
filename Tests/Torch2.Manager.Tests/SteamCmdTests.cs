using Torch2.API.Steam;

namespace Torch2.Manager.Tests;

public class SteamCmdTests
{
    [Theory]
    [InlineData("Success! App '298740' fully installed.", true)]
    [InlineData("Success! App '298740' already up to date.", true)]
    [InlineData("Success! App '740' fully installed.", false)]
    [InlineData("Error! App '298740' state is 0x202 after update job.", false)]
    public void IsSuccess_OnlyForTheRequestedApp(string line, bool expected) =>
        Assert.Equal(expected, SteamCmd.IsSuccess(line, 298740));

    [Theory]
    [InlineData("Update state (0x61) downloading, progress: 42.05 (123 / 456)", "Downloading game files, 42.05%")]
    [InlineData("Update state (0x81) verifying update, progress: 2.57 (228 / 888)", "Checking game files, 2.57%")]
    [InlineData("Update state (0x101) committing, progress: 14.09 (125 / 888)", "Installing game files, 14.09%")]
    [InlineData("Loading Steam API...", null)]
    public void DescribeProgress_OnlyForProgressLines(string line, string? expected) =>
        Assert.Equal(expected, SteamCmd.DescribeProgress(line));

    [Theory]
    [InlineData("[2026-12-23 01:54:13]  Update state (0x61) downloading", "Update state (0x61) downloading")]
    [InlineData("[  0%] Checking for available updates...", "[  0%] Checking for available updates...")]
    public void WithoutTime_OnlyRemovesTheTime(string line, string expected) =>
        Assert.Equal(expected, SteamCmd.WithoutTime(line));

    [Fact]
    public void BuildItemArguments_GoesOnAfterAnItemThatFails() =>
        Assert.Equal(
            "+@ShutdownOnFailedCommand 0 +@NoPromptForPassword 1 +force_install_dir X +login anonymous "
            + "+workshop_download_item 244850 1 +workshop_download_item 244850 2 +quit",
            string.Join(' ', SteamCmd.BuildItemArguments(244850, [1, 2], "X")));

    [Theory]
    [InlineData("+quit", "\"+quit\"")]
    [InlineData("C:\\My Games\\", "\"C:\\My Games\\\\\"")]
    [InlineData("a\"b & c", "\"a\\\"b & c\"")]
    public void Arguments_KeepTheirText(string argument, string expected) => Assert.Equal(expected, SteamCmd.Quote(argument));

    [Fact]
    public void LogFollower_ReturnsOnlyNewWholeLines()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "old\r\n");
            var log = new LogFollower(path);
            Assert.Empty(log.ReadNew());

            File.AppendAllText(path, "one\r\ntw");
            Assert.Equal(["one"], log.ReadNew());
            File.AppendAllText(path, "o\r\nthree");
            Assert.Equal(["two"], log.ReadNew());
            Assert.Equal(["three"], log.ReadNew(includeUnfinished: true));

            File.WriteAllText(path, "new\r\n");
            Assert.Equal(["new"], log.ReadNew());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
