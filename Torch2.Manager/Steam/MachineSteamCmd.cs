using System.Diagnostics;
using System.Formats.Tar;
using Torch2.API.Steam;
using Torch2.Manager.Configs;

namespace Torch2.Manager.Steam;

/// <summary>The machine's own SteamCMD, which all of its servers share. Also runs on Linux.</summary>
public class MachineSteamCmd(ManagerConfig config, ILogger<SteamCmd> logger)
    : SteamCmd(Path.Combine(config.FullDataDirectory, "SteamCMD"), line => logger.LogInformation("{Line}", line)), IWorkshop
{
    protected override void End(Process process) => process.Kill(entireProcessTree: true);

    protected override Task UnpackTarAsync(Stream download, string destination, CancellationToken ct) =>
        TarFile.ExtractToDirectoryAsync(download, destination, overwriteFiles: true, ct);
}
