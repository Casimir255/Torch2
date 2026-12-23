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

    // SteamCMD often ends with this code when it updated itself first, even if the install then worked.
    private const int UpdatedItselfExitCode = 7;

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
            var arguments = BuildArguments(appId, folder, branch, branchPassword);
            var result = await RunAsync(arguments, appId, progress, ct);
            if (!result.Succeeded && result.ExitCode == UpdatedItselfExitCode)
            {
                logger.LogInformation("SteamCMD ended with exit code {Code}, trying once more", result.ExitCode);
                result = await RunAsync(arguments, appId, progress, ct);
            }

            if (result.Succeeded)
                return;

            logger.LogError("SteamCMD ended with exit code {Code}. {Error}", result.ExitCode, result.LastError);
            throw new GameOperationException(
                $"Steam couldn't install the game (exit code {result.ExitCode}). {result.LastError}".TrimEnd());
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

    /// <summary>
    /// True for "Success! App '298740' fully installed." and "Success! App '298740' already up to date."
    /// </summary>
    internal static bool IsSuccess(string line, int appId) =>
        line.Contains($"Success! App '{appId}'", StringComparison.Ordinal);

    private async Task<RunResult> RunAsync(
        List<string> arguments, int appId, IProgress<string> progress, CancellationToken ct)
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
        var installed = false;
        try
        {
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                line = line.Trim();
                if (line.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
                    lastError = line;
                installed |= IsSuccess(line, appId);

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

        return new RunResult(process.ExitCode, installed, lastError);
    }

    private readonly record struct RunResult(int ExitCode, bool Installed, string LastError)
    {
        public bool Succeeded => Installed || ExitCode == 0;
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
