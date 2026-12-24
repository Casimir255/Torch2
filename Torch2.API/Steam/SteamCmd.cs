using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Torch2.API.Games;

namespace Torch2.API.Steam;

/// <summary>Downloads SteamCMD when it is missing, and uses it to install dedicated servers and mods.</summary>
/// <param name="folder">Where SteamCMD is, or goes.</param>
/// <param name="log">Gets everything SteamCMD says, and what went wrong.</param>
public class SteamCmd(string folder, Action<string> log)
{
    // SteamCMD can't run twice from the same folder.
    private readonly SemaphoreSlim _gate = new(1, 1);

    // SteamCMD often ends with this code when it updated itself first, even if the install then worked.
    private const int UpdatedItselfExitCode = 7;

    // SteamCMD's other log, about its own updates, also has many lines that only matter for finding faults in it.
    private static readonly string[] SelfUpdateLines =
        ["Checking for", "Downloading update", "Download Complete", "Extracting", "Installing update", "Update complete"];

    private static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    private string Executable => Path.Combine(folder, IsWindows ? "steamcmd.exe" : "steamcmd.sh");

    /// <param name="output">Gets every line SteamCMD prints, as it happens.</param>
    public async Task InstallAsync(
        int appId, string installFolder, string? branch, string? branchPassword,
        IProgress<string> progress, Action<string>? output, CancellationToken ct)
    {
        void OnLine(string line)
        {
            if (!string.IsNullOrWhiteSpace(branchPassword))
                line = line.Replace(branchPassword!, "***");
            log($"SteamCMD: {line}");
            output?.Invoke(line);
            if (DescribeProgress(line) is { } text)
                progress.Report(text);
        }

        var result = await RunAsync(
            BuildArguments(appId, installFolder, branch, branchPassword), installFolder, line => IsSuccess(line, appId), progress, OnLine, ct);
        if (!result.Succeeded)
        {
            throw new GameOperationException(
                $"Steam couldn't install the game (exit code {result.ExitCode}). {result.LastError}".TrimEnd());
        }
    }

    public async Task DownloadItemsAsync(
        int appId, IReadOnlyCollection<ulong> items, string installFolder, Action<string> output, CancellationToken ct)
    {
        void OnLine(string line)
        {
            log($"SteamCMD: {line}");
            output(line);
        }

        // The result says nothing about single items.
        await RunAsync(BuildItemArguments(appId, items, installFolder), installFolder, _ => false, null, OnLine, ct);
    }

    /// <summary>Runs SteamCMD when nothing else is using it, and downloads it first when it is missing.</summary>
    private async Task<RunResult> RunAsync(
        List<string> arguments, string installFolder, Func<string, bool> isSuccess, IProgress<string>? progress,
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

            Directory.CreateDirectory(installFolder);
            progress?.Report("Checking for updates");
            var result = await RunProcessAsync(arguments, isSuccess, onLine, ct);
            if (!result.Succeeded && result.ExitCode == UpdatedItselfExitCode)
            {
                log($"SteamCMD ended with exit code {result.ExitCode}, trying once more");
                result = await RunProcessAsync(arguments, isSuccess, onLine, ct);
            }

            if (!result.Succeeded)
                log($"SteamCMD ended with exit code {result.ExitCode}. {result.LastError}");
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
        arguments.AddRange(["-beta", string.IsNullOrWhiteSpace(branch) ? "public" : branch!]);
        if (!string.IsNullOrWhiteSpace(branchPassword))
            arguments.AddRange(["-betapassword", branchPassword!]);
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
        line.Contains($"Success! App '{appId}'");

    /// <summary>
    /// Turns "Update state (0x61) downloading, progress: 42.05 (123 / 456)" into a short text for the server's card.
    /// </summary>
    internal static string? DescribeProgress(string line)
    {
        if (ProgressLine.Match(line) is not { Success: true } match)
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
    internal static string WithoutTime(string line) => LogTime.Replace(line, "").Trim();

    private static readonly Regex ProgressLine = new(@"^Update state \(0x[0-9a-fA-F]+\) (?<step>[^,]+), progress: (?<percent>[\d.]+)");
    private static readonly Regex LogTime = new(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\]");

    /// <summary>Puts quotes around an argument the way programs expect them.</summary>
    internal static string Quote(string argument) => '"' + Regex.Replace(argument, @"(\\*)(""|$)", m =>
        m.Groups[1].Value + m.Groups[1].Value + (m.Groups[2].Length > 0 ? "\\\"" : "")) + '"';

    /// <summary>Ends SteamCMD when nobody waits for it any more.</summary>
    protected virtual void End(Process process) => process.Kill();

    /// <summary>Unpacks the download for Linux.</summary>
    protected virtual Task UnpackTarAsync(Stream download, string destination, CancellationToken ct) =>
        throw new PlatformNotSupportedException();

    private async Task<RunResult> RunProcessAsync(
        List<string> arguments, Func<string, bool> isSuccess, Action<string> onLine, CancellationToken ct)
    {
        var info = new ProcessStartInfo(Executable)
        {
            Arguments = string.Join(" ", arguments.Select(Quote)),
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true
        };

        // On Windows SteamCMD holds redirected output back until it has a few kilobytes, which can take minutes. It
        // writes the same lines to its log files at once, so those are shown, and the output only gives the result.
        var live = IsWindows ? new LiveLog(Path.Combine(folder, "logs"), onLine) : null;

        using var process = Process.Start(info) ?? throw new GameOperationException("SteamCMD didn't start.");
        process.StandardInput.Close();
        var lastError = "";
        var installed = false;
        var held = new List<string>();
        using var ended = new CancellationTokenSource();
        var following = live?.FollowAsync(ended.Token) ?? Task.CompletedTask;
        using var cancelled = ct.Register(() =>
        {
            try
            {
                End(process); // This also ends its output.
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // It has just ended.
            }
        });
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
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

            await Task.Run(process.WaitForExit);
            ct.ThrowIfCancellationRequested();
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

    private sealed class RunResult(int exitCode, bool installed, string lastError)
    {
        public int ExitCode => exitCode;
        public string LastError => lastError;
        public bool Succeeded => installed || exitCode == 0;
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
                await Task.WhenAny(Task.Delay(500, ended));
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
        var url = "https://steamcdn-a.akamaihd.net/client/installer/" + (IsWindows ? "steamcmd.zip" : "steamcmd_linux.tar.gz");
        Directory.CreateDirectory(folder);

        using var client = new HttpClient();
        using var response = await client.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        using var download = await response.Content.ReadAsStreamAsync();
        if (IsWindows)
        {
            using var archive = new ZipArchive(download);
            foreach (var entry in archive.Entries.Where(e => e.Name.Length > 0))
            {
                var file = Path.Combine(folder, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                entry.ExtractToFile(file, overwrite: true);
            }
        }
        else
        {
            using var unzipped = new GZipStream(download, CompressionMode.Decompress);
            await UnpackTarAsync(unzipped, folder, ct);
        }
    }
}
