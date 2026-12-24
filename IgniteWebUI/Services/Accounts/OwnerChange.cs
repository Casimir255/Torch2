namespace IgniteWebUI.Services.Accounts;

/// <summary>
/// Makes somebody the owner from the website's own computer, for when the owner is gone. Whoever can run this can also
/// open the database, so it asks for nothing else.
/// </summary>
public static class OwnerChange
{
    public const string Command = "set-owner";

    /// <returns>The program's exit code.</returns>
    public static async Task<int> RunAsync(AccessService access, string[] args, TextWriter output)
    {
        var people = access.Rules.People.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (people.Count == 0)
        {
            await output.WriteLineAsync("There are no users yet. Start the website and create the first one with the code from its log. They become the owner.");
            return 1;
        }

        var person = args.Length == 1 ? people.Find(p => p.Name.Equals(args[0].Trim(), StringComparison.OrdinalIgnoreCase)) : null;
        if (person == null)
        {
            await output.WriteLineAsync($"Usage: IgniteWebUI {Command} <name>");
            await output.WriteLineAsync($"Users: {string.Join(", ", people.Select(p => p.IsOwner ? $"{p.Name} (owner)" : p.Name))}");
            return 1;
        }

        if (await access.HandOverAsync(Caller.Website, person.Id) is { } problem)
        {
            await output.WriteLineAsync(problem);
            return 1;
        }

        await output.WriteLineAsync($"{person.Name} is the owner now. Restart the website if it is running.");
        return 0;
    }
}
