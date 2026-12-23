using System.Reflection;
using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Plugins;
using IgniteWebUI.PluginPages;
using IgniteWebUI.Widgets;
using NLog;

namespace IgniteWebUI.Services.Plugins
{
    /// <summary>A version of a plugin whose website part someone turned on.</summary>
    public sealed record ApprovedWebPart(string Id, string Name, string Version, string Hash, string Assembly);

    public sealed record WebPartPage(string Id, string Title, Type Component);

    /// <summary>
    /// The website parts of plugins. They run with the same rights as the website, so each version only runs after
    /// someone turned it on. The website loads them when it starts.
    /// </summary>
    public class WebParts
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        private readonly string _folder;
        private readonly string _file;
        private readonly Lock _sync = new();
        private readonly Dictionary<string, (ApprovedWebPart Part, Assembly? Assembly, List<WebPartPage> Pages)> _loaded = [];
        private readonly Dictionary<string, List<WebPartPage>> _fromFolders = [];
        private volatile IReadOnlyList<ApprovedWebPart> _approved;

        public WebParts(string dataDirectory)
        {
            _folder = Path.Combine(dataDirectory, "WebParts");
            _file = Path.Combine(_folder, "approved.json");
            try
            {
                _approved = File.Exists(_file) ? JsonSerializer.Deserialize<List<ApprovedWebPart>>(File.ReadAllText(_file)) ?? [] : [];
            }
            catch (JsonException ex)
            {
                Log.Error(ex, "Couldn't read {File}, so no website part of a plugin is on", _file);
                _approved = [];
            }
        }

        public event Action? Changed;

        public ApprovedWebPart? FindApproved(string id) => _approved.FirstOrDefault(p => p.Id == id);

        /// <summary>The version that runs now, also when it couldn't be loaded.</summary>
        public ApprovedWebPart? FindRunning(string id) => _loaded.TryGetValue(id, out var loaded) ? loaded.Part : null;

        public bool Failed(string id) => _loaded.TryGetValue(id, out var loaded) && loaded.Assembly == null;

        /// <summary>True when what runs isn't what was chosen.</summary>
        public bool NeedsRestart(string id) => FindApproved(id) != FindRunning(id);

        public IReadOnlyList<WebPartPage> Pages(string id) => _fromFolders.TryGetValue(id, out var pages) ? pages : _loaded.TryGetValue(id, out var loaded) ? loaded.Pages : [];

        /// <summary>Loads what was turned on. Runs once, before the website's services are built.</summary>
        internal List<Assembly> Load(IServiceCollection services)
        {
            var wanted = _approved.Select(Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in Directory.Exists(_folder) ? Directory.GetDirectories(_folder).Where(f => !wanted.Contains(f)) : [])
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn("Couldn't delete the old website part {Folder}: {Reason}", folder, ex.Message);
                }
            }

            foreach (var part in _approved)
            {
                var assembly = WebPlugins.LoadFile(part.Name, Path.Combine(Folder(part), PluginPackage.WebFolder, part.Assembly), services);
                _loaded[part.Id] = (part, assembly, assembly == null ? [] : FindPages(assembly));
            }

            return _loaded.Values.Select(l => l.Assembly).OfType<Assembly>().ToList();
        }

        /// <summary>
        /// Shows the pages of a website plugin that was put next to the website by hand. The plugin.json in its folder says
        /// which plugin they belong to, and they win over the uploaded version.
        /// </summary>
        internal void AddFromFolder(Assembly assembly)
        {
            var folder = Path.GetDirectoryName(assembly.Location)!;
            if (!File.Exists(Path.Combine(folder, PluginPackage.ManifestFile)))
                return;

            try
            {
                _fromFolders[PluginPackage.ReadUnpacked(folder).Id] = FindPages(assembly);
            }
            catch (Exception ex) when (ex is JsonException or IOException or GameOperationException)
            {
                Log.Error("The pages of the plugin in {Folder} can't be shown, because its {File} can't be read: {Reason}", folder, PluginPackage.ManifestFile, ex.Message);
            }
        }

        /// <summary>Lets the website use this version from its next start.</summary>
        public void TurnOn(StoredPlugin plugin, string package)
        {
            if (plugin.Manifest.Web.Length == 0)
                throw new GameOperationException($"{plugin.Name} has no part for the website.");

            var part = new ApprovedWebPart(plugin.Id, plugin.Name, plugin.Version, plugin.Hash, plugin.Manifest.Web);
            lock (_sync)
            {
                var folder = Folder(part);
                if (!Directory.Exists(folder))
                {
                    // The name only appears once everything is there.
                    var temporary = folder + ".tmp";
                    if (Directory.Exists(temporary))
                        Directory.Delete(temporary, true);
                    if (PluginPackage.Hash(package) != plugin.Hash)
                        throw new GameOperationException("The package has changed since it was added.");
                    PluginPackage.Unpack(package, temporary);
                    Directory.Move(temporary, folder);
                }

                Save([.. _approved.Where(p => p.Id != plugin.Id), part]);
            }

            Changed?.Invoke();
        }

        /// <summary>It keeps running until the website restarts.</summary>
        public void TurnOff(string id)
        {
            lock (_sync)
                Save(_approved.Where(p => p.Id != id).ToList());
            Changed?.Invoke();
        }

        private void Save(List<ApprovedWebPart> approved)
        {
            Directory.CreateDirectory(_folder);
            var temporary = _file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(approved));
            File.Move(temporary, _file, overwrite: true);
            _approved = approved;
        }

        private string Folder(ApprovedWebPart part) => Path.Combine(_folder, $"{part.Id}-{part.Version}-{part.Hash[..12]}");

        private static List<WebPartPage> FindPages(Assembly assembly) => assembly.GetTypes()
            .Select(t => (Type: t, Page: t.GetCustomAttribute<PluginPageAttribute>()))
            .Where(t => t.Page != null && t.Type.IsAssignableTo(typeof(PluginPageBase)))
            .OrderBy(t => t.Page!.Order).ThenBy(t => t.Page!.Title)
            .Select(t => new WebPartPage(t.Type.Name, t.Page!.Title, t.Type))
            .ToList();
    }
}
