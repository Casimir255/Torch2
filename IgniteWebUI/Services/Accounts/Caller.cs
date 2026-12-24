namespace IgniteWebUI.Services.Accounts;

/// <summary>
/// Who asks for something. Everything that reads or changes a server needs one, so a new page can't forget to say it.
/// </summary>
public sealed record Caller
{
    private Caller(string name) => Name = name;

    /// <summary>The website's own background work, such as updating plugins by itself. It may do everything.</summary>
    public static Caller Website { get; } = new("The website") { IsWebsite = true };

    /// <summary>Somebody who isn't signed in. They may do nothing.</summary>
    public static Caller Nobody { get; } = new("");

    public static Caller User(int id, string name) => new(name) { UserId = id };

    public string Name { get; }
    public bool IsWebsite { get; private init; }
    public int? UserId { get; private init; }

    /// <summary>Set while somebody looks at the website the way a role or another person sees it. They can't change anything then.</summary>
    public Preview? Preview { get; init; }
}

/// <summary>Whose view of the website is shown: one person's, or that of somebody with only one role.</summary>
public sealed record Preview(string Name, int? UserId, int? RoleId);
