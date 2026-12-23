using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteWebUI.Models;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.Worlds
{
    public sealed record WorldPlace(TorchInstance Server, string World);

    public sealed record WorldCopyResult(WorldPlace Place, bool Success, string Message);

    /// <summary>Copies settings between worlds, which can be on different servers and machines.</summary>
    public class WorldSettingsCopier(InstanceManager servers, MachineRegistry machines)
    {
        /// <summary>The worlds of the same game, except the one that is copied. A server that can't answer is named with the reason.</summary>
        public async Task<(List<WorldPlace> Places, List<string> Problems)> FindOthersAsync(TorchInstance source, string world)
        {
            var found = await Task.WhenAll(servers.ActiveInstances.Values
                .Where(s => s.GameId == source.GameId)
                .OrderBy(s => s.InstanceID != source.InstanceID).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(async server =>
                {
                    var key = machines.FindGame(server.MachineId, server.GameId)?.Settings.FirstOrDefault(f => f.Type == SettingType.World)?.Key;
                    var answer = await machines.ExecuteAsync(server.MachineId, MachineOperations.GetSettings, server.InstanceID);
                    var names = answer.Success && key != null
                        ? answer.Data!.Value.Deserialize<ServerConfiguration>(MachineProtocol.JsonOptions)!.Options.GetValueOrDefault(key)
                        : null;
                    return (Server: server, Names: names ?? [], Problem: answer.Success ? null : $"{server.Name}: {answer.Message}");
                }));

            return ([.. found.SelectMany(f => f.Names
                        .Where(n => f.Server.InstanceID != source.InstanceID || !n.Equals(world, StringComparison.OrdinalIgnoreCase))
                        .Select(n => new WorldPlace(f.Server, n)))],
                [.. found.Select(f => f.Problem).OfType<string>()]);
        }

        public async Task<List<WorldCopyResult>> CopyAsync(WorldSettings source, IReadOnlyList<WorldPlace> places)
        {
            var results = new List<WorldCopyResult>();
            foreach (var place in places)
                results.Add(await CopyAsync(source, place));
            return results;
        }

        private async Task<WorldCopyResult> CopyAsync(WorldSettings source, WorldPlace place)
        {
            var (server, world) = place;
            var answer = await machines.ExecuteAsync(server.MachineId, MachineOperations.GetWorldSettings, server.InstanceID, new WorldSettingsRequest { World = world });
            if (!answer.Success)
                return new WorldCopyResult(place, false, answer.Message ?? "Its settings can't be read.");

            // The other server can have another version of the game, so only settings that both have are copied.
            var target = answer.Data!.Value.Deserialize<WorldSettings>(MachineProtocol.JsonOptions)!;
            var from = source.Fields.ToDictionary(f => f.Key);
            var changes = new Dictionary<string, JsonElement>();
            foreach (var field in target.Fields.Where(f => !f.ShapesWorld && from.TryGetValue(f.Key, out var same) && same.Type == f.Type))
            {
                if (source.Get(from[field.Key]) is { } value && (target.Get(field) is not { } current || !JsonElement.DeepEquals(value, current)))
                    changes[field.Key] = value;
            }

            if (changes.Count == 0)
                return new WorldCopyResult(place, true, "already had the same settings.");

            var saved = await machines.ExecuteAsync(server.MachineId, MachineOperations.SaveWorldSettings, server.InstanceID,
                new WorldSettingsChange { World = world, Settings = changes });
            return new WorldCopyResult(place, saved.Success,
                saved.Success ? $"{changes.Count} {(changes.Count == 1 ? "setting" : "settings")} changed." : saved.Message ?? "The settings weren't saved.");
        }
    }
}
