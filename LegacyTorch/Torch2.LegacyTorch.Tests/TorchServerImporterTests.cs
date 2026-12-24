using System.IO.Compression;
using System.Xml.Linq;
using Torch2.API.Games;
using Torch2.API.Imports;
using Xunit;

namespace Torch2.LegacyTorch.Tests;

public sealed class TorchServerImporterTests : IDisposable
{
    private const string Essentials = "cbfdd6ab-4cda-4544-a201-f73efa3d46c0";
    private const string Hangar = "24fc7724-0740-4a54-8bb3-1191fd3c8db4";

    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private readonly string _root = Directory.CreateTempSubdirectory("torch-importer-").FullName;
    private readonly TorchServerImporter _importer = new();

    private string Torch => Path.Combine(_root, "torch");

    private string Instance => Path.Combine(Torch, "Instance");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string path, string text)
    {
        var file = Path.Combine(Torch, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private void WriteTorch(string settings = "") => Write("Torch.cfg", $"<?xml version=\"1.0\"?><TorchConfig>{settings}</TorchConfig>");

    private void WriteGame(string settings = "") =>
        Write("Instance/SpaceEngineers-Dedicated.cfg", $"<?xml version=\"1.0\"?><MyConfigDedicated>{settings}</MyConfigDedicated>");

    private void WriteWorld(string name) => Write($"Instance/Saves/{name}/Sandbox.sbc", "<MyObjectBuilder_Checkpoint />");

    private void WritePlugin(string file, string guid, string version = "1.0")
    {
        Directory.CreateDirectory(Path.Combine(Torch, "Plugins"));
        using var zip = ZipFile.Open(Path.Combine(Torch, "Plugins", file), ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("manifest.xml").Open());
        writer.Write($"<PluginManifest><Name>{file.Split('.', '-')[0]}</Name><Guid>{guid}</Guid><Version>{version}</Version></PluginManifest>");
    }

    private ImportSource Read() => _importer.Read(Torch, Ct);

    [Fact]
    public void Folder_CanBeOneServerOrHaveSeveral()
    {
        WriteTorch();
        Directory.CreateDirectory(Path.Combine(_root, "photos"));
        Directory.CreateDirectory(Path.Combine(_root, "second"));
        File.WriteAllText(Path.Combine(_root, "second", "Torch.Server.exe"), "");

        Assert.Equal([Torch], _importer.Find(Torch));
        Assert.Equal([Path.Combine(_root, "second"), Torch], _importer.Find(_root));
        Assert.Empty(_importer.Find(Path.Combine(_root, "photos")));
    }

    [Fact]
    public void Server_IsRead()
    {
        WriteTorch("<Autostart>true</Autostart><RestartOnCrash>true</RestartOnCrash><LoginToken>SECRET</LoginToken>");
        WriteGame("<ServerName>My server</ServerName><ServerPort>27020</ServerPort><ServerPasswordHash>HASH</ServerPasswordHash>"
            + "<Administrators><unsignedLong>1</unsignedLong><unsignedLong>2</unsignedLong></Administrators><Banned><unsignedLong>3</unsignedLong></Banned>"
            + @"<LoadWorld>D:\Somewhere else\Saves\Mars</LoadWorld>");
        WriteWorld("Earth");
        WriteWorld("Mars");
        Directory.CreateDirectory(Path.Combine(Instance, "Saves", "not a world"));

        var server = Read();
        Assert.Equal(("My server", 27020, true, true), (server.Name, server.Port, server.AutoStart, server.RestartOnCrash));
        Assert.Equal([("Earth", false), ("Mars", true)], server.Worlds.Select(w => (w.Name, w.IsActive)));
        Assert.Contains("2 administrators", server.Settings);
        Assert.Contains("1 banned player", server.Settings);
        Assert.Contains("Server password", server.Settings);
        Assert.Contains("Steam login token", server.Settings);
        Assert.DoesNotContain(server.Settings.Concat(server.Notes.Select(n => n.Text)), t => t.Contains("SECRET") || t.Contains("HASH"));
    }

    [Fact]
    public void World_WithoutAChoice_IsTheLastOneThatWasSaved()
    {
        WriteTorch();
        WriteWorld("New");
        WriteWorld("Old");
        File.SetLastWriteTimeUtc(Path.Combine(Instance, "Saves", "Old", "Sandbox.sbc"), DateTime.UtcNow.AddDays(-1));
        Assert.Equal("New", Read().Worlds.Single(w => w.IsActive).Name);
    }

    [Fact]
    public void Instance_ComesFromTorchCfg_UnlessItIsGoneOrOnAnotherComputer()
    {
        WriteWorld("Usual");
        foreach (var path in new[] { "", @"Q:\gone\Instance", @"\\server\share", "//server/share" })
        {
            WriteTorch($"<InstancePath>{path}</InstancePath>");
            Assert.Equal(Instance, Read().DataFolder);
        }

        var other = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
        WriteTorch($"<InstancePath>{other}</InstancePath>");
        var server = Read();
        Assert.Equal(other, server.DataFolder);
        Assert.Contains(server.Notes, n => n.Text.Contains(other));
    }

    [Fact]
    public void MissingInstance_SaysWhatToDo()
    {
        WriteTorch();
        Assert.Contains("Instance folder", Assert.Throws<GameOperationException>(Read).Message);
    }

    [Fact]
    public void Files_OfPluginsAndMods_ComeAlong()
    {
        WriteTorch();
        WriteGame();
        Write("Instance/Essentials.cfg", "<x />");
        Write("Instance/ranks.json", "{}");
        Write("Instance/QuantumHangar/ship.sbc", "");
        Write("Instance/Storage/1.sbm_Mod/settings.xml", "");
        Write("Instance/QuantumHangar.cfg", $"<x><FolderDirectory>{Path.Combine(Instance, "QuantumHangar")}</FolderDirectory></x>");
        Write("Instance/hangar.json", $"{{\"path\": \"{Instance.Replace(@"\", @"\\")}\"}}");
        Write("Instance/other.cfg", $"<x>{Path.Combine(Torch, "Logs")}</x>");
        Write("Instance/SpaceEngineersDedicated_1.log", "");
        Write("Instance/content/244850/1/mod.sbm", "");

        var files = Read().Files;
        Assert.Equal(["Config/Storage", "Essentials.cfg", "hangar.json", "other.cfg", "QuantumHangar", "QuantumHangar.cfg", "ranks.json"], files.Select(f => f.Target));
        Assert.Equal(["other.cfg"], files.Where(f => f.NamesOldFolder).Select(f => f.Target));
    }

    [Fact]
    public void Plugins_AreTheNewestAndKnowIfTorchUsesThem()
    {
        WriteTorch($"<Plugins><guid>{Essentials.ToUpperInvariant()}</guid><guid>11111111-0422-43ba-a6e6-2e228611cca6</guid></Plugins>");
        Directory.CreateDirectory(Instance);
        WritePlugin("Essentials-old.zip", Essentials, "v1.7.6");
        WritePlugin("Essentials-new.zip", Essentials, "v1.7.10");
        WritePlugin("Hangar.zip", Hangar);
        Write("Plugins/broken.zip", "nothing");
        Write("Plugins/Notes/readme.txt", "");

        var server = Read();
        Assert.Equal([("broken", false, false), ("Essentials", true, true), ("Hangar", false, true)], server.Plugins.Select(p => (p.Name, p.IsActive, p.CanImport)));
        Assert.Equal("1.7.10", server.Plugins[1].Version);
        Assert.Contains(server.Notes, n => n.Text.Contains("names a plugin that"));

        WriteTorch("<LocalPlugins>true</LocalPlugins>");
        Assert.True(Read().Plugins.Single(p => p.Name == "Hangar").IsActive);
    }

    [Fact]
    public void Whitelist_WarnsOnlyForServersWithoutPlugins()
    {
        WriteTorch("<EnableWhitelist>true</EnableWhitelist>");
        Directory.CreateDirectory(Instance);
        Assert.Contains(Read().Notes, n => n.OnlyWithoutPlugins && n.Text.Contains("everybody can join"));
    }

    [Fact]
    public void OpenLog_MeansThatTheServerRuns()
    {
        WriteTorch();
        var log = Write("Instance/SpaceEngineersDedicated_1.log", "");
        Assert.Null(_importer.FindProblem(Read()));
        using (new FileStream(log, FileMode.Open, FileAccess.Write, FileShare.Read))
            Assert.Contains("Stop it first", _importer.FindProblem(Read()));
        Assert.Null(_importer.FindProblem(Read()));
    }

    [Fact]
    public void Settings_AreWrittenWithoutOldPathsAndPrograms()
    {
        WriteTorch("<RestartOnGameUpdate>true</RestartOnGameUpdate><GameUpdateRestartDelayMins>7</GameUpdateRestartDelayMins><AnalyticsToken>x</AnalyticsToken><ChatName>Bob</ChatName>");
        WriteGame(@"<ServerName>Mine</ServerName><LoadWorld>C:\old\Saves\Mars</LoadWorld><ServerPasswordHash>H</ServerPasswordHash><ServerPasswordSalt>S</ServerPasswordSalt>"
            + @"<Plugins><string>C:\old\evil.dll</string></Plugins><Banned><unsignedLong>3</unsignedLong></Banned><AutoUpdateEnabled>false</AutoUpdateEnabled>");
        var before = Snapshot();
        var data = Path.Combine(_root, "data");
        var world = Directory.CreateDirectory(Path.Combine(data, "Worlds", "Mars")).FullName;
        File.WriteAllText(Path.Combine(world, "Sandbox.sbc"), "<C><Mods><ModItem><PublishedFileId>3270275515</PublishedFileId></ModItem><ModItem><PublishedFileId>5</PublishedFileId></ModItem></Mods></C>");

        var server = Read();
        Assert.Contains(server.Notes, n => n.Text.Contains("extra DLLs"));
        _importer.Finish(server, data);

        var game = XElement.Load(Path.Combine(data, "Config", "SpaceEngineers-Dedicated.cfg"));
        Assert.Equal(("H", "S", "true", "7", "3"), ((string?)game.Element("ServerPasswordHash"), (string?)game.Element("ServerPasswordSalt"),
            (string?)game.Element("AutoUpdateEnabled"), (string?)game.Element("AutoUpdateRestartDelayInMin"), (string?)game.Element("Banned")));
        Assert.Null(game.Element("LoadWorld"));
        Assert.Null(game.Element("Plugins"));
        Assert.Equal("Mine", File.ReadAllText(Path.Combine(data, "Config", "given-server-name.txt")));

        var torch = XElement.Load(Path.Combine(data, "Torch.cfg"));
        Assert.Equal(("Bob", null), ((string?)torch.Element("ChatName"), (string?)torch.Element("AnalyticsToken")));
        Assert.Equal("5", XElement.Load(Path.Combine(world, "Sandbox.sbc")).Element("Mods")!.Value);
        Assert.Equal(before, Snapshot()); // The old server can go on as if nothing happened.
    }

    [Fact]
    public void SaveFolders_WithoutAWorld_AreNamed()
    {
        WriteTorch();
        WriteGame("<LoadWorld>Gone</LoadWorld>");
        WriteWorld("Mars");
        Write("Instance/Saves/Mods only/Storage/a.cfg", "");
        Write("Instance/Saves/Broken/SANDBOX_0_0_0_.sbs", "");
        Write("Instance/Saves/Old/Backup/2024-01-01 120000/Sandbox.sbc", "");
        Write("Instance/Saves/Player/Venus/Sandbox.sbc", "");
        Directory.CreateDirectory(Path.Combine(Instance, "Saves", "Empty"));

        var server = Read();
        Assert.Equal("Mars", Assert.Single(server.Worlds).Name);
        Assert.Collection(server.Notes.Select(n => n.Text),
            n => Assert.Contains("Broken in Saves isn't in the list of worlds. It has parts of a world", n),
            n => Assert.Contains("Mods only in Saves isn't in the list of worlds. It has no Sandbox.sbc", n),
            n => Assert.Contains("older saves in its Backup folder", n),
            n => Assert.Contains("It has worlds inside: Venus.", n),
            n => Assert.Contains("set to load the world Gone", n));
    }

    [Fact]
    public void Paths_InSettings_LeadToTheNewServer()
    {
        const string gone = @"D:\Old\Instance";
        WriteTorch($"<InstancePath>{gone}</InstancePath>");
        Write("Instance/hangar.cfg", "<x>" + Path.Combine(Instance, "Hangar") + @"</x><y>d:\old\instance\Hangar</y><z>D:\Old\Instance2</z><w>D:\Old\Instance\Saves\Mars</w>");
        Write("Instance/a.json", "[\"D:\\\\Old\\\\Instance\\\\é\", \"D:/Old/Instance\"]");
        var data = Directory.CreateDirectory(Path.Combine(_root, "data")).FullName;
        foreach (var file in new[] { "hangar.cfg", "a.json" })
            File.Copy(Path.Combine(Instance, file), Path.Combine(data, file));

        var server = Read();
        Assert.Equal(["hangar.cfg"], server.Files.Where(f => f.NamesOldFolder).Select(f => f.Target)); // For the world, which has another place now.
        _importer.Finish(server, data);
        Assert.Equal($@"<x>{data}\Hangar</x><y>{data}\Hangar</y><z>D:\Old\Instance2</z><w>D:\Old\Instance\Saves\Mars</w>", File.ReadAllText(Path.Combine(data, "hangar.cfg")));
        Assert.Equal([data + @"\é", data.Replace('\\', '/')], System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(data, "a.json")))!);
    }

    private string Snapshot() => string.Join('\n', Directory.GetFiles(Torch, "*", SearchOption.AllDirectories).Order()
        .Select(f => $"{f} {File.GetLastWriteTimeUtc(f):O} {File.ReadAllText(f)}"));
}
