namespace IgniteWebUI.Services.Accounts;

/// <summary>Says for the history what a change of the roles did.</summary>
public static class AccessChanges
{
    /// <param name="nameOf">The name of a permission.</param>
    /// <returns>What somebody did, and the server it is about when it is only about one.</returns>
    public static IEnumerable<(string Action, string ServerId)> Describe(AccessRules before, AccessRules after, Func<string, string> nameOf)
    {
        foreach (var role in after.Ordered)
        {
            if (before.Find(role.Id) is not { } old)
            {
                yield return ($"added the role {role.Name}", "");
                continue;
            }

            var changes = new List<string>();
            if (old.Name != role.Name)
                changes.Add($"it was called {old.Name}");
            if (role.OnAllServers != old.OnAllServers || !role.Servers.SetEquals(old.Servers))
                changes.Add(role.OnAllServers ? "counts on all servers" : $"counts on {(role.Servers.Count == 1 ? "1 server" : $"{role.Servers.Count} servers")}");
            changes.AddRange(Lists(("allows", role.Permissions.Except(old.Permissions)), ("no longer allows", old.Permissions.Except(role.Permissions))));
            if (changes.Count > 0 || role.Color != old.Color)
                yield return ($"changed the role {role.Name}{Details(changes)}", "");
        }

        foreach (var old in before.Ordered.Where(r => after.Find(r.Id) == null))
            yield return ($"deleted the role {old.Name}", "");

        // Adding or deleting a role moves others without changing which one is higher.
        if (!before.Ordered.Select(r => r.Id).Where(id => after.Find(id) != null).SequenceEqual(after.Ordered.Select(r => r.Id).Where(id => before.Find(id) != null)))
            yield return ("changed the order of the roles", "");

        foreach (var (roleId, serverId) in before.Exceptions.Concat(after.Exceptions).Select(e => (e.RoleId, e.ServerId)).Distinct())
        {
            if (after.Find(roleId) is not { } role)
                continue;
            var (old, now) = (before.FindException(roleId, serverId), after.FindException(roleId, serverId));
            if (now == null)
                yield return ($"removed the exceptions of the role {role.Name}", serverId);
            else if (old == null || !old.Allow.SetEquals(now.Allow) || !old.Deny.SetEquals(now.Deny))
                yield return ($"changed the exceptions of the role {role.Name}{Details(Lists(("allowed", now.Allow), ("denied", now.Deny)))}", serverId);
        }

        foreach (var person in after.People.Values)
        {
            if (!before.People.TryGetValue(person.Id, out var old))
                continue;
            var given = person.Roles.Except(old.Roles).Select(after.Find).OfType<Role>().Select(r => r.Name).ToList();
            var taken = old.Roles.Except(person.Roles).Select(after.Find).OfType<Role>().Select(r => r.Name).ToList();
            if (given.Count > 0)
                yield return ($"gave {person.Name} the role {string.Join(", ", given)}", "");
            if (taken.Count > 0)
                yield return ($"took the role {string.Join(", ", taken)} from {person.Name}", "");
        }

        IEnumerable<string> Lists(params (string Verb, IEnumerable<string> Permissions)[] lists) =>
            lists.Where(l => l.Permissions.Any()).Select(l => $"{l.Verb} {string.Join(", ", l.Permissions.Select(nameOf).Order())}");
    }

    private static string Details(IEnumerable<string> details) => details.Any() ? $" ({string.Join("; ", details)})" : "";
}
