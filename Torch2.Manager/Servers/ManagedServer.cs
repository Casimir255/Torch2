using System.Net.NetworkInformation;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Torch2.API.DTOs.Logs;
using Torch2.API.Games;
using Torch2.API.Links;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.Manager.Files;
using Torch2.Manager.Plugins;

namespace Torch2.Manager.Servers;

/// <summary>Runs one server: installs it, starts it, watches its process and restarts it after a crash.</summary>
public sealed class ManagedServer(
    ServerDefinition definition,
    IGameModule game,
    ServerStore store,
    InstallUsage installs,
    ServerPlugins plugins,
    ServerFiles files,
    ServerOptions options,
    Action<ManagedServer> upgrade,
    Func<IServerHooks?> hooks,
    ILogger logger)
{
    private const int LogHistorySize = 500;

    // Counting checks instead of time keeps a computer that slept from looking like a frozen game.
    private const int FreezeChecks = 12;

    // On Linux, Ctrl+C and closing the terminal also reach the servers, which ends them before they can save. A session
    // of their own keeps them out of it. setsid becomes the server, so the process id stays the same.
    private static readonly string? OwnSessionCommand = OperatingSystem.IsWindows()
        ? null
        : new[] { "/usr/bin/setsid", "/bin/setsid" }.FirstOrDefault(File.Exists);

    // Only one of start, stop and restart works on the server at a time.
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _sync = new();
    private readonly LogHistory _log = new(LogHistorySize);
    private readonly Queue<DateTime> _crashes = new();

    private ServerState _state = ServerState.Stopped;
    private DateTime _stateSince = DateTime.UtcNow;
    private string? _message;

    private Process? _process;
    private TextWriter? _input;
    private ServerLinkHost? _link;
    private LaunchMode _mode;
    private string? _runningWorld;
    private List<PluginReport> _pluginReports = [];
    private bool _stopRequested;
    private int _stopRequests;
    private bool _detached;
    private DateTime _startedUtc;
    private int _failedStarts;
    private bool _reportsAlive;
    private int _silentChecks;
    private string? _frozen;
    private TaskCompletionSource _exited = Completed();
    private CancellationTokenSource _startCancellation = new();

    public event Action<ManagedServer>? Changed;
    public event Action<ServerEvent>? EventRaised;

    public ServerDefinition Definition => definition;
    public IGameModule Game => game;

    public ServerState State
    {
        get { lock (_sync) return _state; }
    }

    /// <summary>True from the moment a start is accepted until the process is gone.</summary>
    public bool IsActive => State is not (ServerState.Stopped or ServerState.Crashed or ServerState.Failed) || HasProcess;

    /// <summary>When the game started, for as long as its process runs.</summary>
    public DateTime StartedUtc
    {
        get { lock (_sync) return _startedUtc; }
    }

    /// <summary>Null while the server is off.</summary>
    public int? ProcessId
    {
        get { lock (_sync) return _process?.Id; }
    }

    private bool HasProcess
    {
        get { lock (_sync) return _process != null; }
    }

    public ServerSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new ServerSnapshot
            {
                Id = definition.Id,
                GameId = definition.GameId,
                Name = definition.Name,
                State = _state,
                StateSince = _stateSince,
                Message = _message,
                Port = Ports().Select(p => (int?)p).FirstOrDefault(),
                World = ChosenWorld,
                AutoStart = definition.AutoStart,
                RestartOnCrash = definition.RestartOnCrash,
                Plugins = definition.Plugins
            };
        }
    }

    /// <summary>The world the server runs, or will run when it starts. Null for games without worlds.</summary>
    public string? CurrentWorld
    {
        get
        {
            lock (_sync)
                return _process != null && _mode == LaunchMode.Normal ? _runningWorld ?? ChosenWorld : ChosenWorld;
        }
    }

    private string? ChosenWorld => game.Descriptor.Settings
        .Where(setting => setting.Type == SettingType.World)
        .Select(setting => definition.Settings.GetString(setting.Key))
        .FirstOrDefault();

    public IEnumerable<int> Ports() =>
        game.Descriptor.Settings
            .Where(setting => setting.Type == SettingType.Port)
            .Select(setting => definition.Settings.GetInt(setting.Key))
            .OfType<int>();

    /// <summary>What the server said about its plugins since it started.</summary>
    public IReadOnlyCollection<PluginReport> PluginReports
    {
        get { lock (_sync) return _pluginReports; }
    }

    public LogLine[] LogHistory()
    {
        lock (_sync)
            return _log.ToArray();
    }

    public ServerContext CreateContext()
    {
        lock (_sync)
        {
            return new ServerContext
            {
                Id = definition.Id,
                Name = definition.Name,
                DataDirectory = store.DataDirectory(definition.Id),
                Settings = definition.Settings,
                Link = _link,
                WriteInput = _input is { } input ? input.WriteLineAsync : null,
                WriteLog = text => AddLog("Install", text.StartsWith("Error", StringComparison.OrdinalIgnoreCase) ? "Error" : "Info", text)
            };
        }
    }

    public void NotifyChanged() => Changed?.Invoke(this);

    /// <summary>Tells the website, and the server itself when it runs, that the settings changed.</summary>
    public async Task OnSettingsSavedAsync()
    {
        NotifyChanged();
        var context = CreateContext();
        if (context.Link == null)
            return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await context.Link.RequestAsync(LinkNames.Settings, game.CreateLaunch(context, _mode).Environment, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug("{Server} didn't take the new settings: {Reason}", definition.Name, ex.Message);
        }
    }

    /// <summary>Installs and starts the server. Failures end up in the server's state.</summary>
    /// <param name="keepTrying">For starts that nobody is watching: a failed start is tried again later.</param>
    public Task StartAsync(LaunchMode mode, bool update = true, bool keepTrying = false, CancellationToken cancelled = default) =>
        StartAsync(mode, update, keepTrying, null, cancelled);

    /// <param name="stopRequests">The second half of a restart passes what it saw at the beginning, so a stop in between counts.</param>
    private async Task StartAsync(LaunchMode mode, bool update, bool keepTrying, int? stopRequests, CancellationToken cancelled)
    {
        await _lifecycle.WaitAsync();
        try
        {
            if (cancelled.IsCancellationRequested)
                return;

            if (HasProcess)
            {
                if (mode == LaunchMode.Normal && State == ServerState.Ready)
                    await StartGameAsync();
                return;
            }

            CancellationToken ct;
            lock (_sync)
            {
                if (stopRequests != null && stopRequests != _stopRequests)
                    return;
                _startCancellation.Cancel(); // A restart that is still waiting isn't needed any more.
                _startCancellation = new CancellationTokenSource();
                ct = _startCancellation.Token;
                _stopRequested = false;
            }

            try
            {
                upgrade(this);
                SetState(ServerState.Installing, "Checking game files");
                var progress = new DirectProgress(text => SetState(ServerState.Installing, text));
                if (hooks() is { } before)
                    update = await before.BeforeInstallAsync(this, update, progress, ct);
                await game.InstallAsync(CreateContext(), update, progress, ct);
                ct.ThrowIfCancellationRequested();
                await PreparePluginsAsync(progress, ct);
                ct.ThrowIfCancellationRequested();
                if (hooks() is { } after)
                    await after.BeforeLaunchAsync(this, progress, ct);
                ct.ThrowIfCancellationRequested();
                files.ApplyWaiting(this);

                WarnAboutUsedPorts();
                SetState(ServerState.Starting);
                Launch(mode);
                _failedStarts = 0;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                installs.Release(definition.Id);
                SetState(ServerState.Stopped);
            }
            catch (Exception ex)
            {
                installs.Release(definition.Id);
                logger.LogError(ex, "Couldn't start {Server}", definition.Name);
                if (keepTrying)
                    TryAgainLater(mode, ex.Message, ct);
                else
                    SetState(ServerState.Failed, ex.Message);
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private void TryAgainLater(LaunchMode mode, string reason, CancellationToken ct)
    {
        var delay = options.StartRetryDelays[Math.Min(_failedStarts++, options.StartRetryDelays.Length - 1)];
        SetState(ServerState.Failed, $"{reason} Trying again in {RestartCountdown.Describe(delay)}.");
        StartLater(mode, delay, ct);
    }

    /// <summary>Only a warning, because the other program may use the port in a way that doesn't get in the way.</summary>
    private void WarnAboutUsedPorts()
    {
        try
        {
            var network = IPGlobalProperties.GetIPGlobalProperties();
            var used = network.GetActiveUdpListeners().Concat(network.GetActiveTcpListeners()).Select(l => l.Port).ToHashSet();
            foreach (var port in Ports().Where(used.Contains))
                AddLog("Manager", "Warn", $"Another program on this machine already uses port {port}. If players can't join, choose another port.");
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
            logger.LogDebug(ex, "Couldn't check the ports of {Server}", definition.Name);
        }
    }

    private void StartLater(LaunchMode mode, TimeSpan delay, CancellationToken ct) => _ = Task.Run(async () =>
    {
        try
        {
            await Task.Delay(delay, ct);
            await StartAsync(mode, keepTrying: true, cancelled: ct);
        }
        catch (OperationCanceledException)
        {
            // Someone stopped or started the server first.
        }
    });

    public Task StopAsync()
    {
        CountStopRequest();
        return StopForNowAsync();
    }

    private async Task StopForNowAsync()
    {
        CancelStart();
        await _lifecycle.WaitAsync();
        try
        {
            await StopProcessAsync();
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// Stops the server, does the work while nothing can start it, and then starts it again if it was on. It is also
    /// started again when the work fails.
    /// </summary>
    public async Task RunStoppedAsync(Func<Task> work)
    {
        LaunchMode? mode = State switch
        {
            ServerState.Running or ServerState.Starting or ServerState.Installing => LaunchMode.Normal,
            ServerState.Ready => LaunchMode.Setup,
            _ => null
        };
        var stopRequests = StopRequests;
        try
        {
            CancelStart();
            await _lifecycle.WaitAsync();
            try
            {
                await StopProcessAsync();
                if (HasProcess)
                    throw new GameOperationException("The server couldn't be stopped.");
                await work();
            }
            finally
            {
                _lifecycle.Release();
            }
        }
        finally
        {
            if (mode != null)
                await StartAsync(mode.Value, update: true, keepTrying: false, stopRequests, CancellationToken.None);
        }
    }

    private async Task StopProcessAsync()
    {
        if (!HasProcess)
        {
            if (State != ServerState.Stopped)
                SetState(ServerState.Stopped);
            return;
        }

        SetState(ServerState.Stopping);
        var asked = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            asked = await game.RequestStopAsync(CreateContext(), timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning("{Server} couldn't be asked to stop: {Reason}", definition.Name, ex.Message);
        }

        if (asked && await ExitedWithinAsync(options.StopTimeout))
            return;

        if (asked)
            logger.LogWarning("{Server} took too long to stop, so it was ended", definition.Name);
        EndProcess();
        await ExitedWithinAsync(TimeSpan.FromSeconds(10));
    }

    /// <param name="keepTrying">For restarts that nobody is watching: a failed start is tried again later.</param>
    public async Task RestartAsync(bool keepTrying = false)
    {
        var stopRequests = StopRequests;
        await StopForNowAsync();
        await StartAsync(LaunchMode.Normal, update: true, keepTrying, stopRequests, CancellationToken.None);
    }

    /// <summary>Ends the process at once, even while another operation is waiting for it.</summary>
    public void Kill()
    {
        CountStopRequest();
        CancelStart();
        EndProcess();
    }

    /// <summary>Finds the server's process again after the manager restarted.</summary>
    public bool TryReattach()
    {
        if (store.LoadProcess(definition.Id) is not { } saved)
            return false;

        try
        {
            var process = Process.GetProcessById(saved.ProcessId);

            // Process ids are reused, so the start time has to match as well.
            if (!process.HasExited && Math.Abs((process.StartTime.ToUniversalTime() - saved.StartedUtc).TotalSeconds) < 2)
            {
                var spec = game.CreateLaunch(CreateContext(), saved.Mode);
                if (spec.InstallDirectory != null)
                    installs.Reserve(spec.InstallDirectory, definition.Id);

                Watch(process, saved, spec);
                SetState(spec.UsesLink ? ServerState.Starting : ServerState.Running, spec.UsesLink ? "Reconnecting" : null);
                logger.LogInformation("Found {Server} still running", definition.Name);
                return true;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // The process is gone, or its id now belongs to something else.
        }

        store.SaveProcess(definition.Id, null);
        return false;
    }

    /// <summary>Leaves the process running and lets go of it.</summary>
    public void Detach()
    {
        lock (_sync)
        {
            _stopRequested = true;
            _detached = true;
            _startCancellation.Cancel();
            _link?.Dispose();
        }
    }

    private async Task StartGameAsync()
    {
        try
        {
            var progress = new DirectProgress(text => SetState(ServerState.Ready, text));
            await PreparePluginsAsync(progress, CancellationToken.None);
            if (hooks() is { } before)
                await before.BeforeLaunchAsync(this, progress, CancellationToken.None);
            files.ApplyWaiting(this);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var context = CreateContext();
            await context.Link!.RequestAsync(LinkNames.Start, game.CreateLaunch(context, LaunchMode.Normal).Environment, timeout.Token);
            lock (_sync)
            {
                _mode = LaunchMode.Normal;
                _runningWorld = ChosenWorld;
                _startedUtc = DateTime.UtcNow;
            }
        }
        catch (Exception ex)
        {
            SetState(ServerState.Ready, $"The game couldn't be started: {ex.Message}");
        }
    }

    private Task PreparePluginsAsync(IProgress<string> progress, CancellationToken ct) =>
        game.Descriptor.SupportsPlugins ? plugins.PrepareAsync(definition, CreateContext(), progress, ct) : Task.CompletedTask;

    private void Launch(LaunchMode mode)
    {
        var context = CreateContext();
        Directory.CreateDirectory(context.DataDirectory);
        var spec = game.CreateLaunch(context, mode);

        var ownSession = OwnSessionCommand is { } command && File.Exists(spec.FileName) ? command : null;
        var info = new ProcessStartInfo(ownSession ?? spec.FileName)
        {
            WorkingDirectory = spec.WorkingDirectory.Length > 0 ? spec.WorkingDirectory : context.DataDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = !spec.UsesLink,
            RedirectStandardOutput = !spec.UsesLink,
            RedirectStandardError = !spec.UsesLink
        };
        if (ownSession != null)
            info.ArgumentList.Add(spec.FileName);
        foreach (var argument in spec.Arguments)
            info.ArgumentList.Add(argument);
        foreach (var (key, value) in spec.Environment)
            info.Environment[key] = value;

        var saved = new RunningProcess
        {
            Pipe = $"torch2-{Guid.NewGuid():N}",
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            Mode = mode,
            World = ChosenWorld
        };
        if (spec.UsesLink)
        {
            info.Environment[LinkEnvironment.Pipe] = saved.Pipe;
            info.Environment[LinkEnvironment.Token] = saved.Token;
        }

        var process = Process.Start(info) ?? throw new GameOperationException("The server's process didn't start.");
        saved.ProcessId = process.Id;
        try
        {
            saved.StartedUtc = process.StartTime.ToUniversalTime();
            store.SaveProcess(definition.Id, saved);
        }
        catch (InvalidOperationException)
        {
            // It has already exited. Watch reports that.
        }

        // Set before watching, because a process that exits at once must not be overwritten with "running".
        if (!spec.UsesLink)
        {
            SetState(ServerState.Running);
            lock (_sync)
                _input = TextWriter.Synchronized(process.StandardInput);
        }

        Watch(process, saved, spec);
        logger.LogInformation("Started {Server} (process {ProcessId})", definition.Name, saved.ProcessId);

        if (!spec.UsesLink)
        {
            _ = PumpOutputAsync(process.StandardOutput, "Info");
            _ = PumpOutputAsync(process.StandardError, "Error");
        }
    }

    private void Watch(Process process, RunningProcess saved, LaunchSpec spec)
    {
        lock (_sync)
        {
            _process = process;
            _mode = saved.Mode;
            _runningWorld = saved.World;
            _startedUtc = saved.StartedUtc;
            _exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _reportsAlive = false;
            _silentChecks = 0;
            _frozen = null;
            if (spec.UsesLink)
            {
                _ = WatchForFreezeAsync(_exited.Task);
                _link = new ServerLinkHost(saved.Pipe, saved.Token, OnLinkEvent, OnLinkRequestAsync, logger);
                _link.Start();
            }
        }

        _ = Task.Run(async () =>
        {
            await process.WaitForExitAsync();
            OnExited(process);
        });
    }

    /// <summary>Ends a game that hangs, so it restarts like after a crash. Without restarts it only says so.</summary>
    private async Task WatchForFreezeAsync(Task exited)
    {
        while (await Task.WhenAny(exited, Task.Delay(options.FrozenAfter / FreezeChecks)) != exited)
        {
            string reason;
            lock (_sync)
            {
                if (_detached)
                    return;
                if (_state != ServerState.Running || !_reportsAlive)
                {
                    _silentChecks = 0;
                    continue;
                }

                if (++_silentChecks <= FreezeChecks || (_frozen != null && !definition.RestartOnCrash))
                    continue;
                reason = _frozen = $"The game stopped responding for {RestartCountdown.Describe(options.FrozenAfter)}.";
            }

            logger.LogWarning("{Server}: {Reason}", definition.Name, reason);
            AddLog("Manager", "Error", reason);
            if (definition.RestartOnCrash)
            {
                EndProcess();
                return;
            }

            ReportState(ServerState.Running, $"{reason} Restart it if it doesn't come back.");
        }
    }

    private void OnAlive(bool watch)
    {
        lock (_sync)
        {
            _reportsAlive = watch;
            _silentChecks = 0;
            if (_frozen == null || _state != ServerState.Running || definition.RestartOnCrash)
                return;
            _frozen = null;
        }

        ReportState(ServerState.Running);
    }

    private void OnExited(Process process)
    {
        bool expected;
        string? failure;
        TaskCompletionSource exited;
        lock (_sync)
        {
            if (_detached)
                return; // The next manager looks after it.

            // The host reports that it is stopping when it was told to from its own console.
            failure = _state == ServerState.Failed ? _message : _frozen;
            expected = _stopRequested || _state == ServerState.Stopping || (_mode == LaunchMode.Setup && failure == null);
            _link?.Dispose();
            _link = null;
            _pluginReports = [];
            _input = null;
            _process = null;
            exited = _exited;
        }

        store.SaveProcess(definition.Id, null);
        installs.Release(definition.Id);

        if (expected)
        {
            SetState(ServerState.Stopped);
            logger.LogInformation("{Server} stopped", definition.Name);
        }
        else
        {
            var code = ExitCode(process);
            logger.LogWarning("{Server} ended unexpectedly{Code}", definition.Name, code);
            RecoverFromCrash(failure ?? $"The server ended unexpectedly{code}.");
        }

        process.Dispose();
        exited.TrySetResult();
    }

    private void RecoverFromCrash(string reason)
    {
        if (!definition.RestartOnCrash || _mode == LaunchMode.Setup)
        {
            SetState(ServerState.Crashed, reason);
            return;
        }

        int recent;
        CancellationToken ct;
        lock (_sync)
        {
            if (_stopRequested)
                return; // Someone stopped it just now, and StopAsync sets the state.

            var now = DateTime.UtcNow;
            _crashes.Enqueue(now);
            while (now - _crashes.Peek() > options.CrashWindow)
                _crashes.Dequeue();
            recent = _crashes.Count;
            _startCancellation = new CancellationTokenSource();
            ct = _startCancellation.Token;
        }

        if (recent > options.RestartDelays.Length)
        {
            lock (_sync)
                _crashes.Clear();
            SetState(ServerState.Crashed, $"{reason} It kept crashing, so it wasn't restarted again.");
            return;
        }

        var delay = options.RestartDelays[recent - 1];
        SetState(ServerState.Crashed, $"{reason} Restarting in {RestartCountdown.Describe(delay)}.");
        StartLater(LaunchMode.Normal, delay, ct);
    }

    private void OnLinkEvent(string name, JsonElement payload)
    {
        switch (name)
        {
            case LinkNames.State:
                if (payload.Deserialize<LinkState>(MachineProtocol.JsonOptions) is { } reported && HasProcess)
                    ReportState(reported.State, reported.Message);
                return;

            case LinkNames.Alive:
                OnAlive(payload.ValueKind != JsonValueKind.False);
                return;

            case ServerEvents.Log:
                if (payload.Deserialize<LogLine>(MachineProtocol.JsonOptions) is { } line)
                    AddLog(line);
                return;

            case ServerEvents.Plugins:
                lock (_sync)
                    _pluginReports = payload.Deserialize<List<PluginReport>>(MachineProtocol.JsonOptions) ?? [];
                break;
        }

        EventRaised?.Invoke(new ServerEvent { ServerId = definition.Id, Name = name, Payload = payload });
    }

    private async Task<object?> OnLinkRequestAsync(string name, JsonElement payload, CancellationToken ct)
    {
        if (name == LinkNames.Restart)
        {
            // Not waited for, because the server has to get its answer before it stops.
            _ = Task.Run(() => RestartAsync(keepTrying: true), CancellationToken.None);
            return null;
        }

        if (game is not IServerRequests requests)
            throw new GameOperationException("This game's servers can't ask the manager for anything.");

        string? before;
        lock (_sync)
            before = _message;
        try
        {
            return await requests.AnswerAsync(CreateContext(), name, payload, new DirectProgress(ShowWhileStarting), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Couldn't answer '{Request}' from {Server}", name, definition.Name);
            throw;
        }
        finally
        {
            ShowWhileStarting(before);
        }
    }

    private void ShowWhileStarting(string? message)
    {
        lock (_sync)
        {
            if (_state != ServerState.Starting || _message == message)
                return;
            _message = message;
        }

        NotifyChanged();
    }

    private async Task PumpOutputAsync(StreamReader reader, string level)
    {
        try
        {
            while (await reader.ReadLineAsync() is { } text)
                AddLog("Console", level, text);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process ended while its output was being read.
        }
    }

    private void AddLog(string source, string level, string text) => AddLog(new LogLine
    {
        InstanceName = definition.Name,
        LoggerName = source,
        Level = level,
        Message = text,
        Timestamp = DateTime.UtcNow
    });

    private void AddLog(LogLine line)
    {
        lock (_sync)
            _log.Add(line);

        EventRaised?.Invoke(new ServerEvent
        {
            ServerId = definition.Id,
            Name = ServerEvents.Log,
            Payload = JsonSerializer.SerializeToElement(line, MachineProtocol.JsonOptions)
        });
    }

    private int StopRequests
    {
        get { lock (_sync) return _stopRequests; }
    }

    private void CountStopRequest()
    {
        lock (_sync)
            _stopRequests++;
    }

    private void CancelStart()
    {
        lock (_sync)
        {
            _stopRequested = true;
            _startCancellation.Cancel();
        }
    }

    private void EndProcess()
    {
        Process? process;
        lock (_sync)
            process = _process;

        try
        {
            process?.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            logger.LogWarning("Couldn't end {Server}: {Reason}", definition.Name, ex.Message);
        }
    }

    private async Task<bool> ExitedWithinAsync(TimeSpan timeout)
    {
        Task exited;
        lock (_sync)
            exited = _exited.Task;
        return await Task.WhenAny(exited, Task.Delay(timeout)) == exited;
    }

    /// <summary>Takes over what the running process says about itself.</summary>
    private void ReportState(ServerState state, string? message = null) => SetState(state, message, isReport: true);

    private void SetState(ServerState state, string? message = null, bool isReport = false)
    {
        lock (_sync)
        {
            // A process that is stopping never goes back, so this was sent before it heard about the stop.
            if (isReport && _state == ServerState.Stopping && state is (ServerState.Starting or ServerState.Ready or ServerState.Running))
                return;
            if (_state == state && _message == message)
                return;
            if (_state != state)
                _stateSince = DateTime.UtcNow;
            _state = state;
            _message = message;
        }

        NotifyChanged();
    }

    private static string ExitCode(Process process)
    {
        try
        {
            return $" (exit code {process.ExitCode})";
        }
        catch (InvalidOperationException)
        {
            return ""; // Unknown for a process this manager didn't start itself.
        }
    }

    private static TaskCompletionSource Completed()
    {
        var source = new TaskCompletionSource();
        source.SetResult();
        return source;
    }

    // Progress<T> reports later and out of order, which could overwrite a newer state.
    private sealed class DirectProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

/// <summary>Lets backups protect the worlds before something changes them.</summary>
public interface IServerHooks
{
    /// <summary>Runs before the game's files are checked. Returns whether they may be updated.</summary>
    Task<bool> BeforeInstallAsync(ManagedServer server, bool update, IProgress<string> progress, CancellationToken ct);

    /// <summary>Runs once the game's files are ready, just before the game starts.</summary>
    Task BeforeLaunchAsync(ManagedServer server, IProgress<string> progress, CancellationToken ct);

    /// <summary>Runs before an action of one of the game's features. Throwing stops the action.</summary>
    Task BeforeActionAsync(ManagedServer server, string feature, string action, JsonElement args, CancellationToken ct);
}

public class ServerOptions
{
    /// <summary>How long players are warned before a restore restarts their server.</summary>
    public TimeSpan PlayerWarning { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The website can change it while servers run. <see cref="Timeout.InfiniteTimeSpan"/> waits as long as it takes.</summary>
    public TimeSpan StopTimeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>How long the closing manager waits. A little longer than its servers get.</summary>
    public TimeSpan ManagerTimeout => StopTimeout == Timeout.InfiniteTimeSpan ? StopTimeout : StopTimeout + TimeSpan.FromSeconds(30);

    /// <summary>How long a running game may be silent. Saving a big world also makes it silent for a while.</summary>
    public TimeSpan FrozenAfter { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>How long to wait before each restart. After this many crashes the server stays down.</summary>
    public TimeSpan[] RestartDelays { get; init; } =
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];

    /// <summary>How long to wait after each failed start that nobody is watching. The last one repeats.</summary>
    public TimeSpan[] StartRetryDelays { get; init; } = [TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    /// <summary>Crashes further apart than this don't count together.</summary>
    public TimeSpan CrashWindow { get; init; } = TimeSpan.FromMinutes(15);
}
