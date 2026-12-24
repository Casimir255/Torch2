using System.Net.Mime;
using System.Text.Json;
using Torch2.API.Games;
using Torch2.API.Machines;
using Torch2.Web.Services.Accounts;
using Torch2.Web.Services.InstanceServices;
using Torch2.Web.Services.Machines;

namespace Torch2.Web.Services.Worlds
{
    public static class WorldSettingsDownloads
    {
        public static string Link(string serverId, string world) =>
            $"/instances/{Uri.EscapeDataString(serverId)}/worlds/settings/download?world={Uri.EscapeDataString(world)}";

        /// <summary>Lets signed-in people save the settings of a world as a file.</summary>
        public static void MapWorldSettingsDownloads(this WebApplication app)
        {
            app.MapGet("/instances/{serverId}/worlds/settings/download", async (
                string serverId, string world, InstanceManager servers, MachineRegistry machines, AccessService access, HistoryService history, HttpContext http) =>
            {
                if (servers.GetInstanceByID(serverId) is not { } server)
                    return Results.NotFound();
                if (access.Refuse(http, Permissions.ChangeWorldSettings, server.InstanceID) is { } refused)
                    return refused;

                var result = await machines.ExecuteAsync(AccessService.CallerOf(http.User), server.MachineId, MachineOperations.ExportWorldSettings, server.InstanceID, new WorldSettingsRequest { World = world });
                if (!result.Success)
                    return Results.Text(result.Message, statusCode: StatusCodes.Status404NotFound);

                var file = result.Data!.Value.Deserialize<WorldSettingsFile>(MachineProtocol.JsonOptions)!;
                await history.AddAsync(AccessService.CallerOf(http.User), $"downloaded the settings of the world {world}", server.InstanceID);
                FileDownloads.SetHeaders(http.Response, MediaTypeNames.Application.Octet, file.Name);
                await http.Response.Body.WriteAsync(file.Data, http.RequestAborted);
                return Results.Empty;
            });
        }
    }
}
