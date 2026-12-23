using System.Text.Json;
using IgniteAPI.Games;
using IgniteAPI.Machines;
using IgniteWebUI.Models;
using IgniteWebUI.Models.DTOs;
using IgniteWebUI.Services.Accounts;
using IgniteWebUI.Services.InstanceServices;
using IgniteWebUI.Services.Machines;

namespace IgniteWebUI.Services.ModServices
{
    /// <summary>One world of one server, and the mods it has.</summary>
    public sealed record ServerWorld(TorchInstance Server, WorldMods Mods)
    {
        public bool Uses(ModListDto list) =>
            Mods.ModListId is { } id ? id == list.Id : Mods.ModListName.Equals(list.Name, StringComparison.OrdinalIgnoreCase);

        public string Title => $"{Server.Name} / {Mods.World}";
    }

    /// <param name="Unreachable">The names of servers whose worlds couldn't be read, for example because their machine is offline.</param>
    public sealed record ServerWorlds(List<ServerWorld> Worlds, List<string> Unreachable);

    public enum WorldModState
    {
        /// <summary>The world doesn't use a list.</summary>
        None,

        /// <summary>The world has the mods of its list.</summary>
        UpToDate,

        /// <summary>The mods wait for the server's next start.</summary>
        Waiting,

        /// <summary>The list was changed after the world got its mods.</summary>
        ListChanged,

        /// <summary>An older version linked the list, but never gave its mods to the game.</summary>
        NeverApplied,

        /// <summary>The world has other mods than it was given, for example because a backup was restored.</summary>
        WorldChanged,

        /// <summary>The list was deleted. The world keeps its mods.</summary>
        ListDeleted
    }

    /// <summary>What a world gains and loses when it gets other mods.</summary>
    public sealed record ModChanges(List<ModReference> Added, List<ModReference> Removed)
    {
        public bool Any => Added.Count + Removed.Count > 0;
    }

    /// <summary>
    /// Connects the mod lists to the worlds of all servers. Editing a list changes no world by itself: a world only
    /// gets the new mods when a user sends them, because adding or removing mods can't be undone in a saved world.
    /// </summary>
    public class WorldModsService(InstanceManager instances, MachineRegistry machines, AccessService access)
    {
        public bool IsSupported(TorchInstance server) => machines.FindGame(server.MachineId, server.GameId)?.SupportsMods == true;

        /// <summary>The worlds of every server that the caller can see and whose game has mods.</summary>
        public async Task<ServerWorlds> LoadAllAsync(Caller caller)
        {
            // An offline machine's games are only known when it was connected since the website started.
            var servers = instances.ActiveInstances.Values
                .Where(s => access.Can(caller, Permissions.ViewServer, s.InstanceID))
                .Where(s => IsSupported(s) || machines.FindGame(s.MachineId, s.GameId) == null)
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var loaded = await Task.WhenAll(servers.Select(s => LoadAsync(caller, s)));

            return new ServerWorlds(
                loaded.SelectMany(l => l.Worlds).ToList(),
                servers.Zip(loaded).Where(s => s.Second.Error != null).Select(s => s.First.Name ?? "").ToList());
        }

        public async Task<(List<ServerWorld> Worlds, string? Error)> LoadAsync(Caller caller, TorchInstance server)
        {
            var result = await machines.ExecuteAsync(caller, server.MachineId, MachineOperations.GetMods, server.InstanceID);
            if (!result.Success)
                return ([], result.Message ?? "The server's mods couldn't be read.");

            var worlds = result.Data!.Value.Deserialize<List<WorldMods>>(MachineProtocol.JsonOptions)!;
            return (worlds.Select(w => new ServerWorld(server, w)).ToList(), null);
        }

        /// <summary>Gives a world the mods of a list. They load at the server's next start.</summary>
        public Task<OperationResult> UseListAsync(Caller caller, ServerWorld world, ModListDto list) =>
            SetAsync(caller, world, new ModSelection { ModListId = list.Id, ModListName = list.Name, Mods = References(list) });

        /// <summary>Stops using a list. The world keeps its mods, unless <paramref name="removeMods"/> is true.</summary>
        public Task<OperationResult> UseNoListAsync(Caller caller, ServerWorld world, bool removeMods) =>
            SetAsync(caller, world, new ModSelection { Mods = removeMods ? [] : null });

        private Task<OperationResult> SetAsync(Caller caller, ServerWorld world, ModSelection selection)
        {
            selection.World = world.Mods.World;
            return machines.ExecuteAsync(caller, world.Server.MachineId, MachineOperations.SetMods, world.Server.InstanceID, selection);
        }

        /// <param name="list">The list this world uses, or null when it no longer exists.</param>
        public static WorldModState GetState(WorldMods world, ModListDto? list)
        {
            if (world.ModListId == null && world.ModListName.Length == 0)
                return world.IsPending ? WorldModState.Waiting : WorldModState.None;
            if (list == null)
                return WorldModState.ListDeleted;
            if (world.Chosen == null)
                return WorldModState.NeverApplied;
            if (!ModReference.SameMods(world.Chosen, References(list)))
                return WorldModState.ListChanged;
            if (world.IsPending)
                return WorldModState.Waiting;
            return world.Installed == null || ModReference.SameMods(world.Installed, world.Chosen) ? WorldModState.UpToDate : WorldModState.WorldChanged;
        }

        /// <summary>True when the world should be given the list's mods again.</summary>
        public static bool NeedsUpdate(WorldMods world, ModListDto list) =>
            GetState(world, list) is WorldModState.ListChanged or WorldModState.NeverApplied or WorldModState.WorldChanged;

        public static ModListDto? FindList(WorldMods world, IEnumerable<ModListDto> lists) =>
            world.ModListId is { } id
                ? lists.FirstOrDefault(l => l.Id == id)
                : lists.FirstOrDefault(l => l.Name.Equals(world.ModListName, StringComparison.OrdinalIgnoreCase));

        public static ModChanges GetChanges(WorldMods world, IReadOnlyCollection<ModReference> mods)
        {
            var current = world.Installed ?? world.Chosen ?? [];
            return new ModChanges(
                mods.Where(m => !current.Any(m.IsSameAs)).ToList(),
                current.Where(m => !mods.Any(m.IsSameAs)).ToList());
        }

        public static List<ModReference> References(ModListDto list) =>
            list.Mods.Select(m => new ModReference { Id = m.ModId, Source = m.Source, Name = m.DisplayName }).ToList();
    }
}
