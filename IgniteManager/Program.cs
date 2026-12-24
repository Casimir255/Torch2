using IgniteAPI.Games;
using IgniteAPI.Plugins;
using IgniteManager.AddOns;
using IgniteManager.Backups;
using IgniteManager.Configs;
using IgniteManager.Files;
using IgniteManager.Games.Apps;
using IgniteManager.Games.SE1;
using IgniteManager.Imports;
using IgniteManager.Panel;
using IgniteManager.Performance;
using IgniteManager.Plugins;
using IgniteManager.Servers;
using IgniteManager.Steam;
using IgniteManager.Terminal;
using NLog;
using NLog.Extensions.Logging;

namespace IgniteManager;

public static class Program
{
    private const string Usage = """
        IgniteManager                         Runs the manager
        IgniteManager enroll <website> <code> Links this machine to a website, using a code from its Machines page
            --fingerprint <sha256>            Accept this self-signed certificate
            --allow-http                      Allow a website without encryption
        """;

    public static async Task<int> Main(string[] args)
    {
        var config = ManagerConfig.LoadYaml(Path.Combine(ManagerConfig.Home, "manager.yml"));
        if (args.Length > 0)
            return args[0] == "enroll" ? await EnrollAsync(args[1..], config) : ShowUsage();

        // The lock is held for as long as the manager runs. Two managers would fight over the same servers.
        Directory.CreateDirectory(config.FullDataDirectory);
        FileStream dataLock;
        try
        {
            dataLock = new FileStream(Path.Combine(config.FullDataDirectory, "manager.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            Console.Error.WriteLine($"Another manager is already using {config.FullDataDirectory}.");
            return 1;
        }

        using (dataLock)
            await BuildHost(config, PanelIdentity.Load(), readTerminal: true).RunAsync();
        return 0;
    }

    internal static IHost BuildHost(ManagerConfig config, PanelIdentity? identity, ServerOptions? options = null, bool readTerminal = false)
    {
        options ??= new ServerOptions { StopTimeout = config.StopTimeout };

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Logging.AddNLog();
        PluginFormats.Load(AppContext.BaseDirectory, (file, ex) => LogManager.GetCurrentClassLogger().Error(ex, "Couldn't load the plugin format {File}", file));
        builder.Services.AddWindowsService(service => service.ServiceName = "Ignite Manager");
        builder.Services.AddSystemd();
        builder.Services.AddHttpClient();

        // Servers get their full time to save and exit when the manager shuts down.
        builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = options.ManagerTimeout);

        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<ServerStore>();
        builder.Services.AddSingleton<InstallUsage>();
        builder.Services.AddSingleton<MachineSteamCmd>();
        builder.Services.AddSingleton<IWorkshop>(services => services.GetRequiredService<MachineSteamCmd>());
        builder.Services.AddSingleton<SE1ModStore>();
        builder.Services.AddSingleton<IPluginSource, PanelPluginSource>();
        builder.Services.AddSingleton<PluginStore>();
        builder.Services.AddSingleton<ServerPlugins>();
        builder.Services.AddSingleton<FileHistory>();
        builder.Services.AddSingleton<ServerFiles>();

        // A new game is one more line here.
        builder.Services.AddSingleton<IGameModule, SE1GameModule>();
        foreach (var app in config.Apps)
            builder.Services.AddSingleton<IGameModule>(new AppGameModule(app));

        builder.Services.AddSingleton<ServerSupervisor>();
        builder.Services.AddSingleton<AddOnService>();
        builder.Services.AddSingleton<ImportService>();
        builder.Services.AddSingleton<BackupStore>();
        builder.Services.AddSingleton<BackupService>();

        // Services stop in the opposite order, so "kill" still works while a closing manager waits for its servers.
        if (readTerminal)
            builder.Services.AddHostedService<TerminalService>();

        // Before the supervisor, which starts servers at once, and those starts may need a backup first.
        builder.Services.AddHostedService(services => services.GetRequiredService<BackupService>());
        builder.Services.AddHostedService(services => services.GetRequiredService<ServerSupervisor>());
        builder.Services.AddHostedService<RestartScheduler>();
        builder.Services.AddSingleton<PerformanceService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<PerformanceService>());
        builder.Services.AddSingleton<MachineSettingsService>();
        builder.Services.AddHostedService(services => services.GetRequiredService<MachineSettingsService>());
        builder.Services.AddSingleton(new PanelIdentitySource(identity));
        builder.Services.AddSingleton<OperationHandler>();
        builder.Services.AddHostedService<PanelConnection>();
        return builder.Build();
    }

    private static async Task<int> EnrollAsync(string[] args, ManagerConfig config)
    {
        string? fingerprint = null;
        var allowHttp = false;
        var values = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--allow-http")
                allowHttp = true;
            else if (args[i] == "--fingerprint" && i + 1 < args.Length)
                fingerprint = args[++i];
            else
                values.Add(args[i]);
        }

        if (values.Count != 2 || values.Any(v => v.StartsWith("--")))
            return ShowUsage();

        try
        {
            var identity = await PanelIdentity.EnrollAsync(values[0], values[1], config.DisplayName, fingerprint, allowHttp);
            identity.Save();
            Console.WriteLine($"This machine is now linked to {identity.PanelUrl}. Start or restart the manager to connect.");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException or IOException)
        {
            Console.Error.WriteLine(ex.InnerException is { } inner ? $"{ex.Message} {inner.Message}" : ex.Message);
            return 1;
        }
    }

    private static int ShowUsage()
    {
        Console.WriteLine(Usage);
        return 2;
    }
}
