using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Torch2.API.Plugins
{
    /// <summary>
    /// Reads plugins that were packaged for something else and have no plugin.json. Such a plugin is kept as the zip
    /// it came in, and an <see cref="IPluginLoader"/> with the same id runs it on the server.
    /// </summary>
    public interface IPluginFormat
    {
        /// <summary>Also the name of the folder in Loaders that has the loader.</summary>
        string Id { get; }

        /// <summary>Returns null when the files aren't a plugin of this format.</summary>
        /// <param name="files">The names of the files, with forward slashes. Of a plugin that isn't zipped, only those at the top.</param>
        /// <exception cref="Games.GameOperationException">It is this format, but it can't be used. The message says why.</exception>
        PluginManifest? Read(IReadOnlyCollection<string> files, Func<string, Stream> open);
    }

    /// <summary>The formats that this program knows besides its own. They come from DLLs in a folder beside it.</summary>
    public static class PluginFormats
    {
        public const string Folder = "PluginFormats";

        private static volatile IReadOnlyList<IPluginFormat> _all = Array.Empty<IPluginFormat>();

        public static IReadOnlyList<IPluginFormat> All => _all;

        public static void Add(IPluginFormat format) => _all = _all.Where(f => f.Id != format.Id).Concat(new[] { format }).ToList();

        /// <summary>Loads what is in the folder. A DLL that doesn't work is left out.</summary>
        /// <param name="failed">Gets the file and the reason.</param>
        public static void Load(string programFolder, Action<string, Exception> failed)
        {
            var folder = Path.Combine(programFolder, Folder);
            foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dll") : Array.Empty<string>())
            {
                try
                {
                    foreach (var type in Assembly.LoadFrom(file).GetExportedTypes().Where(t => typeof(IPluginFormat).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract))
                        Add((IPluginFormat)Activator.CreateInstance(type)!);
                }
                catch (Exception ex)
                {
                    failed(file, ex);
                }
            }
        }
    }
}
