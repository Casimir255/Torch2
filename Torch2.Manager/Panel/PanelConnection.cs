using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using Torch2.API.Machines;
using Torch2.API.Utils;
using Torch2.Manager.Servers;
using Microsoft.AspNetCore.SignalR.Client;

namespace Torch2.Manager.Panel;

/// <summary>
/// The machine's single connection to the website. It always connects outward, so the machine needs no open port
/// for it. Servers keep running while the website can't be reached.
/// </summary>
public sealed class PanelConnection(
    ServerSupervisor supervisor,
    OperationHandler operations,
    MachineSettingsService machine,
    PanelIdentitySource identities,
    ILogger<PanelConnection> logger) : BackgroundService
{
    private const int MaxEventsPerMessage = 100;
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(60);

    // When the website can't keep up or is gone, the oldest events are dropped instead of filling the memory.
    // Log lines have their own queue, so a server that logs a lot can't push out what matters more.
    private readonly Channel<ServerEvent> _logs = CreateQueue();
    private readonly Channel<ServerEvent> _events = CreateQueue();

    private readonly Channel<bool> _serversChanged = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private volatile bool _machineChanged;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (identities.Identity is not { } identity)
        {
            logger.LogWarning(
                "This machine isn't linked to a website yet. On the website choose Machines, then Add machine, and run the command it shows");
            return;
        }

        supervisor.EventRaised += e => (e.Name == ServerEvents.Log ? _logs : _events).Writer.TryWrite(e);
        supervisor.ServersChanged += () => _serversChanged.Writer.TryWrite(true);
        machine.Changed += () =>
        {
            _machineChanged = true;
            _serversChanged.Writer.TryWrite(true);
        };

        await using var connection = Build(identity);
        connection.On<OperationRequest>(MachineProtocol.Execute, request =>
        {
            // Handled in the background, because SignalR waits for this before it delivers the next request.
            _ = Task.Run(() => AnswerAsync(connection, request, ct), ct);
        });
        connection.Reconnecting += error =>
        {
            logger.LogWarning("Lost the connection to the website: {Reason}", error?.Message ?? "closed");
            return Task.CompletedTask;
        };
        connection.Reconnected += async _ =>
        {
            try
            {
                await SayHelloAsync(connection, ct);
                logger.LogInformation("Connected to {Url} again", identity.PanelUrl);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("The website didn't accept this machine: {Reason}", ex.Message);
                await connection.StopAsync(ct);
            }
        };

        var closed = new SemaphoreSlim(0);
        connection.Closed += _ =>
        {
            closed.Release();
            return Task.CompletedTask;
        };

        var senders = Task.WhenAll(SendEventsAsync(connection, _logs, ct), SendEventsAsync(connection, _events, ct), SendServersAsync(connection, ct));
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await ConnectAsync(connection, identity, ct);
                await closed.WaitAsync(ct);
                logger.LogWarning("The website closed the connection");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }

        await senders;
    }

    private static Channel<ServerEvent> CreateQueue() => Channel.CreateBounded<ServerEvent>(
        new BoundedChannelOptions(5000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    internal static HubConnection Build(PanelIdentity identity)
    {
        var builder = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(identity.PanelUrl), MachineProtocol.HubPath), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>($"{identity.MachineId}.{identity.Key}");
                if (identity.CertificateFingerprint is { } fingerprint)
                {
                    options.HttpMessageHandlerFactory = handler => PanelIdentity.ConfigureHandler(handler, fingerprint);
                    options.WebSocketConfiguration = socket => socket.RemoteCertificateValidationCallback =
                        (_, certificate, _, _) => PanelIdentity.Matches(certificate, fingerprint);
                }
            })
            .WithAutomaticReconnect(new KeepTrying());
        builder.AddJsonProtocol(options => MachineProtocol.Configure(options.PayloadSerializerOptions));
        return builder.Build();
    }

    private async Task ConnectAsync(HubConnection connection, PanelIdentity identity, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var delay = KeepTrying.Delay(attempt);
            try
            {
                await connection.StartAsync(ct);
                await SayHelloAsync(connection, ct);
                logger.LogInformation("Connected to {Url}", identity.PanelUrl);
                return;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                logger.LogError("The website refused this machine's key. If the machine was removed there, add it again");
                delay = TimeSpan.FromMinutes(1);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                if (attempt == 0)
                    logger.LogWarning("Can't reach {Url}: {Reason}. Trying again until it works", identity.PanelUrl, ex.Message);
                if (connection.State != HubConnectionState.Disconnected)
                    await connection.StopAsync(ct);
            }

            await Task.Delay(delay, ct);
        }
    }

    private async Task SayHelloAsync(HubConnection connection, CancellationToken ct)
    {
        var report = machine.Report;
        await connection.InvokeAsync(MachineProtocol.Hello, new MachineInfo
        {
            MachineName = report.MachineName,
            OperatingSystem = RuntimeInformation.OSDescription,
            ManagerVersion = ProgramVersion.Of(typeof(PanelConnection).Assembly),
            LowDiskFree = report.LowDiskFree,
            Games = supervisor.Games,
            Servers = supervisor.Snapshots()
        }, ct);

        foreach (var server in supervisor.Servers)
        {
            await connection.InvokeAsync(MachineProtocol.ReportEvents, new List<ServerEvent>
            {
                new()
                {
                    ServerId = server.Definition.Id,
                    Name = ServerEvents.LogHistory,
                    Payload = JsonSerializer.SerializeToElement(server.LogHistory(), MachineProtocol.JsonOptions)
                }
            }, ct);
        }
    }

    private async Task AnswerAsync(HubConnection connection, OperationRequest request, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(OperationTimeout);
        var result = await operations.HandleAsync(request, timeout.Token);
        try
        {
            await connection.InvokeAsync(MachineProtocol.CompleteOperation, result, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Couldn't tell the website how {Operation} went: {Reason}", request.Operation, ex.Message);
        }
    }

    private async Task SendEventsAsync(HubConnection connection, Channel<ServerEvent> events, CancellationToken ct)
    {
        try
        {
            while (await events.Reader.WaitToReadAsync(ct))
            {
                var batch = new List<ServerEvent>();
                while (batch.Count < MaxEventsPerMessage && events.Reader.TryRead(out var next))
                    batch.Add(next);
                await TrySendAsync(connection, MachineProtocol.ReportEvents, batch, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SendServersAsync(HubConnection connection, CancellationToken ct)
    {
        try
        {
            while (await _serversChanged.Reader.WaitToReadAsync(ct))
            {
                // Taken off the queue before reading the servers, so a change during the send is sent again.
                _serversChanged.Reader.TryRead(out _);

                // First, because the website shows the machine's name with its servers.
                if (_machineChanged)
                {
                    _machineChanged = false;
                    await TrySendAsync(connection, MachineProtocol.ReportMachine, machine.Report, ct);
                }

                await TrySendAsync(connection, MachineProtocol.ReportServers, supervisor.Snapshots(), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task TrySendAsync(HubConnection connection, string method, object payload, CancellationToken ct)
    {
        // Hello repeats everything that matters after a reconnect, so nothing is kept for later.
        if (connection.State != HubConnectionState.Connected)
            return;

        try
        {
            await connection.InvokeAsync(method, payload, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Couldn't send {Method}", method);
        }
    }

    private sealed class KeepTrying : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext context) => Delay(context.PreviousRetryCount);

        /// <summary>1 to 30 seconds, plus a little chance so many machines don't all return at the same moment.</summary>
        public static TimeSpan Delay(long attempt) =>
            TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Min(attempt, 5))) + Random.Shared.NextDouble());
    }
}

public record PanelIdentitySource(PanelIdentity? Identity);
