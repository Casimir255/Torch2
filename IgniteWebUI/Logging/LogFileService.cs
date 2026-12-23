using System.Net.Mime;
using System.Text.Json;
using IgniteAPI.Machines;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using Microsoft.Net.Http.Headers;

namespace IgniteWebUI.Logging
{
    public enum LogPlaceKind { Server, Machine, Website }

    /// <summary>Something that keeps its own log files.</summary>
    public sealed record LogPlace(LogPlaceKind Kind, string Id, string Name)
    {
        public string Link(LogFileInfo file) => $"/logs/files/{Kind}/{Uri.EscapeDataString(Id)}/{Uri.EscapeDataString(file.Name)}";
    }

    /// <summary>Gets log files from the website's own folder, and from the machines through their connection.</summary>
    public class LogFileService(IgniteWebUICfg config, InstanceManager servers, MachineRegistry machines)
    {
        private const string WebsiteId = "all";

        // The same place NLog puts them.
        private string WebsiteFolder => Path.GetFullPath(config.Logging.LogDirectory, AppContext.BaseDirectory);

        /// <summary>Everything that has log files right now: the servers first, then what runs them.</summary>
        public List<LogPlace> GetPlaces() =>
        [
            .. servers.ActiveInstances.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(s => new LogPlace(LogPlaceKind.Server, s.InstanceID, s.Name)),
            .. machines.Machines.OrderBy(m => m.Info.MachineName, StringComparer.OrdinalIgnoreCase).Select(m => new LogPlace(LogPlaceKind.Machine, m.Id, $"Manager on {m.Info.MachineName}")),
            new LogPlace(LogPlaceKind.Website, WebsiteId, "Website")
        ];

        /// <param name="serverId">The server's full or short id.</param>
        public LogPlace? FindServer(string serverId) =>
            servers.GetInstanceByID(serverId) is { } server ? new LogPlace(LogPlaceKind.Server, server.InstanceID, server.Name) : null;

        public LogPlace? Find(LogPlaceKind kind, string id) => kind switch
        {
            LogPlaceKind.Server => FindServer(id),
            _ => GetPlaces().FirstOrDefault(p => p.Kind == kind && p.Id == id)
        };

        /// <returns>The files, newest first, or the reason why they can't be listed.</returns>
        public async Task<(List<LogFileInfo> Files, string? Problem)> ListAsync(LogPlace place)
        {
            if (place.Kind == LogPlaceKind.Website)
                return (LogFolder.List(WebsiteFolder), null);

            var (files, problem) = await AskAsync<List<LogFileInfo>>(place, MachineOperations.GetLogFiles, null);
            return (files ?? [], problem);
        }

        /// <returns>The piece of the file that starts at the offset, or the reason why there is none.</returns>
        public async Task<(LogFilePart? Part, string? Problem)> ReadAsync(LogPlace place, string name, long offset)
        {
            if (place.Kind == LogPlaceKind.Website)
                return LogFolder.Read(WebsiteFolder, name, offset) is { } part ? (part, null) : (null, "That log file no longer exists.");

            return await AskAsync<LogFilePart>(place, MachineOperations.ReadLogFile, new LogFileRequest { Name = name, Offset = offset });
        }

        private async Task<(T? Data, string? Problem)> AskAsync<T>(LogPlace place, string operation, object? payload) where T : class
        {
            var isServer = place.Kind == LogPlaceKind.Server;
            var machine = isServer ? servers.GetInstanceByID(place.Id)?.MachineId : place.Id;
            var result = await machines.ExecuteAsync(machine, operation, isServer ? place.Id : "", payload);
            var data = result.Success ? result.Data?.Deserialize<T>(MachineProtocol.JsonOptions) : null;
            return (data, data == null ? result.Message ?? "The machine sent no answer." : null);
        }
    }

    public static class LogDownloads
    {
        /// <summary>Lets signed-in people save whole log files.</summary>
        public static void MapLogDownloads(this WebApplication app) =>
            app.MapGet("/logs/files/{kind}/{id}/{name}", async (LogPlaceKind kind, string id, string name, LogFileService files, HttpContext http) =>
            {
                if (files.Find(kind, id) is not { } place)
                    return Results.NotFound();

                var (part, problem) = await files.ReadAsync(place, name, 0);
                if (part == null)
                    return Results.Text(problem, statusCode: StatusCodes.Status404NotFound);

                // The file can grow in the meantime. People get what was there when they asked.
                var left = part.Size;
                var response = http.Response;
                response.ContentType = MediaTypeNames.Text.Plain + "; charset=utf-8";
                response.ContentLength = left;
                response.Headers.CacheControl = "no-store";
                response.Headers.XContentTypeOptions = "nosniff";
                var disposition = new ContentDispositionHeaderValue("attachment");
                disposition.SetHttpFileName(string.Join("_", $"{place.Name} {name}".Split(Path.GetInvalidFileNameChars())));
                response.Headers.ContentDisposition = disposition.ToString();

                for (long offset = 0; left > 0;)
                {
                    if (part is not { Data.Length: > 0 })
                    {
                        // Too late for an error page, but the browser shows that the download failed.
                        http.Abort();
                        break;
                    }

                    var count = (int)Math.Min(left, part.Data.Length);
                    await response.Body.WriteAsync(part.Data.AsMemory(0, count), http.RequestAborted);
                    offset += count;
                    left -= count;
                    if (left > 0)
                        (part, _) = await files.ReadAsync(place, name, offset);
                }

                return Results.Empty;
            });
    }
}
