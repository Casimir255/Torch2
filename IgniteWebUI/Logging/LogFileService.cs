using System.IO.Compression;
using System.Net.Mime;
using System.Text;
using System.Text.Json;
using IgniteAPI.Machines;
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace IgniteWebUI.Logging
{
    public enum LogPlaceKind { Server, Machine, Website }

    /// <summary>Something that keeps its own log files.</summary>
    public sealed record LogPlace(LogPlaceKind Kind, string Id, string Name)
    {
        public string Link(LogFileInfo file) => $"/logs/files/{Kind}/{Uri.EscapeDataString(Id)}/{Uri.EscapeDataString(file.Name)}";
    }

    /// <summary>A log file and what keeps it.</summary>
    public sealed record PlacedLogFile(LogPlace Place, LogFileInfo File)
    {
        /// <summary>The day the file is about. Its name says so, because an old file can still be changed later.</summary>
        public DateOnly Day { get; } =
            DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(File.Name).Split('-', 2)[^1], "yyyy-MM-dd", out var day)
                ? day
                : DateOnly.FromDateTime(File.ChangedUtc.ToLocalTime());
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

        /// <summary>One server, or everything when no server is given.</summary>
        public List<LogPlace> GetPlaces(string? serverId) =>
            serverId == null ? GetPlaces() : FindServer(serverId) is { } server ? [server] : [];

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

        /// <summary>Writes a file as it is right now. The piece is its first one. Returns false when the rest can't be read any more.</summary>
        public async Task<bool> CopyAsync(LogPlace place, string name, LogFilePart? part, Stream target, CancellationToken ct)
        {
            // The file can grow in the meantime. People get what was there when they asked.
            var size = part?.Size ?? 0;
            for (long offset = 0; offset < size;)
            {
                if (part is not { Data.Length: > 0 })
                    return false;

                var count = (int)Math.Min(size - offset, part.Data.Length);
                await target.WriteAsync(part.Data.AsMemory(0, count), ct);
                offset += count;
                if (offset < size)
                    (part, _) = await ReadAsync(place, name, offset);
            }

            return true;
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
        /// <param name="serverId">Null for the files of everything.</param>
        public static string DayLink(DateOnly day, string? serverId) =>
            $"/logs/days/{day:yyyy-MM-dd}" + (serverId == null ? "" : $"?server={Uri.EscapeDataString(serverId)}");

        /// <summary>Lets signed-in people save whole log files.</summary>
        public static void MapLogDownloads(this WebApplication app)
        {
            app.MapGet("/logs/files/{kind}/{id}/{name}", async (LogPlaceKind kind, string id, string name, LogFileService files, HttpContext http) =>
            {
                if (files.Find(kind, id) is not { } place)
                    return Results.NotFound();

                var (part, problem) = await files.ReadAsync(place, name, 0);
                if (part == null)
                    return Results.Text(problem, statusCode: StatusCodes.Status404NotFound);

                SetHeaders(http.Response, MediaTypeNames.Text.Plain + "; charset=utf-8", $"{place.Name} {name}");
                http.Response.ContentLength = part.Size;
                if (!await files.CopyAsync(place, name, part, http.Response.Body, http.RequestAborted))
                    http.Abort(); // Too late for an error page, but the browser shows that the download failed.
                return Results.Empty;
            });

            app.MapGet("/logs/days/{day}", async (DateOnly day, string? server, LogFileService files, HttpContext http) =>
            {
                var places = files.GetPlaces(server);
                var lists = await Task.WhenAll(places.Select(async place => (Place: place, Found: await files.ListAsync(place))));
                var wanted = lists.SelectMany(l => l.Found.Files.Select(f => new PlacedLogFile(l.Place, f))).Where(f => f.Day == day).ToList();
                if (wanted.Count == 0)
                    return Results.NotFound();

                var missing = lists.Where(l => l.Found.Problem != null).Select(l => $"{l.Place.Name}: {l.Found.Problem}").ToList();
                SetHeaders(http.Response, MediaTypeNames.Application.Zip, $"{(server == null ? "Logs" : places[0].Name)} {day:yyyy-MM-dd}.zip");

                // ZipArchive still ends each file with a few small writes that aren't asynchronous.
                if (http.Features.Get<IHttpBodyControlFeature>() is { } body)
                    body.AllowSynchronousIO = true;

                var ct = http.RequestAborted;
                await using var zip = await ZipArchive.CreateAsync(http.Response.Body, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, ct);

                // Two servers can have the same name.
                var folders = new Dictionary<LogPlace, string>();
                foreach (var (place, file) in wanted)
                {
                    if (!folders.TryGetValue(place, out var folder))
                    {
                        folder = FileName(place.Name);
                        folders[place] = folder = folders.ContainsValue(folder) ? $"{folder} {FileName(place.Id)}" : folder;
                    }

                    var (part, problem) = await files.ReadAsync(place, file.Name, 0);
                    if (part == null)
                    {
                        missing.Add($"{place.Name}, {file.Name}: {problem}");
                        continue;
                    }

                    await using var entry = await zip.CreateEntry($"{folder}/{file.Name}").OpenAsync(ct);
                    if (!await files.CopyAsync(place, file.Name, part, entry, ct))
                        missing.Add($"{place.Name}, {file.Name}: only its first part could be read.");
                }

                if (missing.Count > 0)
                {
                    await using var note = await zip.CreateEntry("Missing files.txt").OpenAsync(ct);
                    await note.WriteAsync(Encoding.UTF8.GetBytes(string.Join("\r\n", missing)), ct);
                }

                return Results.Empty;
            });
        }

        private static void SetHeaders(HttpResponse response, string type, string fileName)
        {
            response.ContentType = type;
            response.Headers.CacheControl = "no-store";
            response.Headers.XContentTypeOptions = "nosniff";
            var disposition = new ContentDispositionHeaderValue("attachment");
            disposition.SetHttpFileName(FileName(fileName));
            response.Headers.ContentDisposition = disposition.ToString();
        }

        // Written out, because Linux allows characters that Windows can't save. Dots alone would lead to another folder.
        private static string FileName(string name) =>
            string.Concat(name.Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.') is { Length: > 0 } safe ? safe : "_";
    }
}
