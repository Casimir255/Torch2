using System.IO.Compression;
using Torch2.API.Games;
using Torch2.API.Plugins;
using Xunit;

namespace Torch2.LegacyTorch.Tests;

public sealed class TorchPluginFormatTests
{
    private const string Guid = "cbfdd6ab-4cda-4544-a201-f73efa3d46c0";

    static TorchPluginFormatTests() => PluginFormats.Add(new TorchPluginFormat());

    [Theory]
    [InlineData("v1.7.7", "1.7.7")]
    [InlineData("v3.03.26", "3.03.26")]
    [InlineData("1.2.3.4-5-gabc123", "1.2.3.4")]
    [InlineData("7", "7.0")]
    [InlineData("beta", "0.0")]
    public void Manifest_BecomesATorch2Plugin(string version, string expected)
    {
        var plugin = Read($"<Name>Essentials</Name><Guid>{Guid.ToUpperInvariant()}</Guid><Version>{version}</Version>");
        Assert.Equal(($"torch-{Guid}", "Essentials", expected, "torch"), (plugin.Id, plugin.Name, plugin.Version, plugin.Format));
    }

    [Fact]
    public void Dependencies_AreKept()
    {
        var plugin = Read($"<Guid>{Guid}</Guid><Version>1.0</Version><Dependencies><PluginDependency><Plugin>28a12184-0422-43ba-a6e6-2e228611cca6</Plugin><MinVersion>v2.5</MinVersion></PluginDependency></Dependencies>");
        var dependency = Assert.Single(plugin.Dependencies);
        Assert.Equal(("torch-28a12184-0422-43ba-a6e6-2e228611cca6", "2.5"), (dependency.Id, dependency.MinVersion));
    }

    [Theory]
    [InlineData("<Guid>nothing</Guid>", "Guid")]
    [InlineData("<Guid>", "can't be read")]
    public void BrokenManifest_SaysWhy(string content, string reason) =>
        Assert.Contains(reason, Assert.Throws<GameOperationException>(() => Read(content)).Message);

    [Fact]
    public void OtherManifest_IsNoTorchPlugin() =>
        Assert.Contains("isn't a plugin package", Assert.Throws<GameOperationException>(() => PluginPackage.Read(Zip("<manifest />"))).Message);

    private static PluginManifest Read(string content) => PluginPackage.Read(Zip($"<?xml version=\"1.0\"?><PluginManifest>{content}</PluginManifest>"));

    private static MemoryStream Zip(string manifest)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("manifest.xml").Open()))
            writer.Write(manifest);
        stream.Position = 0;
        return stream;
    }
}
