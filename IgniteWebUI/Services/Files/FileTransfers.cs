using System.Net.Mime;
using System.Text.Json;
using IgniteAPI.DTOs.Instances;
using IgniteAPI.Machines;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.Files
{
    /// <summary>Sends files between a browser and the machine of a server.</summary>
    public static class FileTransfers
    {
        public static string Link(string serverId, string path) =>
            $"/instances/{Uri.EscapeDataString(serverId)}/files/download?path={Uri.EscapeDataString(path)}";

        /// <summary>Lets signed-in people save one of a server's files.</summary>
        public static void MapFileDownloads(this WebApplication app)
        {
            app.MapGet("/instances/{serverId}/files/download", async (
                string serverId, string path, InstanceManager servers, MachineRegistry machines, AccessService access, HistoryService history, HttpContext http) =>
            {
                if (servers.GetInstanceByID(serverId) is not { } server)
                    return Results.NotFound();
                if (access.Refuse(http, Permissions.ReadFiles, server.InstanceID) is { } refused)
                    return refused;
                var caller = AccessService.CallerOf(http.User);

                async Task<(FilePart? Part, string? Problem)> ReadAsync(long offset)
                {
                    var result = await machines.ExecuteAsync(caller, server.MachineId, MachineOperations.ReadFile, server.InstanceID, new FileRequest { Path = path, Offset = offset });
                    var part = result.Success ? result.Data?.Deserialize<FilePart>(MachineProtocol.JsonOptions) : null;
                    return (part, part == null ? result.Message ?? "The machine sent no answer." : null);
                }

                var (first, problem) = await ReadAsync(0);
                if (first == null)
                    return Results.Text(problem, statusCode: StatusCodes.Status404NotFound);

                await history.AddAsync(caller, $"downloaded the file {path}", server.InstanceID);
                FileDownloads.SetHeaders(http.Response, MediaTypeNames.Application.Octet, path.Split('/')[^1]);
                http.Response.ContentLength = first.Size;
                if (!await FileDownloads.CopyAsync(first, async offset => (await ReadAsync(offset)).Part, http.Response.Body, http.RequestAborted))
                    http.Abort(); // Too late for an error page, but the browser shows that the download failed.
                return Results.Empty;
            });
        }

        /// <summary>Sends a file piece by piece and then puts it in its place. Returns why it didn't work, or null.</summary>
        public static async Task<string?> UploadAsync(
            this MachineRegistry machines, Caller caller, TorchInstanceBase server, Stream content, PlaceFileRequest request, Action<long>? progress = null)
        {
            var buffer = new byte[FilePart.MaxSize];
            request.UploadId = "";
            request.Size = 0;
            do
            {
                var count = await content.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
                if (count == 0 && request.Size > 0)
                    break;

                var sent = await machines.ExecuteAsync(caller, server.MachineId, MachineOperations.UploadFile, server.InstanceID,
                    new UploadPart { UploadId = request.UploadId, Path = request.Path, Data = buffer[..count] });
                if (!sent.Success)
                    return sent.Message ?? "The machine sent no answer.";

                request.UploadId = sent.Message!;
                request.Size += count;
                progress?.Invoke(request.Size);
                if (count < buffer.Length)
                    break;
            }
            while (true);

            var placed = await machines.ExecuteAsync(caller, server.MachineId, MachineOperations.PlaceFile, server.InstanceID, request);
            return placed.Success ? null : placed.Message ?? "The machine sent no answer.";
        }
    }
}
