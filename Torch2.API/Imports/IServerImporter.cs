using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Torch2.API.Plugins;

namespace Torch2.API.Imports
{
    /// <summary>
    /// Reads servers that were made with another program, so the manager can make its own servers from them. It comes
    /// from a DLL in the folder <see cref="PluginFormats.Folder"/>. Without one, the website doesn't offer imports.
    /// </summary>
    public interface IServerImporter
    {
        ImporterInfo Info { get; }

        /// <summary>The game of the servers.</summary>
        string GameId { get; }

        /// <summary>The add-on that the servers' plugins need, or empty.</summary>
        string AddOn { get; }

        /// <summary>The folders of the servers: the folder itself, or the ones directly in it.</summary>
        IReadOnlyList<string> Find(string folder);

        /// <summary>Reads what a server has. Changes nothing in its folder.</summary>
        /// <exception cref="Games.GameOperationException">The server can't be read. The message says why.</exception>
        ImportSource Read(string folder, CancellationToken ct);

        /// <summary>Why the server can't be copied right now, such as that it is running. Null when it can.</summary>
        string? FindProblem(ImportSource source);

        /// <summary>Writes the settings, once the chosen worlds and files are in the new server's data folder.</summary>
        void Finish(ImportSource source, string dataDirectory);
    }

    /// <summary>A server of another program, with where everything is and where it goes.</summary>
    public class ImportSource
    {
        public string Folder { get; set; } = "";

        /// <summary>Where the worlds and settings are. Can be somewhere else.</summary>
        public string DataFolder { get; set; } = "";

        /// <summary>Every path that the data folder had, also on another computer. In copied settings they become the new one.</summary>
        public List<string> DataPaths { get; set; } = new();

        public string Name { get; set; } = "";
        public int? Port { get; set; }
        public bool AutoStart { get; set; }
        public bool RestartOnCrash { get; set; }
        public List<SourceWorld> Worlds { get; set; } = new();

        /// <summary>Everything else that is copied, such as the settings of plugins.</summary>
        public List<SourceFile> Files { get; set; } = new();
        public List<SourcePlugin> Plugins { get; set; } = new();

        /// <summary>Settings that come along, as short texts for people. Never has a password.</summary>
        public List<string> Settings { get; set; } = new();
        public List<ImportNote> Notes { get; set; } = new();
    }

    public class SourceWorld
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";

        /// <summary>Where it goes, in the new server's data folder.</summary>
        public string Target { get; set; } = "";

        /// <summary>True for the world that the server runs.</summary>
        public bool IsActive { get; set; }

        /// <summary>Folders directly in the world that aren't copied.</summary>
        public List<string> Without { get; set; } = new();
    }

    public class SourceFile
    {
        /// <summary>A file or a folder.</summary>
        public string Path { get; set; } = "";
        public string Target { get; set; } = "";

        /// <summary>True when it has a path in the old folder that isn't copied, so somebody has to change it.</summary>
        public bool NamesOldFolder { get; set; }
    }

    public class SourcePlugin
    {
        /// <summary>A zip, or a folder with the same files.</summary>
        public string Path { get; set; } = "";
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";

        /// <summary>False when the server has the file, but doesn't use it.</summary>
        public bool IsActive { get; set; }

        /// <summary>Why it can't be used, or what is known not to work.</summary>
        public string? Problem { get; set; }
        public bool CanImport { get; set; } = true;
    }

    /// <summary>The importers that this program knows.</summary>
    public static class ServerImporters
    {
        /// <summary>Makes the importers in the DLLs beside the program. A DLL that doesn't work is left out.</summary>
        public static List<IServerImporter> Load(string programFolder, Action<string, Exception> failed)
        {
            var found = new List<IServerImporter>();
            var folder = Path.Combine(programFolder, PluginFormats.Folder);
            foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dll") : Array.Empty<string>())
            {
                try
                {
                    found.AddRange(Assembly.LoadFrom(file).GetExportedTypes()
                        .Where(t => typeof(IServerImporter).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract)
                        .Select(t => (IServerImporter)Activator.CreateInstance(t)!));
                }
                catch (Exception ex)
                {
                    failed(file, ex);
                }
            }

            return found;
        }
    }
}
