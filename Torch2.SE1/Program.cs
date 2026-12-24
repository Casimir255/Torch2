using Torch2.API.Models.SE1;
using Torch2.SE1.Commands;
using Torch2.SE1.Services;
using Torch2.SE1.Services.Networking;
using Torch2.Utils.Commands;
using Torch2.Utils.Commands.TestCommand;
using Torch2.Utils.Models.Server;
using Torch2.Utils.Plugins;
using Torch2.Utils.Services;
using Torch2.Utils.Services.Networking;
using Torch2.Utils.Services.WebPanel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Spectre.Console;
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VRage;

namespace Torch2.SE1
{
    internal class Program
    {
        public const string AppName = "Torch2.SE1";

        static async Task<int> Main(string[] args)
        {
            // The manager asks this without a server, so nothing else of the program may start.
            if (args.Length == 3 && args[0] == SE1WorldSettings.DescribeArgument)
                return WorldSettingsDescriber.Run(args[1], args[2]);

            // Arguments are always for a server that already runs. Only the manager's own servers ignore them.
            if (args.Length > 0 && !ManagedEnvironment.IsManaged)
                return await new CommandLineClient(AppContext.BaseDirectory).RunAsync(args);

            ConsoleManager.TryConsole(Console.Clear);

            //Setup directories and logging
            ConfigService ConfigService = new ConfigService();
            ConfigService.LoadConfig();


            ConsoleManager console = new ConsoleManager(AppName, ConfigService);

            // Initialize Console
            if (!console.InitConsole())
                return 0;

            IHostBuilder builder = Host.CreateDefaultBuilder(args).UseConsoleLifetime();
            builder.ConfigureServices((hostContext, services) =>
            {
                // Add hosted services or other services here if needed
                services.AddHostedService<ServiceManager>();

                // Setup Dependency Injection
                services.AddCoreServices();

                services.AddSingletonWithBase<ConfigService, IConfigService>(ConfigService);
                services.AddSingletonWithBase<ConsoleManager>(console);
                services.AddSingletonWithBase<SteamService>();

                services.AddSingleton<SE1PluginGame>();
                services.AddSingleton<IPluginGame>(sp => sp.GetRequiredService<SE1PluginGame>());
                services.AddSingleton<PluginHost>();
                services.AddSingletonWithBase<GameService>();
                services.AddSingletonWithBase<GameChatService>();
                services.AddSingletonWithBase<WorldManager>();

                services.AddSingleton<WorldCopyService>();
                services.AddSingleton<PlayerService>();
                services.AddHostedService<ManagerLinkService>();


            }).ConfigureLogging(logging => { logging.ClearProviders(); });

            IHost host = builder.Build();
            IServiceProvider provider = host.Services;

            // Start Named Pipe server for CLI communication
            var commandService = provider.GetService<CommandService>();
            var namedPipeServer = new NamedPipeCommandServer(commandService, ConfigService.Identification.InstanceID, ConfigService.InstanceName);
            namedPipeServer.Start();
            //Console.WriteLine("Named Pipe server started for CLI communication");

            await host.RunAsync();
            return 0;
        }
    }
}
