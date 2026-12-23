namespace IgniteWebUI.Services.Machines;

/// <summary>Writes the command that links a manager to this website.</summary>
public static class EnrollCommand
{
    public static string Create(string program, string website, string code)
    {
        // The manager only accepts an unencrypted address from another computer when it is told to.
        var allowHttp = IsUnencrypted(website) ? " --allow-http" : "";
        return $"{program} enroll {website.TrimEnd('/')} {code}{allowHttp}";
    }

    /// <summary>True when others on the network could read what a manager sends to this address.</summary>
    public static bool IsUnencrypted(string website) =>
        Uri.TryCreate(website, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp && !url.IsLoopback;

    /// <summary>The website's address for a manager on the same computer.</summary>
    public static string OnThisComputer(string website) =>
        Uri.TryCreate(website, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp ? $"http://localhost:{url.Port}" : website.TrimEnd('/');

    /// <summary>The website's address for other computers, or null when that isn't known.</summary>
    public static string? ForOtherComputers(string website, string computerName, bool inContainer)
    {
        if (!Uri.TryCreate(website, UriKind.Absolute, out var url))
            return null;
        if (!url.IsLoopback)
            return website.TrimEnd('/');

        // The name of a container means nothing outside of it.
        return inContainer ? null : $"{url.Scheme}://{computerName.ToLowerInvariant()}:{url.Port}";
    }

    /// <summary>True for a complete web address. The command is run in a terminal, so nothing else may get into it.</summary>
    public static bool IsAddress(string? website) =>
        Uri.TryCreate(website?.Trim(), UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
        && website!.Trim().All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '/' or '.' or '-' or '[' or ']');
}
