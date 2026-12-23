using IgniteManager.Steam;

namespace IgniteManager.Tests;

public class SteamCmdTests
{
    [Theory]
    [InlineData("Success! App '298740' fully installed.", true)]
    [InlineData("Success! App '298740' already up to date.", true)]
    [InlineData("Success! App '740' fully installed.", false)]
    [InlineData("Error! App '298740' state is 0x202 after update job.", false)]
    public void IsSuccess_OnlyForTheRequestedApp(string line, bool expected) =>
        Assert.Equal(expected, SteamCmd.IsSuccess(line, 298740));
}
