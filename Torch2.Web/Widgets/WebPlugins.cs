using System.Reflection;
using System.Runtime.Loader;
using NLog;

namespace Torch2.Web.Widgets;

/// <summary>A plugin can implement this to add its own services to the website.</summary>
public interface IWebPlugin
{
    void ConfigureServices(IServiceCollection services);
}

/// <summary>
/// Loads plugins for the website from Plugins/Name/Name.dll. They run with the same rights as the website itself.
/// </summary>
internal static class WebPlugins
{
    private static readonly Logger Log = LogManager.GetCurrentClassLogger();

    public static List<Assembly> Load(string directory, IServiceCollection services)
    {
        var plugins = new List<Assembly>();
        if (!Directory.Exists(directory))
            return plugins;

        foreach (var folder in Directory.GetDirectories(directory).Order())
        {
            var name = Path.GetFileName(folder);
            var file = Path.Combine(folder, name + ".dll");
            if (!File.Exists(file))
            {
                Log.Warn("Skipped the plugin folder {Name}, because it has no {Name}.dll", name, name);
                continue;
            }

            if (LoadFile(name, file, services) is { } assembly)
                plugins.Add(assembly);
        }

        return plugins;
    }

    /// <summary>Returns null when it doesn't work. The log then says why.</summary>
    public static Assembly? LoadFile(string name, string file, IServiceCollection services)
    {
        try
        {
            var assembly = new PluginContext(file).LoadFromAssemblyPath(file);
            if (assembly.GetReferencedAssemblies().Any(r => r.Name is "IgniteWebUI" or "IgniteAPI"))
            {
                Log.Error("Couldn't load the plugin {Name}, because it was built for Ignite, the old name of Torch2. Ask its author for a new version", name);
                return null;
            }

            foreach (var type in assembly.GetTypes().Where(t => t is { IsAbstract: false } && t.IsAssignableTo(typeof(IWebPlugin))))
                ((IWebPlugin)Activator.CreateInstance(type)!).ConfigureServices(services);
            Log.Info("Loaded the plugin {Name}", name);
            return assembly;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Couldn't load the plugin {Name}", name);
            return null;
        }
    }

    /// <summary>Lets every plugin bring its own libraries, but share the ones the website already has.</summary>
    private sealed class PluginContext(string file) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(file))
    {
        private readonly AssemblyDependencyResolver _resolver = new(file);

        protected override Assembly? Load(AssemblyName name)
        {
            var shared = File.Exists(Path.Combine(AppContext.BaseDirectory, name.Name + ".dll"));
            return !shared && _resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
        }
    }
}
