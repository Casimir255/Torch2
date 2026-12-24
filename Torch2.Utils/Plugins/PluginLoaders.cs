#nullable enable
using Torch2.API.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torch2.PluginsAPI;

namespace Torch2.Utils.Plugins
{
    /// <summary>Runs the plugins that came in another format, with the loader for it. Without such plugins it does nothing.</summary>
    internal sealed class PluginLoaders
    {
        private volatile IReadOnlyList<IPluginLoader> _running = Array.Empty<IPluginLoader>();

        public IReadOnlyList<IPluginLoader> Running => _running;

        /// <summary>Loads plugins of one format, and sets the problem of those that don't work.</summary>
        /// <param name="folder">Has a folder for each format.</param>
        public async Task StartAsync(string folder, string format, IPluginLoaderHost host, IReadOnlyList<PluginToLoad> plugins)
        {
            var usable = plugins.Where(p => p.Problem == null).ToList();
            if (usable.Count == 0)
                return;

            try
            {
                var loader = Create(Path.Combine(folder, format));
                await loader.StartAsync(host, usable);
                _running = _running.Concat(new[] { loader }).ToList();
            }
            catch (Exception ex)
            {
                var reason = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                if (reason is not PluginException)
                    NLog.LogManager.GetCurrentClassLogger().Error(ex, $"The loader for {format} plugins had an error while it started");
                usable.ForEach(p => p.Problem ??= reason.Message);
            }
        }

        public void Close()
        {
            foreach (var loader in _running)
            {
                try
                {
                    loader.Close();
                }
                catch (Exception ex)
                {
                    NLog.LogManager.GetCurrentClassLogger().Error(ex, "An error during stopping");
                }
            }

            _running = Array.Empty<IPluginLoader>();
        }

        private static IPluginLoader Create(string folder)
        {
            var file = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.Loader.dll").FirstOrDefault() : null;
            if (file == null)
                throw new PluginException("This server can't run plugins of this kind, because the add-on for them isn't installed. On the website's Machines page, choose Add-ons in the machine's menu.");
            var assembly = Assembly.LoadFrom(file);
            if (assembly.GetReferencedAssemblies().All(r => r.Name != typeof(IPluginLoader).Assembly.GetName().Name))
                throw new PluginException("The add-on for this kind of plugin is from an older version of Torch2. On the website's Machines page, choose Add-ons in the machine's menu, and update it.");
            var type = assembly.GetExportedTypes().First(t => typeof(IPluginLoader).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract);
            return (IPluginLoader)Activator.CreateInstance(type)!;
        }
    }
}
