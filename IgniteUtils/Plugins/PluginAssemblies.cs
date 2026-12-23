#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace InstanceUtils.Plugins
{
    /// <summary>
    /// Finds the libraries that plugins bring along. Every plugin gets its own, also when another one has a library
    /// with the same name. The exception are libraries of the plugins it depends on, so they can share objects.
    /// </summary>
    public static class PluginAssemblies
    {
        private static readonly object Sync = new();
        private static readonly Dictionary<string, PluginFolder> Folders = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Assembly> Loaded = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Func<AssemblyName, Assembly?>> Resolvers = new();

        static PluginAssemblies() => AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(args);

        /// <summary>Loads a plugin's DLL.</summary>
        /// <param name="dependencies">The DLLs of the plugins it depends on, which are loaded already.</param>
        internal static Assembly Load(string file, IEnumerable<string> dependencies)
        {
            file = Path.GetFullPath(file);
            lock (Sync)
            {
                var known = dependencies.Select(d => Folders.TryGetValue(Path.GetDirectoryName(Path.GetFullPath(d))!, out var folder) ? folder : null).OfType<PluginFolder>();
                Folders[Path.GetDirectoryName(file)!] = new PluginFolder(file, known.SelectMany(d => new[] { d }.Concat(d.Dependencies)).Distinct().ToList());
            }

            return LoadFile(file);
        }

        internal static void Add(Func<AssemblyName, Assembly?> resolver)
        {
            lock (Sync)
                Resolvers.Add(resolver);
        }

        /// <summary>Returns null when no plugin asked, or when its plugins don't have it.</summary>
        public static Assembly? Resolve(ResolveEventArgs args)
        {
            var wanted = new AssemblyName(args.Name);
            Func<AssemblyName, Assembly?>[] resolvers;
            lock (Sync)
            {
                if (args.RequestingAssembly is { IsDynamic: false, Location: { Length: > 0 } location }
                    && Folders.TryGetValue(Path.GetDirectoryName(location)!, out var plugin))
                    return plugin.Find(wanted) is { } file ? LoadFile(file) : null;
                resolvers = Resolvers.ToArray();
            }

            if (resolvers.Select(r => r(wanted)).FirstOrDefault(a => a != null) is { } found)
                return found;

            // Code that is made while the server runs, such as for reading XML, looks for the plugin's DLL without saying who asks.
            lock (Sync)
            {
                var plugins = Folders.Values.Select(f => Loaded.TryGetValue(f.File, out var assembly) ? assembly : null).OfType<Assembly>();
                return plugins.FirstOrDefault(a => a.FullName == wanted.FullName);
            }
        }

        /// <summary>
        /// Finds what keeps parts of a loaded plugin from working: libraries that nobody has, that the server has in an
        /// older version, or that aren't made for .NET and can't be loaded.
        /// </summary>
        internal static List<string> Check(Assembly plugin)
        {
            var problems = new List<string>();
            var folder = Path.GetDirectoryName(plugin.Location)!;
            foreach (var file in Directory.GetFiles(folder, "*.dll"))
            {
                // Windows takes the server's copy of a library without a signature, whatever its version is.
                if (ReadName(file) is not { } own || own.GetPublicKeyToken() is { Length: > 0 })
                    continue;
                if (ReadName(Path.Combine(AppContext.BaseDirectory, own.Name + ".dll")) is { } servers && servers.Version < own.Version)
                    problems.Add($"It brings {own.Name} {own.Version}, but the server uses its own {servers.Version}. Parts of the plugin may not work.");
            }

            foreach (var wanted in plugin.GetReferencedAssemblies().Where(r => !Exists(plugin, r)))
                problems.Add($"It needs {wanted.Name} {wanted.Version}, which isn't there. Parts of the plugin may not work.");

            // Windows only looks beside the plugin's DLL, and these are found once they are loaded.
            foreach (var native in new[] { "win-x64", "win" }.Select(s => Path.Combine(folder, "runtimes", s, "native")).Where(Directory.Exists).SelectMany(f => Directory.GetFiles(f, "*.dll")))
            {
                if (LoadLibraryEx(native, IntPtr.Zero, LoadWithAlteredSearchPath) == IntPtr.Zero)
                    problems.Add($"Its library {Path.GetFileName(native)} can't be loaded: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
            }

            return problems;
        }

        private static bool Exists(Assembly plugin, AssemblyName wanted)
        {
            lock (Sync)
            {
                if (Folders[Path.GetDirectoryName(plugin.Location)!].Find(wanted) != null)
                    return true;
            }

            try
            {
                Assembly.Load(wanted);
                return true;
            }
            catch (Exception ex) when (ex is IOException or BadImageFormatException)
            {
                return false;
            }
        }

        // Unlike LoadFrom, this keeps two libraries apart that have the same name but are in different folders.
        private static Assembly LoadFile(string file)
        {
            lock (Sync)
            {
                if (!Loaded.TryGetValue(file, out var assembly))
                    Loaded[file] = assembly = Assembly.LoadFile(file);
                return assembly;
            }
        }

        /// <summary>Returns null when there is no such file, or when it isn't a .NET library.</summary>
        private static AssemblyName? ReadName(string file)
        {
            try
            {
                return File.Exists(file) ? AssemblyName.GetAssemblyName(file) : null;
            }
            catch (BadImageFormatException)
            {
                return null;
            }
        }

        private const uint LoadWithAlteredSearchPath = 8;

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);

        private sealed class PluginFolder
        {
            private readonly string _folder;

            public PluginFolder(string file, List<PluginFolder> dependencies)
            {
                File = file;
                _folder = Path.GetDirectoryName(file)!;
                Dependencies = dependencies;
            }

            /// <summary>The plugin's DLL.</summary>
            public string File { get; }

            /// <summary>The plugins it depends on, and those that they depend on.</summary>
            public List<PluginFolder> Dependencies { get; }

            public string? Find(AssemblyName wanted)
            {
                // Builds copy the DLL of another plugin beside this one. That copy would have different types than the plugin that runs.
                if (Dependencies.FirstOrDefault(d => Path.GetFileNameWithoutExtension(d.File).Equals(wanted.Name, StringComparison.OrdinalIgnoreCase)) is { } plugin)
                    return plugin.File;

                var own = FindHere(wanted);
                var shared = Dependencies.Select(d => d.FindHere(wanted)).OfType<string>().ToList();
                return own == null ? shared.FirstOrDefault() : shared.FirstOrDefault(f => Fits(ReadName(f)?.Version, wanted.Version)) ?? own;
            }

            private string? FindHere(AssemblyName wanted)
            {
                var translated = wanted.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase) ? wanted.CultureName ?? "" : "";
                var file = Path.Combine(_folder, translated, wanted.Name + ".dll");
                return System.IO.File.Exists(file) ? file : null;
            }

            private static bool Fits(Version? found, Version? wanted) =>
                found != null && (wanted == null || (found.Major == wanted.Major && found >= wanted));
        }
    }
}
