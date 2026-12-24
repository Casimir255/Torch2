using System.IO.Compression;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Manager.Backups;
using Torch2.Manager.Servers;
using static Torch2.Manager.Tests.TestEnvironment;

namespace Torch2.Manager.Tests;

public sealed class BackupTests : IAsyncDisposable
{
    private readonly TestEnvironment _env = new();
    private readonly BackupService _backups;

    public BackupTests() => _backups = _env.CreateBackups();

    public ValueTask DisposeAsync() => _env.DisposeAsync();

    private string World(ManagedServer server, string name = "Home") => Path.Combine(_env.Store.DataDirectory(server.Definition.Id), "Worlds", name);

    private static string Read(string world) => File.ReadAllText(Path.Combine(world, "world.txt"));

    private async Task<ManagedServer> CreateWithWorldAsync(string text = "first", int port = 1000)
    {
        var server = await _env.CreateAsync(port: port);
        Directory.CreateDirectory(Path.Combine(World(server), "Storage", "mod"));
        Directory.CreateDirectory(Path.Combine(World(server), "Backup", "old"));
        File.WriteAllText(Path.Combine(World(server), "world.txt"), text);
        File.WriteAllText(Path.Combine(World(server), "Storage", "mod", "data.xml"), "mod data");
        File.WriteAllText(Path.Combine(World(server), "Backup", "old", "world.txt"), "old");
        return server;
    }

    private BackupStatus Status(ManagedServer server) => _backups.GetStatus(server.Definition.Id);

    private async Task<BackupStatus> DoneAsync(ManagedServer server)
    {
        await WaitAsync(() => Status(server).Activity == null, $"the backups, which are at: {Status(server).Activity}");
        return Status(server);
    }

    private async Task<WorldBackup> BackUpAsync(ManagedServer server)
    {
        _backups.BeginCreate(server.Definition.Id);
        var status = await DoneAsync(server);
        Assert.Null(status.Problem);
        return status.Backups[0];
    }

    private async Task<BackupStatus> RestoreAsync(ManagedServer server, string backupId, bool withSettings = false, bool withServerFiles = false)
    {
        _backups.BeginRestore(server.Definition.Id, backupId, withSettings, withServerFiles);
        return await DoneAsync(server);
    }

    [Fact]
    public async Task StoppedServer_IsBackedUpWithoutTheGamesOldSaves()
    {
        var server = await CreateWithWorldAsync();
        var backup = await BackUpAsync(server);

        Assert.True(backup.Kept);
        Assert.Equal(BackupReason.Manual, backup.Reason);
        using var zip = ZipFile.OpenRead(_env.BackupStore.ZipPath(server.Definition.Id, backup));
        Assert.Equal(["World/Storage/mod/data.xml", "World/world.txt", "backup.json"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(_env.BackupStore.WorkFolder(server.Definition.Id)));
    }

    [Fact]
    public async Task RunningServer_SavesFirst_AndRestoreRestartsIt_AndUndoGoesBack()
    {
        var server = await CreateWithWorldAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
        var backup = await BackUpAsync(server);

        File.WriteAllText(Path.Combine(World(server), "world.txt"), "griefed");
        File.WriteAllText(Path.Combine(World(server), "extra.txt"), "new file");
        var status = await RestoreAsync(server, backup.Id);

        Assert.Null(status.Problem);
        Assert.Equal("saved while running", Read(World(server)));
        Assert.False(File.Exists(Path.Combine(World(server), "extra.txt")));
        await WaitForAsync(server, ServerState.Running);
        lock (_env.Events)
            Assert.Contains(_env.Events, e => e.Name == "announced");

        Assert.Equal(backup.CreatedUtc, status.LastRestore!.ToUtc);
        await RestoreAsync(server, status.LastRestore.UndoId);
        Assert.Equal("griefed", Read(World(server)));
        Assert.True(File.Exists(Path.Combine(World(server), "extra.txt")));
        Assert.False(Directory.Exists(Path.Combine(_env.Store.DataDirectory(server.Definition.Id), ".restore")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServerFiles_OnlyGoBackWhenAsked(bool withServerFiles)
    {
        var server = await CreateWithWorldAsync();
        var root = _env.Store.DataDirectory(server.Definition.Id);
        var (plugin, mod) = (Path.Combine(root, "Plugin.cfg"), Path.Combine(root, "Config", "Storage", "mod", "mod.cfg"));
        Directory.CreateDirectory(Path.GetDirectoryName(mod)!);
        File.WriteAllText(plugin, "old");
        File.WriteAllText(mod, "old");
        var backup = await BackUpAsync(server);
        Assert.True(backup.HasServerFiles);
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        File.WriteAllText(plugin, "new");
        File.WriteAllText(mod, "new");
        _env.Files.Save(server, new() { Path = "Worlds/Home/Storage/mod/data.xml", Text = "waits", AtNextStart = true });
        var status = await RestoreAsync(server, backup.Id, withServerFiles: withServerFiles);

        Assert.Null(status.Problem);
        var expected = withServerFiles ? "old" : "new";
        Assert.Equal((expected, expected), (File.ReadAllText(plugin), File.ReadAllText(mod)));
        Assert.Equal("mod data", File.ReadAllText(Path.Combine(World(server), "Storage", "mod", "data.xml")));

        Assert.Equal(withServerFiles, status.LastRestore!.WithServerFiles);
        await RestoreAsync(server, status.LastRestore.UndoId, withServerFiles: withServerFiles);
        Assert.Equal("new", File.ReadAllText(plugin));
    }

    [Fact]
    public async Task FailedSave_IsReported_AndLeavesNothingBehind()
    {
        _env.Game.Version = "1";
        _env.Game.FailCopy = true;
        var server = await CreateWithWorldAsync();
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);

        _backups.BeginCreate(server.Definition.Id);
        var status = await DoneAsync(server);

        Assert.Contains("The disk is on fire.", status.Problem);
        Assert.Empty(status.Backups);
        Assert.Equal(ServerState.Running, server.State);
    }

    [Fact]
    public async Task DamagedBackup_TouchesNothing()
    {
        var server = await CreateWithWorldAsync();
        var backup = await BackUpAsync(server);
        File.WriteAllText(Path.Combine(World(server), "world.txt"), "second");
        var zip = _env.BackupStore.ZipPath(server.Definition.Id, backup);
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            archive.GetEntry("World/world.txt")!.Delete();
            using var writer = new StreamWriter(archive.CreateEntry("World/world.txt").Open());
            writer.Write("changed");
        }

        var status = await RestoreAsync(server, backup.Id);

        Assert.Contains("damaged", status.Problem);
        Assert.Equal("second", Read(World(server)));
        Assert.Single(status.Backups);
    }

    [Fact]
    public async Task Restore_IsStoppedWhenTheCurrentWorldCantBeBackedUp()
    {
        var server = await CreateWithWorldAsync();
        var backup = await BackUpAsync(server);
        File.WriteAllText(Path.Combine(World(server), "world.txt"), "second");
        _env.Game.FailStoppedCopy = true;

        var status = await RestoreAsync(server, backup.Id);

        Assert.NotNull(status.Problem);
        Assert.Equal("second", Read(World(server)));
    }

    [Fact]
    public async Task Restore_BringsBackSettingsOnlyWhenAsked_AndModsAlways()
    {
        var server = await CreateWithWorldAsync();
        var id = server.Definition.Id;
        var mods = Path.Combine(_env.Store.DataDirectory(id), "Mods", "Home.json");
        await SetAsync("motd", "old");
        var backup = await BackUpAsync(server);
        await SetAsync("motd", "new");
        await SetAsync("port", 2000);
        Directory.CreateDirectory(Path.GetDirectoryName(mods)!);
        File.WriteAllText(mods, "chosen later");

        var undo = (await RestoreAsync(server, backup.Id)).LastRestore!.UndoId;
        Assert.Equal("new", server.Definition.Settings.GetString("motd"));
        Assert.False(File.Exists(mods));

        await RestoreAsync(server, undo);
        Assert.Equal("chosen later", File.ReadAllText(mods));

        Assert.Null((await RestoreAsync(server, backup.Id, withSettings: true)).Problem);
        Assert.Equal("old", server.Definition.Settings.GetString("motd"));
        Assert.Equal(2000, server.Definition.Settings.GetInt("port"));

        async Task SetAsync(string key, object value)
        {
            var configuration = _env.Supervisor.GetConfiguration(id);
            configuration.Settings = new() { [key] = System.Text.Json.JsonSerializer.SerializeToElement(value) };
            await _env.Supervisor.SaveConfigurationAsync(id, configuration);
        }
    }

    [Fact]
    public async Task DeletedWorld_ComesBackWithNothingToUndo()
    {
        var server = await CreateWithWorldAsync();
        var backup = await BackUpAsync(server);
        Directory.Delete(World(server), recursive: true);

        var status = await RestoreAsync(server, backup.Id);

        Assert.Equal("first", Read(World(server)));
        Assert.Equal("", status.LastRestore!.UndoId);
        Assert.Single(status.Backups);
    }

    [Fact]
    public async Task OpenAsWorld_LeavesTheCurrentWorldAlone()
    {
        var server = await CreateWithWorldAsync();
        var backup = await BackUpAsync(server);
        File.WriteAllText(Path.Combine(World(server), "world.txt"), "second");

        var first = await _backups.OpenAsWorldAsync(server.Definition.Id, backup.Id, CancellationToken.None);
        var second = await _backups.OpenAsWorldAsync(server.Definition.Id, backup.Id, CancellationToken.None);

        Assert.NotEqual(first, second);
        Assert.Equal("first", Read(World(server, first)));
        Assert.Equal("second", Read(World(server)));
    }

    [Fact]
    public async Task Update_KeepsABackupOnlyWhenTheGameChanged()
    {
        _env.Game.Version = "1";
        var server = await CreateWithWorldAsync();
        await StartAndStopAsync(server);
        Assert.Empty(Status(server).Backups);

        _env.Game.Install = _ =>
        {
            _env.Game.Version = "2";
            return Task.CompletedTask;
        };
        await StartAndStopAsync(server);
        var backup = Assert.Single(Status(server).Backups);
        Assert.Equal((BackupReason.BeforeUpdate, "1"), (backup.Reason, backup.GameVersion));
    }

    [Fact]
    public async Task Update_IsSkippedWhenTheBackupFails()
    {
        _env.Game.Version = "1";
        _env.Game.FailStoppedCopy = true;
        var server = await CreateWithWorldAsync();
        Assert.False(await _backups.BeforeInstallAsync(server, true, new Progress<string>(), CancellationToken.None));
        Assert.Contains("wasn't updated", Status(server).Problem);
    }

    [Fact]
    public async Task ModChange_GetsABackup()
    {
        _env.Game.HasNewMods = true;
        _env.Game.Version = "1";
        var server = await CreateWithWorldAsync();
        await StartAndStopAsync(server);
        Assert.Equal(BackupReason.BeforeModChange, Assert.Single(Status(server).Backups).Reason);
    }

    [Fact]
    public async Task DeletedServer_KeepsItsBackupsUnlessAsked()
    {
        var first = await CreateWithWorldAsync();
        var second = await CreateWithWorldAsync(port: 1001);
        await BackUpAsync(first);
        await BackUpAsync(second);

        await _backups.DeleteServerAsync(first.Definition.Id, deleteBackups: false);
        await _backups.DeleteServerAsync(second.Definition.Id, deleteBackups: true);

        Assert.Single(_env.BackupStore.List(first.Definition.Id));
        Assert.Equal("Server", _env.BackupStore.LoadState(first.Definition.Id).ServerName);
        Assert.False(Directory.Exists(_env.BackupStore.Folder(second.Definition.Id)));
    }

    private string Second => Path.Combine(_env.Folder, "second");

    private string[] Copies(ManagedServer server) => Directory.Exists(_env.BackupStore.CopyFolder(server.Definition.Id, Second))
        ? [.. Directory.GetFiles(_env.BackupStore.CopyFolder(server.Definition.Id, Second), "*.zip").Select(f => Path.GetFileNameWithoutExtension(f)).Order()]
        : [];

    [Fact]
    public async Task SecondFolder_GetsEveryBackup_AndSurvivesLosingTheFirst()
    {
        var server = await CreateWithWorldAsync();
        var id = server.Definition.Id;
        var first = await BackUpAsync(server);
        _backups.SaveOptions(id, new BackupOptions { SecondFolder = Second });
        await WaitAsync(() => Copies(server).Length == 1, "the copy of the backup that was there");
        var second = await BackUpAsync(server);
        await WaitAsync(() => Copies(server).Length == 2, "the copy of the new backup");

        _backups.Delete(id, second.Id);
        await WaitAsync(() => Copies(server).Length == 1, "the copy to go too");
        Assert.Equal([first.Id], Copies(server));

        // As if the first folder's drive broke. Its copy stays, and gets company.
        File.Delete(_env.BackupStore.ZipPath(id, first));
        await BackUpAsync(server);
        await WaitAsync(() => Copies(server).Length == 2, "both copies");
        Assert.Contains(first.Id, Copies(server));

        // Copies are normal backups again once they are put back.
        File.Copy(Path.Combine(_env.BackupStore.CopyFolder(id, Second), first.Id + ".zip"), _env.BackupStore.ZipPath(id, first));
        Assert.Contains(Status(server).Backups, b => b.Id == first.Id);

        await _backups.DeleteServerAsync(id, deleteBackups: true);
        await WaitAsync(() => !Directory.Exists(_env.BackupStore.CopyFolder(id, Second)), "all copies to go");
    }

    [Fact]
    public async Task SecondFolder_ThatStopsWorking_DoesntFailTheBackup()
    {
        var server = await CreateWithWorldAsync();
        _backups.SaveOptions(server.Definition.Id, new BackupOptions { SecondFolder = Second });
        await WaitAsync(() => Directory.Exists(_env.BackupStore.CopyFolder(server.Definition.Id, Second)), "the first copy");
        await Task.Delay(300);
        Directory.Delete(Second, recursive: true);
        File.WriteAllText(Second, "in the way");

        await BackUpAsync(server);
        await WaitAsync(() => Status(server).CopyProblem != null, "the problem");
        Assert.Single(Status(server).Backups);

        File.Delete(Second);
        await BackUpAsync(server);
        await WaitAsync(() => Status(server).CopyProblem == null && Copies(server).Length == 2, "both copies");
    }

    [Fact]
    public async Task SecondFolder_StaysWhenOnlyTheOtherOptionsChange()
    {
        var id = (await CreateWithWorldAsync()).Definition.Id;
        _backups.SaveOptions(id, new BackupOptions { SecondFolder = Second });
        _backups.SaveOptions(id, new BackupOptions { SecondFolder = Second + "2", MaxGigabytes = 25, KeepSecondFolder = true });
        var options = _backups.GetStatus(id).Options;
        Assert.Equal(25, options.MaxGigabytes);
        Assert.Equal(Second, options.SecondFolder);
        Assert.False(Directory.Exists(Second + "2"));
    }

    [Fact]
    public async Task SecondFolder_HasToBeUsable()
    {
        var id = (await CreateWithWorldAsync()).Definition.Id;
        foreach (var folder in new[] { "backups", Path.Combine(_env.Folder, "Backups"), Path.Combine(_env.Folder, "Backups", "x") })
            Assert.Throws<GameOperationException>(() => _backups.SaveOptions(id, new BackupOptions { SecondFolder = folder }));
        Assert.Equal("", _backups.GetStatus(id).Options.SecondFolder);
    }

    [Fact]
    public async Task List_SurvivesALostDescription()
    {
        var server = await CreateWithWorldAsync();
        var backup = await BackUpAsync(server);
        File.Delete(Path.ChangeExtension(_env.BackupStore.ZipPath(server.Definition.Id, backup), ".json"));
        Assert.Equal(backup.CreatedUtc, Assert.Single(Status(server).Backups).CreatedUtc);
    }

    [Fact]
    public void InterruptedRestore_PutsTheOldWorldBack()
    {
        var world = Path.Combine(_env.Folder, "server", "Worlds", "Home");
        var old = Path.Combine(_env.Folder, "server", ".restore", "old", "Home");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "world.txt"), "first");

        Staging.Recover(world);

        Assert.Equal("first", Read(world));
        Assert.False(Directory.Exists(Path.Combine(_env.Folder, "server", ".restore")));
    }

    [Theory]
    [InlineData(BackupHistory.Light, 180, 11)]
    [InlineData(BackupHistory.Normal, 60, 35)]
    [InlineData(BackupHistory.Long, 60, 90)]
    public void History_StaysWithinItsLimitAndReachesBack(BackupHistory history, int minutes, int limit)
    {
        var start = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var backups = new List<WorldBackup>();
        for (var now = start; now < start.AddDays(150); now = now.AddMinutes(minutes))
        {
            backups.Add(new WorldBackup { World = "Home", CreatedUtc = now });
            backups.RemoveAll(BackupRetention.Expired(backups, history, now).Contains);
            Assert.True(backups.Count <= limit + 2, $"{backups.Count} backups at {now}");
        }

        var oldest = (start.AddDays(150) - backups.Min(b => b.CreatedUtc)).TotalDays;
        var expected = history switch { BackupHistory.Light => 2, BackupHistory.Normal => 21, _ => 77 };
        Assert.True(oldest >= expected, $"The oldest is {oldest:0.0} days old");
    }

    [Fact]
    public void Limits_NeverRemoveKeptOrTheNewest()
    {
        var now = DateTime.UtcNow;
        var backups = Enumerable.Range(0, 10)
            .Select(i => new WorldBackup { World = "Home", CreatedUtc = now.AddHours(-i), SizeBytes = 100, Kept = i == 9, Reason = i == 8 ? BackupReason.BeforeUpdate : BackupReason.Scheduled })
            .ToList();

        Assert.Equal([backups[7], backups[6]], BackupRetention.OverLimit(backups, 800));
        Assert.Equal(6, BackupRetention.OverLimit(backups, 0).Count);

        var safety = new WorldBackup { World = "Home", CreatedUtc = now.AddDays(-15), Reason = BackupReason.BeforeRestore };
        Assert.Equal([safety], BackupRetention.Expired([safety, new() { World = "Home", CreatedUtc = safety.CreatedUtc, Kept = true, Reason = BackupReason.Manual }], BackupHistory.Normal, now));
    }

    private static async Task StartAndStopAsync(ManagedServer server)
    {
        await server.StartAsync(LaunchMode.Normal);
        await WaitForAsync(server, ServerState.Running);
        await server.StopAsync();
    }
}
