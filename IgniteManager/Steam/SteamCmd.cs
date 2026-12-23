using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.RegularExpressions;
using IgniteAPI.Games;
using IgniteManager.Configs;

namespace IgniteManager.Steam;

/// <summary>Downloads SteamCMD when it is missing, and uses it to install dedicated servers and mods.</summary>
public partial class SteamCmd(ManagerConfig config, IHttpClientFactory httpClients, ILogger<SteamCmd> logger) : IWorkshop
{
    // SteamCMD can't run twice from the same folder.
    private readonly SemaphoreSlim _gate = new(1, 1);

    // SteamCMD often ends with this code when it updated itself first, even if the install then worked.
    private const int UpdatedItselfExitCode = 7;

    // SteamCMD's other log, about its own updates, also has many lines that only matter for finding faults in it.
    private static readonly string[] SelfUpdateLines =
        ["Checking for", "Downloading update", "Download Complete", "Extracting", "Installing update", "Update complete"];

    private string Folder => Path.Combine(config.FullDataDirectory, "SteamCMD");

    private string Executable => Path.Combine(Folder, OperatingSystem.IsWindows() ? "steamcmd.exe" : "steamcmd.sh");

    /// <param name="output">Gets every line SteamCMD prints, as it happens.</param>
    public async Task InstallAsync(
        int appId, string folder, string? branch, string? branchPassword,
        IProgress<string> progress, Action<string>? output, CancellationToken ct)
    {
        void OnLine(string line)
        {
            if (!string.IsNullOrWhiteSpace(branchPassword))
                line = line.Replace(branchPassword, "***");
            logger.LogInformation("SteamCMD: {Line}", line);
            output?.Invoke(line);
            if (DescribeProgress(line) is { } text)
                progress.Report(text);
        }

        var result = await RunAsync(
            BuildArguments(appId, folder, branch, branchPassword), folder, line => IsSuccess(line, appId), progress, OnLine, ct);
        if (!result.Succeeded)
        {
            throw new GameOperationException(
                $"Steam couldn't install the game (exit code {result.ExitCode}). {result.LastError}".TrimEnd());
        }
    }

    public async Task DownloadItemsAsync(
        int appId, IReadOnlyCollection<ulong> items, string folder, Action<string> output, CancellationToken ct)
    {
        void OnLine(string line)
        {
            logger.LogInformation("SteamCMD: {Line}", line);
            output(line);
        }

        // The result says nothing about single items.
        await RunAsync(BuildItemArguments(appId, items, folder), folder, _ => false, null, OnLine, ct);
    }

    /// <summary>Runs SteamCMD when nothing else is using it, and downloads it first when it is missing.</summary>
    private async Task<RunResult> RunAsync(
        List<string> arguments, string folder, Func<string, bool> isSuccess, IProgress<string>? progress,
        Action<string> onLine, CancellationToken ct)
    {
        progress?.Report("Waiting for SteamCMD");
        await _gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(Executable))
            {
                progress?.Report("Downloading SteamCMD");
                onLine("Downloading SteamCMD");
                await DownloadAsync(ct);
            }

            Directory.CreateDirectory(folder);
            progress?.Report("Checking for updates");
            var result = await RunProcessAsync(arguments, isSuccess, onLine, ct);
            if (!result.Succeeded && result.ExitCode == UpdatedItselfExitCode)
            {
                logger.LogInformation("SteamCMD ended with exit code {Code}, trying once more", result.ExitCode);
                result = await RunProcessAsync(arguments, isSuccess, onLine, ct);
            }

            if (!result.Succeeded)
                logger.LogError("SteamCMD ended with exit code {Code}. {Error}", result.ExitCode, result.LastError);
            return result;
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

    internal static List<string> BuildItemArguments(int appId, IEnumerable<ulong> items, string folder)
    {
        // One item that can't be downloaded doesn't stop the others.
        List<string> arguments =
        [
            "+@ShutdownOnFailedCommand", "0",
            "+@NoPromptForPassword", "1",
            "+force_install_dir", folder,
            "+login", "anonymous"
        ];
        foreach (var item in items)
            arguments.AddRange(["+workshop_download_item", appId.ToString(), item.ToString()]);
        arguments.Add("+quit");
        return arguments;
    }

    /// <summary>
    /// True for "Success! App '298740' fully installed." and "Success! App '298740' already up to date."
    /// </summary>
    internal static bool IsSuccess(string line, int appId) =>
        line.Contains($"Success! App '{appId}'", StringComparison.Ordinal);

    /// <summary>
    /// Turns "Update state (0x61) downloading, progress: 42.05 (123 / 456)" into a short text for the server's card.
    /// </summary>
    internal static string? DescribeProgress(string line)
    {
        if (ProgressLine().Match(line) is not { Success: true } match)
            return null;

        var step = match.Groups["step"].Value switch
        {
            "downloading" => "Downloading game files",
            "verifying install" or "verifying update" => "Checking game files",
            "committing" => "Installing game files",
            _ => "Preparing game files"
        };
        return $"{step}, {match.Groups["percent"].Value}%";
    }

    /// <summary>Removes the time that SteamCMD puts before each line in its log files.</summary>
    internal static string WithoutTime(string line) => LogTime().Replace(line, "").Trim();

    [GeneratedRegex(@"^Update state \(0x[0-9a-fA-F]+\) (?<step>[^,]+), progress: (?<percent>[\d.]+)")]
    private static partial Regex ProgressLine();

    [GeneratedRegex(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\]")]
    private static partial Regex LogTime();

    private async Task<RunResult> RunProcessAsync(
        List<string> arguments, Func<string, bool> isSuccess, Action<string> onLine, CancellationToken ct)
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

        // On Windows SteamCMD holds redirected output back until it has a few kilobytes, which can take minutes. It
        // writes the same lines to its log files at once, so those are shown, and the output only gives the result.
        var live = OperatingSystem.IsWindows() ? new LiveLog(Path.Combine(Folder, "logs"), onLine) : null;

        using var process = Process.Start(info) ?? throw new GameOperationException("SteamCMD didn't start.");
        process.StandardInput.Close();
        var lastError = "";
        var installed = false;
        var held = new List<string>();
        using var ended = new CancellationTokenSource();
        var following = live?.FollowAsync(ended.Token) ?? Task.CompletedTask;
        try
        {
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                line = line.Trim();
                if (line.Length == 0)
                    continue;
                if (live == null)
                    onLine(line);
                else
                    held.Add(line);
                if (line.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
                    lastError = line;
                installed |= isSuccess(line);
            }

            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        finally
        {
            ended.Cancel();
            await following;
        }

        // Without its log files the lines come late, but they still come.
        if (live is { HasLines: false })
            held.ForEach(onLine);

        return new RunResult(process.ExitCode, installed, lastError);
    }

    private readonly record struct RunResult(int ExitCode, bool Installed, string LastError)
    {
        public bool Succeeded => Installed || ExitCode == 0;
    }

    private sealed class LiveLog(string folder, Action<string> onLine)
    {
        private readonly LogFollower _selfUpdate = new(Path.Combine(folder, "bootstrap_log.txt"));
        private readonly LogFollower _console = new(Path.Combine(folder, "console_log.txt"));

        public bool HasLines { get; private set; }

        public async Task FollowAsync(CancellationToken ended)
        {
            while (!ended.IsCancellationRequested)
            {
                Show(includeUnfinished: false);
                await Task.Delay(500, ended).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            Show(includeUnfinished: true);
        }

        private void Show(bool includeUnfinished)
        {
            foreach (var line in _selfUpdate.ReadNew(includeUnfinished).Select(WithoutTime))
            {
                if (SelfUpdateLines.Any(start => line.StartsWith(start, StringComparison.Ordinal)))
                    onLine(line);
            }

            foreach (var line in _console.ReadNew(includeUnfinished).Select(WithoutTime).Where(line => line.Length > 0))
            {
                HasLines = true;
                onLine(line);
            }
        }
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
