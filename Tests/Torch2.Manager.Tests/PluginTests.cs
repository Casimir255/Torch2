using System.IO.Compression;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Manager.Plugins;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Tests;

public sealed class PluginTests : IAsyncDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly TestEnvironment _env = new();

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    [Fact]
    public async Task ServersWithTheSamePlugin_ShareOneDownload()
    {
        var plugin = _env.Plugins.Add("Votes", "1.0.0");
        var one = await _env.CreateAsync(port: 1001);
        var two = await _env.CreateAsync(port: 1002);
        await Task.WhenAll(new[] { one, two }.Select(s => _env.Supervisor.SetPluginAsync(s.Definition.Id, plugin, Ct)));

        await StartAsync(one);
        await StartAsync(two);

        Assert.Equal(["Votes 1.0.0"], _env.Plugins.Downloads);
        var loads = new[] { one, two }.Select(LoadList).ToList();
        Assert.Equal(loads[0].Single().Assembly, loads[1].Single().Assembly);
        Assert.Equal("Votes 1.0.0", File.ReadAllText(loads[0].Single().Assembly));
        Assert.Equal("Votes", _env.Store.LoadAll().Single(s => s.Id == one.Definition.Id).Plugins.Single().Id);
    }

    [Fact]
    public async Task ServerFiles_CanBeReadWhileTheyAreSaved()
    {
        var server = (await _env.CreateAsync()).Definition;
        var saving = Task.Run(() =>
        {
            for (var i = 0; i < 300; i++)
                _env.Store.Save(server);
        }, Ct);
        do
            Assert.Single(_env.Store.LoadAll());
        while (!saving.IsCompleted);
        await saving;
    }

    [Fact]
    public async Task Update_KeepsTheOldVersionUntilNoServerLoadsIt()
    {
        var server = await _env.CreateAsync();
        await _env.Supervisor.SetPluginAsync(server.Definition.Id, _env.Plugins.Add("Votes", "1.0.0"), Ct);
        await StartAsync(server);
        var old = LoadList(server).Single().Assembly;

        await _env.Supervisor.SetPluginAsync(server.Definition.Id, _env.Plugins.Add("Votes", "1.1.0"), Ct);
        await _env.PluginService.CleanUpAsync();
        Assert.True(File.Exists(old));

        await server.RestartAsync();
        await _env.PluginService.CleanUpAsync();
        Assert.Equal("1.1.0", LoadList(server).Single().Version);
        Assert.False(File.Exists(old));
    }

    [Theory]
    [InlineData("")]
    [InlineData("server")]
    public async Task Folder_IsReadAgainAtEachStart(string place)
    {
        var folder = Directory.CreateTempSubdirectory("plugin").FullName;
        try
        {
            Build("1.0.0");
            var server = await _env.CreateAsync();
            var id = server.Definition.Id;
            await _env.Supervisor.SetPluginAsync(id, new PluginChoice { Folder = $"\"{folder}\"" }, Ct);
            var choice = Assert.Single(_env.Store.LoadAll().Single().Plugins);
            Assert.Equal(("Votes", "1.0.0", folder), (choice.Id, choice.Version, choice.Folder));

            await StartAsync(server);
            var loaded = LoadList(server).Single().Assembly;
            Assert.StartsWith(_env.Store.DataDirectory(id), loaded);

            // As a running server does. The build output has to stay free.
            using (File.Open(loaded, FileMode.Open, FileAccess.Read, FileShare.Read))
                Build("1.1.0");
            Assert.Equal("1.0.0", File.ReadAllText(loaded));

            await server.RestartAsync();
            Assert.Equal("1.1.0", LoadList(server).Single().Version);
            Assert.Equal("1.1.0", File.ReadAllText(loaded));

            // Someone can still change the choice while a build has removed the DLL, and the next start says what's wrong.
            File.Delete(Path.Combine(folder, place, "Votes.dll"));
            choice.Required = true;
            await _env.Supervisor.SetPluginAsync(id, choice, Ct);
            await server.StopAsync();
            await server.StartAsync(LaunchMode.Normal);
            await TestEnvironment.WaitForAsync(server, ServerState.Failed);

            await _env.Supervisor.RemovePluginAsync(id, "Votes");
            await StartAsync(server);
            Assert.False(File.Exists(loaded));
        }
        finally
        {
            TestFolder.Delete(folder);
        }

        void Build(string version)
        {
            Directory.CreateDirectory(Path.Combine(folder, place));
            File.WriteAllText(Path.Combine(folder, "plugin.json"), JsonSerializer.Serialize(new PluginManifest { Id = "Votes", Name = "Votes", Version = version, Game = "fake", Server = "Votes.dll" }));
            File.WriteAllText(Path.Combine(folder, place, "Votes.dll"), version);
        }
    }

    [Theory]
    [InlineData(@"Votes", "whole path")]
    [InlineData(@"\\other\share\Votes", "whole path")]
    [InlineData(@"C:\no such folder\Votes", "There is no folder")]
    [InlineData(@"C:\Windows", "has no plugin.json")]
    public async Task FolderThatCannotBeUsed_IsRefused(string folder, string reason)
    {
        var server = await _env.CreateAsync();
        var error = await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.SetPluginAsync(server.Definition.Id, new PluginChoice { Folder = folder }, Ct));
        Assert.Contains(reason, error.Message);
        Assert.Empty(server.Definition.Plugins);
    }

    [Fact]
    public async Task PackageThatIsNotTheChosenOne_IsRefused()
    {
        var server = await _env.CreateAsync();
        var plugin = _env.Plugins.Add("Votes", "1.0.0");
        plugin.Hash = new string('A', 64);

        await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.SetPluginAsync(server.Definition.Id, plugin, Ct));
        Assert.Empty(server.Definition.Plugins);
    }

    [Theory]
    [InlineData(true, ServerState.Failed)]
    [InlineData(false, ServerState.Running)]
    public async Task MissingPlugin_OnlyStopsAServerThatRequiresIt(bool required, ServerState expected)
    {
        var server = await _env.CreateAsync();
        var plugin = _env.Plugins.Add("Votes", "1.0.0");
        plugin.Required = required;
        await _env.Supervisor.SetPluginAsync(server.Definition.Id, plugin, Ct);
        Directory.Delete(Path.Combine(_env.Folder, "Plugins"), recursive: true);
        _env.Plugins.Packages.Clear();

        await server.StartAsync(LaunchMode.Normal);
        await TestEnvironment.WaitForAsync(server, expected);
        if (required)
            Assert.Contains("Votes is required", server.Snapshot().Message);
        else
            Assert.Contains(server.LogHistory(), l => l.Level == "Error" && l.Message.Contains("starts without Votes"));
    }

    [Fact]
    public void Dependencies_LoadFirst()
    {
        var ordered = ServerPlugins.Order([Found("A", "1.0", ("B", "")), Found("B", "1.0", ("C", "1.0.0")), Found("C", "1.0")]);
        Assert.Equal(["C", "B", "A"], ordered.Select(p => p.Id));
        Assert.All(ordered, p => Assert.Null(p.Problem));
    }

    [Fact]
    public void DependencyProblems_AreExplained()
    {
        var ordered = ServerPlugins.Order(
            [Found("A", "1.0", ("B", "2.0")), Found("B", "1.9"), Found("C", "1.0", ("X", "")), Found("D", "1.0", ("C", "")), Found("E", "1.0", ("F", "")), Found("F", "1.0", ("E", ""))])
            .ToDictionary(p => p.Id, p => p.Problem);
        Assert.Contains("B 2.0 or newer", ordered["A"]);
        Assert.Null(ordered["B"]);
        Assert.Contains("needs the plugin X", ordered["C"]);
        Assert.Contains("needs C, which can't be loaded", ordered["D"]);
        Assert.NotNull(ordered["E"]);
        Assert.NotNull(ordered["F"]);
    }

    [Fact]
    public void PluginOfAnotherFormat_CantBeADependency()
    {
        var old = Found("Old", "1.0");
        old.Item1.Format = "old";
        var ordered = ServerPlugins.Order([Found("New", "1.0", ("Old", "")), old]);
        Assert.Contains("can't use plugins of other kinds", ordered.Single(p => p.Id == "New").Problem);
        Assert.Null(ordered.Single(p => p.Id == "Old").Problem);
    }

    [Fact]
    public async Task Settings_CanBeChangedWhileTheServerIsOff()
    {
        var server = await _env.CreateAsync();
        var id = server.Definition.Id;
        await _env.Supervisor.SetPluginAsync(id, _env.Plugins.Add("Votes", "1.0.0"), Ct);
        Assert.False(_env.Supervisor.GetPlugins(id).Single().IsKnown);
        Assert.Throws<GameOperationException>(() => _env.Supervisor.GetPluginSettings(id, "Votes"));

        Describe(server);
        await _env.Supervisor.SavePluginSettingsAsync(id, Save(("votes", 5), ("token", "abc")), Ct);
        await _env.Supervisor.SavePluginSettingsAsync(id, Save(("votes", 6)), Ct);

        var settings = _env.Supervisor.GetPluginSettings(id, "Votes");
        Assert.Equal(6, settings.Values.GetInt("votes"));
        Assert.DoesNotContain("token", settings.Values.Keys);
        Assert.Equal(["token"], settings.SavedSecrets);
        await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.SavePluginSettingsAsync(id, Save(("votes", 99)), Ct));
    }

    [Fact]
    public async Task RunningPlugin_ReportsItsStateAndSavesItsOwnSettings()
    {
        var server = await _env.CreateAsync();
        var id = server.Definition.Id;
        await _env.Supervisor.SetPluginAsync(id, _env.Plugins.Add("Votes", "1.0.0"), Ct);
        Assert.Equal(PluginState.NotLoaded, _env.Supervisor.GetPlugins(id).Single().State);

        await StartAsync(server);
        await server.CreateContext().Link!.RequestAsync("plugins", new[] { new PluginReport { Id = "Votes", Version = "1.0.0", Warnings = ["Too old"] } }, Ct);
        await TestEnvironment.WaitAsync(() => _env.Supervisor.GetPlugins(id).Single().State == PluginState.Loaded, "the report");
        Assert.Equal(["Too old"], _env.Supervisor.GetPlugins(id).Single().Warnings);

        await _env.Supervisor.SavePluginSettingsAsync(id, Save(("votes", 5)), Ct);
        await TestEnvironment.WaitAsync(() => { lock (_env.Events) return _env.Events.Any(e => e.Name == "saved"); }, "the save");

        var call = TestEnvironment.Args(new PluginCall { PluginId = "Votes", Name = "double", Payload = TestEnvironment.Args(21) });
        Assert.Equal(42, (await _env.Supervisor.AskPluginAsync(id, PluginRequests.Call, call, Ct)).GetInt32());

        await server.StopAsync();
        Assert.Equal(PluginState.NotLoaded, _env.Supervisor.GetPlugins(id).Single().State);
        await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.AskPluginAsync(id, PluginRequests.Call, call, Ct));
    }

    [Fact]
    public async Task ServerThatAsksForARestart_IsStartedAgain()
    {
        var server = await _env.CreateAsync();
        await StartAsync(server);
        var process = _env.Store.LoadProcess(server.Definition.Id)!.ProcessId;

        await server.CreateContext().Link!.RequestAsync("restart me", null, Ct);
        await TestEnvironment.WaitAsync(
            () => server.State == ServerState.Running && _env.Store.LoadProcess(server.Definition.Id) is { } p && p.ProcessId != process, "the restart");
    }

    [Fact]
    public void OtherFormat_IsKeptAsItsZip()
    {
        PluginFormats.Add(new OldFormat());
        var root = Directory.CreateTempSubdirectory("Torch2Tests_");
        try
        {
            var folder = root.CreateSubdirectory("source").FullName;
            File.WriteAllText(Path.Combine(folder, "old.txt"), "Votes");
            File.WriteAllText(Path.Combine(folder, "Votes.dll"), "dll");
            var file = Path.Combine(root.FullName, "votes.zip");
            ZipFile.CreateFromDirectory(folder, file);

            using (var stream = File.OpenRead(file))
                Assert.Equal(("Votes", "old"), (PluginPackage.Read(stream).Id, PluginPackage.Read(stream).Format));

            var unpacked = Path.Combine(root.FullName, "unpacked");
            PluginPackage.Unpack(file, unpacked);
            Check(PluginPackage.ReadUnpacked(unpacked), unpacked);
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(unpacked, "server", "package.zip")));

            Assert.Equal("old", PluginFolders.Read(folder).Manifest.Format);
            var (manifest, copy) = PluginFolders.Copy(folder, Path.Combine(root.FullName, "data"));
            Check(manifest, copy);

            File.Delete(Path.Combine(folder, "old.txt"));
            Assert.Contains("plugin.json", Assert.Throws<GameOperationException>(() => PluginFolders.Read(folder)).Message);
        }
        finally
        {
            TestFolder.Delete(root.FullName);
        }

        static void Check(PluginManifest manifest, string folder)
        {
            Assert.Equal(("Votes", "old", "package.zip"), (manifest.Id, manifest.Format, manifest.Server));
            using var zip = ZipFile.OpenRead(Path.Combine(folder, "server", manifest.Server));
            Assert.Equal(["Votes.dll", "old.txt"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        }
    }

    private sealed class OldFormat : IPluginFormat
    {
        public string Id => "old";

        public PluginManifest? Read(IReadOnlyCollection<string> files, Func<string, Stream> open)
        {
            if (!files.Contains("old.txt"))
                return null;
            using var reader = new StreamReader(open("old.txt"));
            return new PluginManifest { Id = reader.ReadToEnd(), Name = "Votes", Version = "1.0.0" };
        }
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("server/../../evil.txt")]
    [InlineData("C:/evil.txt")]
    public void PackageWithAFileOutsideItsFolder_IsRefused(string name)
    {
        using var package = Package("""{"id":"Votes","version":"1.0.0","server":"Votes.dll"}""", "server/Votes.dll", name);
        Assert.Throws<GameOperationException>(() => PluginPackage.Read(package));
    }

    [Theory]
    [InlineData("""{"id":"../Votes","version":"1.0.0","server":"Votes.dll"}""")]
    [InlineData("""{"id":"Votes","version":"one","server":"Votes.dll"}""")]
    [InlineData("""{"id":"Votes","version":"1.0.0"}""")]
    [InlineData("""{"id":"Votes","version":"1.0.0","server":"Other.dll"}""")]
    [InlineData("""{"id":"Votes","version":"1.0.0","server":"Votes.dll","apiVersion":99}""")]
    [InlineData("""{"id":"Votes","version":"1.0.0","server":"Votes.dll","permissions":[{"id":"a/b","name":"Reset"}]}""")]
    [InlineData("""{"id":"Votes","version":"1.0.0","server":"Votes.dll","permissions":[{"id":"reset"}]}""")]
    [InlineData("""{"id":"Votes","version":"1.0.0","server":"Votes.dll","permissions":[{"id":"reset","name":"Reset"},{"id":"reset","name":"Again"}]}""")]
    [InlineData("""not json""")]
    public void PackageWithABadManifest_IsRefused(string manifest)
    {
        using var package = Package(manifest, "server/Votes.dll");
        Assert.Throws<GameOperationException>(() => PluginPackage.Read(package));
    }

    [Fact]
    public void FileThatIsNoPackage_IsRefused() =>
        Assert.Throws<GameOperationException>(() => PluginPackage.Read(new MemoryStream("hello"u8.ToArray())));

    [Fact]
    public void Versions_AreComparedAsNumbers()
    {
        Assert.True(PluginPackage.CompareVersions("1.10.0", "1.9") > 0);
        Assert.Equal(0, PluginPackage.CompareVersions("1.2", "1.2.0"));
    }

    private static MemoryStream Package(string manifest, params string[] files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("plugin.json").Open()))
                writer.Write(manifest);
            foreach (var file in files)
                zip.CreateEntry(file).Open().Dispose();
        }

        stream.Position = 0;
        return stream;
    }

    private static (PluginToLoad, PluginManifest?) Found(string id, string version, params (string Id, string MinVersion)[] dependencies) =>
        (new PluginToLoad { Id = id, Name = id, Version = version },
            new PluginManifest { Dependencies = [.. dependencies.Select(d => new PluginDependency { Id = d.Id, MinVersion = d.MinVersion })] });

    private static SavePluginSettings Save(params (string Key, object Value)[] values) =>
        new() { PluginId = "Votes", Values = values.ToDictionary(v => v.Key, v => TestEnvironment.Args(v.Value)) };

    // A real server writes this when it loads the plugin.
    private void Describe(ManagedServer server)
    {
        var folder = Path.Combine(_env.Store.DataDirectory(server.Definition.Id), PluginDescription.Root, "Votes");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, PluginDescription.FileName), JsonSerializer.Serialize(new PluginDescription
        {
            Settings = [new() { Key = "votes", Label = "Votes", Type = SettingType.Integer, Max = 10 }, new() { Key = "token", Label = "Token", Type = SettingType.Secret }]
        }, MachineProtocol.JsonOptions));
    }

    private List<PluginToLoad> LoadList(ManagedServer server) => ServerPlugins.ReadLoadList(_env.Store.DataDirectory(server.Definition.Id));

    private static async Task StartAsync(ManagedServer server)
    {
        await server.StartAsync(LaunchMode.Normal);
        await TestEnvironment.WaitForAsync(server, ServerState.Running);
    }
}

/// <summary>Stands in for the website's packages.</summary>
internal sealed class FakePluginSource : IPluginSource
{
    public Dictionary<string, byte[]> Packages { get; } = [];
    public List<string> Downloads { get; } = [];

    public PluginChoice Add(string id, string version)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var manifest = zip.CreateEntry(PluginPackage.ManifestFile).Open())
                JsonSerializer.Serialize(manifest, new PluginManifest { Id = id, Name = id, Version = version, Game = "fake", Server = id + ".dll" });
            using var assembly = new StreamWriter(zip.CreateEntry($"server/{id}.dll").Open());
            assembly.Write($"{id} {version}");
        }

        var package = stream.ToArray();
        Packages[$"{id} {version}"] = package;
        return new PluginChoice { Id = id, Name = id, Version = version, Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(package)) };
    }

    public Task DownloadAsync(string id, string version, string file, CancellationToken ct)
    {
        Downloads.Add($"{id} {version}");
        return Packages.TryGetValue($"{id} {version}", out var package)
            ? File.WriteAllBytesAsync(file, package, ct)
            : throw new HttpRequestException("The website is away.");
    }
}
