namespace IgniteWebUI.Services.Accounts;

/// <summary>Checks for addresses that send a file. Pages have their own way.</summary>
public static class DownloadAccess
{
    /// <summary>Returns what to answer when the signed-in person may not have this, or null. Somebody who can't see a server isn't told that it exists.</summary>
    /// <param name="serverId">The full id of the server, or null for something of the whole website.</param>
    public static IResult? Refuse(this AccessService access, HttpContext http, string permission, string? serverId = null)
    {
        var caller = AccessService.CallerOf(http.User);
        if (serverId != null && !access.Can(caller, Permissions.ViewServer, serverId))
            return Results.NotFound();
        return access.Can(caller, permission, serverId) ? null : Results.Text(AccessService.Refused, statusCode: StatusCodes.Status403Forbidden);
    }
}
