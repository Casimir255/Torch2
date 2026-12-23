using IgniteAPI.Utils;
using IgniteSE1.Services;
using InstanceUtils.Logging;
using InstanceUtils.Logging;
using InstanceUtils.Models.Server;
using InstanceUtils.Services;
using InstanceUtils.Services.WebPanel;
using Microsoft.Extensions.DependencyInjection;
using NLog;
using NLog.Config;
using Spectre.Console;
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace InstanceUtils.Services
{
    public class ConsoleManager : ServiceBase
    {
        private static Logger Logger;
        private static Mutex appMutex;

        private readonly ConfigService _ConfigService;


        public string ConsoleName { get; private set; }
        public string mutexName { get; private set; }



        public static string AppArguments => Environment.CommandLine;


        public ConsoleManager(string Name, ConfigService configs)
        {
            _ConfigService = configs;
            ConsoleName = Name;

            // Each instance has its own, so several can run on one machine.
            mutexName = MutexNameFor(configs.Identification.InstanceID);
        }


        private static string MutexNameFor(Guid instanceId) =>
            $"{AppDomain.CurrentDomain.FriendlyName.Replace("\\", "_")}-{instanceId:N}";

        /// <summary>True when a server with this ID runs in this Windows session, even if it is still loading.</summary>
        public static bool IsRunning(Guid instanceId)
        {
            if (!Mutex.TryOpenExisting(MutexNameFor(instanceId), out var mutex))
                return false;

            mutex.Dispose();
            return true;
        }

        /// <summary>Sets up the console for a new server.</summary>
        /// <returns>False when this server is already running, so this process has to exit.</returns>
        public bool InitConsole()
        {
            bool IsServer = CheckMutexNew();

            if (IsServer)
            {
                UpdateConsoleTitle($"{_ConfigService.InstanceName} - Loading");
                // New App
                SetupConsole();
            }
            else
            {
                Console.WriteLine("This server is already running. Add --interactive to send it commands.");
            }

            return IsServer;
        }

        public void UpdateConsoleTitle(string newTitle)
        {
            TryConsole(() => Console.Title = newTitle);
        }


        /// <summary>Runs something that needs a console window. There is none when the manager runs as a service.</summary>
        public static void TryConsole(Action action)
        {
            try
            {
                action();
            }
            catch (IOException)
            {
            }
        }


        private void SetupConsole()
        {

            // Very early in startup, before loading config / creating loggers
            LogManager.Setup()
                .SetupExtensions(ext =>
                {
                    ext.RegisterTarget<ColoredConsoleLogTarget>("ColoredConsole");
                    ext.RegisterTarget<WebSocketLogTarget>("WebSocketLog");
                })
                .LoadConfigurationFromFile("nlog.config");

            LogManager.Configuration.Variables["logDirectory"] = Path.Combine(ManagedEnvironment.DataDirectory, "Logs");
            LogManager.ReconfigExistingLoggers();
            Logger = LogManager.GetCurrentClassLogger();

            

            //Enable Colored Console Formattings
            TryConsole(() => Console.InputEncoding = new System.Text.UTF8Encoding(false));
            TryConsole(() => Console.OutputEncoding = new System.Text.UTF8Encoding(false));

            var version = ProgramVersion.Of(Assembly.GetExecutingAssembly());

            AnsiConsole.Write(
                new Rule($"[yellow]Ignite (Torch2) v{version}[/]")
                    .RuleStyle("grey")
                    .Centered());


        }

        public bool CheckMutexNew()
        {
            appMutex = new Mutex(true, mutexName, out bool isNewInstance);
            return isNewInstance;
        }

        public override Task<bool> Init()
        {
            return Task.FromResult(true);
        }
    }
}
