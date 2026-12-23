using IgniteAPI.Machines;
using IgniteWebUI.Services.Machines;
using Microsoft.AspNetCore.Authorization;

namespace IgniteWebUI.Services.Plugins
{
    public static class PluginDownloads
    {
        /// <summary>Where machines get the packages. Only their keys are accepted here.</summary>
        public static void MapPluginDownloads(this WebApplication app) =>
            app.MapGet(MachineProtocol.PluginPath("{id}", "{version}"), (string id, string version, PluginLibrary library) =>
                    library.FindFile(id, version) is { } file ? Results.File(file, "application/zip") : Results.NotFound())
                .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = MachineKeyAuthentication.SchemeName });
    }
}
