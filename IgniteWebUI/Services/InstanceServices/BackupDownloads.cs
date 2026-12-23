using System.Net.Mime;
using System.Text.Json;
using IgniteAPI.Machines;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.InstanceServices
{
    public static class BackupDownloads
    {
        public static string Link(string serverId, WorldBackup backup) =>
            $"/instances/{Uri.EscapeDataString(serverId)}/backups/{Uri.EscapeDataString(backup.Id)}/download";

        /// <summary>Lets signed-in people save a backup's zip, on whichever machine it is.</summary>
        public static void MapBackupDownloads(this WebApplication app)
        {
            app.MapGet("/instances/{serverId}/backups/{backupId}/download", async (
                string serverId, string backupId, InstanceManager servers, MachineRegistry machines, AccessService access, HistoryService history, HttpContext http) =>
            {
                if (servers.GetInstanceByID(serverId) is not { } server)
                    return Results.NotFound();
                if (access.Refuse(http, Permissions.DownloadBackups, server.InstanceID) is { } refused)
                    return refused;
                var caller = AccessService.CallerOf(http.User);

                async Task<(FilePart? Part, string? Problem)> ReadAsync(long offset)
                {
                    var result = await machines.ExecuteAsync(caller, server.MachineId, MachineOperations.ReadBackup, server.InstanceID,
                        new BackupPartRequest { BackupId = backupId, Offset = offset });
                    var part = result.Success ? result.Data?.Deserialize<FilePart>(MachineProtocol.JsonOptions) : null;
                    return (part, part == null ? result.Message ?? "The machine sent no answer." : null);
                }

                var (first, problem) = await ReadAsync(0);
                if (first == null)
                    return Results.Text(problem, statusCode: StatusCodes.Status404NotFound);

                // The id starts with the backup's date and time.
                await history.AddAsync(caller, $"downloaded the backup {backupId}", server.InstanceID);
                FileDownloads.SetHeaders(http.Response, MediaTypeNames.Application.Zip, $"{server.Name} {backupId}.zip");
                http.Response.ContentLength = first.Size;
                if (!await FileDownloads.CopyAsync(first, async offset => (await ReadAsync(offset)).Part, http.Response.Body, http.RequestAborted))
                    http.Abort(); // Too late for an error page, but the browser shows that the download failed.
                return Results.Empty;
            });
        }
    }
}
