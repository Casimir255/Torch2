using IgniteAPI.DTOs.Instances;
using IgniteAPI.Machines;
using IgniteAPI.Models;
using IgniteAPI.Models.Configs;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.SQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>
/// Tests for <see cref="InstanceManager"/> — the panel-side in-memory registry
/// of the servers on each machine, including syncing, status updates, and lookups.
/// </summary>
public class InstanceManagerTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly InstanceManager _sut;
    private readonly ServiceProvider _sp;
    private readonly Microsoft.Data.Sqlite.SqliteConnection _connection;

    public InstanceManagerTests(ITestOutputHelper output)
    {
        _output = output;

        // Use a shared in-memory connection so the schema persists across scopes
        _connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt =>
            opt.UseSqlite(_connection));
        _sp = services.BuildServiceProvider();

        // Create the schema
        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Database.EnsureCreated();
        }

        var scopeFactory = _sp.GetRequiredService<IServiceScopeFactory>();

        _sut = new InstanceManager(scopeFactory, NullLogger<InstanceManager>.Instance);
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private const string IdA = "00000000-0000-0000-0000-0000000aaaaa";
    private const string IdB = "00000000-0000-0000-0000-0000000bbbbb";

    private static ServerSnapshot Server(string id, string name = "TestServer", ServerState state = ServerState.Running) => new()
    {
        Id = id,
        GameId = "se1",
        Name = name,
        Port = 27016,
        State = state,
        StateSince = DateTime.UtcNow.AddMinutes(-5)
    };

    private void Sync(params ServerSnapshot[] servers) => SyncAs("machine-1", servers).GetAwaiter().GetResult();

    private Task SyncAs(string machineId, params ServerSnapshot[] servers) => _sut.SyncServersAsync(machineId, "HOST", "10.0.0.1", servers);

    [Fact]
    public void Sync_AddsUpdatesAndRemovesServers()
    {
        Sync(Server(IdA), Server(IdB));
        Assert.Equal(2, _sut.ActiveInstances.Count);

        Sync(Server(IdA, "Renamed", ServerState.Stopped));

        var instance = Assert.Single(_sut.ActiveInstances).Value;
        Assert.Equal("Renamed", instance.Name);
        Assert.Equal(ServerStatusEnum.Stopped, instance.ServerStatus);
    }

    [Fact]
    public async Task Sync_CannotTouchAnotherMachinesServers()
    {
        Sync(Server(IdA, "Mine"));
        await SyncAs("machine-2", Server(IdA, "Stolen"));
        await SyncAs("machine-2");

        Assert.Equal("Mine", _sut.ActiveInstances[IdA].Name);
        Assert.Equal("machine-1", _sut.ActiveInstances[IdA].MachineId);
    }

    [Fact]
    public async Task SavedServers_ShowAsOfflineAfterARestart()
    {
        Sync(Server(IdA, "Saved"));
        var restarted = new InstanceManager(_sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<InstanceManager>.Instance);
        await restarted.LoadAsync();

        var instance = Assert.Single(restarted.ActiveInstances).Value;
        Assert.Equal("Saved", instance.Name);
        Assert.Equal("se1", instance.GameId);
        Assert.False(instance.IsOnline);
        Assert.Equal(ServerStatusEnum.Offline, instance.ServerStatus);
    }

    [Fact]
    public async Task RemovedMachine_StaysGoneWhenALateReportArrives()
    {
        Sync(Server(IdA));
        await _sut.RemoveMachineAsync("machine-1");
        Sync(Server(IdA));
        Assert.Empty(_sut.ActiveInstances);
    }

    [Fact]
    public void SetMachineOffline_OnlyAffectsThatMachine()
    {
        Sync(Server(IdA));
        SyncAs("machine-2", Server(IdB)).GetAwaiter().GetResult();
        _sut.SetMachineOffline("machine-1");
        Assert.False(_sut.ActiveInstances[IdA].IsOnline);
        Assert.True(_sut.ActiveInstances[IdB].IsOnline);
    }

    /// <summary>
    /// Verifies that UpdateStatus stores what the game reports, but not the name, which the manager decides.
    /// </summary>
    [Fact]
    public void UpdateStatus_UpdatesExistingInstance()
    {
        Sync(Server(IdA, "Original"));
        string? changedId = null;
        _sut.OnChange += id => changedId = id;

        _sut.UpdateStatus(IdA, new TorchInstanceBase { InstanceID = IdA, Name = "Other", SimSpeed = 0.95f, PlayersOnline = 3 });

        var inst = _sut.ActiveInstances[IdA];

        _output.WriteLine($"Name: {inst.Name}, SimSpeed: {inst.SimSpeed}, Players: {inst.PlayersOnline}");

        Assert.Equal("Original", inst.Name);
        Assert.Equal(0.95f, inst.SimSpeed);
        Assert.Equal((ushort)3, inst.PlayersOnline);
        Assert.Equal(IdA, changedId);
    }

    /// <summary>
    /// Verifies that GetInstanceByID finds an instance by its full ID and by its 6-character short ID.
    /// </summary>
    [Theory]
    [InlineData(IdA, IdA)]
    [InlineData("0AAAAA", IdA)]
    [InlineData("nonexistent", null)]
    [InlineData("", null)]
    public void GetInstanceByID_FindsByFullAndShortId(string id, string? expected)
    {
        Sync(Server(IdA), Server(IdB));

        var result = _sut.GetInstanceByID(id);

        _output.WriteLine($"GetInstanceByID(\"{id}\"): {result?.InstanceID ?? "null"}");

        Assert.Equal(expected, result?.InstanceID);
    }

    /// <summary>
    /// Verifies that UpdateProfiles stores profiles on the instance.
    /// </summary>
    [Fact]
    public void UpdateProfiles_StoresProfilesOnInstance()
    {
        Sync(Server(IdA));

        var profiles = new List<ProfileCfg>
        {
            new() { InstanceName = "Default" },
            new() { InstanceName = "Custom" }
        };

        var result = _sut.UpdateProfiles(IdA, profiles);

        _output.WriteLine($"UpdateProfiles returned: {result}, profile count: {_sut.ActiveInstances[IdA].Profiles.Count}");

        Assert.True(result);
        Assert.Equal(2, _sut.ActiveInstances[IdA].Profiles.Count);
    }

    /// <summary>
    /// Verifies that UpdateProfiles returns false for unknown instance IDs.
    /// </summary>
    [Fact]
    public void UpdateProfiles_ReturnsFalse_ForUnknownInstance()
    {
        var result = _sut.UpdateProfiles("unknown", new List<ProfileCfg>());

        _output.WriteLine($"UpdateProfiles for unknown: {result}");

        Assert.False(result);
    }

    /// <summary>
    /// Verifies that GetInstanceName returns the instance name or falls back to the ID.
    /// </summary>
    [Fact]
    public void GetInstanceName_ReturnsName_OrFallbackToId()
    {
        Sync(Server(IdA, "MyServer"));

        var name = _sut.GetInstanceName(IdA);
        var fallback = _sut.GetInstanceName("unknown-id");

        _output.WriteLine($"Known: {name}, Unknown fallback: {fallback}");

        Assert.Equal("MyServer", name);
        Assert.Equal("unknown-id", fallback);
    }
}
