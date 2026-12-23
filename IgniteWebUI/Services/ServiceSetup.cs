using FluentMigrator.Runner;
using Microsoft.EntityFrameworkCore; // Add this using directive
using NLog;
using NLog.Config;
using NLog.Targets;
using System.Reflection;
using System.Threading.Tasks; // Add this using directive
using IgniteWebUI.Configs;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;
using IgniteWebUI.Services.ModServices;
using IgniteWebUI.Services.SQL;

namespace IgniteWebUI.Services
{
    public static class ServiceSetup
    {
        static readonly string DatabaseFileName = "Torch2";

        public static void SetupSQL(this IServiceCollection Services, string directoryPath)
        {
            //Create Base Directory
            Directory.CreateDirectory(directoryPath);

            string databasePath = Path.Combine(directoryPath, $"{DatabaseFileName}.db");
            string SQLiteConnectionString = $"Data Source={databasePath}";

            Services.AddDbContext<AppDbContext>(options => options.UseSqlite(SQLiteConnectionString));
            Services.AddFluentMigratorCore().ConfigureRunner(rb => rb.AddSQLite().WithGlobalConnectionString(SQLiteConnectionString).ScanIn(typeof(ServiceSetup).Assembly).For.Migrations());

            // Register Mods Service
            Services.AddScoped<ModsService>();
            Services.AddScoped<IModsService, GuardedModsService>();
            Services.AddSingleton<WorldModsService>();

            // Register Steam Service for fetching mod metadata
            Services.AddHttpClient<ISteamService, ModServices.SteamService>();
        }

        /// <summary>
        /// Scans <paramref name="assembly"/> for every concrete <see cref="IServerEventHandler"/> implementation,
        /// registers each as a singleton of its own type (if not already registered), then adds a second
        /// <see cref="IServerEventHandler"/> registration that resolves the same singleton instance.
        /// New handlers are picked up automatically with no changes to Program.cs.
        /// </summary>
        public static IServiceCollection AddServerEventHandlers(this IServiceCollection services, Assembly assembly)
        {
            var handlerTypes = assembly.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract && typeof(IServerEventHandler).IsAssignableFrom(t));

            foreach (var handlerType in handlerTypes)
            {
                if (services.All(sd => sd.ServiceType != handlerType))
                    services.AddSingleton(handlerType);

                var captured = handlerType;
                services.AddSingleton<IServerEventHandler>(sp => (IServerEventHandler)sp.GetRequiredService(captured));
            }

            return services;
        }

        public static Task MigrateDatabase(this IServiceProvider serviceProvider)
        {
            using (var scope = serviceProvider.CreateScope())
            {
                var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();

                // Run migrations (FluentMigrator handles schema creation)
                runner.MigrateUp();
            }

            return Task.CompletedTask;
        }
    }
}
