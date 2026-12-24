using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Manager.AddOns;
using Torch2.Manager.Servers;
using Microsoft.Extensions.Logging.Abstractions;

namespace Torch2.Manager.Tests;

public sealed class AddOnTests : IAsyncDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly AddOnRequest Old = new() { GameId = "fake", Id = "old" };

    private readonly TestEnvironment _env = new();
    private readonly AddOnService _addOns;
    private readonly string _source;

    public AddOnTests()
    {
        _source = Path.Combine(_env.Folder, "AddOns");
        _addOns = new AddOnService([_env.Game], _env.Supervisor, _env.Store, NullLogger<AddOnService>.Instance) { Source = _source };
        Ship("old", "one");
    }

    private string Installed => Path.Combine(_env.Game.AddOnFolder, "old");

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    private void Ship(string id, string content, string game = "fake")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_source, id)).FullName;
        File.WriteAllText(Path.Combine(folder, "addon.json"), $$"""{"game":"{{game}}","name":"Old plugins"}""");
        File.WriteAllText(Path.Combine(folder, "Old.Loader.dll"), content);
    }

    private async Task<AddOnStatus> StatusAsync() => Assert.Single(await _addOns.GetAsync(Ct));

    [Fact]
    public async Task AddOn_IsInstalledUpdatedAndUninstalled()
    {
        Ship("other", "one", game: "another");
        var status = await StatusAsync();
        Assert.Equal(("Old plugins", null, false), (status.Name, status.InstalledVersion, status.HasUpdate));

        await _addOns.InstallAsync(Old, Ct);
        Assert.Equal("one", File.ReadAllText(Path.Combine(Installed, "Old.Loader.dll")));
        status = await StatusAsync();
        Assert.True(status is { InstalledVersion: not null, HasUpdate: false });

        Ship("old", "two");
        File.WriteAllText(Path.Combine(Installed, "left over.dll"), "");
        Assert.True((await StatusAsync()).HasUpdate);
        await _addOns.InstallAsync(Old, Ct);
        Assert.Equal("two", File.ReadAllText(Path.Combine(Installed, "Old.Loader.dll")));
        Assert.False(File.Exists(Path.Combine(Installed, "left over.dll")));

        await _addOns.UninstallAsync(Old, Ct);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(_env.Game.AddOnFolder)!));
        Assert.Null((await StatusAsync()).InstalledVersion);
    }

    [Fact]
    public async Task AddOnThatIsOnlyInstalled_CanBeUninstalled()
    {
        await _addOns.InstallAsync(Old, Ct);
        Directory.Delete(_source, recursive: true);
        Directory.CreateDirectory(Path.Combine(_env.Game.AddOnFolder, "something else"));

        Assert.True(await StatusAsync() is { AvailableVersion: null, HasUpdate: false, InstalledVersion: not null });
        await Assert.ThrowsAsync<GameOperationException>(() => _addOns.InstallAsync(Old, Ct));
        await _addOns.UninstallAsync(Old, Ct);
        Assert.Empty(await _addOns.GetAsync(Ct));
        Assert.True(Directory.Exists(Path.Combine(_env.Game.AddOnFolder, "something else")));
    }

    [Theory]
    [InlineData("../old")]
    [InlineData("")]
    [InlineData("missing")]
    public async Task UnknownAddOn_IsRefused(string id) =>
        await Assert.ThrowsAsync<GameOperationException>(() => _addOns.UninstallAsync(new AddOnRequest { GameId = "fake", Id = id }, Ct));

    [Fact]
    public async Task RunningServerThatUsesIt_HasToStopFirst()
    {
        await _addOns.InstallAsync(Old, Ct);
        var user = await _env.CreateAsync(port: 1001, name: "Uses it");
        var other = await _env.CreateAsync(port: 1002, name: "Doesn't");
        foreach (var server in new[] { user, other })
        {
            await server.StartAsync(LaunchMode.Normal);
            await TestEnvironment.WaitForAsync(server, ServerState.Running);
        }

        user.Definition.Plugins = [new PluginChoice { Id = "Votes" }];
        await File.WriteAllTextAsync(Path.Combine(_env.Store.DataDirectory(user.Definition.Id), PluginLoadList.FileName),
            JsonSerializer.Serialize(new PluginLoadList { Plugins = [new() { Id = "Votes", Format = "old" }] }, MachineProtocol.JsonOptions), Ct);

        var status = await StatusAsync();
        Assert.Equal(["Uses it"], status.InUseBy);
        Assert.Equal(["Uses it"], status.UsedBy);
        Ship("old", "two");
        foreach (var change in new[] { _addOns.InstallAsync, _addOns.UninstallAsync })
            Assert.Contains("Uses it", (await Assert.ThrowsAsync<GameOperationException>(() => change(Old, Ct))).Message);
        Assert.Equal("one", File.ReadAllText(Path.Combine(Installed, "Old.Loader.dll")));

        await user.StopAsync();
        await _addOns.InstallAsync(Old, Ct);
        Assert.Equal(ServerState.Running, other.State);
        Assert.False((await StatusAsync()).HasUpdate);
    }

    [Fact]
    public async Task FileInUseByAnotherProgram_ChangesNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Other systems don't lock files.");
        await _addOns.InstallAsync(Old, Ct);
        Ship("old", "two");
        using (File.OpenRead(Path.Combine(Installed, "Old.Loader.dll")))
        {
            await Assert.ThrowsAsync<GameOperationException>(() => _addOns.InstallAsync(Old, Ct));
            await Assert.ThrowsAsync<GameOperationException>(() => _addOns.UninstallAsync(Old, Ct));
        }

        Assert.Equal("one", File.ReadAllText(Path.Combine(Installed, "Old.Loader.dll")));
        await _addOns.InstallAsync(Old, Ct);
        Assert.Equal("two", File.ReadAllText(Path.Combine(Installed, "Old.Loader.dll")));
    }

    [Fact]
    public async Task PluginThatNeedsIt_CanOnlyBeAddedOnceItIsInstalled()
    {
        PluginFormats.Add(new Format());
        Ship("addon-test", "one");
        var folder = Directory.CreateDirectory(Path.Combine(_env.Folder, "plugin")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "addon-test.txt"), "", Ct);
        var server = (await _env.CreateAsync()).Definition;
        var plugin = new PluginChoice { Folder = folder };

        Assert.Contains("Add-ons", (await Assert.ThrowsAsync<GameOperationException>(() => _env.Supervisor.SetPluginAsync(server.Id, plugin, Ct))).Message);
        await _addOns.InstallAsync(new AddOnRequest { GameId = "fake", Id = "addon-test" }, Ct);
        await _env.Supervisor.SetPluginAsync(server.Id, plugin, Ct);
        Assert.Single(server.Plugins);
    }

    private sealed class Format : IPluginFormat
    {
        public string Id => "addon-test";

        public PluginManifest? Read(IReadOnlyCollection<string> files, Func<string, Stream> open) =>
            files.Contains("addon-test.txt") ? new PluginManifest { Id = "Tested", Name = "Tested", Version = "1.0.0", Game = "fake" } : null;
    }
}
