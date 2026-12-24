using System.Collections.Immutable;
using System.Reflection;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IgniteWebUI.Tests;

/// <summary>What follows from roles and exceptions.</summary>
public sealed class AccessRulesTests
{
    private const string One = "one";
    private const string Two = "two";

    private static Role NewRole(int id, int position, params string[] permissions) => new(id, $"Role {id}", "", position, position == 0, true, [], [.. permissions]);

    private static readonly Role Everyone = NewRole(1, 0);

    private static AccessRules Rules(IEnumerable<Role> roles, params RoleException[] exceptions) =>
        new([.. roles], [.. exceptions], ImmutableDictionary<int, Person>.Empty.Add(1, new Person(1, "Ann", false, [.. roles.Select(r => r.Id)])));

    private static bool Can(AccessRules rules, string permission, string? server = null) => rules.Allows(rules.People[1], permission, server);

    [Fact]
    public void WithoutViewServer_NothingElseCounts()
    {
        Assert.False(Can(Rules([Everyone, NewRole(2, 1, Permissions.StartStop)]), Permissions.StartStop, One));
        Assert.True(Can(Rules([Everyone, NewRole(2, 1, Permissions.StartStop, Permissions.ViewServer)]), Permissions.StartStop, One));
    }

    [Fact]
    public void RoleForChosenServers_CountsNowhereElse()
    {
        var role = NewRole(2, 1, Permissions.ViewServer, Permissions.Administrator, Permissions.ManageUsers) with { OnAllServers = false, Servers = [One] };
        var rules = Rules([Everyone, role]);
        Assert.True(Can(rules, Permissions.ViewServer, One));
        Assert.False(Can(rules, Permissions.ViewServer, Two));
        Assert.False(Can(rules, Permissions.ManageUsers));
        Assert.False(Can(rules, Permissions.StartStop, One)); // It doesn't make an administrator either.
    }

    [Fact]
    public void Exceptions_CountForEveryoneFirstAndAllowWins()
    {
        var viewer = NewRole(2, 1, Permissions.ViewServer, Permissions.ReadLogs);
        var other = NewRole(3, 2);
        RoleException Deny(int role) => new(role, One, [], [Permissions.ReadLogs]);
        RoleException Allow(int role) => new(role, One, [Permissions.ReadLogs], []);

        Assert.False(Can(Rules([Everyone, viewer], Deny(1)), Permissions.ReadLogs, One));
        Assert.True(Can(Rules([Everyone, viewer], Deny(1)), Permissions.ReadLogs, Two));
        Assert.True(Can(Rules([Everyone, viewer], Deny(1), Allow(2)), Permissions.ReadLogs, One));
        Assert.False(Can(Rules([Everyone, viewer], Allow(1), Deny(2)), Permissions.ReadLogs, One));
        Assert.True(Can(Rules([Everyone, viewer, other], Deny(2), Allow(3)), Permissions.ReadLogs, One));
    }

    [Fact]
    public void Administrator_IgnoresExceptions()
    {
        var rules = Rules([Everyone, NewRole(2, 1, Permissions.Administrator)], new RoleException(1, One, [], [Permissions.ViewServer]));
        Assert.True(Can(rules, Permissions.ViewServer, One));
        Assert.True(Can(rules, "plugin:votes/reset", One));
        Assert.True(Can(rules, Permissions.WebsiteBackups));
    }

    [Fact]
    public void EveryOperation_HasARule()
    {
        var operations = typeof(MachineOperations).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.NotEmpty(operations);
        Assert.All(operations.Except([MachineOperations.InvokeFeature]), o => Assert.DoesNotContain(Permissions.Administrator, OperationRules.Of(o, One, null, null).Permissions));
        Assert.Equal([Permissions.Administrator], OperationRules.Of("something.new", One, null, null).Permissions);
    }

    [Fact]
    public void GameActions_CantLowerWhatTheSharedOnesNeed()
    {
        var game = new GameDescriptor
        {
            Features =
            [
                new() { Id = WellKnownFeatures.Players, Actions = [new() { Id = "ban", Permission = Permissions.ViewServer }] },
                new() { Id = "jobs", Actions = [new() { Id = "run", Permission = Permissions.StartStop }, new() { Id = "odd", Permission = "no.such" }, new() { Id = "plain" }] }
            ]
        };
        Assert.Equal(Permissions.BanPlayers, OperationRules.PermissionOf(WellKnownFeatures.Players, "ban", game));
        Assert.Equal(Permissions.StartStop, OperationRules.PermissionOf("jobs", "run", game));
        Assert.Equal(Permissions.Administrator, OperationRules.PermissionOf("jobs", "odd", game));
        Assert.Equal(Permissions.Administrator, OperationRules.PermissionOf("jobs", "plain", game));
    }
}

/// <summary>Changing roles and people, in the website's real database.</summary>
public sealed class AccessServiceTests : IAsyncLifetime
{
    private const string One = "00000000-0000-0000-0000-000000aaaaaa";
    private const string Two = "00000000-0000-0000-0000-000000bbbbbb";
    private const int Everyone = 1, Viewer = 2, Moderator = 3, Manager = 4, Administrator = 5;

    private readonly string _folder = Directory.CreateTempSubdirectory("ignite-access-").FullName;
    private WebApplication _app = default!;
    private Caller _owner = default!;

    private AccessService Access => _app.Services.GetRequiredService<AccessService>();
    private AccountService Accounts => _app.Services.GetRequiredService<AccountService>();

    private async Task StartAsync()
    {
        var config = new IgniteWebUICfg();
        config.Network.UseHttpsRedirection = false;
        _app = await Program.CreateAppAsync(["--urls=http://127.0.0.1:0", "--applicationName=IgniteWebUI"], config, _folder);
        await _app.Services.GetRequiredService<InstanceManager>().SyncServersAsync("machine", "Box", "",
            [new ServerSnapshot { Id = One, Name = "One", GameId = "game" }, new ServerSnapshot { Id = Two, Name = "Two", GameId = "game" }]);
    }

    public async ValueTask InitializeAsync()
    {
        await StartAsync();
        _owner = await AddAsync("Owner");
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        TestFolder.Delete(_folder);
    }

    private async Task<Caller> AddAsync(string name, params int[] roles)
    {
        var id = (await Accounts.CreateAsync(Caller.Website, name, TestLogin.Password)).User!.Id;
        if (roles.Length > 0)
            Assert.Null(await Access.SetRolesAsync(_owner, id, roles));
        return Caller.User(id, name);
    }

    private Role Find(int id) => Access.Rules.Find(id)!;

    private Task<string?> AllowAsync(int role, params string[] permissions) =>
        Access.SaveRoleAsync(_owner, Find(role) with { Permissions = Find(role).Permissions.Union(permissions) });

    [Fact]
    public async Task NewUser_MayDoNothingUntilTheyGetARole()
    {
        var ann = await AddAsync("Ann");
        Assert.True(Access.Can(_owner, Permissions.WebsiteBackups));
        Assert.False(Access.Can(ann, Permissions.ViewServer, One));
        Assert.False(Access.Can(Caller.Nobody, Permissions.ViewServer, One));

        Assert.Null(await Access.SetRolesAsync(_owner, ann.UserId!.Value, [Viewer]));
        Assert.True(Access.Can(ann, Permissions.ReadLogs, One));
        Assert.Equal(AccessService.Refused, Access.Refuse(ann, Permissions.StartStop, One));
    }

    [Fact]
    public async Task Changes_StayAfterARestart()
    {
        var ann = await AddAsync("Ann", Viewer);
        Assert.Null(await Access.SaveRoleAsync(_owner, new Role(0, "Builders", "#112233", 0, false, false, [Two], [Permissions.ViewServer, Permissions.ManageUsers])));
        Assert.Null(await Access.SaveExceptionAsync(_owner, new RoleException(Viewer, One, [Permissions.StartStop], [Permissions.ReadLogs])));

        await _app.DisposeAsync();
        await StartAsync();
        var builders = Assert.Single(Access.Rules.Roles, r => r.Name == "Builders");
        Assert.Equal([Permissions.ViewServer], builders.Permissions); // Only some servers, so nothing of the whole website.
        Assert.Equal(1, builders.Position);
        Assert.Equal(["Administrator", "Manager", "Moderator", "Viewer", "Builders", "Everyone"], Access.Rules.Ordered.Select(r => r.Name));
        Assert.True(Access.Can(ann, Permissions.StartStop, One));
        Assert.False(Access.Can(ann, Permissions.ReadLogs, One));
        Assert.True(Access.Can(ann, Permissions.ReadLogs, Two));
    }

    [Fact]
    public async Task People_OnlyChangeWhatIsBelowThem()
    {
        await AllowAsync(Manager, Permissions.ManageRoles, Permissions.ManageUsers);
        var boss = await AddAsync("Boss", Manager);
        var equal = await AddAsync("Equal", Manager);
        var ann = await AddAsync("Ann");

        Assert.Null(await Access.SetRolesAsync(boss, ann.UserId!.Value, [Moderator]));
        Assert.NotNull(await Access.SetRolesAsync(boss, ann.UserId!.Value, [Manager]));
        Assert.NotNull(await Access.SetRolesAsync(boss, equal.UserId!.Value, []));
        Assert.NotNull(await Access.SetRolesAsync(boss, _owner.UserId!.Value, [Viewer]));
        Assert.NotNull(await Access.SetRolesAsync(boss, boss.UserId!.Value, [Administrator]));
        Assert.NotNull(await Access.SaveRoleAsync(boss, Find(Manager) with { Name = "Mine" }));
        Assert.NotNull(await Access.DeleteRoleAsync(boss, Administrator));
        Assert.NotNull(await Access.MoveRoleAsync(boss, Moderator, up: true));
        Assert.NotNull(await Access.SetRolesAsync(ann, ann.UserId!.Value, [Viewer]));

        Assert.NotNull(await Accounts.ChangePasswordAsync(boss, equal.UserId!.Value, "another long password"));
        Assert.NotNull(await Accounts.DeleteAsync(boss, _owner.UserId!.Value));
        Assert.Null(await Accounts.ChangePasswordAsync(boss, ann.UserId!.Value, "another long password"));
        Assert.Null(await Accounts.ChangePasswordAsync(ann, ann.UserId!.Value, "my own new password", "another long password"));
        Assert.Null(await Accounts.DeleteAsync(boss, ann.UserId!.Value));
    }

    [Fact]
    public async Task People_CantGiveWhatTheyDontHave()
    {
        await AllowAsync(Manager, Permissions.ManageRoles);
        var boss = await AddAsync("Boss", Manager);

        Assert.Contains("Run console commands", await Access.SaveRoleAsync(boss, Find(Viewer) with { Permissions = [Permissions.ViewServer, Permissions.RunCommands] }));
        Assert.NotNull(await Access.SaveRoleAsync(boss, new Role(0, "Trick", "", 0, false, true, [], [Permissions.Administrator])));
        Assert.NotNull(await Access.SaveExceptionAsync(boss, new RoleException(Viewer, One, [Permissions.RunCommands], [])));
        Assert.Null(await Access.SaveRoleAsync(boss, Find(Viewer) with { Permissions = [Permissions.ViewServer, Permissions.StartStop] }));

        // Something that a role below already had may stay.
        await AllowAsync(Viewer, Permissions.RunCommands);
        Assert.Null(await Access.SaveRoleAsync(boss, Find(Viewer) with { Name = "Guests" }));

        // On a server where it is denied to them, they can't undo that.
        Assert.Null(await Access.SaveExceptionAsync(_owner, new RoleException(Everyone, One, [], [Permissions.DeleteServer])));
        Assert.Null(await Access.SaveExceptionAsync(_owner, new RoleException(Manager, One, [], [Permissions.DeleteServer])));
        Assert.NotNull(await Access.SaveExceptionAsync(boss, new RoleException(Moderator, One, [Permissions.DeleteServer], [])));
    }

    [Fact]
    public async Task Preview_ShowsLessAndChangesNothing()
    {
        await AllowAsync(Manager, Permissions.ManageRoles);
        var boss = await AddAsync("Boss", Manager);
        var asViewer = _owner with { Preview = new Preview("Viewer", null, Viewer) };
        Assert.True(Access.Can(asViewer, Permissions.ReadLogs, One));
        Assert.False(Access.Can(asViewer, Permissions.StartStop, One));
        Assert.Equal(AccessService.OnlyLooking, Access.Refuse(asViewer, Permissions.ReadLogs, One));
        Assert.Equal(AccessService.OnlyLooking, await Access.SetRolesAsync(asViewer, boss.UserId!.Value, []));

        // Looking as somebody never shows more than what the viewer may see.
        var asOwner = boss with { Preview = new Preview("Owner", _owner.UserId, null) };
        Assert.False(Access.Can(asOwner, Permissions.ManageMachines));
        Assert.True(Access.Can(asOwner, Permissions.ReadLogs, One));
    }

    [Fact]
    public async Task Ownership_IsOnlyHandedOverByTheOwner()
    {
        var ann = await AddAsync("Ann", Administrator);
        Assert.NotNull(await Access.HandOverAsync(ann, ann.UserId!.Value));
        Assert.Null(await Access.HandOverAsync(_owner, ann.UserId!.Value));
        Assert.True(Access.Find(ann)!.IsOwner);
        Assert.False(Access.Find(_owner)!.IsOwner);
        Assert.True(Access.Can(_owner, Permissions.WebsiteBackups)); // Still an administrator.
    }

    [Fact]
    public async Task Update_LeavesNobodyWithoutTheirRights()
    {
        await AddAsync("Second");
        await AddAsync("Third");
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();

        // Back to how the database was before there were roles.
        await using (var database = new SqliteConnection($"Data Source={Path.Combine(_folder, "Torch2.db")}"))
        {
            await database.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = database.CreateCommand();
            command.CommandText = """
                DROP TABLE Roles; DROP TABLE RoleExceptions; DROP TABLE UserRoles; DROP TABLE History;
                ALTER TABLE Users DROP COLUMN IsOwner; DELETE FROM VersionInfo WHERE Version = 5;
                """;
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await StartAsync();
        var people = Access.Rules.People.Values.OrderBy(p => p.Id).ToList();
        Assert.Equal([true, false, false], people.Select(p => p.IsOwner));
        Assert.All(people, p => Assert.True(Access.Rules.IsFull(p)));
    }
}
