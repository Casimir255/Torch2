using Torch2.API.Games;
using Torch2.API.Imports;
using Torch2.API.Machines;
using Torch2.Manager.Imports;
using Microsoft.Extensions.Logging.Abstractions;

namespace Torch2.Manager.Tests;

public sealed class ImportTests : IAsyncDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly TestEnvironment _env = new();
    private readonly string _old = Directory.CreateTempSubdirectory("torch2-old-server-").FullName;
    private readonly FakeImporter _importer = new();
    private readonly ImportService _imports;

    public ImportTests()
    {
        _imports = new ImportService(_env.Config, [_env.Game], _env.Supervisor, NullLogger<ImportService>.Instance, [_importer]);
        Write("Saves/Mars/world.txt", "mars");
        Write("Saves/Mars/Storage/deep/file.txt", "deep");
        Write("Saves/Mars/Backup/world.txt", "old save");
        Write("Saves/Earth/world.txt", "earth");
        Write("plugin.cfg", "settings");
    }

    public async ValueTask DisposeAsync()
    {
        await _env.DisposeAsync();
        TestFolder.Delete(_old);
    }

    private void Write(string path, string text)
    {
        var file = Path.Combine(_old, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private StartImportRequest Request(params string[] worlds) =>
        new() { Importer = "fake", Folder = _old, Name = "Moved", Worlds = [.. worlds], Files = ["plugin.cfg"] };

    private async Task<ImportStatus> RunAsync(StartImportRequest request)
    {
        var status = _imports.Start(request, Ct);
        await _imports.Copying;
        Assert.False(status.IsRunning);
        return status;
    }

    private string Data(ImportStatus status) => _env.Store.DataDirectory(status.ServerId);

    private static ImportRequest At(string folder) => new() { Importer = "fake", Folder = folder };

    [Fact]
    public void Website_IsToldWhatCanBeImported() => Assert.Equal("fake", Assert.Single(_env.Game.Descriptor.Imports).Id);

    [Fact]
    public void Look_ShowsSizesWithoutOldSaves()
    {
        var preview = _imports.Look(At(_old), Ct).Preview!;
        Assert.Equal([("Mars", 8L), ("Earth", 5L)], preview.Worlds.Select(w => (w.Name, w.Size)));
        Assert.Equal(("plugin.cfg", 8L), (preview.Files.Single().Name, preview.Files.Single().Size));
        Assert.True(preview.FreeSpace > 0);
    }

    [Fact]
    public void Look_WithSeveralServers_AsksWhichOne()
    {
        _importer.Folders = ["one", "two"];
        Assert.Equal(["one", "two"], _imports.Look(At(_old), Ct).Folders);
    }

    [Theory]
    [InlineData(@"\\computer\share")]
    [InlineData("//computer/share")]
    [InlineData("relative")]
    [InlineData("")]
    public void Look_RefusesOtherComputersAndHalfPaths(string folder) =>
        Assert.Contains("whole path", Assert.Throws<GameOperationException>(() => _imports.Look(At(folder), Ct)).Message);

    [Fact]
    public void Look_RefusesTheManagersOwnServers()
    {
        var own = Directory.CreateDirectory(Path.Combine(_env.Folder, "Servers", "x", "data")).FullName;
        Assert.Contains("belongs to this manager", Assert.Throws<GameOperationException>(() => _imports.Look(At(own), Ct)).Message);
    }

    [Fact]
    public async Task Import_MakesAServerWithWhatWasChosen()
    {
        var status = await RunAsync(Request("Mars"));
        Assert.Null(status.Problem);
        Assert.Equal((16L, 16L), (status.Copied, status.Total));

        var server = _env.Supervisor.Get(status.ServerId);
        Assert.Equal(("Moved", ServerState.Stopped, true), (server.Definition.Name, server.State, server.Definition.AutoStart));
        Assert.Equal(("Mars", 1234), (server.Definition.Settings.GetString("world"), server.Definition.Settings.GetInt("port")));
        Assert.Equal("mars", File.ReadAllText(Path.Combine(Data(status), "Worlds", "Mars", "world.txt")));
        Assert.Equal("deep", File.ReadAllText(Path.Combine(Data(status), "Worlds", "Mars", "Storage", "deep", "file.txt")));
        Assert.False(Directory.Exists(Path.Combine(Data(status), "Worlds", "Mars", "Backup")));
        Assert.False(Directory.Exists(Path.Combine(Data(status), "Worlds", "Earth")));
        Assert.Equal("settings", File.ReadAllText(Path.Combine(Data(status), "plugin.cfg")));
        Assert.True(File.Exists(Path.Combine(Data(status), "finished.txt")));
        Assert.False(Directory.Exists(Path.Combine(_env.Folder, "Imports")));
        Assert.Contains(_env.Store.LoadAll(), s => s.Id == status.ServerId);
    }

    [Fact]
    public async Task Import_WithATakenPort_GetsAnother()
    {
        await _env.CreateAsync(port: 1234);
        var status = await RunAsync(Request("Mars", "Earth"));
        Assert.Equal(1235, _env.Supervisor.Get(status.ServerId).Definition.Settings.GetInt("port"));
        Assert.Contains("1235", Assert.Single(status.Notes));
    }

    [Fact]
    public async Task FailedImport_LeavesNothing()
    {
        _importer.Failure = new GameOperationException("No.");
        var status = await RunAsync(Request("Mars"));
        Assert.Equal(("No.", ""), (status.Problem, status.ServerId));
        Assert.Empty(_env.Supervisor.Servers);
        Assert.False(Directory.Exists(Path.Combine(_env.Folder, "Imports")));

        _importer.Failure = null;
        Assert.Null((await RunAsync(Request("Mars"))).Problem);
    }

    [Fact]
    public async Task FailedCreation_LeavesNoFolder()
    {
        await Assert.ThrowsAsync<IOException>(() => _env.Supervisor.CreateAsync(
            new CreateServerRequest { GameId = "fake", Configuration = new ServerConfiguration { Name = "x" } }, _ => throw new IOException("No.")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(_env.Folder, "Servers")));
    }

    [Fact]
    public async Task RunningOrMissing_IsRefusedBeforeAnythingIsCopied()
    {
        Assert.Contains("at least one world", Assert.Throws<GameOperationException>(() => _imports.Start(Request("Pluto"), Ct)).Message);
        _importer.Problem = "It is running.";
        Assert.Equal("It is running.", Assert.Throws<GameOperationException>(() => _imports.Start(Request("Mars"), Ct)).Message);
        await _imports.Copying;
        Assert.Empty(_env.Supervisor.Servers);
    }

    [Fact]
    public async Task SecondImport_WaitsAndCancelStopsTheFirst()
    {
        var hold = new ManualResetEventSlim();
        _importer.OnFinish = hold.Wait;
        var status = _imports.Start(Request("Mars"), Ct);
        Assert.Contains("already importing", Assert.Throws<GameOperationException>(() => _imports.Start(Request("Earth"), Ct)).Message);

        await _imports.HandleAsync(new OperationRequest { Operation = ImportOperations.Cancel }, Ct);
        hold.Set();
        await _imports.Copying;
        Assert.Equal("The import was cancelled.", status.Problem);
        Assert.Empty(_env.Supervisor.Servers);
    }

    [Fact]
    public void Plugin_InAFolder_IsSentAsAZip()
    {
        Write("Plugins/Votes/manifest.xml", "x");
        var part = _imports.ReadPlugin(new ImportPluginRequest { Importer = "fake", Folder = _old, PluginId = "votes" }, Ct);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(part.Data));
        Assert.Equal("manifest.xml", Assert.Single(zip.Entries).FullName);
        Assert.Throws<GameOperationException>(() => _imports.ReadPlugin(new ImportPluginRequest { Importer = "fake", Folder = _old, PluginId = @"..\secret" }, Ct));
    }

    private sealed class FakeImporter : IServerImporter
    {
        public string[]? Folders { get; set; }
        public string? Problem { get; set; }
        public Exception? Failure { get; set; }
        public Action OnFinish { get; set; } = () => { };

        public ImporterInfo Info { get; } = new() { Id = "fake", Name = "Fake" };
        public string GameId => "fake";
        public string AddOn => "";

        public IReadOnlyList<string> Find(string folder) => Folders ?? [folder];

        public ImportSource Read(string folder, CancellationToken ct) => new()
        {
            Folder = folder, DataFolder = folder, Name = "Old", Port = 1234, AutoStart = true,
            Worlds = [World(folder, "Mars", true), World(folder, "Earth", false)],
            Files = [new() { Path = Path.Combine(folder, "plugin.cfg"), Target = "plugin.cfg" }],
            Plugins = [new() { Id = "votes", Path = Path.Combine(folder, "Plugins", "Votes") }]
        };

        private static SourceWorld World(string folder, string name, bool active) =>
            new() { Name = name, Path = Path.Combine(folder, "Saves", name), Target = $"Worlds/{name}", IsActive = active, Without = { "Backup" } };

        public string? FindProblem(ImportSource source) => Problem;

        public void Finish(ImportSource source, string dataDirectory)
        {
            OnFinish();
            if (Failure != null)
                throw Failure;
            File.WriteAllText(Path.Combine(dataDirectory, "finished.txt"), "");
        }
    }
}
