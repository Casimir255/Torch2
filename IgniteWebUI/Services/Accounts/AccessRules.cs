using System.Collections.Immutable;

namespace IgniteWebUI.Services.Accounts;

/// <param name="Position">Higher roles win. Everyone is always 0.</param>
/// <param name="Servers">Where the role counts when it isn't on all servers.</param>
public sealed record Role(
    int Id, string Name, string Color, int Position, bool IsEveryone, bool OnAllServers, ImmutableHashSet<string> Servers, ImmutableHashSet<string> Permissions)
{
    public bool CountsOn(string serverId) => OnAllServers || Servers.Contains(serverId);
}

/// <summary>What is different for a role on one server.</summary>
public sealed record RoleException(int RoleId, string ServerId, ImmutableHashSet<string> Allow, ImmutableHashSet<string> Deny);

public sealed record Person(int Id, string Name, bool IsOwner, ImmutableHashSet<int> Roles);

/// <summary>
/// All roles, exceptions and people at one moment, and what follows from them. The order is Discord's: the owner and
/// administrators may do everything, everybody else gets what their roles allow, and then the server's exceptions count.
/// </summary>
public sealed record AccessRules(ImmutableList<Role> Roles, ImmutableList<RoleException> Exceptions, ImmutableDictionary<int, Person> People)
{
    /// <summary>Stands for "every server, also later ones" where permissions are compared.</summary>
    private const string AllServers = "*";

    public static AccessRules Empty { get; } = new([], [], ImmutableDictionary<int, Person>.Empty);

    /// <summary>The roles from high to low. Everyone is last.</summary>
    public IEnumerable<Role> Ordered => Roles.OrderByDescending(r => r.Position);

    public Role? Find(int roleId) => Roles.Find(r => r.Id == roleId);

    public RoleException? FindException(int roleId, string serverId) => Exceptions.Find(e => e.RoleId == roleId && e.ServerId == serverId);

    /// <summary>The roles of a person, with the one that everybody has.</summary>
    public List<Role> RolesOf(Person person) => [.. Roles.Where(r => r.IsEveryone || person.Roles.Contains(r.Id))];

    /// <summary>How high a person stands. People can only change what is below them.</summary>
    public int RankOf(Person person) => person.IsOwner ? int.MaxValue : RolesOf(person).Select(r => r.Position).DefaultIfEmpty(0).Max();

    public bool IsFull(Person person) => person.IsOwner || IsFull(RolesOf(person));

    /// <param name="serverId">The full id of the server, or null for a permission of the whole website.</param>
    public bool Allows(Person person, string permission, string? serverId = null) => person.IsOwner || Allows(RolesOf(person), permission, serverId);

    /// <summary>What somebody with exactly these roles may do.</summary>
    public bool Allows(IReadOnlyCollection<Role> roles, string permission, string? serverId = null)
    {
        if (IsFull(roles))
            return true;
        if (!Permissions.IsOnServers(permission))
            return roles.Any(r => r.OnAllServers && r.Permissions.Contains(permission));
        if (serverId == null)
            return false;
        return OnServer(roles, Permissions.ViewServer, serverId) && (permission == Permissions.ViewServer || OnServer(roles, permission, serverId));
    }

    /// <summary>Everything that decides what somebody with these roles may do, to notice when that changed.</summary>
    public string Describe(IReadOnlyCollection<Role> roles) => IsFull(roles) ? "everything" : string.Join('\n', roles.OrderBy(r => r.Id).Select(r =>
        string.Join('|', new[] { r.IsEveryone.ToString(), r.OnAllServers.ToString(), List(r.Servers), List(r.Permissions) }
            .Concat(Exceptions.Where(e => e.RoleId == r.Id).OrderBy(e => e.ServerId, StringComparer.Ordinal).Select(e => $"{e.ServerId}+{List(e.Allow)}-{List(e.Deny)}")))));

    /// <summary>Whether somebody with only this role may do something on a server, and what decides that.</summary>
    public (bool Allowed, string Why) Explain(Role role, string permission, string serverId)
    {
        List<Role> roles = [.. Roles.Where(r => r.IsEveryone && r.Id != role.Id), role];
        if (IsFull(roles))
            return (true, "Administrators may do everything");
        if (!OnServer(roles, Permissions.ViewServer, serverId))
            return (false, permission == Permissions.ViewServer ? Reason() : "Needs View server");
        return (OnServer(roles, permission, serverId), Reason());

        string Reason()
        {
            foreach (var one in roles.Where(r => r.CountsOn(serverId)).Reverse())
            {
                if (FindException(one.Id, serverId) is { } exception && (exception.Allow.Contains(permission) || exception.Deny.Contains(permission)))
                    return one.Id == role.Id ? "Exception here" : $"Exception for {one.Name}";
            }

            return roles.FirstOrDefault(r => r.CountsOn(serverId) && r.Permissions.Contains(permission)) is { } giving
                ? $"From the role {giving.Name}" : "Not in the role";
        }
    }

    private static string List(IEnumerable<string> ids) => string.Join(',', ids.Order(StringComparer.Ordinal));

    // A role for chosen servers says nothing about the whole website.
    private static bool IsFull(IReadOnlyCollection<Role> roles) => roles.Any(r => r.OnAllServers && r.Permissions.Contains(Permissions.Administrator));

    private bool OnServer(IReadOnlyCollection<Role> roles, string permission, string serverId)
    {
        var counting = roles.Where(r => r.CountsOn(serverId)).ToList();
        var allowed = counting.Any(r => r.Permissions.Contains(permission));

        // First what is different for everyone, then for the person's own roles. When those disagree, allow wins.
        foreach (var step in counting.GroupBy(r => r.IsEveryone).OrderByDescending(g => g.Key))
        {
            var exceptions = step.Select(r => FindException(r.Id, serverId)).OfType<RoleException>().ToList();
            if (exceptions.Any(e => e.Allow.Contains(permission)))
                allowed = true;
            else if (exceptions.Any(e => e.Deny.Contains(permission)))
                allowed = false;
        }

        return allowed;
    }

    /// <summary>
    /// Finds something this change gives that the person who makes it doesn't have, or returns null. It looks at each role,
    /// so a role can't be prepared for later, and at each person, because taking a denial away gives something too.
    /// </summary>
    public string? FindTooMuch(AccessRules after, Person actor, IReadOnlyCollection<string> servers)
    {
        if (IsFull(actor))
            return null;

        var known = Permissions.All.Select(p => p.Id)
            .Concat(after.Roles.SelectMany(r => r.Permissions)).Concat(after.Exceptions.SelectMany(e => e.Allow)).ToHashSet();
        var mine = Everything(actor, known, servers);

        foreach (var role in after.Roles)
        {
            var before = Find(role.Id) is { } old ? Given(old, servers) : [];
            if (after.Given(role, servers).Except(before).FirstOrDefault(g => !mine.Contains(g)) is { Permission: not null } given)
                return given.Permission;
        }

        foreach (var person in after.People.Values)
        {
            var before = People.TryGetValue(person.Id, out var old) ? Everything(old, known, servers) : [];
            if (after.Everything(person, known, servers).Except(before).FirstOrDefault(g => !mine.Contains(g)) is { Permission: not null } given)
                return given.Permission;
        }

        return null;
    }

    /// <summary>Finds something this change takes from somebody who isn't below the person who makes it, or returns null.</summary>
    public (string Permission, Person From)? FindTaken(AccessRules after, Person actor, IReadOnlyCollection<string> servers)
    {
        if (IsFull(actor))
            return null;

        var known = Permissions.All.Select(p => p.Id).Concat(Roles.SelectMany(r => r.Permissions)).Concat(Exceptions.SelectMany(e => e.Allow)).ToHashSet();
        foreach (var person in People.Values.Where(p => p.Id != actor.Id && RankOf(p) >= RankOf(actor)))
        {
            var left = after.People.TryGetValue(person.Id, out var changed) ? after.Everything(changed, known, servers) : [];
            if (Everything(person, known, servers).Except(left).FirstOrDefault() is { Permission: not null } taken)
                return (taken.Permission, person);
        }

        return null;
    }

    /// <summary>Finds something that a person may do and another may not, or returns null.</summary>
    public string? FindMissing(Person actor, Person other, IReadOnlyCollection<string> servers)
    {
        if (IsFull(actor))
            return null;
        var known = Permissions.All.Select(p => p.Id).Concat(Roles.SelectMany(r => r.Permissions)).Concat(Exceptions.SelectMany(e => e.Allow)).ToHashSet();
        return Everything(other, known, servers).Except(Everything(actor, known, servers)).FirstOrDefault().Permission;
    }

    private HashSet<(string Permission, string Server)> Given(Role role, IReadOnlyCollection<string> servers)
    {
        var given = new HashSet<(string, string)>();
        foreach (var permission in role.Permissions)
        {
            if (role.OnAllServers)
                given.Add((permission, AllServers));
            if (Permissions.IsOnServers(permission))
                given.UnionWith(servers.Where(role.CountsOn).Select(s => (permission, s)));
        }

        foreach (var exception in Exceptions.Where(e => e.RoleId == role.Id && role.CountsOn(e.ServerId)))
        {
            given.ExceptWith(exception.Deny.Select(p => (p, exception.ServerId)));
            given.UnionWith(exception.Allow.Select(p => (p, exception.ServerId)));
        }

        return given;
    }

    private HashSet<(string Permission, string Server)> Everything(Person person, IEnumerable<string> known, IReadOnlyCollection<string> servers)
    {
        var roles = RolesOf(person);
        var full = IsFull(person);
        var result = new HashSet<(string, string)>();
        foreach (var permission in known)
        {
            if (full || roles.Any(r => r.OnAllServers && r.Permissions.Contains(permission)))
                result.Add((permission, AllServers));
            if (Permissions.IsOnServers(permission))
                result.UnionWith(servers.Where(s => Allows(person, permission, s)).Select(s => (permission, s)));
        }

        return result;
    }
}
