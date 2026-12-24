using Microsoft.AspNetCore.Components;
using MudBlazor;
using MudBlazor.Services;
using NLog;
using NLog.Extensions.Logging;
using NLog.Targets;
using Torch2.Web.Components;
using Microsoft.AspNetCore.HttpsPolicy;
using Torch2.Web.Configs;
using Torch2.Web.Logging;
using Torch2.API.Machines;
using Torch2.API.Plugins;
using Torch2.API.Utils;
using Torch2.Web.Services;
using Torch2.Web.Services.Accounts;
using Torch2.Web.Services.Files;
using Torch2.Web.Services.InstanceServices;
using Torch2.Web.Services.Machines;
using Torch2.Web.Services.Worlds;
using Torch2.Web.Services.Plugins;
using Torch2.Web.Services.Setup;
using Torch2.Web.Services.Website;
using Torch2.Web.Widgets;

namespace Torch2.Web
{
    internal class Program
    {
        //Main entry point for the Web UI application. Sets up the web host, configures services, and starts the application.
        public static async Task Main(string[] args)
        {
            // Settings, data and plugins. A container sets it to a folder that outlives the container.
            var home = Environment.GetEnvironmentVariable("TORCH2_HOME") is { Length: > 0 } folder ? Path.GetFullPath(folder) : AppContext.BaseDirectory;

            OldNames.TakeOverWebsiteSettings(home);

            // Load Web Yaml configuration
            WebsiteConfig config = WebsiteConfig.LoadYaml(Path.Combine(home, "website.yml"));

            var dataDirectory = Path.Combine(home, "Data");
            if (args is [PasswordReset.Command or OwnerChange.Command, ..])
            {
                LogManager.GlobalThreshold = NLog.LogLevel.Off; // Only the answer should show.
                await using var website = await CreateAppAsync([], config, dataDirectory);
                Environment.ExitCode = args[0] == OwnerChange.Command
                    ? await OwnerChange.RunAsync(website.Services.GetRequiredService<AccessService>(), args[1..], Console.Out)
                    : await PasswordReset.RunAsync(website.Services.GetRequiredService<AccountService>(), args[1..], Console.Out);
                return;
            }

            LogFiles.Configure(Path.Combine(AppContext.BaseDirectory, "nlog.config"), config.Logging);

            Console.WriteLine("Starting Torch2 Web UI...");
            var app = await CreateAppAsync(args, config, dataDirectory, Path.Combine(home, "Plugins"));

            LogViewerTarget.Register(app.Services.GetRequiredService<InstanceLogService>());
            Console.WriteLine($"ConfigPath: {config.filePath}");
            Console.WriteLine($"Panel: {config.PanelName}");

            await app.StartAsync();
            Console.WriteLine($"Torch2 Web UI started. Address: {string.Join(", ", app.Urls)}");
            await app.WaitForShutdownAsync();
        }

        /// <summary>Builds the website, ready to run. Its database and dashboards go in <paramref name="dataDirectory"/>.</summary>
        internal static async Task<WebApplication> CreateAppAsync(string[] args, WebsiteConfig config, string dataDirectory, string? pluginDirectory = null)
        {
            var builder = WebApplication.CreateBuilder(args);
            var certificate = new WebsiteCertificate(dataDirectory, new NLogLoggerFactory().CreateLogger<WebsiteCertificate>());
            if (!HasAddress(builder.Configuration))
                builder.WebHost.UseUrls([$"http://*:{config.Port}", .. certificate.TryOpen(config.Network.HttpsPort) ? [$"https://*:{config.Network.HttpsPort}"] : Array.Empty<string>()]);
            if (certificate.Current != null)
                builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(certificate.Configure));
            builder.Services.AddSingleton(certificate);
            builder.Services.Configure<HttpsRedirectionOptions>(options => options.HttpsPort = certificate.OpenPort);

            builder.Services.AddControllers();

            // Add MudBlazor services
            builder.Services.AddMudServices();
            builder.Services.AddMemoryCache();

            // Add services to the container.
            builder.Services.AddRazorComponents().AddInteractiveServerComponents();

            builder.Services.AddSingleton<InstanceManager>();
            builder.Services.AddSingleton<InstanceChatService>();
            builder.Services.AddScoped<InstanceCommandService>();
            builder.Services.AddSingleton<WorldSettingsCopier>();
            builder.Services.AddScoped<ServerControl>();
            builder.Services.AddSingleton<InstanceMetricsService>();
            builder.Services.AddSingleton<PlayerDirectory>();
            builder.Services.AddHostedService(s => s.GetRequiredService<PlayerDirectory>());
            builder.Services.AddSingleton<ThemeService>();
            builder.Services.AddScoped<VisitorTime>();
            builder.Services.AddSingleton(s => new WebsiteBackups(dataDirectory, config, s.GetRequiredService<TimeProvider>(), s.GetRequiredService<ILogger<WebsiteBackups>>()));
            builder.Services.AddHostedService(s => s.GetRequiredService<WebsiteBackups>());
            builder.Services.AddSingleton<WidgetCatalog>();
            builder.Services.AddSingleton(s => new DashboardStore(dataDirectory, s.GetRequiredService<ILogger<DashboardStore>>()));
            builder.Services.AddSingleton(s => new PluginLibrary(dataDirectory, s.GetRequiredService<ILogger<PluginLibrary>>()));
            builder.Services.AddSingleton(s => new SetupGuide(dataDirectory, s.GetRequiredService<InstanceManager>(), s.GetRequiredService<ILogger<SetupGuide>>()));
            builder.Services.AddSingleton(config);
            builder.Services.AddServerEventHandlers(typeof(Program).Assembly);
            builder.Services.SetupSQL(dataDirectory);
            builder.Services.AddLogin();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<MachineKeys>();
            builder.Services.AddSingleton<MachineRegistry>();
            builder.Services.AddSingleton<ServerEventDispatcher>();
            builder.Services.AddSingleton<LogFileService>();
            builder.Services.AddSingleton<Torch2.Web.Services.Import.ServerImports>();
            builder.Services.AddSignalR()
                .AddHubOptions<MachineHub>(options => options.MaximumReceiveMessageSize = 4 * 1024 * 1024)
                .AddJsonProtocol(options => MachineProtocol.Configure(options.PayloadSerializerOptions));
            builder.Logging.ClearProviders();
            builder.Logging.AddNLog();

            PluginFormats.Load(AppContext.BaseDirectory, (file, ex) => LogManager.GetCurrentClassLogger().Error(ex, "Couldn't load the plugin format {File}", file));
            var plugins = pluginDirectory == null ? [] : WebPlugins.Load(pluginDirectory, builder.Services);
            var webParts = new WebParts(dataDirectory);
            plugins.ForEach(webParts.AddFromFolder);
            plugins.AddRange(webParts.Load(builder.Services));
            builder.Services.AddSingleton(webParts);

            var app = builder.Build();

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Error", createScopeForErrors: true);
                // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
                // Not with a certificate from the settings: browsers would refuse the plain address for a month, also after it was removed.
                if (certificate.OpenPort == null)
                    app.UseHsts();
            }

            // Machines keep the address they were linked with, because they leave out their key when they are sent on.
            // This computer does too, so there is always a way in when something is wrong with the certificate.
            app.UseWhen(
                http => config.Network.UseHttpsRedirection && http.Request.Host.Host != "localhost"
                    && !http.Request.Path.StartsWithSegments("/api") && !http.Request.Path.StartsWithSegments("/hubs"),
                pages => pages.UseHttpsRedirection());

            await app.Services.MigrateDatabase();
            await app.Services.GetRequiredService<AccessService>().LoadAsync();

            // People get a page of this website for a wrong address. Programs only need the status.
            app.UseWhen(
                http => HttpMethods.IsGet(http.Request.Method) && !http.Request.Path.StartsWithSegments("/api") && !http.Request.Path.StartsWithSegments("/hubs") && !http.Request.Path.StartsWithSegments("/_blazor"),
                pages => pages.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

            // After the line above, so the other page can be looked up.
            app.UseRouting();

            app.UseAuthentication();
            app.UseAuthorization();
            app.UseRateLimiter();
            app.UseAntiforgery();
            app.MapControllers();
            app.MapLogin();
            app.MapPluginDownloads();
            app.MapLogDownloads();
            app.MapBackupDownloads();
            app.MapWorldSettingsDownloads();
            app.MapFileDownloads();
            app.MapWebsiteBackupDownloads();
            app.MapHub<MachineHub>(MachineProtocol.HubPath);

            app.MapStaticAssets().AllowAnonymous();
            app.MapRazorComponents<App>().AddInteractiveServerRenderMode();


            // Wire up metrics service to instance manager
            var instanceManager = app.Services.GetRequiredService<InstanceManager>();
            var metricsService = app.Services.GetRequiredService<InstanceMetricsService>();
            instanceManager.SetMetricsService(metricsService);
            await instanceManager.LoadAsync();
            app.Services.GetRequiredService<SetupGuide>(); // It has to see servers start, also when nobody has a page open.

            if (!await app.Services.GetRequiredService<AccountService>().AnyAsync())
            {
                app.Logger.LogWarning(
                    "Nobody can sign in yet. Open the website and create the first user with this code: {Code}",
                    app.Services.GetRequiredService<SetupCode>().Value);
            }

            // The website's own widgets come first, so a plugin can't replace them.
            var widgets = app.Services.GetRequiredService<WidgetCatalog>();
            widgets.AddFrom(typeof(Program).Assembly);
            plugins.ForEach(p => widgets.AddFrom(p, p.GetName().Name));
            return app;
        }

        /// <summary>True when the addresses are set in one of ASP.NET's own ways, which then replace the port setting.</summary>
        private static bool HasAddress(IConfiguration configuration) =>
            new[] { "urls", "http_ports", "https_ports" }.Any(key => !string.IsNullOrEmpty(configuration[key]))
            || configuration.GetSection("Kestrel:Endpoints").Exists();
    }
}
