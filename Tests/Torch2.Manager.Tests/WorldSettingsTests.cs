using System.Text.Json;
using System.Xml.Linq;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using Torch2.Manager.Games.SE1;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Tests;

public sealed class WorldSettingsTests : IAsyncDisposable
{
    private static readonly List<SE1WorldSetting> Settings =
    [
        new() { Field = new() { Key = "MaxPlayers", Label = "Max Players", Type = SettingType.Integer, Min = 2, Max = 64, Default = SettingValues.ToElement(4) } },
        new() { Field = new() { Key = "HackSpeed", Label = "Hacking Speed", Type = SettingType.Decimal, Default = SettingValues.ToElement(0.33m) } },
        new() { Field = new() { Key = "Mode", Label = "Mode", Type = SettingType.Choice, Options = ["Creative", "Survival"], Default = SettingValues.ToElement("Creative") } },
        new() { Field = new() { Key = "Oxygen", Label = "Oxygen", Type = SettingType.Boolean, Default = SettingValues.ToElement(false) } },
        new()
        {
            Field = new() { Key = "Trash", Label = "Trash", Type = SettingType.Flags, Options = ["Fixed", "Powered"], Default = SettingValues.ToElement(Array.Empty<string>()) },
            Flags = new() { ["Fixed"] = 1, ["Powered"] = 4 }
        },
        new() { Field = new() { Key = "Limits", Label = "Limits", Type = SettingType.NumberMap, Min = 0, Max = 100, Default = SettingValues.ToElement(new { Drill = 30 }) } }
    ];

    private readonly TestEnvironment _env = new();
    private ManagedServer _server = null!;

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    private SE1ServerFolder Folder => new(_env.Store.DataDirectory(_server.Definition.Id));
    private SE1WorldSettings Host => new(Folder);
    private string Configuration => Path.Combine(Folder.Worlds, "Earth", "Sandbox_config.sbc");
    private XElement InWorld => XDocument.Load(Configuration).Root!.Element("Settings")!;

    private async Task CreateAsync(bool withGame = true)
    {
        _server = await _env.CreateAsync("se1");
        Directory.CreateDirectory(Path.GetDirectoryName(Configuration)!);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Configuration)!, "Sandbox.sbc"), "<MyObjectBuilder_Checkpoint />");
        File.WriteAllText(Configuration, """
            <MyObjectBuilder_WorldConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <Settings xsi:type="MyObjectBuilder_SessionSettings">
                <MaxPlayers>200</MaxPlayers>
                <Mode>Survival</Mode>
                <Trash>13</Trash>
                <Limits><dictionary><item><Key>Drill</Key><Value>5</Value></item></dictionary></Limits>
                <FromAnotherVersion>7</FromAnotherVersion>
              </Settings>
              <Mods><ModItem><Name>1.sbm</Name></ModItem></Mods>
            </MyObjectBuilder_WorldConfiguration>
            """);
        if (withGame)
            InstallGame(Settings);
    }

    /// <summary>The fake Torch2.SE1 answers with the text in this file.</summary>
    private void InstallGame(List<SE1WorldSetting> settings)
    {
        var file = Path.Combine(_env.Config.FullDataDirectory, "Games", "se1", "public", "DedicatedServer64", "VRage.Game.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(settings, MachineProtocol.JsonOptions));
    }

    private Task<WorldSettings> GetAsync() => _env.Supervisor.GetWorldSettingsAsync(_server.Definition.Id, "earth", TestContext.Current.CancellationToken);

    private Task SaveAsync(object settings, string world = "Earth") => _env.Supervisor.SaveWorldSettingsAsync(_server.Definition.Id, new WorldSettingsChange
    {
        World = world,
        Settings = JsonSerializer.SerializeToElement(settings).EnumerateObject().ToDictionary(s => s.Name, s => s.Value)
    }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Changes_WaitUntilTheWorldLoads()
    {
        await CreateAsync();
        var before = await GetAsync();
        Assert.Equal("""{"MaxPlayers":200,"Mode":"Survival","Trash":["Fixed","Powered"],"Limits":{"Drill":5}}""", JsonSerializer.Serialize(before.Values));

        await SaveAsync(new { HackSpeed = 0.5, Mode = "Creative", Oxygen = true, Trash = new[] { "Powered" }, Limits = new Dictionary<string, int> { ["Blast Furnace"] = 3 } });
        Assert.Equal("200", InWorld.Element("MaxPlayers")!.Value);
        Assert.Equal("Survival", InWorld.Element("Mode")!.Value);
        var waiting = await GetAsync();
        Assert.Equal(["HackSpeed", "Mode", "Oxygen", "Trash", "Limits"], waiting.Pending);

        Assert.Equal(5, Host.Apply("Earth"));
        Assert.Equal(0, Host.Apply("Earth"));
        var after = await GetAsync();
        Assert.Empty(after.Pending);
        Assert.Equal(JsonSerializer.Serialize(waiting.Values), JsonSerializer.Serialize(after.Values));
        Assert.Equal(("0.5", "true"), (InWorld.Element("HackSpeed")!.Value, InWorld.Element("Oxygen")!.Value));

        // A flag without a name (8), a value past the limit, another version's setting and the mods are all still there.
        Assert.Equal("12", InWorld.Element("Trash")!.Value);
        Assert.Equal("200", InWorld.Element("MaxPlayers")!.Value);
        Assert.Equal("7", InWorld.Element("FromAnotherVersion")!.Value);
        Assert.NotNull(XDocument.Load(Configuration).Root!.Element("Mods")!.Element("ModItem"));
    }

    [Fact]
    public async Task InterruptedApply_IsRepeatedWithLaterChanges()
    {
        await CreateAsync();
        await SaveAsync(new { MaxPlayers = 10, Oxygen = true });
        File.Move(Host.PendingFile("Earth"), Host.ApplyingFile("Earth"));
        await SaveAsync(new { MaxPlayers = 20 });

        Assert.Equal("20", (await GetAsync()).Values["MaxPlayers"].ToString());
        Host.Apply("Earth");
        Assert.Equal(("20", "true"), (InWorld.Element("MaxPlayers")!.Value, InWorld.Element("Oxygen")!.Value));
        Assert.False(File.Exists(Host.ApplyingFile("Earth")) || File.Exists(Host.PendingFile("Earth")));
    }

    [Fact]
    public async Task WrongValues_AreRefused()
    {
        await CreateAsync();
        async Task RefusesAsync(object settings, string reason)
        {
            var error = await Assert.ThrowsAsync<GameOperationException>(() => SaveAsync(settings));
            Assert.Contains(reason, error.Message);
        }

        await RefusesAsync(new { MaxPlayers = 65 }, "at most 64");
        await RefusesAsync(new { Mode = "Other" }, "must be one of");
        await RefusesAsync(new { Trash = new[] { "Other" } }, "can only have");
        await RefusesAsync(new { Limits = new { Drill = 101 } }, "'Drill' needs a whole number from 0 to 100");
        await RefusesAsync(new { FromAnotherVersion = 1 }, "no setting called");
        await Assert.ThrowsAsync<GameOperationException>(() => SaveAsync(new { MaxPlayers = 5 }, "../Earth"));
        Assert.False(File.Exists(Host.PendingFile("Earth")));
    }

    [Fact]
    public async Task ExportedFile_HasEverythingAndCanBeRead()
    {
        await CreateAsync();
        await SaveAsync(new { MaxPlayers = 10 });
        var ct = TestContext.Current.CancellationToken;
        var file = await _env.Supervisor.ExportWorldSettingsAsync(_server.Definition.Id, "Earth", ct);

        Assert.Equal("Earth settings.sbc", file.Name);
        Assert.Contains("<FromAnotherVersion>7</FromAnotherVersion>", System.Text.Encoding.UTF8.GetString(file.Data));
        var read = await _env.Supervisor.ReadWorldSettingsFileAsync(_server.Definition.Id, file, ct);
        Assert.Equal(JsonSerializer.Serialize((await GetAsync()).Values), JsonSerializer.Serialize(read.Values));
        Assert.Equal("10", read.Values["MaxPlayers"].ToString());
    }

    [Theory]
    [InlineData("<MyConfigDedicated><SessionSettings><MaxPlayers>9</MaxPlayers></SessionSettings></MyConfigDedicated>", true)]
    [InlineData("<MyObjectBuilder_Checkpoint><Settings><MaxPlayers>9</MaxPlayers></Settings></MyObjectBuilder_Checkpoint>", true)]
    [InlineData("<Settings><MaxPlayers>9</MaxPlayers></Settings>", false)]
    [InlineData("not xml", false)]
    [InlineData("", false)]
    public async Task GameFiles_CanBeRead(string content, bool works)
    {
        await CreateAsync();
        var read = _env.Supervisor.ReadWorldSettingsFileAsync(_server.Definition.Id,
            new WorldSettingsFile { Data = System.Text.Encoding.UTF8.GetBytes(content) }, TestContext.Current.CancellationToken);
        if (works)
            Assert.Equal("""{"MaxPlayers":9}""", JsonSerializer.Serialize((await read).Values));
        else
            Assert.Contains("no world settings", (await Assert.ThrowsAsync<GameOperationException>(() => read)).Message);
    }

    [Fact]
    public async Task GameUpdate_ChangesTheSettings()
    {
        await CreateAsync(withGame: false);
        Assert.Contains("hasn't been downloaded", (await Assert.ThrowsAsync<GameOperationException>(GetAsync)).Message);

        InstallGame(Settings);
        Assert.Equal(6, (await GetAsync()).Fields.Count);
        InstallGame([.. Settings, new() { Field = new() { Key = "FromAnotherVersion", Label = "New", Type = SettingType.Integer } }]);
        Assert.Equal("7", (await GetAsync()).Values["FromAnotherVersion"].ToString());
    }

    [Fact]
    public async Task GamesWithoutWorldSettings_SaySo()
    {
        _server = await _env.CreateAsync();
        await Assert.ThrowsAsync<GameOperationException>(GetAsync);
    }
}
