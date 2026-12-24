using System.Reflection;

namespace IgniteWebUI.Services.Accounts;

/// <summary>
/// Who may open a page: whoever has one of these permissions. Without any, everybody who is signed in, or everybody who
/// may see the server when the page is about one.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class NeedsAttribute(params string[] permissions) : Attribute
{
    public IReadOnlyList<string> Permissions { get; } = permissions;

    /// <summary>What a page needs. One that doesn't say it needs an administrator, so nothing new is open by accident.</summary>
    public static IReadOnlyList<string> Of(Type page) =>
        page.GetCustomAttribute<NeedsAttribute>()?.Permissions ?? [Accounts.Permissions.Administrator];
}

/// <summary>The page that is open. The router sets it before the page is drawn.</summary>
public sealed class CurrentPage
{
    public Type? Type { get; set; }

    /// <summary>True for the page of one server.</summary>
    public bool IsOnServer { get; set; }
}
