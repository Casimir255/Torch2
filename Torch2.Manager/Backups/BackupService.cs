using System.Collections.Concurrent;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Manager.Files;
using Torch2.Manager.Servers;

namespace Torch2.Manager.Backups;

/// <summary>
/// Makes, keeps and restores the backups of every server's worlds. It belongs to the manager and not to the game, so
/// it also works while a server is stopped or can't load its world.
/// </summary>
/// <remarks>
/// Work on a server's files takes the server's lifecycle first and the backup lock second, never the other way round.
/// </remarks>
public sealed class BackupService(
    ServerSupervisor supervisor, BackupStore store, ServerFiles files, ServerOptions options, ILogger<BackupService> logger)
    : BackgroundService, IServerHooks
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AfterStart = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromMinutes(30);
    private const long SpareBytes = 1L << 30;

    private readonly ConcurrentDictionary<string, Live> _live = new();

    /// <summary>What is only known while the manager runs.</summary>
    private sealed class Live
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);
        public volatile string? Activity;
        public string? Problem;
        public DateTime? ProblemUtc;
        public int Failures;

        /// <summary>For the second folder, which may be slow. Work on it doesn't hold up the other work.</summary>
        public SemaphoreSlim CopyLock { get; } = new(1, 1);
        public string? CopyProblem;

        /// <summary>The backup made before an update that may turn out not to exist, and the version before it.</summary>
        public (WorldBackup Backup, string? Version)? BeforeUpdate;
    }

    public override Task StartAsync(CancellationToken ct)
    {
        supervisor.Hooks = this;
        foreach (var server in supervisor.Servers.Where(s => s.Game is IWorldBackups))
            Recover(server);
        return base.StartAsync(ct);
    }

    #region Schedule

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        try
        {
            do
            {
                foreach (var server in supervisor.Servers.Where(s => s.Game is IWorldBackups))
                {
                    if (NextUtc(server) is { } next && next <= DateTime.UtcNow && LiveOf(server).Activity == null)
                        _ = CreateScheduledAsync(server, ct);
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private DateTime? NextUtc(ManagedServer server)
    {
        var settings = store.LoadState(server.Definition.Id).Options;
        if (settings.IntervalMinutes <= 0 || server.State != ServerState.Running || server.CurrentWorld is not { } world)
            return null;

        // Shortly after a start at the earliest, so a server that restarts often still gets its backups.
        var next = server.Snapshot().StateSince + AfterStart;
        var last = store.List(server.Definition.Id).FirstOrDefault(b => b.Reason == BackupReason.Scheduled && IsSame(b.World, world));
        if (last != null)
            next = Later(next, last.CreatedUtc.AddMinutes(settings.IntervalMinutes));

        var live = LiveOf(server);
        if (live is { Failures: > 0, ProblemUtc: { } failed })
            next = Later(next, failed + (live.Failures == 1 ? RetryDelay : TimeSpan.FromMinutes(settings.IntervalMinutes)));
        return next;

        static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
    }

    private async Task CreateScheduledAsync(ManagedServer server, CancellationToken ct)
    {
        try
        {
            await CreateAsync(server, server.CurrentWorld!, BackupReason.Scheduled, ct);
        }
        catch (Exception ex)
        {
            LiveOf(server).Failures++;
            Report(server, "The scheduled backup didn't work.", ex);
        }
    }

    #endregion

    #region Requests from the website

    public BackupStatus GetStatus(string serverId) => Status(Supported(serverId));

    public void BeginCreate(string serverId)
    {
        var server = Supported(serverId);
        EnsureIdle(server);
        var world = server.CurrentWorld is { } name && Directory.Exists(Game(server).GetWorldFolder(server.CreateContext(), name))
            ? name
            : throw new GameOperationException("This server has no world yet. Start it once, and try again.");
        LiveOf(server).Activity = "Saving the world";
        Begin(server, "The backup didn't work.", () => CreateAsync(server, world, BackupReason.Manual, CancellationToken.None));
    }

    public void BeginRestore(string serverId, string backupId, bool withSettings, bool withServerFiles)
    {
        var server = Supported(serverId);
        var backup = store.Get(serverId, backupId);
        EnsureIdle(server);
        LiveOf(server).Activity = "Checking the backup";
        Begin(server, "The restore didn't work.", () => RestoreAsync(server, backup, withSettings, withServerFiles && backup.HasServerFiles));
    }

    /// <summary>Adds the backup as another world and returns its name. The current world isn't touched.</summary>
    public async Task<string> OpenAsWorldAsync(string serverId, string backupId, CancellationToken ct)
    {
        var server = Supported(serverId);
        var backup = store.Get(serverId, backupId);
        EnsureIdle(server);
        var live = LiveOf(server);
        await live.Lock.WaitAsync(ct);
        try
        {
            var game = Game(server);
            var context = server.CreateContext();
            var wanted = $"{backup.World} {backup.CreatedUtc.ToLocalTime():yyyy-MM-dd HH-mm}";
            var name = wanted;
            for (var i = 2; Directory.Exists(game.GetWorldFolder(context, name)); i++)
                name = $"{wanted} ({i})";

            using var staging = new Staging(game.GetWorldFolder(context, name));
            await BackupArchive.CheckAsync(store.ZipPath(serverId, backup), staging.Unpacked, ct);
            staging.Replace(game.GetWorldFolder(context, name), game.GetCompanionFiles(context, name));
            await RefreshWorldsAsync(server);
            return name;
        }
        finally
        {
            live.Lock.Release();
        }
    }

    public void Keep(string serverId, string backupId, bool keep)
    {
        var server = Supported(serverId);
        var backup = store.Get(serverId, backupId);
        backup.Kept = keep;
        store.Update(serverId, backup);
        Notify(server);
        BeginCopy(server);
    }

    public void Delete(string serverId, string backupId)
    {
        var server = Supported(serverId);
        EnsureIdle(server);
        var backup = store.Get(serverId, backupId);
        store.Delete(serverId, backup);
        Notify(server);
        BeginOnCopies(server, second =>
        {
            store.DeleteCopy(serverId, second, backup);
            return Task.CompletedTask;
        });
    }

    /// <summary>Reads a piece of a backup's zip, for a download. Other work on the backups can go on meanwhile.</summary>
    public FilePart Read(string serverId, string backupId, long offset) => store.Read(Supported(serverId).Definition.Id, backupId, offset);

    public void SaveOptions(string serverId, BackupOptions changed)
    {
        var server = Supported(serverId);
        if (changed.IntervalMinutes is < 0 or > 7 * 24 * 60 or (> 0 and < 10))
            throw new GameOperationException("Choose between 10 minutes and a week.");
        if (changed.MaxGigabytes is < 1 or > 100_000)
            throw new GameOperationException("Choose at least 1 GB.");

        var state = store.LoadState(serverId);
        changed.SecondFolder = changed.KeepSecondFolder ? state.Options.SecondFolder : changed.SecondFolder ?? "";
        changed.KeepSecondFolder = false;
        if (changed.SecondFolder != state.Options.SecondFolder)
            changed.SecondFolder = store.CheckSecondFolder(changed.SecondFolder);
        state.Options = changed;
        store.SaveState(serverId, state);
        LiveOf(server).CopyProblem = null;
        Notify(server);
        BeginCopy(server);
    }

    public void DismissUndo(string serverId)
    {
        var state = store.LoadState(serverId);
        state.LastRestore = null;
        store.SaveState(serverId, state);
        Notify(Supported(serverId));
    }

    public async Task DeleteServerAsync(string serverId, bool deleteBackups)
    {
        var server = supervisor.Get(serverId);
        if (server.Game is IWorldBackups)
            EnsureIdle(server);
        await supervisor.DeleteAsync(serverId);
        if (server.Game is not IWorldBackups)
            return;

        if (deleteBackups)
        {
            BeginOnCopies(server, second =>
            {
                store.DeleteAllCopies(serverId, second);
                return Task.CompletedTask;
            });
            store.DeleteAll(serverId);
        }
        else if (store.List(serverId).Count > 0)
        {
            // The folder is named after an id, so this tells whose backups they are.
            var state = store.LoadState(serverId);
            state.ServerName = server.Definition.Name;
            store.SaveState(serverId, state);
        }

        _live.TryRemove(serverId, out _);
    }

    private void BeginCopy(ManagedServer server) =>
        BeginOnCopies(server, _ => store.CopyAsync(server.Definition.Id, server.Definition.Name, CancellationToken.None));

    /// <summary>Works on the second folder in the background, when there is one.</summary>
    private void BeginOnCopies(ManagedServer server, Func<string, Task> work)
    {
        var folder = store.LoadState(server.Definition.Id).Options.SecondFolder;
        if (string.IsNullOrEmpty(folder))
            return;

        var live = LiveOf(server);
        _ = Task.Run(async () =>
        {
            await live.CopyLock.WaitAsync();
            var before = live.CopyProblem;
            try
            {
                await work(folder);
                live.CopyProblem = null;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Couldn't update the backups of {Server} in {Folder}", server.Definition.Name, folder);
                live.CopyProblem = Explain(ex);
            }
            finally
            {
                live.CopyLock.Release();
            }

            if (live.CopyProblem != before)
                Notify(server);
        });
    }

    private void Begin(ManagedServer server, string failure, Func<Task> work)
    {
        Notify(server);
        _ = Task.Run(async () =>
        {
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                Report(server, failure, ex);
            }
            finally
            {
                SetActivity(server, null);
            }
        });
    }

    private void EnsureIdle(ManagedServer server)
    {
        if (LiveOf(server).Activity is { } activity)
            throw new GameOperationException($"The backups are busy: {activity}. Try again in a moment.");
    }

    #endregion

    #region Making backups

    private async Task<WorldBackup> CreateAsync(
        ManagedServer server, string world, BackupReason reason, CancellationToken ct, DateTime? restoringUtc = null, string? activity = null)
    {
        var id = server.Definition.Id;
        var live = LiveOf(server);
        await live.Lock.WaitAsync(ct);
        try
        {
            SetActivity(server, activity ?? "Saving the world");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(CaptureTimeout);
            var game = Game(server);
            var context = server.CreateContext();
            var source = game.GetWorldFolder(context, world);
            if (!Directory.Exists(source))
                throw new GameOperationException($"The world '{world}' doesn't exist.");

            store.CleanUp(id);
            EnsureSpace(store.Folder(id), 2 * SizeOf(source));

            var nowUtc = DateTime.UtcNow;
            var manifest = new BackupManifest
            {
                GameId = server.Definition.GameId,
                ServerName = server.Definition.Name,
                Settings = supervisor.GetConfiguration(id).Settings,
                Backup = new WorldBackup
                {
                    Id = BackupStore.NewId(nowUtc),
                    World = world,
                    CreatedUtc = nowUtc,
                    Reason = reason,
                    Kept = reason == BackupReason.Manual,
                    GameVersion = game.GetInstalledVersion(context),
                    RestoringUtc = restoringUtc
                }
            };

            var work = store.WorkFolder(id);
            var copy = Path.Combine(work, BackupArchive.WorldFolder);
            await CaptureAsync(server, world, source, copy, timeout.Token);

            // A restore also protects worlds that are already broken. Those are kept as they are.
            if (reason != BackupReason.BeforeRestore && !game.IsWorld(copy))
                throw new GameOperationException($"The world '{world}' is missing important files, so it wasn't backed up.");

            foreach (var (name, path) in game.GetCompanionFiles(context, world).Where(f => File.Exists(f.Value)))
            {
                Directory.CreateDirectory(Path.Combine(work, BackupArchive.CompanionFolder));
                File.Copy(path, Path.Combine(work, BackupArchive.CompanionFolder, name));
            }

            manifest.Backup.HasServerFiles = await Task.Run(() => files.CopyForBackup(server, Path.Combine(work, BackupArchive.ServerFolder)), timeout.Token);

            if (activity == null)
                SetActivity(server, "Storing and checking the backup");
            await store.AddAsync(id, work, manifest, timeout.Token);
            store.CleanUp(id);
            RemoveOld(id, manifest.Backup);
            BeginCopy(server);

            live.Problem = null;
            live.ProblemUtc = null;
            live.Failures = 0;
            logger.LogInformation("Backed up {World} of {Server} ({Reason})", world, server.Definition.Name, reason);
            return manifest.Backup;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new GameOperationException("It took too long.");
        }
        finally
        {
            TryCleanUp(id);
            if (activity == null)
                SetActivity(server, null);
            live.Lock.Release();
        }
    }

    private async Task CaptureAsync(ManagedServer server, string world, string source, string copy, CancellationToken ct)
    {
        var game = Game(server);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(copy))
                Directory.Delete(copy, recursive: true);

            var inUse = IsSame(world, server.CurrentWorld);
            if (inUse && server.State is ServerState.Starting or ServerState.Stopping)
            {
                // The game is reading or writing the world right now.
                await Task.Delay(500, ct);
                continue;
            }

            if (!inUse || server.State != ServerState.Running)
            {
                await Task.Run(() => game.CopyWorld(source, copy), ct);
                return;
            }

            try
            {
                Directory.CreateDirectory(copy);
                await game.CaptureRunningAsync(server.CreateContext(), world, copy, ct);
                return;
            }
            catch (GameOperationException) when (server.State != ServerState.Running)
            {
                // It stopped meanwhile. Its files can be copied once it is gone.
            }
        }
    }

    private void RemoveOld(string serverId, WorldBackup newest)
    {
        var settings = store.LoadState(serverId).Options;
        var undo = store.LoadState(serverId).LastRestore?.UndoId;
        foreach (var backup in BackupRetention.Expired(store.List(serverId), settings.History, DateTime.UtcNow)
                     .Concat(BackupRetention.OverLimit(store.List(serverId), settings.MaxGigabytes * (1L << 30)))
                     .Where(b => b.Id != newest.Id && b.Id != undo).DistinctBy(b => b.Id))
        {
            try
            {
                store.Delete(serverId, backup);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Couldn't remove the old backup {Id}: {Reason}", backup.Id, ex.Message);
            }
        }
    }

    private static void EnsureSpace(string folder, long bytes)
    {
        Directory.CreateDirectory(folder);
        long free;
        try
        {
            free = new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return; // A network folder, for example. Writing shows whether it fits.
        }

        if (free < bytes + SpareBytes)
            throw new GameOperationException($"The disk is almost full. It has {free / (1L << 20):N0} MB left. Free some space, then try again.");
    }

    #endregion

    #region Restoring

    private async Task RestoreAsync(ManagedServer server, WorldBackup backup, bool withSettings, bool withServerFiles)
    {
        var id = server.Definition.Id;
        var game = Game(server);
        var context = server.CreateContext();
        var folder = game.GetWorldFolder(context, backup.World);
        EnsureSpace(Path.GetDirectoryName(folder)!, 2 * backup.SizeBytes);

        // Unpacked first. If anything is wrong with the backup, nothing has been touched yet.
        using var staging = new Staging(folder);
        var manifest = await BackupArchive.CheckAsync(store.ZipPath(id, backup), staging.Unpacked, CancellationToken.None);

        var when = backup.CreatedUtc.ToLocalTime();
        string? settingsProblem = null;
        async Task ReplaceAsync()
        {
            WorldBackup? before = null;
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                before = await CreateAsync(server, backup.World, BackupReason.BeforeRestore, CancellationToken.None, backup.CreatedUtc, "Backing up the current world");

            var live = LiveOf(server);
            await live.Lock.WaitAsync();
            try
            {
                SetActivity(server, "Putting the backup in place");
                staging.Replace(folder, game.GetCompanionFiles(context, backup.World));
                files.DropWaitingIn(server, folder); // Those changes were meant for the world as it was.
                if (withServerFiles)
                    files.RestoreFromBackup(server, Path.Combine(staging.Unpacked, BackupArchive.ServerFolder));
                var state = store.LoadState(id);
                state.LastRestore = new RestoreRecord
                {
                    World = backup.World,
                    ToUtc = backup.CreatedUtc,
                    UndoId = before?.Id ?? "",
                    WithSettings = withSettings,
                    WithServerFiles = withServerFiles
                };
                store.SaveState(id, state);
            }
            finally
            {
                live.Lock.Release();
            }

            if (withSettings)
                settingsProblem = await RestoreSettingsAsync(server, manifest);
        }

        if (server.IsActive && !withServerFiles && !IsSame(backup.World, server.CurrentWorld))
        {
            await ReplaceAsync();
            await RefreshWorldsAsync(server);
        }
        else
        {
            if (server.State == ServerState.Running)
                {
                    SetActivity(server, "Warning players");
                    var countdown = new RestartCountdown(server, logger) { Why = $"to go back to {when:g}", SkipWhenEmpty = true };
                    await countdown.WaitAsync(DateTime.UtcNow + options.PlayerWarning, options.PlayerWarning);
                }
            SetActivity(server, "Stopping the server");
            await server.RunStoppedAsync(ReplaceAsync);
        }

        logger.LogInformation("Restored {World} of {Server} to {When}", backup.World, server.Definition.Name, when);
        if (settingsProblem != null)
            throw new GameOperationException($"The world was restored, but the settings weren't: {settingsProblem}");
    }

    private async Task<string?> RestoreSettingsAsync(ManagedServer server, BackupManifest manifest)
    {
        try
        {
            // What says where this server runs stays as it is now.
            var fields = server.Game.Descriptor.Settings
                .Where(f => f.Type is not (SettingType.Port or SettingType.World or SettingType.Secret) && !f.OnlyWhenCreating)
                .Select(f => f.Key).ToHashSet();
            var configuration = supervisor.GetConfiguration(server.Definition.Id);
            configuration.Settings = manifest.Settings.Where(s => fields.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value);
            await supervisor.SaveConfigurationAsync(server.Definition.Id, configuration);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't restore the settings of {Server}", server.Definition.Name);
            return Explain(ex);
        }
    }

    /// <summary>The game only looks for worlds when it is asked to.</summary>
    private async Task RefreshWorldsAsync(ManagedServer server)
    {
        if (server.CreateContext().Link == null || server.Game.Features.All(f => f.Descriptor.Id != WellKnownFeatures.Worlds))
            return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await supervisor.InvokeFeatureAsync(server.Definition.Id, new FeatureRequest { Feature = WellKnownFeatures.Worlds, Action = "list" }, timeout.Token);
        }
        catch (Exception ex) when (ex is GameOperationException or OperationCanceledException)
        {
            logger.LogDebug("{Server} didn't refresh its worlds: {Reason}", server.Definition.Name, ex.Message);
        }
    }

    /// <summary>Finishes what a manager that was ended halfway left behind.</summary>
    private void Recover(ManagedServer server)
    {
        try
        {
            store.CleanUp(server.Definition.Id);
            var game = Game(server);
            Staging.Recover(game.GetWorldFolder(server.CreateContext(), "world"));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't clean up after the last backup of {Server}", server.Definition.Name);
        }
    }

    #endregion

    #region Before changes

    public async Task<bool> BeforeInstallAsync(ManagedServer server, bool update, IProgress<string> progress, CancellationToken ct)
    {
        if (!update || server.Game is not IWorldBackups game)
            return update;

        var id = server.Definition.Id;
        var live = LiveOf(server);
        live.BeforeUpdate = null;
        var context = server.CreateContext();
        if (!store.LoadState(id).Options.BeforeUpdates || !game.UpdatesOnStart(context)
            || !NeedsBackup(server, game, context, server.CurrentWorld))
            return true;

        try
        {
            progress.Report("Backing up the world");
            var version = game.GetInstalledVersion(context);
            live.BeforeUpdate = (await CreateAsync(server, server.CurrentWorld!, BackupReason.BeforeUpdate, ct), version);
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Report(server, "The game wasn't updated, because the backup before it didn't work.", ex);
            return false;
        }
    }

    public async Task BeforeLaunchAsync(ManagedServer server, IProgress<string> progress, CancellationToken ct)
    {
        if (server.Game is not IWorldBackups game)
            return;

        var id = server.Definition.Id;
        var live = LiveOf(server);
        var context = server.CreateContext();
        var version = game.GetInstalledVersion(context);
        var state = store.LoadState(id);

        // Another server that shares the game's files may have updated them.
        var isUpdate = version != null && state.GameVersion != null && version != state.GameVersion && state.Options.BeforeUpdates;
        var isModChange = state.Options.BeforeModChanges && HasPendingMods(server, game, context);
        if (live.BeforeUpdate is { } made)
        {
            live.BeforeUpdate = null;
            if (version != null && version == made.Version && !isUpdate)
            {
                // There was no update, so there is nothing to go back from. A change of mods needs the backup too.
                if (isModChange)
                {
                    made.Backup.Reason = BackupReason.BeforeModChange;
                    store.Update(id, made.Backup);
                }
                else
                {
                    store.Delete(id, made.Backup);
                }

                Notify(server);
            }
        }
        else if ((isUpdate || isModChange) && NeedsBackup(server, game, context, server.CurrentWorld))
        {
            try
            {
                progress.Report("Backing up the world");
                await CreateAsync(server, server.CurrentWorld!, isUpdate ? BackupReason.BeforeUpdate : BackupReason.BeforeModChange, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                Report(server, $"The backup before the {(isUpdate ? "update" : "mod change")} didn't work.", ex);
            }
        }

        // The game must not change files that are being copied.
        await live.Lock.WaitAsync(ct);
        live.Lock.Release();
        if (version != null && version != state.GameVersion)
        {
            state = store.LoadState(id);
            state.GameVersion = version;
            store.SaveState(id, state);
        }
    }

    public async Task BeforeActionAsync(ManagedServer server, string feature, string action, JsonElement args, CancellationToken ct)
    {
        if (server.Game is not IWorldBackups game || feature != WellKnownFeatures.Worlds || action != "delete")
            return;

        var context = server.CreateContext();
        var name = args.TryGetProperty("worldname", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (game.GetWorlds(context).FirstOrDefault(w => IsSame(w, name)) is not { } world || IsSame(world, server.CurrentWorld))
            return; // The game refuses these by itself.

        try
        {
            // Goes on when the website stops waiting for a big world. Deleting it again then doesn't need another backup.
            if (NeedsBackup(server, game, context, world))
                await CreateAsync(server, world, BackupReason.BeforeDelete, CancellationToken.None).WaitAsync(ct);
        }
        catch (Exception ex)
        {
            throw new GameOperationException($"The world wasn't deleted, because it couldn't be backed up first. {Explain(ex)}", ex);
        }
    }

    /// <summary>False when there is no world yet, or when it hasn't changed since its last backup.</summary>
    private bool NeedsBackup(ManagedServer server, IWorldBackups game, ServerContext context, string? world)
    {
        if (world == null)
            return false;
        var folder = game.GetWorldFolder(context, world);
        if (!game.IsWorld(folder))
            return false;

        var last = store.List(server.Definition.Id).FirstOrDefault(b => IsSame(b.World, world));
        return last == null || new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Any(f => f.LastWriteTimeUtc > last.CreatedUtc);
    }

    private bool HasPendingMods(ManagedServer server, IWorldBackups game, ServerContext context)
    {
        try
        {
            return server.CurrentWorld is { } world && game.HasPendingMods(context, world);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("Couldn't read the mods chosen for {Server}: {Reason}", server.Definition.Name, ex.Message);
            return false;
        }
    }

    #endregion

    private ManagedServer Supported(string serverId)
    {
        var server = supervisor.Get(serverId);
        return server.Game is IWorldBackups ? server : throw new GameOperationException("This game's worlds can't be backed up yet.");
    }

    private static IWorldBackups Game(ManagedServer server) => (IWorldBackups)server.Game;

    private Live LiveOf(ManagedServer server) => _live.GetOrAdd(server.Definition.Id, _ => new Live());

    private BackupStatus Status(ManagedServer server)
    {
        var id = server.Definition.Id;
        var live = LiveOf(server);
        var state = store.LoadState(id);
        var backups = store.List(id);
        return new BackupStatus
        {
            World = server.CurrentWorld ?? "",
            Options = state.Options,
            Backups = backups,
            NextUtc = NextUtc(server),
            Activity = live.Activity,
            Problem = live.Problem,
            ProblemUtc = live.ProblemUtc,
            CopyProblem = live.CopyProblem,
            LastRestore = state.LastRestore is { } restore && (restore.UndoId.Length == 0 || backups.Any(b => b.Id == restore.UndoId)) ? restore : null,
            Folder = store.Folder(id)
        };
    }

    private void SetActivity(ManagedServer server, string? activity)
    {
        LiveOf(server).Activity = activity;
        Notify(server);
    }

    private void Report(ManagedServer server, string what, Exception ex)
    {
        logger.LogError(ex, "{Server}: {What}", server.Definition.Name, what);
        var live = LiveOf(server);
        live.Problem = $"{what} {Explain(ex)}";
        live.ProblemUtc = DateTime.UtcNow;
        Notify(server);
    }

    private static string Explain(Exception ex) => ex switch
    {
        GameOperationException => ex.Message,
        UnauthorizedAccessException or IOException => $"A file couldn't be read or written: {ex.Message}",
        OperationCanceledException => "It took too long.",
        _ => "The manager's log has the details."
    };

    private void Notify(ManagedServer server)
    {
        try
        {
            supervisor.RaiseEvent(new ServerEvent
            {
                ServerId = server.Definition.Id,
                Name = ServerEvents.Backups,
                Payload = JsonSerializer.SerializeToElement(Status(server), MachineProtocol.JsonOptions)
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Couldn't report the backups of {Server}", server.Definition.Name);
        }
    }

    private void TryCleanUp(string serverId)
    {
        try
        {
            store.CleanUp(serverId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Couldn't clean up after a backup: {Reason}", ex.Message);
        }
    }

    private static long SizeOf(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    private static bool IsSame(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
