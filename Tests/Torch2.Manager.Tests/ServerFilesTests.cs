using System.Text;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using Torch2.API.Plugins;
using Torch2.Manager.Files;
using Torch2.Manager.Games.SE1;
using Torch2.Manager.Servers;
using static Torch2.Manager.Tests.TestEnvironment;

namespace Torch2.Manager.Tests;

public sealed class ServerFilesTests : IAsyncLifetime
{
    private readonly TestEnvironment _env = new();
    private ManagedServer _server = null!;

    public async ValueTask InitializeAsync()
    {
        _server = await _env.CreateAsync();
        Write("Worlds/Home/world.txt", "world");
        Write("Worlds/Home/Storage/1.sbm_Mod/config.xml", "<a>\r\n  <b>1</b>\r\n</a>");
        Write("Old.cfg", "one");
        Write("secret.json", "password");
        Write("Data/plugin/hidden.txt", "password");
        Write("Data/plugin/shown.txt", "text");
    }

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    private ServerFiles Files => _env.Files;

    private string Full(string path) => Path.Combine(_env.Store.DataDirectory(_server.Definition.Id), path);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        File.WriteAllText(Full(path), text);
    }

    private string Read(string path) => File.ReadAllText(Full(path));

    private string[] Names(string path = "") => [.. Files.List(_server, path).Entries.Select(e => e.Name)];

    private SaveFileResult Save(string path, string text, bool atNextStart = false) => Files.Save(_server, new SaveFileRequest
    {
        Path = path, Text = text, Stamp = Files.Open(_server, path).Stamp, AtNextStart = atNextStart, User = "Garrison"
    });

    private void Upload(string path, string text, bool replace = false)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var id = Files.Upload(_server, new UploadPart { Path = path, Data = data[..1] });
        Files.Upload(_server, new UploadPart { UploadId = id, Data = data[1..] });
        Files.PlaceUpload(_server, new PlaceFileRequest { Path = path, UploadId = id, Size = data.Length, Replace = replace });
    }

    private void Undo() => Files.Undo(_server, new UndoFileRequest { Id = Files.GetChanges(_server)[0].Id });

    private async Task StartAsync()
    {
        await _server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(_server, ServerState.Running);
    }

    [Fact]
    public void HiddenFiles_AreNeitherListedNorOpened()
    {
        Assert.DoesNotContain("secret.json", Names());
        Assert.Equal(["shown.txt"], Names("Data/plugin"));
        foreach (var path in new[] { "secret.json", "SECRET.json", "Data/plugin/hidden.txt", "./secret.json", "Data/../secret.json", "secret.json.", "secret.json::$DATA", "SECRET~1.JSO" })
        {
            Assert.Throws<GameOperationException>(() => Files.Open(_server, path));
            Assert.Throws<GameOperationException>(() => Files.Read(_server, path, 0));
            Assert.Throws<GameOperationException>(() => Upload(path, "new", replace: true));
        }

        Assert.Throws<GameOperationException>(() => Files.Delete(_server, new() { Path = "Data" }));
        Assert.Throws<GameOperationException>(() => Files.Rename(_server, new() { Path = "Old.cfg", NewName = "secret.json" }));
        Assert.Equal("password", Read("secret.json"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../server.json")]
    [InlineData("Worlds/../../server.json")]
    [InlineData("..\\server.json")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("/etc/passwd")]
    [InlineData("//localhost/c$/Windows/win.ini")]
    public void PathsOutside_AreRefused(string path)
    {
        Assert.Throws<GameOperationException>(() => Files.List(_server, path));
        Assert.Throws<GameOperationException>(() => Files.Open(_server, path));
        Assert.Throws<GameOperationException>(() => Upload(path, "new", replace: true));
        Assert.Throws<GameOperationException>(() => Files.Delete(_server, new() { Path = path }));
    }

    [Fact]
    public void Links_AreNotFollowed()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(_env.Folder, "elsewhere")).FullName;
        File.WriteAllText(Path.Combine(elsewhere, "private.txt"), "private");
        if (OperatingSystem.IsWindows())
        {
            // Unlike symbolic links, these need no special rights.
            var info = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Full("link")}\" \"{elsewhere}\"") { CreateNoWindow = true };
            System.Diagnostics.Process.Start(info)!.WaitForExit();
        }
        else
        {
            Directory.CreateSymbolicLink(Full("link"), elsewhere);
        }

        Assert.True(File.Exists(Full("link/private.txt")));
        Assert.DoesNotContain("link", Names());
        Assert.Throws<GameOperationException>(() => Files.Open(_server, "link/private.txt"));
        Assert.Throws<GameOperationException>(() => Files.Delete(_server, new() { Path = "link" }));
        Directory.Delete(Full("link"));
    }

    [Theory]
    [InlineData("new.dll")]
    [InlineData("new.EXE")]
    [InlineData("new.ps1")]
    [InlineData("con.txt")]
    [InlineData("new.dll.")]
    [InlineData("new.dll ")]
    [InlineData("a:b")]
    public void ProgramsAndBadNames_AreRefused(string name)
    {
        Assert.Throws<GameOperationException>(() => Upload(name, "text"));
        Assert.Throws<GameOperationException>(() => Files.Rename(_server, new() { Path = "Old.cfg", NewName = name }));
        Assert.True(File.Exists(Full("Old.cfg")));
    }

    [Fact]
    public void Save_KeepsTheFormat_AndUndoGoesBackAndForth()
    {
        const string path = "Worlds/Home/Storage/1.sbm_Mod/config.xml";
        File.WriteAllText(Full(path), Read(path), new UTF8Encoding(true));
        var opened = Files.Open(_server, path);
        Assert.Equal("<a>\n  <b>1</b>\n</a>", opened.Text);

        Save(path, opened.Text.Replace("1", "é"));
        Assert.Equal([0xEF, 0xBB, 0xBF, .. "<a>\r\n  <b>é</b>\r\n</a>"u8], File.ReadAllBytes(Full(path)));
        var change = Assert.Single(Files.GetChanges(_server));
        Assert.Equal((path, FileChangeKind.Changed, "Garrison"), (change.Path, change.Kind, change.User));

        Undo();
        Assert.Contains("<b>1</b>", Read(path));
        Undo();
        Assert.Contains("<b>é</b>", Read(path));
        Assert.Single(Files.GetChanges(_server));
        Assert.DoesNotContain(Directory.GetFiles(Full("Worlds/Home/Storage/1.sbm_Mod")), f => f.EndsWith(FileArea.Unfinished));
    }

    [Fact]
    public void Save_NoticesThatTheFileChanged()
    {
        var stamp = Files.Open(_server, "Old.cfg").Stamp;
        Write("Old.cfg", "by the mod");
        Assert.True(Files.Save(_server, new() { Path = "Old.cfg", Text = "mine", Stamp = stamp }).IsConflict);
        Assert.Equal("by the mod", Read("Old.cfg"));
        Assert.False(Files.Save(_server, new() { Path = "Old.cfg", Text = "mine" }).IsConflict);
        Assert.Equal("mine", Read("Old.cfg"));
    }

    [Fact]
    public void OnlyTextOfANormalSize_CanBeEdited()
    {
        File.WriteAllBytes(Full("data.bin"), [1, 0, 255]);
        Write("big.txt", new string('x', FileText.MaxBytes + 1));
        Assert.Contains("text file", Files.Open(_server, "data.bin").Problem);
        Assert.Contains("too big", Files.Open(_server, "big.txt").Problem);
        Assert.Equal(FilePart.MaxSize, Files.Read(_server, "big.txt", 0).Data.Length);
        Assert.Single(Files.Read(_server, "big.txt", FilePart.MaxSize).Data);
    }

    [Fact]
    public void UploadRenameAndDelete_CanBeUndone()
    {
        Upload("new.txt", "hello");
        Assert.Equal("hello", Read("new.txt"));
        Assert.Throws<GameOperationException>(() => Upload("new.txt", "other"));
        Upload("new.txt", "other", replace: true);
        Undo();
        Assert.Equal("hello", Read("new.txt"));

        Files.Rename(_server, new() { Path = "new.txt", NewName = "New.txt" });
        Files.Rename(_server, new() { Path = "New.txt", NewName = "better.txt" });
        Assert.Throws<GameOperationException>(() => Files.Rename(_server, new() { Path = "better.txt", NewName = "Old.cfg" }));
        Undo();
        Assert.Contains("New.txt", Names());

        Files.Delete(_server, new() { Path = "Worlds/Home/Storage" });
        Assert.False(Directory.Exists(Full("Worlds/Home/Storage")));
        Undo();
        Assert.True(File.Exists(Full("Worlds/Home/Storage/1.sbm_Mod/config.xml")));
        Assert.Throws<GameOperationException>(() => Files.Delete(_server, new() { Path = "Worlds/Home" }));

        // Programs can't be added, but one that was here before comes back.
        Write("old.dll", "program");
        Files.Delete(_server, new() { Path = "old.dll" });
        Undo();
        Assert.Equal("program", Read("old.dll"));
    }

    [Fact]
    public void AddedFile_IsRemovedByUndo_AndComesBackByUndoingThat()
    {
        Upload("new.txt", "hello");
        Undo();
        Assert.False(File.Exists(Full("new.txt")));
        Undo();
        Assert.Equal("hello", Read("new.txt"));
    }

    [Fact]
    public void InterruptedUploads_ChangeNothing()
    {
        var id = Files.Upload(_server, new UploadPart { Path = "Old.cfg", Data = [1] });
        Assert.Throws<GameOperationException>(() => Files.PlaceUpload(_server, new() { Path = "Old.cfg", UploadId = id, Size = 2, Replace = true }));
        Assert.Throws<GameOperationException>(() => Files.Upload(_server, new() { UploadId = id, Data = [1] }));
        Assert.Equal("one", Read("Old.cfg"));

        // What was kept for undoing isn't an upload.
        Save("Old.cfg", "two");
        Assert.Throws<GameOperationException>(() => Files.Upload(_server, new() { UploadId = Files.GetChanges(_server)[0].Id, Data = [1] }));
    }

    [Fact]
    public async Task RunningServer_LocksItsWorld_ButNotTheModSettings()
    {
        await StartAsync();
        Assert.Contains("Stop the server", Files.Open(_server, "Worlds/Home/world.txt").Locked);
        Assert.Throws<GameOperationException>(() => Save("Worlds/Home/world.txt", "x"));
        Assert.Throws<GameOperationException>(() => Upload("Worlds/Home/new.txt", "xy"));
        Save("Worlds/Home/Storage/1.sbm_Mod/config.xml", "<c/>");
        Assert.Equal("<c/>", Read("Worlds/Home/Storage/1.sbm_Mod/config.xml"));
    }

    [Fact]
    public async Task WaitingChange_WinsFromWhatThePluginSavesWhenItStops()
    {
        await StartAsync();
        Assert.True(Save("Old.cfg", "mine", atNextStart: true).IsWaiting);
        Assert.Equal("one", Read("Old.cfg"));
        Assert.True(Files.List(_server, "").Entries.Single(e => e.Name == "Old.cfg").IsWaiting);
        var shown = Files.Open(_server, "Old.cfg");
        Assert.Equal(("mine", true), (shown.Text, shown.IsWaiting));
        Assert.Throws<GameOperationException>(() => Files.Delete(_server, new() { Path = "Old.cfg" }));

        await _server.StopAsync();
        Write("Old.cfg", "by the plugin");
        await StartAsync();
        Assert.Equal("mine", Read("Old.cfg"));
        Assert.False(Files.Open(_server, "Old.cfg").IsWaiting);

        Undo();
        Assert.Equal("by the plugin", Read("Old.cfg"));
    }

    [Fact]
    public async Task WaitingChange_CanBeCancelled()
    {
        await StartAsync();
        Save("Old.cfg", "mine", atNextStart: true);
        Files.Cancel(_server, "Old.cfg");
        await _server.StopAsync();
        await StartAsync();
        Assert.Equal("one", Read("Old.cfg"));
        Assert.Empty(Files.GetChanges(_server));
    }

    [Fact]
    public async Task WaitingChange_OfAFolderThatIsGone_DoesNotStopTheStart()
    {
        await StartAsync();
        Save("Worlds/Home/Storage/1.sbm_Mod/config.xml", "<c/>", atNextStart: true);
        await _server.StopAsync();
        Directory.Delete(Full("Worlds/Home/Storage"), recursive: true);
        await StartAsync();
        Assert.False(Directory.Exists(Full("Worlds/Home/Storage")));
    }

    [Fact]
    public async Task DeletedServer_TakesItsHistoryWithIt()
    {
        Save("Old.cfg", "two");
        var folder = Path.Combine(_env.Folder, "FileHistory", _server.Definition.Id);
        Assert.True(Directory.Exists(folder));
        await _env.Supervisor.DeleteAsync(_server.Definition.Id);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void History_LetsGoOfTheOldest()
    {
        var history = new FileHistory(_env.Config) { MaxChanges = 3, MaxBytes = 10 };
        var id = _server.Definition.Id;
        var ids = new List<string>();
        foreach (var size in new[] { 1, 1, 1, 1, 100 })
        {
            ids.Add(history.NewId(id));
            File.WriteAllText(history.Kept(id, ids[^1]), "x");
            history.Add(id, new FileChange { Id = ids[^1], Size = size });
            if (ids.Count == 4)
                Assert.Equal(3, history.Load(id).Changes.Count);
        }

        Assert.Equal(ids[^1], Assert.Single(history.Load(id).Changes).Id);
        Assert.Single(ids, i => File.Exists(history.Kept(id, i)));
    }

    [Fact]
    public async Task SpaceEngineers_NamesModsAndPlugins_AndHidesPasswords()
    {
        var server = await _env.CreateAsync("se1", 27020, name: "SE");
        var root = _env.Store.DataDirectory(server.Definition.Id);
        foreach (var file in new[]
                 {
                     "Worlds/My World/Sandbox.sbc", "Worlds/My World/Storage/152.sbm_Encounters/Config.xml", "Config/Storage/152.sbm_Encounters/x.cfg",
                     "Config/Storage/152.sbm_Encounters/x.log", "Config/SpaceEngineers-Dedicated.cfg", "cfg.yml", "QuantumHangar.cfg", "PluginData/greeter/settings.json",
                     "PluginData/greeter/visits.txt"
                 })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, file))!);
            File.WriteAllText(Path.Combine(root, file), "<a />");
        }

        File.Delete(Path.Combine(root, "cfg.yml"));
        new SE1WorldMods(new SE1ServerFolder(root)).Choose(new ModSelection { World = "My World", Mods = [new() { Id = "152", Name = "Encounters!", Source = ModSources.SteamWorkshop }] });
        server.Definition.Plugins = [new PluginChoice { Id = "greeter", Name = "Greeter" }, new PluginChoice { Id = "torch-1", Name = "Quantum Hangar" }];

        var top = Files.List(server, "");
        Assert.Equal(["Config", "PluginData", "Worlds", "QuantumHangar.cfg"], top.Entries.Select(e => e.Name));
        Assert.Equal("Quantum Hangar", top.Entries[^1].Label);
        Assert.Equal("Worlds/My World/Storage", top.Shortcuts.Single(s => s.Name == "Mod settings").Path);
        Assert.Equal("Encounters!", Assert.Single(Files.List(server, "Worlds/My World/Storage").Entries).Label);
        Assert.Equal("Encounters!", Files.Open(server, "Worlds/My World/Storage/152.sbm_Encounters/Config.xml").Label);
        Assert.Equal(["Storage"], Files.List(server, "Config").Entries.Select(e => e.Name));
        Assert.Equal(["visits.txt"], Files.List(server, "PluginData/greeter").Entries.Select(e => e.Name));
        Assert.Throws<GameOperationException>(() => Files.Open(server, "PluginData/greeter/settings.json"));

        var copy = Path.Combine(_env.Folder, "copy");
        Assert.True(Files.CopyForBackup(server, copy));
        Assert.Equal(["Config/Storage/152.sbm_Encounters/x.cfg", "QuantumHangar.cfg"],
            Directory.GetFiles(copy, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(copy, f).Replace('\\', '/')).Order(StringComparer.Ordinal));
    }
}
