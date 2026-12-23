using IgniteAPI.Machines;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.Setup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IgniteWebUI.Tests;

public sealed class SetupGuideTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-guide-").FullName;

    public void Dispose() => TestFolder.Delete(_folder);

    [Fact]
    public void Guide_OnlyShowsAfterItBegan()
    {
        var guide = Create();
        Assert.False(guide.IsUnfinished);
        guide.Skip();
        Assert.False(guide.IsUnfinished);

        guide.Begin();
        Assert.True(guide.IsUnfinished);
        Assert.True(guide.IsSuggested);
    }

    [Fact]
    public void SkippedGuide_CanStillBeFoundAfterARestart()
    {
        var guide = Create();
        guide.Begin();
        Assert.True(Create().IsSuggested);

        guide.Skip();
        var restarted = Create();
        Assert.True(restarted.IsUnfinished);
        Assert.False(restarted.IsSuggested);
    }

    [Theory]
    [InlineData("http://localhost:7076/", "x enroll http://localhost:7076 CODE")]
    [InlineData("https://panel.example/", "x enroll https://panel.example CODE")]
    [InlineData("http://192.168.1.20:7076/", "x enroll http://192.168.1.20:7076 CODE --allow-http")]
    public void Command_AllowsHttpOnlyWhereTheManagerNeedsIt(string website, string expected) =>
        Assert.Equal(expected, EnrollCommand.Create("x", website, "CODE"));

    [Fact]
    public void Addresses_FitThePlaceOfTheManager()
    {
        Assert.Equal("http://localhost:7076", EnrollCommand.OnThisComputer("http://192.168.1.20:7076/"));
        Assert.Equal("https://panel.example", EnrollCommand.OnThisComputer("https://panel.example/"));
        Assert.Equal("http://gamebox:7076", EnrollCommand.ForOtherComputers("http://localhost:7076/", "GAMEBOX", inContainer: false));
        Assert.Null(EnrollCommand.ForOtherComputers("http://localhost:7076/", "4f1c2d", inContainer: true));
        Assert.Equal("http://192.168.1.20:7076", EnrollCommand.ForOtherComputers("http://192.168.1.20:7076/", "4f1c2d", inContainer: true));
    }

    [Theory]
    [InlineData("http://192.168.1.20:7076", true)]
    [InlineData(" https://panel.example/ ", true)]
    [InlineData("", false)]
    [InlineData("panel.example", false)]
    [InlineData("ftp://panel.example", false)]
    [InlineData("http://panel.example/;calc", false)]
    [InlineData("http://panel.example/ & calc", false)]
    public void Address_IsOnlyUsedWhenItIsSafeInATerminal(string address, bool expected) => Assert.Equal(expected, EnrollCommand.IsAddress(address));

    private SetupGuide Create() => new(_folder,
        new InstanceManager(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<InstanceManager>.Instance),
        NullLogger<SetupGuide>.Instance);
}
