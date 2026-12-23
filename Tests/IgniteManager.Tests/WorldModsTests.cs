using System.IO.Compression;
using System.Xml.Linq;
using IgniteAPI.Games;
using IgniteAPI.Models.SE1;

namespace IgniteManager.Tests;

public sealed class WorldModsTests : IDisposable
{
    private readonly SE1ServerFolder _folder = new(Directory.CreateTempSubdirectory("ignite-mods-").FullName);
    private readonly SE1WorldMods _mods;
    private string World => Path.Combine(_folder.Worlds, "Earth");
    private string Configuration => Path.Combine(World, "Sandbox_config.sbc");

    public WorldModsTests()
    {
        _mods = new SE1WorldMods(_folder);
        Directory.CreateDirectory(World);
        File.WriteAllText(Path.Combine(World, "Sandbox.sbc"), "<MyObjectBuilder_Checkpoint><SessionName>Earth</SessionName></MyObjectBuilder_Checkpoint>");
        File.WriteAllText(Configuration, """
            <MyObjectBuilder_WorldConfiguration>
              <Settings><MaxPlayers>4</MaxPlayers></Settings>
              <Mods>
                <ModItem FriendlyName="One"><Name>1.sbm</Name><PublishedFileId>1</PublishedFileId><PublishedServiceName>Steam</PublishedServiceName></ModItem>
                <ModItem FriendlyName="Needed"><Name>2.sbm</Name><PublishedFileId>2</PublishedFileId><PublishedServiceName>Steam</PublishedServiceName><IsDependency>true</IsDependency></ModItem>
              </Mods>
              <SessionName>Earth</SessionName>
            </MyObjectBuilder_WorldConfiguration>
            """);
    }

    public void Dispose() => Directory.Delete(_folder.Root, recursive: true);

    private static ModSelection Select(params string[] ids) =>
        new() { World = "Earth", ModListId = 3, ModListName = "Shared", Mods = [.. ids.Select(i => new ModReference { Id = i, Name = "Mod " + i })] };

    private string Installed => string.Join(" ", _mods.Read("Earth").Installed!.Select(m => m.Id));

    [Fact]
    public void Choice_ReachesTheWorldOnceAtTheNextStart()
    {
        Assert.Equal("1", Installed);
        Assert.Null(_mods.Apply("Earth"));

        _mods.Choose(Select("9", "8"));
        Assert.True(_mods.Read("Earth").IsPending);
        Assert.Equal("1", Installed);

        Assert.Equal(2, _mods.Apply("Earth"));
        Assert.Equal("9 8", Installed);
        Assert.False(_mods.Read("Earth").IsPending);
        Assert.Equal("4", XDocument.Load(Configuration).Root!.Element("Settings")!.Element("MaxPlayers")!.Value);

        // A restored backup keeps its own mods.
        File.WriteAllText(Configuration, File.ReadAllText(Configuration).Replace("<PublishedFileId>9<", "<PublishedFileId>7<"));
        Assert.Null(_mods.Apply("Earth"));
        Assert.Equal("7 8", Installed);

        // Sending the same mods again is a new choice.
        _mods.Choose(Select("9", "8"));
        Assert.Equal(2, _mods.Apply("Earth"));
        Assert.Equal("9 8", Installed);
    }

    [Fact]
    public void Apply_WorksOnACompressedCheckpointWithoutConfiguration()
    {
        File.Delete(Configuration);
        var checkpoint = Path.Combine(World, "Sandbox.sbc");
        var text = File.ReadAllBytes(checkpoint);
        using (var file = new GZipStream(File.Create(checkpoint), CompressionMode.Compress))
            file.Write(text);

        _mods.Choose(Select("5"));
        _mods.Apply("Earth");
        Assert.Equal("5", Installed);
    }

    [Fact]
    public void Forget_KeepsTheModsInTheWorld()
    {
        _mods.Choose(Select("5"));
        _mods.Apply("Earth");
        _mods.Choose(new ModSelection { World = "Earth" });

        var world = _mods.Read("Earth");
        Assert.Equal(("", null, false), (world.ModListName, world.ModListId, world.IsPending));
        Assert.Equal("5", Installed);
    }

    [Fact]
    public void LinkOfAnOlderVersion_ShowsButChangesNothing()
    {
        File.WriteAllText(Path.Combine(World, ".modlist"), """{"ModListName":"Old"}""");
        var world = _mods.Read("Earth");
        Assert.Equal(("Old", null, false), (world.ModListName, world.ModListId, world.IsPending));
        Assert.Null(world.Chosen);
        Assert.Null(_mods.Apply("Earth"));
        Assert.Equal("1", Installed);
    }

    [Theory]
    [InlineData("0", ModSources.SteamWorkshop)]
    [InlineData("name", ModSources.SteamWorkshop)]
    [InlineData("5", "Elsewhere")]
    public void Choose_RefusesModsTheGameCannotLoad(string id, string source) =>
        Assert.Throws<GameOperationException>(() => _mods.Choose(new() { World = "Earth", Mods = [new() { Id = id, Source = source }] }));

    [Fact]
    public async Task Server_RefusesUnknownWorldsAndGamesWithoutMods()
    {
        await using var env = new TestEnvironment();
        var server = await env.CreateAsync();
        Assert.Throws<GameOperationException>(() => env.Supervisor.GetMods(server.Definition.Id));

        var space = await env.CreateAsync("se1");
        await Assert.ThrowsAsync<GameOperationException>(() => env.Supervisor.SetModsAsync(space.Definition.Id, new() { World = "../x", Mods = [] }));
    }
}
