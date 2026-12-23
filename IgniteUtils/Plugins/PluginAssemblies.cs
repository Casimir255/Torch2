#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace InstanceUtils.Plugins
{
    /// <summary>Finds the libraries that plugins bring along, first in their own folder and then in those of the plugins they depend on.</summary>
    public static class PluginAssemblies
    {
        private static readonly object Sync = new();
        private static readonly Dictionary<string, List<string>> Folders = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Func<AssemblyName, Assembly?>> Resolvers = new();

        static PluginAssemblies() => AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(args);

        internal static void Add(string folder, IEnumerable<string> dependencies)
        {
            lock (Sync)
                Folders[folder] = new[] { folder }.Concat(dependencies.SelectMany(d => Folders.TryGetValue(d, out var known) ? known : new List<string>())).Distinct().ToList();
        }

        internal static void Add(Func<AssemblyName, Assembly?> resolver)
        {
            lock (Sync)
                Resolvers.Add(resolver);
        }

        /// <summary>Returns null when no plugin asked, or when its plugins don't have it.</summary>
        public static Assembly? Resolve(ResolveEventArgs args)
        {
            Func<AssemblyName, Assembly?>[] resolvers;
            lock (Sync)
                resolvers = Resolvers.ToArray();
            if (resolvers.Select(r => r(new AssemblyName(args.Name))).FirstOrDefault(a => a != null) is { } found)
                return found;

            if (args.RequestingAssembly is not { IsDynamic: false, Location: { Length: > 0 } location })
                return null;

            List<string>? folders;
            lock (Sync)
            {
                if (!Folders.TryGetValue(Path.GetDirectoryName(location)!, out folders))
                    return null;
            }

            var file = folders.Select(f => Path.Combine(f, new AssemblyName(args.Name).Name + ".dll")).FirstOrDefault(File.Exists);
            return file == null ? null : Assembly.LoadFrom(file);
        }
    }
}
