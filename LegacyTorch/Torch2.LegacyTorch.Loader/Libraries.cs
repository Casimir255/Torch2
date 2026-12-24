using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Torch2.LegacyTorch
{
    /// <summary>
    /// Finds libraries for Torch and its plugins. They ask for the versions that Torch had, and get the newer ones that
    /// the server and the game bring along.
    /// </summary>
    internal static class Libraries
    {
        private static readonly string[] Folders =
        {
            Path.GetDirectoryName(typeof(Libraries).Assembly.Location), AppContext.BaseDirectory
        };

        public static Assembly Resolve(AssemblyName wanted)
        {
            if (wanted.Name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
                return null;

            // Those without a file came from a plugin's zip. Torch goes by the first two numbers for them, and gives every
            // plugin the one that loaded first. Some plugins talk to each other through such a library.
            var loaded = FindLoaded(wanted.Name);
            return loaded.FirstOrDefault(a => IsShared(a) && IsEnough(a.GetName(), wanted))
                ?? FindFile(wanted)
                ?? FindBesidePlugin(wanted)
                ?? loaded.FirstOrDefault(a => a.Location.Length == 0 && IsSame(a.GetName().Version, wanted.Version));
        }

        /// <summary>True for a library that the server, the game or Torch has in the same or a newer version.</summary>
        public static bool IsProvided(byte[] library)
        {
            AssemblyName name;
            try
            {
                name = Assembly.ReflectionOnlyLoad(library).GetName();
            }
            catch (Exception ex) when (ex is BadImageFormatException or FileLoadException)
            {
                // Torch says what is wrong with it when it loads it.
                return false;
            }

            return FindLoaded(name.Name).Any(a => IsShared(a) && IsEnough(a.GetName(), name))
                || Folders.Concat(new[] { GameFolder }).Any(f => HasFile(f, name));
        }

        private static string GameFolder => Path.GetDirectoryName(typeof(Sandbox.MySandboxGame).Assembly.Location);

        // The others belong to a plugin that was made for Torch2, and can be in any version.
        private static bool IsShared(Assembly library) => library.GlobalAssemblyCache
            || (library.Location.Length > 0 && Folders.Concat(new[] { GameFolder }).Any(f => IsSameFolder(f, Path.GetDirectoryName(library.Location))));

        private static bool IsSameFolder(string left, string right) =>
            Path.GetFullPath(left).TrimEnd('\\').Equals(Path.GetFullPath(right).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static List<Assembly> FindLoaded(string name) =>
            AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.GetName().Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();

        private static Assembly FindFile(AssemblyName wanted)
        {
            var folder = Folders.FirstOrDefault(f => HasFile(f, wanted));
            return folder == null ? null : Assembly.LoadFrom(Path.Combine(folder, wanted.Name + ".dll"));
        }

        /// <summary>
        /// Some plugins unpack their libraries to a folder of their own. When another library has the same name, they take
        /// that one, whatever its version is. This finds theirs.
        /// </summary>
        private static Assembly FindBesidePlugin(AssemblyName wanted)
        {
            if (!IsOnlyOurs(wanted.Name))
                return null;

            var folders = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => !a.IsDynamic && a.Location.Length > 0 && !IsShared(a) && a.GetReferencedAssemblies().Any(r => r.FullName == wanted.FullName))
                .Select(a => Path.GetDirectoryName(a.Location));
            var folder = folders.FirstOrDefault(f => HasFile(f, wanted));
            return folder == null ? null : Assembly.LoadFile(Path.Combine(folder, wanted.Name + ".dll"));
        }

        private static bool HasFile(string folder, AssemblyName wanted)
        {
            var file = Path.Combine(folder, wanted.Name + ".dll");
            return File.Exists(file) && IsEnough(AssemblyName.GetAssemblyName(file), wanted);
        }

        private static bool IsEnough(AssemblyName found, AssemblyName wanted)
        {
            if (wanted.Version == null || found.Version == wanted.Version)
                return true;

            // Its parts are separate libraries that only work with each other in the same version. Plugins bring all of them.
            if (found.Name.Equals("Mono.Cecil", StringComparison.OrdinalIgnoreCase))
                return false;
            return found.Version > wanted.Version && (found.Version.Major == wanted.Version.Major || !IsOnlyOurs(found.Name));
        }

        /// <summary>
        /// True for a library that Torch didn't have, so plugins bring their own. A newer major version can lack what they
        /// call. Those of .NET itself keep everything.
        /// </summary>
        private static bool IsOnlyOurs(string name) => ServerLibraries.Contains(name);

        private static readonly HashSet<string> ServerLibraries = new(FindServerLibraries(), StringComparer.OrdinalIgnoreCase);

        private static IEnumerable<string> FindServerLibraries() => Directory.GetFiles(AppContext.BaseDirectory, "*.dll").Select(Path.GetFileNameWithoutExtension)
            .Where(n => !n.StartsWith("System.", StringComparison.OrdinalIgnoreCase) && !n.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
            .Where(n => n is not ("NLog" or "0Harmony"))
            .Where(n => !File.Exists(Path.Combine(GameFolder, n + ".dll")));

        private static bool IsSame(Version found, Version wanted) => wanted == null || (found.Major == wanted.Major && found.Minor == wanted.Minor);
    }
}
