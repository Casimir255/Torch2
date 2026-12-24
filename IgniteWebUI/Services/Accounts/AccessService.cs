using System.Collections.Immutable;
using System.Security.Claims;
using IgniteAPI.Plugins;
using IgniteWebUI.Models;
using IgniteWebUI.Models.Database;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.SQL;
using Microsoft.EntityFrameworkCore;

namespace IgniteWebUI.Services.Accounts;

/// <summary>
/// Knows who may do what, and changes it. The answers come from memory, so they can be asked for each action, and a
/// change counts at once for everybody.
/// </summary>
public class AccessService(IServiceScopeFactory scopes, InstanceManager servers, HistoryService history, PermissionCatalog permissions)
{
    public const string Refused = "You don't have permission to do that.";
    public const string OnlyLooking = "You are only looking at how someone else sees the website. Stop that first.";

    private readonly SemaphoreSlim _changes = new(1, 1);
    private volatile AccessRules _rules = AccessRules.Empty;

    public AccessRules Rules => _rules;

    /// <summary>Raised when roles, exceptions or people changed.</summary>
    public event Action? Changed;

    public static Caller CallerOf(ClaimsPrincipal? login) =>
        login?.Identity?.IsAuthenticated == true && int.TryParse(login.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? Caller.User(id, login.Identity.Name ?? "")
            : Caller.Nobody;

    public Person? Find(Caller caller) => caller.UserId is { } id ? _rules.People.GetValueOrDefault(id) : null;

    /// <summary>Whether somebody has more than what everyone has.</summary>
    public bool HasRole(Caller caller) => caller.Preview switch
    {
        { RoleId: { } role } => _rules.Find(role) is { IsEveryone: false },
        { UserId: { } other } => _rules.People.TryGetValue(other, out var shown) && (shown.IsOwner || shown.Roles.Count > 0),
        _ => Find(caller) is { } person && (person.IsOwner || person.Roles.Count > 0)
    };

    /// <summary>What a plugin gets to know about whoever uses it on a server.</summary>
    public PluginUser DescribeForPlugin(Caller caller, string pluginId, string serverId)
    {
        var prefix = PermissionCatalog.PrefixOf(pluginId);
        var rules = _rules;
        return new PluginUser
        {
            Name = caller.Name,
            MayDoEverything = Can(caller, Permissions.Administrator),
            MayUsePages = Can(caller, Permissions.UsePluginPages, serverId),
            Permissions =
            [
                .. rules.Roles.SelectMany(r => r.Permissions).Concat(rules.Exceptions.SelectMany(e => e.Allow)).Distinct()
                    .Where(p => p.StartsWith(prefix, StringComparison.Ordinal) && Can(caller, p, serverId)).Select(p => p[prefix.Length..])
            ]
        };
    }

    public TorchInstance? FindServer(string serverId) => servers.ActiveInstances.GetValueOrDefault(serverId);

    /// <summary>Whether somebody may see or do something. In a preview it is only what both the viewer and the other one may.</summary>
    /// <param name="serverId">The full id of the server, or null for a permission of the whole website.</param>
    public bool Can(Caller caller, string permission, string? serverId = null)
    {
        if (caller.IsWebsite)
            return true;

        var rules = _rules;
        if (caller.UserId is not { } id || !rules.People.TryGetValue(id, out var person) || !rules.Allows(person, permission, serverId))
            return false;

        return caller.Preview switch
        {
            null => true,
            { UserId: { } other } => rules.People.TryGetValue(other, out var shown) && rules.Allows(shown, permission, serverId),
            { RoleId: var role } => rules.Allows([.. rules.Roles.Where(r => r.IsEveryone || r.Id == role)], permission, serverId)
        };
    }

    /// <summary>Changes together with the answers that <see cref="Can"/> gives this person.</summary>
    public string Describe(Caller caller)
    {
        var rules = _rules;
        var shown = caller.Preview switch
        {
            null => "",
            { UserId: { } other } => rules.People.TryGetValue(other, out var person) ? Of(person) : "nobody",
            { RoleId: var role } => rules.Describe([.. rules.Roles.Where(r => r.IsEveryone || r.Id == role)])
        };
        return (caller.UserId is { } id && rules.People.TryGetValue(id, out var self) ? Of(self) : "nobody") + (caller.Preview == null ? "" : $"\nas {shown}");

        string Of(Person person) => person.IsOwner ? "everything" : rules.Describe(rules.RolesOf(person));
    }

    /// <summary>Like <see cref="Can"/>, but for changing something. Returns why it isn't possible, or null.</summary>
    public string? Refuse(Caller caller, string permission, string? serverId = null) =>
        caller.Preview != null ? OnlyLooking : Can(caller, permission, serverId) ? null : Refused;

    public Task LoadAsync() => ChangeAsync(_ => Task.CompletedTask);

    /// <summary>Changes the users in the database, and what is known about them together with that.</summary>
    internal async Task ChangeAsync(Func<AppDbContext, Task> change)
    {
        await _changes.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await change(database);
            _rules = await ReadAsync(database);
        }
        finally
        {
            _changes.Release();
        }

        Changed?.Invoke();
    }

    /// <summary>Adds a role or changes one. Returns why it can't, or null.</summary>
    public Task<string?> SaveRoleAsync(Caller caller, Role role) => ChangeRulesAsync(caller, (rules, actor) =>
    {
        var name = role.Name.Trim();
        if (name.Length is 0 or > 50)
            return (null, "Enter a name of up to 50 characters.");
        if (rules.Roles.Any(r => r.Id != role.Id && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return (null, "There already is a role with that name.");

        if (role.Color.Length != 7 || role.Color[0] != '#' || !role.Color.Skip(1).All(char.IsAsciiHexDigit))
            return (null, "Choose a colour.");

        var old = rules.Find(role.Id);
        if (old == null && role.Id != 0)
            return (null, "That role was deleted in the meantime.");
        if (old != null && !IsBelow(rules, actor, old))
            return (null, "You can only change roles below your own highest one.");

        // Only what the page may change. The place in the list has its own way.
        var saved = old == null
            ? role with { Id = rules.Roles.Max(r => r.Id) + 1, IsEveryone = false, Position = 1 }
            : role with { IsEveryone = old.IsEveryone, Position = old.Position };
        saved = saved with { Name = old?.IsEveryone == true ? old.Name : name, OnAllServers = saved.IsEveryone || saved.OnAllServers };
        saved = saved with { Permissions = [.. saved.Permissions.Where(PermissionCatalog.IsValid)] };
        if (!saved.OnAllServers)
            saved = saved with { Permissions = [.. saved.Permissions.Where(Permissions.IsOnServers)] };

        // A new role comes just above Everyone.
        var others = old == null ? rules.Roles.Select(r => r.IsEveryone ? r : r with { Position = r.Position + 1 }) : rules.Roles.Where(r => r.Id != role.Id);
        return (rules with { Roles = [.. others, saved] }, null);
    });

    public Task<string?> DeleteRoleAsync(Caller caller, int roleId) => ChangeRulesAsync(caller, (rules, actor) =>
    {
        if (rules.Find(roleId) is not { } role)
            return (rules, null);
        if (role.IsEveryone)
            return (null, "Everyone always has this role, so it can't be deleted.");
        if (!IsBelow(rules, actor, role))
            return (null, "You can only delete roles below your own highest one.");

        return (rules with
        {
            Roles = rules.Roles.Remove(role),
            Exceptions = rules.Exceptions.RemoveAll(e => e.RoleId == roleId),
            People = rules.People.ToImmutableDictionary(p => p.Key, p => p.Value with { Roles = p.Value.Roles.Remove(roleId) })
        }, null);
    });

    /// <summary>Moves a role one place up or down.</summary>
    public Task<string?> MoveRoleAsync(Caller caller, int roleId, bool up) => ChangeRulesAsync(caller, (rules, actor) =>
    {
        var order = rules.Ordered.Where(r => !r.IsEveryone).ToList();
        var from = order.FindIndex(r => r.Id == roleId);
        var to = from + (up ? -1 : 1);
        if (from < 0 || to < 0 || to >= order.Count)
            return (rules, null);
        if (!IsBelow(rules, actor, order[from]) || !IsBelow(rules, actor, order[to]))
            return (null, "You can only move roles below your own highest one.");

        var (first, second) = (order[from], order[to]);
        return (rules with
        {
            Roles = [.. rules.Roles.Select(r => r.Id == first.Id ? r with { Position = second.Position } : r.Id == second.Id ? r with { Position = first.Position } : r)]
        }, null);
    });

    /// <summary>Replaces what is different for a role on a server.</summary>
    public Task<string?> SaveExceptionAsync(Caller caller, RoleException exception) => ChangeRulesAsync(caller, (rules, actor) =>
    {
        if (rules.Find(exception.RoleId) is not { } role)
            return (null, "That role was deleted in the meantime.");
        if (!rules.Allows(actor, Permissions.ViewServer, exception.ServerId))
            return (null, Refused);
        if (!IsBelow(rules, actor, role))
            return (null, "You can only change roles below your own highest one.");

        var clean = exception with
        {
            Allow = [.. exception.Allow.Where(p => PermissionCatalog.IsValid(p) && Permissions.IsOnServers(p))],
            Deny = [.. exception.Deny.Where(p => PermissionCatalog.IsValid(p) && Permissions.IsOnServers(p) && !exception.Allow.Contains(p))]
        };
        var others = rules.Exceptions.RemoveAll(e => e.RoleId == clean.RoleId && e.ServerId == clean.ServerId);
        return (rules with { Exceptions = clean.Allow.Count + clean.Deny.Count > 0 ? others.Add(clean) : others }, null);
    });

    /// <summary>Gives somebody exactly these roles.</summary>
    public Task<string?> SetRolesAsync(Caller caller, int userId, IReadOnlyCollection<int> roles) => ChangeRulesAsync(caller, (rules, actor) =>
    {
        if (!rules.People.TryGetValue(userId, out var person))
            return (null, "That user no longer exists.");
        if (person.Id != actor.Id && rules.RankOf(person) >= rules.RankOf(actor))
            return (null, "You can only change people below you.");

        var wanted = roles.ToImmutableHashSet();
        foreach (var id in wanted.SymmetricExcept(person.Roles))
        {
            if (rules.Find(id) is not { IsEveryone: false } role)
                return (null, "That role was deleted in the meantime.");
            if (!IsBelow(rules, actor, role))
                return (null, "You can only give and take roles below your own highest one.");
        }

        return (rules with { People = rules.People.SetItem(userId, person with { Roles = wanted }) }, null);
    });

    /// <summary>Makes somebody else the owner. The old one becomes an administrator, so they don't lose everything.</summary>
    public async Task<string?> HandOverAsync(Caller caller, int userId)
    {
        string? problem = null;
        string? name = null;
        await ChangeAsync(async database =>
        {
            var users = await database.Users.ToListAsync();
            var owner = users.FirstOrDefault(u => u.IsOwner);
            if (caller.Preview != null || (!caller.IsWebsite && (owner == null || caller.UserId != owner.Id)))
                problem = "Only the owner can do that.";
            else if (users.FirstOrDefault(u => u.Id == userId) is not { } next)
                problem = "That user no longer exists.";
            else if (!next.IsOwner)
            {
                next.IsOwner = true;
                if (owner != null)
                {
                    owner.IsOwner = false;
                    var full = _rules.Ordered.FirstOrDefault(r => r.OnAllServers && r.Permissions.Contains(Permissions.Administrator));
                    if (full != null && !await database.UserRoles.AnyAsync(r => r.UserId == owner.Id && r.RoleId == full.Id))
                        database.UserRoles.Add(new UserRoleRow { UserId = owner.Id, RoleId = full.Id });
                }

                await database.SaveChangesAsync();
                name = next.Name;
            }
        });
        if (name != null)
            await history.AddAsync(caller, $"made {name} the owner");
        return problem;
    }

    /// <summary>Why somebody can't change another user's account, or null. For their own password they need no permission.</summary>
    public string? RefuseAccount(Caller caller, int userId, bool withLogin)
    {
        if (caller.IsWebsite)
            return null;
        if (caller.Preview != null)
            return OnlyLooking;

        var rules = _rules;
        if (Find(caller) is not { } actor)
            return Refused;
        if (withLogin && actor.Id == userId)
            return null;
        if (!rules.Allows(actor, Permissions.ManageUsers))
            return Refused;
        if (!rules.People.TryGetValue(userId, out var person))
            return "That user no longer exists.";
        if (person.IsOwner)
            return "Nobody else can change the owner's account.";
        if (person.Id != actor.Id && rules.RankOf(person) >= rules.RankOf(actor))
            return "You can only change people below you.";

        // Whoever sets a password can sign in with it.
        return withLogin && rules.FindMissing(actor, person, ServerIds) != null ? $"{person.Name} may do things that you can't, so you can't set their password." : null;
    }

    public bool IsBelow(Caller caller, Role role) => Find(caller) is { } actor && IsBelow(_rules, actor, role);

    public bool IsBelow(Caller caller, Person person) => Find(caller) is { } actor && _rules.RankOf(person) < _rules.RankOf(actor);

    private static bool IsBelow(AccessRules rules, Person actor, Role role) => actor.IsOwner || role.Position < rules.RankOf(actor);

    private List<string> ServerIds => [.. servers.ActiveInstances.Keys];

    private async Task<string?> ChangeRulesAsync(Caller caller, Func<AccessRules, Person, (AccessRules? Rules, string? Problem)> change)
    {
        List<(string Action, string ServerId)> done;
        await _changes.WaitAsync();
        try
        {
            if (Refuse(caller, Permissions.ManageRoles) is { } refused)
                return refused;
            var before = _rules;
            if (Find(caller) is not { } actor)
                return Refused;

            var (after, problem) = change(before, actor);
            if (after == null)
                return problem;
            if (before.FindTooMuch(after, actor, ServerIds) is { } extra)
                return $"That gives \"{NameOf(extra)}\", which you don't have yourself everywhere it would count.";
            if (before.FindTaken(after, actor, ServerIds) is { } taken)
                return $"That takes \"{NameOf(taken.Permission)}\" away from {taken.From.Name}, who isn't below you. An administrator can do it.";

            await SaveAsync(after);
            _rules = after;
            done = [.. AccessChanges.Describe(before, after, NameOf)];
        }
        finally
        {
            _changes.Release();
        }

        Changed?.Invoke();
        foreach (var (action, serverId) in done)
            await history.AddAsync(caller, action, serverId);
        return null;
    }

    private string NameOf(string permission) => permissions.All.FirstOrDefault(p => p.Id == permission)?.Name ?? permission;

    // There are only a few of them, so all are written again.
    private async Task SaveAsync(AccessRules rules)
    {
        using var scope = scopes.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.Roles.ExecuteDeleteAsync();
        await database.RoleExceptions.ExecuteDeleteAsync();
        await database.UserRoles.ExecuteDeleteAsync();
        database.Roles.AddRange(rules.Roles.Select(r => new RoleRow
        {
            Id = r.Id, Name = r.Name, Color = r.Color, Position = r.Position, IsEveryone = r.IsEveryone, OnAllServers = r.OnAllServers,
            Servers = Join(r.Servers), Permissions = Join(r.Permissions)
        }));
        database.RoleExceptions.AddRange(rules.Exceptions.Select(e => new RoleExceptionRow { RoleId = e.RoleId, ServerId = e.ServerId, Allow = Join(e.Allow), Deny = Join(e.Deny) }));
        database.UserRoles.AddRange(rules.People.Values.SelectMany(p => p.Roles.Select(r => new UserRoleRow { UserId = p.Id, RoleId = r })));
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private static async Task<AccessRules> ReadAsync(AppDbContext database)
    {
        var given = (await database.UserRoles.AsNoTracking().ToListAsync()).ToLookup(r => r.UserId, r => r.RoleId);
        return new AccessRules(
            [.. (await database.Roles.AsNoTracking().ToListAsync()).Select(r =>
                new Role(r.Id, r.Name, r.Color, r.Position, r.IsEveryone, r.OnAllServers, Split(r.Servers), Split(r.Permissions)))],
            [.. (await database.RoleExceptions.AsNoTracking().ToListAsync()).Select(e => new RoleException(e.RoleId, e.ServerId, Split(e.Allow), Split(e.Deny)))],
            (await database.Users.AsNoTracking().ToListAsync()).ToImmutableDictionary(u => u.Id, u => new Person(u.Id, u.Name, u.IsOwner, [.. given[u.Id]])));
    }

    private static string Join(IEnumerable<string> ids) => string.Join(',', ids.Order(StringComparer.Ordinal));

    private static ImmutableHashSet<string> Split(string ids) => [.. ids.Split(',', StringSplitOptions.RemoveEmptyEntries)];
}
