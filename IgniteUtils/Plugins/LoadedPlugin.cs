#nullable enable
using IgniteAPI.Machines;
using IgniteAPI.Plugins;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Torch2.PluginsAPI;

namespace InstanceUtils.Plugins
{
    /// <summary>One plugin with its objects. They live in a container of their own, so plugins can't get in each other's way.</summary>
    internal sealed class LoadedPlugin : IDisposable
    {
        private readonly List<(Type Type, object Instance)> _shared = new();
        private readonly Dictionary<string, (Type Type, PageAttribute Page)> _pages = new();
        private ServiceProvider _services = null!;

        private LoadedPlugin(PluginToLoad source, ILog log, IPluginGame game, Func<bool> isRunning)
        {
            Source = source;
            Log = log;
            Chat = new PluginChat(game, log);
            Players = new PluginPlayers(game, log);
            Commands = new PluginCommandEvents(log);
            Website = new PluginWebsite(game, source.Id);
            Server = new PluginServer(game, isRunning, log);
        }

        public PluginToLoad Source { get; }
        public ILog Log { get; }
        public PluginChat Chat { get; }
        public PluginPlayers Players { get; }
        public PluginCommandEvents Commands { get; }
        public PluginWebsite Website { get; }
        public PluginServer Server { get; }
        public PluginSettingsStore? Settings { get; private set; }

        /// <summary>The plugin's own start, when it has one.</summary>
        public ServerPlugin? Main { get; private set; }

        public List<Type> CommandClasses { get; } = new();

        public string AssemblyFolder => Path.GetDirectoryName(Source.Assembly)!;

        public static LoadedPlugin Load(PluginToLoad source, IReadOnlyList<LoadedPlugin> dependencies, IPluginGame game, Func<bool> isRunning)
        {
            var plugin = new LoadedPlugin(source, new PluginLog(source.Name), game, isRunning);
            try
            {
                plugin.Load(dependencies, Path.Combine(game.DataFolder, PluginDescription.Root, source.Id));
                return plugin;
            }
            catch
            {
                plugin.Dispose();
                throw;
            }
        }

        public object Create(Type type) => ActivatorUtilities.CreateInstance(_services, type);

        public PageAttribute FindPage(string id, out ServerPage page)
        {
            if (!_pages.TryGetValue(id, out var found))
                throw new PluginException("The plugin doesn't have this page.");
            page = (ServerPage)Create(found.Type);
            return found.Page;
        }

        public void Dispose() => _services?.Dispose();

        private void Load(IReadOnlyList<LoadedPlugin> dependencies, string dataFolder)
        {
            PluginAssemblies.Add(AssemblyFolder, dependencies.Select(d => d.AssemblyFolder));
            WarnAboutOtherVersions();

            var types = GetTypes(Assembly.LoadFrom(Source.Assembly)).Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }).ToList();
            Directory.CreateDirectory(dataFolder);

            var services = new ServiceCollection();
            services.AddSingleton<ILog>(Log);
            services.AddSingleton<IServer>(Server);
            services.AddSingleton<IChat>(Chat);
            services.AddSingleton<IPlayers>(Players);
            services.AddSingleton<ICommands>(Commands);
            services.AddSingleton<IWebsite>(Website);
            services.AddSingleton<IPluginInfo>(new PluginInfo
            {
                Id = Source.Id, Name = Source.Name, Version = Source.Version, DataFolder = dataFolder, PackageFolder = Path.GetDirectoryName(AssemblyFolder)!
            });
            foreach (var (type, instance) in dependencies.SelectMany(d => d._shared))
                services.AddSingleton(type, instance);

            if (FindSettingsClass(types) is { } settings)
            {
                Settings = PluginSettingsStore.Create(settings, dataFolder, Log);
                services.AddSingleton(typeof(ISettings<>).MakeGenericType(settings), Settings);
            }

            var own = types.Select(t => (Type: t, Service: t.GetCustomAttribute<PluginServiceAttribute>())).Where(t => t.Service != null).ToList();
            foreach (var (type, service) in own)
            {
                if (service!.As != null && !service.As.IsAssignableFrom(type))
                    throw new PluginException($"{type.Name} can't be used as {service.As.Name}.");
                services.AddSingleton(service.As ?? type, type);
            }

            var main = types.Where(t => typeof(ServerPlugin).IsAssignableFrom(t)).ToList();
            if (main.Count > 1)
                throw new PluginException($"It has more than one class that derives from {nameof(ServerPlugin)}: {string.Join(", ", main.Select(t => t.Name))}.");
            main.ForEach(t => services.AddSingleton(typeof(ServerPlugin), t));

            foreach (var type in types.Where(t => typeof(ServerPage).IsAssignableFrom(t)))
                _pages.Add(type.Name, (type, type.GetCustomAttribute<PageAttribute>() ?? throw new PluginException($"The page {type.Name} needs a [Page] with a title.")));
            CommandClasses.AddRange(types.Where(t => t.GetCustomAttribute<CommandsAttribute>() != null));

            _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
            _shared.AddRange(own.Where(o => o.Service!.Shared).Select(o => o.Service!.As ?? o.Type).Select(t => (t, _services.GetRequiredService(t))));
            Main = _services.GetService<ServerPlugin>();

            // The website shows this while the server is off.
            File.WriteAllText(Path.Combine(dataFolder, PluginDescription.FileName), JsonSerializer.Serialize(new PluginDescription
            {
                Version = Source.Version,
                Settings = Settings?.Fields ?? new(),
                Pages = _pages.OrderBy(p => p.Value.Page.Order).ThenBy(p => p.Value.Page.Title)
                    .Select(p => new PluginPageInfo { Id = p.Key, Title = p.Value.Page.Title }).ToList()
            }, MachineProtocol.JsonOptions));
        }

        private static IEnumerable<Type> GetTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                var reason = ex.LoaderExceptions.FirstOrDefault(e => e != null)?.Message ?? ex.Message;
                throw new PluginException($"It doesn't fit this server or its game version: {reason}");
            }
        }

        // Found by who asks for it, because classes for a page's forms have the same attributes.
        private static Type? FindSettingsClass(List<Type> types)
        {
            var found = types
                .SelectMany(t => t.GetConstructors())
                .SelectMany(c => c.GetParameters())
                .Select(p => p.ParameterType)
                .Where(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ISettings<>))
                .Select(t => t.GetGenericArguments()[0])
                .Distinct()
                .ToList();
            if (found.Count > 1)
                throw new PluginException($"It has more than one class with settings: {string.Join(", ", found.Select(t => t.Name))}. Put them in one, and use groups.");
            if (found.Count == 1 && !SettingsClass.HasSettings(found[0]))
                throw new PluginException($"No property of {found[0].Name} has [Setting].");
            return found.FirstOrDefault();
        }

        // .NET Framework runs one version of most libraries in a process, which can surprise whoever wrote the plugin.
        private void WarnAboutOtherVersions()
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName()).ToLookup(a => a.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(AssemblyFolder, "*.dll"))
            {
                AssemblyName name;
                try
                {
                    name = AssemblyName.GetAssemblyName(file);
                }
                catch (BadImageFormatException)
                {
                    continue; // Not a .NET library.
                }

                if (loaded[name.Name].FirstOrDefault() is { } other && other.Version != name.Version)
                    Log.Info($"Brings {name.Name} {name.Version}, but the server already uses {other.Version}. If something in the plugin is missing, this is why.");
            }
        }
    }
}
