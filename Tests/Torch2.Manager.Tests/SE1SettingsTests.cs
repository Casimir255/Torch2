using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Links;
using Torch2.API.Models.SE1;
using Torch2.Manager.Games.SE1;
using Torch2.Manager.Servers;
using static Torch2.Manager.Tests.TestEnvironment;

namespace Torch2.Manager.Tests;

/// <summary>A Space Engineers server's settings, and the profiles that servers used to have.</summary>
public sealed class SE1SettingsTests : IAsyncDisposable
{
    private const string OldId = "11111111-1111-1111-1111-111111111111";
    private readonly TestEnvironment _env = new();

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    private SE1ServerFolder Folder(string id) => new(_env.Store.DataDirectory(id));

    private Task<ManagedServer> CreateAsync(int port = 27016, params (string Key, object? Value)[] settings) =>
        _env.Supervisor.CreateAsync(new CreateServerRequest
        {
            GameId = "se1",
            Configuration = new ServerConfiguration { Name = "Space " + port, Settings = Values([("port", port), .. settings]) }
        });

    private Task SaveAsync(string id, params (string Key, object? Value)[] settings)
    {
        var configuration = _env.Supervisor.GetConfiguration(id);
        configuration.Settings = Values(settings);
        return _env.Supervisor.SaveConfigurationAsync(id, configuration);
    }

    private static Dictionary<string, JsonElement> Values((string Key, object? Value)[] settings) =>
        settings.ToDictionary(s => s.Key, s => JsonSerializer.SerializeToElement(s.Value));

    private static void WriteGameSettings(string file, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $"<?xml version=\"1.0\"?><MyConfigDedicated>{content}</MyConfigDedicated>");
    }

    private static void AddWorld(string worlds, string name, string content = "world")
    {
        Directory.CreateDirectory(Path.Combine(worlds, name, "Backup"));
        File.WriteAllText(Path.Combine(worlds, name, "Sandbox.sbc"), content);
        File.WriteAllText(Path.Combine(worlds, name, "Backup", "old.sbc"), "old");
    }

    [Fact]
    public void SettingsThatLoadPrograms_SaySo() =>
        Assert.Equal(["Plugins"], _env.Supervisor.Games.Single(g => g.Id == "se1").Settings.Where(f => f.LoadsPrograms).Select(f => f.Key));

    [Fact]
    public void EverySettingIsInAKnownGroup()
    {
        var fields = _env.Supervisor.Games.Single(g => g.Id == "se1").Settings;
        Assert.Equal(SE1Settings.Groups, fields.Select(f => f.Group).Distinct());
        Assert.Equal(fields.Count, fields.Select(f => f.Key).Distinct().Count());
    }

    [Fact]
    public async Task NewServer_HasAWorldBeforeItsFirstStart()
    {
        var server = await CreateAsync();
        Assert.Equal("My World", server.Snapshot().World);
        Assert.Equal("Star System", server.Definition.Settings.GetString("worldTemplate"));
        Assert.Empty(_env.Supervisor.GetConfiguration(server.Definition.Id).Options["world"]);
    }

    [Fact]
    public async Task World_HasToBeOneOfTheServersWorlds()
    {
        var id = (await CreateAsync()).Definition.Id;
        await SaveAsync(id, ("world", "Typed before the first start"));

        AddWorld(Folder(id).Worlds, "Mars");
        AddWorld(Folder(id).Worlds, "Earth");
        Directory.CreateDirectory(Path.Combine(Folder(id).Worlds, "Not a world"));
        Assert.Equal(["Earth", "Mars"], _env.Supervisor.GetConfiguration(id).Options["world"]);

        await Assert.ThrowsAsync<GameOperationException>(() => SaveAsync(id, ("world", "Venus")));
        await SaveAsync(id, ("world", "Mars"));
        Assert.Equal("Mars", _env.Supervisor.Get(id).Snapshot().World);
    }

    [Theory]
    [InlineData("..\\other")]
    [InlineData("a/b")]
    [InlineData("dot.")]
    public async Task World_CantLeaveItsFolder(string name) =>
        await Assert.ThrowsAsync<GameOperationException>(() => CreateAsync(settings: ("world", name)));

    [Fact]
    public async Task GameSettings_ComeFromTheGamesFileAndWaitForTheNextStart()
    {
        var id = (await CreateAsync()).Definition.Id;
        var folder = Folder(id);
        WriteGameSettings(folder.DedicatedConfig, """
            <ServerDescription>Hello</ServerDescription><PauseGameWhenEmpty>true</PauseGameWhenEmpty><SpamMessagesTime>0.25</SpamMessagesTime>
            <Administrators><unsignedLong>76561198000000001</unsignedLong><unsignedLong>76561198000000002</unsignedLong></Administrators>
            <Banned><unsignedLong>76561198000000003</unsignedLong></Banned>
            """);
        var original = File.ReadAllText(folder.DedicatedConfig);

        var settings = _env.Supervisor.GetConfiguration(id).Settings;
        Assert.Equal("Hello", settings.GetString("ServerDescription"));
        Assert.True(settings.GetBool("PauseGameWhenEmpty"));
        Assert.Equal(0.25, settings["SpamMessagesTime"].GetDouble());
        Assert.Equal("76561198000000001\n76561198000000002", settings.GetString("Administrators"));

        await SaveAsync(id, ("ServerDescription", null), ("Reserved", "76561198000000004\r\n"));
        await SaveAsync(id, ("Banned", ""));

        settings = _env.Supervisor.GetConfiguration(id).Settings;
        Assert.Null(settings.GetString("ServerDescription"));
        Assert.Equal("76561198000000004", settings.GetString("Reserved"));
        Assert.Null(settings.GetString("Banned"));

        // Only the game writes its own file, and only what changed waits for it.
        Assert.Equal(original, File.ReadAllText(folder.DedicatedConfig));
        Assert.Equal(["Banned", "Reserved", "ServerDescription"], folder.ReadPending().Keys.Order());
        Assert.DoesNotContain("ServerDescription", File.ReadAllText(Path.Combine(folder.Root, "..", "server.json")));
    }

    [Fact]
    public async Task Password_IsOnlyStoredHashed()
    {
        var id = (await CreateAsync()).Definition.Id;
        await SaveAsync(id, ("ServerPassword", "secret words"));

        Assert.DoesNotContain("secret words", File.ReadAllText(Folder(id).PendingSettings));
        var configuration = _env.Supervisor.GetConfiguration(id);
        Assert.Contains("ServerPassword", configuration.SavedSecrets);
        Assert.False(configuration.Settings.ContainsKey("ServerPassword"));

        await SaveAsync(id, ("ServerPassword", ""));
        Assert.DoesNotContain("ServerPassword", _env.Supervisor.GetConfiguration(id).SavedSecrets);
    }

    [Fact]
    public async Task WrongSteamId_SavesNothing()
    {
        var id = (await CreateAsync()).Definition.Id;
        await Assert.ThrowsAsync<GameOperationException>(() => SaveAsync(id, ("port", 27099), ("Banned", "Bob")));
        Assert.Equal(27016, _env.Supervisor.Get(id).Snapshot().Port);
        Assert.False(File.Exists(Folder(id).PendingSettings));
    }

    [Fact]
    public async Task OpenServer_HearsAboutAChangedWorld()
    {
        var server = await CreateAsync(settings: ("updateOnStart", false));
        var id = server.Definition.Id;
        var game = Path.Combine(_env.Folder, "Games", "se1", "public", "DedicatedServer64");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "SpaceEngineersDedicated.exe"), "");

        await server.StartAsync(LaunchMode.Setup);
        await WaitForAsync(server, ServerState.Ready);
        await SaveAsync(id, ("world", "Second"));
        await WaitAsync(() => World("settings") == "Second", "the new world");

        await server.StartAsync(LaunchMode.Normal);
        await WaitAsync(() => World("start") == "Second", "the start");

        string? World(string name)
        {
            lock (_env.Events)
                return _env.Events.LastOrDefault(e => e.Name == name)?.Payload.GetProperty(LinkEnvironment.World).GetString();
        }
    }

    /// <summary>A server from before, with three profiles of which "Main" is in use.</summary>
    private SE1ServerFolder WriteOldServer(params string[] profiles)
    {
        _env.Store.Save(new ServerDefinition
        {
            Id = OldId, GameId = "se1", Name = "Old", AutoStart = false,
            Settings = Values([("port", 27016), ("branch", "public"), ("updateOnStart", false)])
        });
        var folder = Folder(OldId);
        Directory.CreateDirectory(folder.Root);
        File.WriteAllText(Path.Combine(folder.Root, "cfg.yml"), "targetInstance: Main\ndirectories:\n  profileDir: Profiles\n  worldsDir: Worlds\n");
        foreach (var profile in profiles)
        {
            var path = Path.Combine(folder.Root, "Profiles", profile);
            WriteGameSettings(Path.Combine(path, SE1ServerFolder.DedicatedFile), $"<ServerDescription>About {profile}</ServerDescription>");
            File.WriteAllText(Path.Combine(path, "instancecfg.yaml"),
                $"instanceName: {profile}\ntargetWorld: World {profile}\ndescription: Notes {profile}\ninstancePort: 27016\nautoStart: true\n");
            AddWorld(folder.Worlds, "World " + profile, profile);
        }

        return folder;
    }

    private ServerSupervisor Restart()
    {
        var supervisor = _env.CreateSupervisor();
        supervisor.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        return supervisor;
    }

    [Fact]
    public void Conversion_KeepsEveryProfile()
    {
        var folder = WriteOldServer("Alpha", "Main", "Zeta");
        var servers = Restart().Snapshots();

        Assert.Equal(["Old", "Old - Alpha", "Old - Zeta"], servers.Select(s => s.Name));
        Assert.Equal(["World Main", "World Alpha", "World Zeta"], servers.Select(s => s.World));
        Assert.Equal([27016, 27017, 27018], servers.Select(s => s.Port!.Value));
        Assert.All(servers, s => Assert.False(s.AutoStart));

        foreach (var (server, profile) in servers.Zip(["Main", "Alpha", "Zeta"]))
        {
            var configuration = _env.Supervisor.GetConfiguration(server.Id);
            Assert.Equal("About " + profile, configuration.Settings.GetString("ServerDescription"));
            Assert.Equal("Notes " + profile, configuration.Notes);
            Assert.Equal(profile, File.ReadAllText(Path.Combine(Folder(server.Id).Worlds, "World " + profile, "Sandbox.sbc")));
        }

        // Nothing of the original is gone: all worlds are where they were, and the profiles are in the backup.
        Assert.Equal(["World Alpha", "World Main", "World Zeta"], folder.GetWorldNames());
        Assert.False(Directory.Exists(Path.Combine(folder.Root, "Profiles")));
        var backup = Assert.Single(Directory.GetDirectories(folder.Backups));
        Assert.Equal(3, Directory.GetDirectories(backup).Length);
        Assert.Single(Directory.GetFiles(folder.Backups, "*cfg.yml"));
        Assert.True(File.Exists(Path.Combine(folder.Root, "..", "server.before-conversion.json")));

        Assert.Equal(3, Restart().Snapshots().Count);
    }

    [Fact]
    public void Conversion_OfAServerWithoutProfiles()
    {
        WriteOldServer();
        var server = Assert.Single(Restart().Snapshots());
        Assert.Equal("My World", server.World);
    }

    [Fact]
    public void Conversion_CanBeTriedAgain()
    {
        var folder = WriteOldServer("Alpha", "Main");
        var broken = Path.Combine(folder.Root, "Profiles", "Broken");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "instancecfg.yaml"), "targetWorld: [");

        var server = Assert.Single(Restart().Snapshots());
        Assert.Null(server.World);
        Assert.True(Directory.Exists(broken));
        Assert.ThrowsAny<Exception>(() => _env.Supervisor.GetConfiguration(OldId));

        Directory.Delete(broken, true);
        Assert.Equal("World Main", _env.Supervisor.GetConfiguration(OldId).Settings.GetString("world"));
        Assert.Equal(2, _env.Supervisor.Snapshots().Count);
    }
}
