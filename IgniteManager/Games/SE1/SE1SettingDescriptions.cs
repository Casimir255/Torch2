using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteAPI.Models.SE1;

namespace IgniteManager.Games.SE1;

/// <summary>
/// Knows which world settings an installed copy of the game has. IgniteSE1 reads them from the game's files, which
/// takes a moment, so they are remembered until those files change.
/// </summary>
internal sealed class SE1SettingDescriptions(string hostPath)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, (long Size, DateTime Changed, List<SE1WorldSetting> Settings)> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<SE1WorldSetting>> GetAsync(string installFolder, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var game = new FileInfo(Path.Combine(installFolder, "DedicatedServer64", "VRage.Game.dll"));
            if (!game.Exists)
                throw new GameOperationException("The game hasn't been downloaded for this server yet. Start the server once, and its world settings appear here.");
            if (_known.TryGetValue(installFolder, out var known) && known.Size == game.Length && known.Changed == game.LastWriteTimeUtc)
                return known.Settings;

            var settings = await DescribeAsync(installFolder, ct);
            _known[installFolder] = (game.Length, game.LastWriteTimeUtc, settings);
            return settings;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<SE1WorldSetting>> DescribeAsync(string installFolder, CancellationToken ct)
    {
        var output = Path.GetTempFileName();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(hostPath, [SE1WorldSettings.DescribeArgument, installFolder, output])
            {
                WorkingDirectory = Path.GetDirectoryName(hostPath)!,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true
            })!;
            try
            {
                var problem = await process.StandardError.ReadToEndAsync(limit.Token);
                await process.WaitForExitAsync(limit.Token);
                if (process.ExitCode != 0)
                    throw Failed(problem.Split('\n')[0].Trim());
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }

            var settings = JsonSerializer.Deserialize<List<SE1WorldSetting>>(await File.ReadAllTextAsync(output, ct), MachineProtocol.JsonOptions);
            return settings is { Count: > 0 } ? settings : throw Failed("It found none.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw Failed("It took too long.");
        }
        catch (Exception ex) when (ex is JsonException or Win32Exception)
        {
            // An IgniteSE1 from before this existed ends without an answer.
            throw Failed("Check that IgniteSE1 has the same version as the manager.");
        }
        finally
        {
            File.Delete(output);
        }
    }

    private static GameOperationException Failed(string reason) => new($"IgniteSE1 couldn't read the world settings from the game. {reason}");
}
