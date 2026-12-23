using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using IgniteAPI.Games;
using IgniteManager.Configs;

namespace IgniteManager.Steam;

/// <summary>Downloads SteamCMD when it is missing, and uses it to install dedicated servers.</summary>
public class SteamCmd(ManagerConfig config, IHttpClientFactory httpClients, ILogger<SteamCmd> logger)
{
    // SteamCMD can't run twice from the same folder.
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string Folder => Path.Combine(config.FullDataDirectory, "SteamCMD");

    private string Executable => Path.Combine(Folder, OperatingSystem.IsWindows() ? "steamcmd.exe" : "steamcmd.sh");

    public async Task InstallAsync(
        int appId, string folder, string? branch, string? branchPassword, IProgress<string> progress, CancellationToken ct)
    {
        progress.Report("Waiting for SteamCMD");
        await _gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(Executable))
            {
                progress.Report("Downloading SteamCMD");
                await DownloadAsync(ct);
            }

            Directory.CreateDirectory(folder);
            progress.Report("Checking for updates");
            await RunAsync(BuildArguments(appId, folder, branch, branchPassword), progress, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static List<string> BuildArguments(int appId, string folder, string? branch, string? branchPassword)
    {
        List<string> arguments =
        [
            "+@ShutdownOnFailedCommand", "1",
            "+@NoPromptForPassword", "1",
            "+force_install_dir", folder,
            "+login", "anonymous",
            "+app_update", appId.ToString()
        ];

        // "public" is Steam's name for the normal version. Naming it also returns an install from a beta to normal.
        arguments.AddRange(["-beta", string.IsNullOrWhiteSpace(branch) ? "public" : branch]);
        if (!string.IsNullOrWhiteSpace(branchPassword))
            arguments.AddRange(["-betapassword", branchPassword]);
        arguments.Add("+quit");
        return arguments;
    }

    private async Task RunAsync(List<string> arguments, IProgress<string> progress, CancellationToken ct)
    {
        var info = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = Folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true
        };
        arguments.ForEach(info.ArgumentList.Add);

        using var process = Process.Start(info) ?? throw new GameOperationException("SteamCMD didn't start.");
        process.StandardInput.Close();
        var lastError = "";
        try
        {
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                line = line.Trim();
                if (line.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
                    lastError = line;

                // For example: Update state (0x61) downloading, progress: 42.05 (123 / 456)
                var at = line.IndexOf("progress: ", StringComparison.Ordinal);
                if (at >= 0)
                    progress.Report($"Downloading game files, {line[(at + 10)..].Split(' ')[0]}%");
            }

            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        if (process.ExitCode == 0)
            return;

        logger.LogError("SteamCMD ended with exit code {Code}. {Error}", process.ExitCode, lastError);
        throw new GameOperationException(
            $"Steam couldn't install the game (exit code {process.ExitCode}). {lastError}".TrimEnd());
    }

    private async Task DownloadAsync(CancellationToken ct)
    {
        var windows = OperatingSystem.IsWindows();
        var url = "https://steamcdn-a.akamaihd.net/client/installer/" + (windows ? "steamcmd.zip" : "steamcmd_linux.tar.gz");
        Directory.CreateDirectory(Folder);

        using var client = httpClients.CreateClient();
        using var download = new MemoryStream(await client.GetByteArrayAsync(url, ct));
        if (windows)
        {
            using var archive = new ZipArchive(download);
            archive.ExtractToDirectory(Folder, overwriteFiles: true);
        }
        else
        {
            await using var unzipped = new GZipStream(download, CompressionMode.Decompress);
            await TarFile.ExtractToDirectoryAsync(unzipped, Folder, overwriteFiles: true, ct);
        }
    }
}
