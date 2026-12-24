using Torch2.API.Utils;
using Xunit;

namespace Torch2.API.Tests;

/// <summary>Setups from when Torch2 was called Ignite have to keep working.</summary>
public sealed class OldNamesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("torch2-old-names-").FullName;

    private string Old => Path.Combine(_folder, "IgniteWebUI.yml");
    private string New => Path.Combine(_folder, "website.yml");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("Hosts/SE1/IgniteSE1.exe", "Hosts/SE1/Torch2.SE1.exe")]
    [InlineData(@"C:\Ignite\IgniteSE1\ignitese1.exe", @"C:\Ignite\IgniteSE1\Torch2.SE1.exe")]
    [InlineData("Hosts/SE1/Torch2.SE1.exe", "Hosts/SE1/Torch2.SE1.exe")]
    [InlineData("Hosts/Mine.exe", "Hosts/Mine.exe")]
    [InlineData("", "")]
    public void ServerProgram_GetsItsNewName(string path, string expected) => Assert.Equal(expected, OldNames.ServerProgram(path));

    [Fact]
    public void Variable_CanHaveItsOldName()
    {
        Assert.Null(OldNames.GetVariable("TORCH2_OLD_NAMES_TEST"));
        Environment.SetEnvironmentVariable("IGNITE_OLD_NAMES_TEST", "old");
        Assert.Equal("old", OldNames.GetVariable("TORCH2_OLD_NAMES_TEST"));
        Environment.SetEnvironmentVariable("TORCH2_OLD_NAMES_TEST", "new");
        Assert.Equal("new", OldNames.GetVariable("TORCH2_OLD_NAMES_TEST"));
    }

    [Fact]
    public void WebsiteSettings_GetTheirNewName()
    {
        OldNames.TakeOverWebsiteSettings(_folder);
        Assert.Empty(Directory.GetFiles(_folder));

        File.WriteAllText(Old, "port: 1");
        OldNames.TakeOverWebsiteSettings(_folder);
        Assert.Equal("port: 1", File.ReadAllText(New));
        Assert.False(File.Exists(Old));
    }

    [Fact]
    public void WebsiteSettings_FromAnOldBackupWin()
    {
        File.WriteAllText(New, "port: 2");
        File.WriteAllText(Old, "port: 1");
        OldNames.TakeOverWebsiteSettings(_folder);
        Assert.Equal("port: 1", File.ReadAllText(New));
        Assert.Equal("port: 2", File.ReadAllText(New + ".old"));
        Assert.False(File.Exists(Old));
    }
}
