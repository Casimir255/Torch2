using Torch2.API.Games;
using Torch2.API.Steam;
using Torch2.Utils.Services;
using Torch2.Utils.Services.WebPanel;
using NLog;
using Spectre.Console;
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Torch2.SE1.Services
{
    /// <summary>Installs and updates the game when this server runs without a manager.</summary>
    public class SteamService : ServiceBase
    {
        private const int SpaceEngineersAppID = 298740;

        private readonly Logger _logger = LogManager.GetCurrentClassLogger();
        private readonly string _steamCmdFolder;

        public string GameInstallDir { get; }

        public SteamService(ConfigService configs)
        {
            _steamCmdFolder = configs.SteamCMDPath;
            GameInstallDir = configs.GamePath;
        }

        public override async Task<bool> Init()
        {
            // The manager installs the game itself, because several servers can share one copy.
            IsInitialized = ManagedEnvironment.IsManaged || await InstallAsync();
            return IsInitialized;
        }

        private async Task<bool> InstallAsync()
        {
            try
            {
                var steam = new SteamCmd(_steamCmdFolder, line => _logger.Info(line));
                await AnsiConsole.Status().Spinner(Spinner.Known.Dots2).SpinnerStyle(Style.Parse("yellow")).StartAsync(
                    "Starting SteamCMD",
                    ctx => steam.InstallAsync(SpaceEngineersAppID, GameInstallDir, null, null,
                        new Status(ctx), null, CancellationToken.None));
                return true;
            }
            catch (Exception ex) when (ex is GameOperationException or HttpRequestException or IOException or UnauthorizedAccessException)
            {
                _logger.Error($"Space Engineers couldn't be installed or updated: {ex.Message}");
                return false;
            }
        }

        private sealed class Status : IProgress<string>
        {
            private readonly StatusContext _context;

            public Status(StatusContext context) => _context = context;

            public void Report(string text) => _context.Status(Markup.Escape(text));
        }
    }
}
