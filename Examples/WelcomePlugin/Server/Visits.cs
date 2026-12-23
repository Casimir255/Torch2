using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Torch2.PluginsAPI;

namespace WelcomePlugin
{
    /// <summary>Counts visits, and keeps them in the plugin's folder on this server.</summary>
    [PluginService]
    public sealed class Visits
    {
        private readonly Dictionary<ulong, Visitor> _visitors = new();
        private readonly string _file;

        public Visits(IPluginInfo plugin)
        {
            _file = Path.Combine(plugin.DataFolder, "visits.txt");
            if (!File.Exists(_file))
                return;

            foreach (var parts in File.ReadAllLines(_file).Select(line => line.Split(new[] { '\t' }, 3)).Where(parts => parts.Length == 3))
                _visitors[ulong.Parse(parts[0])] = new Visitor(ulong.Parse(parts[0]), parts[2], int.Parse(parts[1]));
        }

        public event Action? Changed;

        public IReadOnlyList<Visitor> All
        {
            get
            {
                lock (_visitors)
                    return _visitors.Values.OrderByDescending(v => v.Count).ToList();
            }
        }

        public int Add(Player player)
        {
            var count = Find(player.SteamId) + 1;
            Change(() => _visitors[player.SteamId] = new Visitor(player.SteamId, player.Name, count));
            return count;
        }

        public int Find(ulong steamId)
        {
            lock (_visitors)
                return _visitors.TryGetValue(steamId, out var visitor) ? visitor.Count : 0;
        }

        public void Forget(ulong steamId) => Change(() => _visitors.Remove(steamId));

        private void Change(Action change)
        {
            lock (_visitors)
            {
                change();
                File.WriteAllLines(_file, _visitors.Values.Select(v => $"{v.SteamId}\t{v.Count}\t{v.Name}"));
            }

            Changed?.Invoke();
        }
    }

    public sealed class Visitor(ulong steamId, string name, int count)
    {
        public ulong SteamId => steamId;
        public string Name => name;
        public int Count => count;
    }
}
