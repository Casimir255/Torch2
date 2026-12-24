using HarmonyLib;
using Torch2.API.Links;
using Torch2.API.Models;
using Torch2.SE1.Patches;
using Torch2.Utils.Plugins;
using Torch2.Utils.Services;
using Torch2.Utils.Services.WebPanel;
using Sandbox;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torch2.PluginsAPI;
using VRage.Game.ModAPI;
using VRage.Network;
using VRageMath;

namespace Torch2.SE1.Services
{
    /// <summary>Connects plugins to Space Engineers.</summary>
    public class SE1PluginGame : IPluginGame
    {
        private static PluginHost _saved;

        // Kept here, because the game's own list can only be read on its thread.
        private readonly ConcurrentDictionary<ulong, string> _online = new ConcurrentDictionary<ulong, string>();
        private readonly ConfigService _configs;
        private readonly WorldManager _worlds;
        private readonly ManagerLink _link;
        private readonly PatchService _patches;
        private readonly ServerStateService _state;
        private volatile bool _worldLoaded;

        public SE1PluginGame(ConfigService configs, WorldManager worlds, ManagerLink link, PatchService patches, ServerStateService state)
        {
            _state = state;
            _configs = configs;
            _worlds = worlds;
            _link = link;
            _patches = patches;
        }

        public string ServerId => _configs.Identification.InstanceID.ToString();
        public string ServerName => _configs.InstanceName;
        public string DataFolder => ManagedEnvironment.DataDirectory;
        public string World => _worlds.LoadedWorld.Length > 0 ? _worlds.LoadedWorld : _configs.ActiveWorld;
        public IReadOnlyList<Player> OnlinePlayers => _online.Select(p => CreatePlayer(p.Key, p.Value)).ToList();

        /// <summary>From now on the game can be asked for things, also when there are no plugins.</summary>
        public void WorldLoaded() => _worldLoaded = true;

        /// <summary>Starts watching the game for plugins. Has to run on the game's thread, once the world has loaded.</summary>
        public void Watch(PluginHost plugins)
        {
            if (!plugins.LoaderReadsChat)
            {
                ChatPatch.Received = (sender, text, channel) => plugins.ChatReceived(GetPlayer(sender), text, channel.ToString());
                ChatPatch.Apply(_patches.Harmony);
            }

            _saved = plugins;
            _patches.Harmony.Patch(
                AccessTools.Method(typeof(MySessionSnapshot), nameof(MySessionSnapshot.Save)),
                postfix: new HarmonyMethod(typeof(SE1PluginGame), nameof(Save_Postfix)));

            MySession.Static.Players.PlayersChanged += (added, id) => OnPlayersChanged(plugins, added, id);
        }

        public Player GetPlayer(ulong steamId) => CreatePlayer(steamId, GetName(steamId));

        public void SendChat(string message, string author, Player to)
        {
            // Can be called from any thread, but the game may only send from its own.
            _ = RunOnGameThreadAsync(() =>
            {
                var chat = new ScriptedChatMsg { Author = author, Text = message, Font = "Blue", Color = Color.White };
                if (to == null)
                {
                    MyMultiplayerBase.SendScriptedChatMessage(ref chat);
                    return true;
                }

                // The player's game ignores messages for another identity.
                chat.Target = MySession.Static.Players.TryGetIdentityId(to.SteamId);
                if (chat.Target != 0)
                    MyMultiplayerBase.SendScriptedChatMessage(ref chat);
                return true;
            });
        }

        public Task<T> RunOnGameThreadAsync<T>(Func<T> function)
        {
            var game = MySandboxGame.Static;
            if (game != null && game.UpdateThread == Thread.CurrentThread)
            {
                try
                {
                    return Task.FromResult(function());
                }
                catch (Exception ex)
                {
                    return Task.FromException<T>(ex);
                }
            }

            if (game == null || !_worldLoaded || MySession.Static == null)
                return Task.FromException<T>(new GameNotRunningException());

            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            game.Invoke(() =>
            {
                try
                {
                    result.TrySetResult(function());
                }
                catch (Exception ex)
                {
                    result.TrySetException(ex);
                }
            }, "Torch2 plugins");
            return result.Task;
        }

        public Task RestartAsync() => _link.Client?.RequestAsync(LinkNames.Restart, null)
            ?? Task.FromException(new PluginException("Only a server with a manager can restart by itself."));

        public void Stop() => _state.RequestServerStateChange(ServerStateCommand.Stop);

        public void Send(string name, object payload) => _link.Send(name, payload);

        private void OnPlayersChanged(PluginHost plugins, bool added, MyPlayer.PlayerId id)
        {
            // Animals and other characters that the game controls have a higher number.
            if (id.SerialId != 0 || id.SteamId == 0 || id.SteamId == Sync.ServerId)
                return;

            if (added)
            {
                var name = MySession.Static.Players.GetPlayerById(id)?.DisplayName ?? GetName(id.SteamId);
                if (_online.TryAdd(id.SteamId, name))
                    plugins.PlayerJoined(CreatePlayer(id.SteamId, name));
            }
            else if (_online.TryRemove(id.SteamId, out var name))
                plugins.PlayerLeft(CreatePlayer(id.SteamId, name));
        }

        private string GetName(ulong steamId)
        {
            if (_online.TryGetValue(steamId, out var online))
                return online;
            var players = MySession.Static.Players;
            return players.TryGetIdentity(players.TryGetIdentityId(steamId))?.DisplayName ?? steamId.ToString();
        }

        private static Player CreatePlayer(ulong steamId, string name) =>
            new Player(steamId, name, ToRank(MySession.Static?.GetUserPromoteLevel(steamId) ?? MyPromoteLevel.None));

        private static PlayerRank ToRank(MyPromoteLevel level)
        {
            switch (level)
            {
                case MyPromoteLevel.Owner: return PlayerRank.Owner;
                case MyPromoteLevel.Admin: return PlayerRank.Admin;
                case MyPromoteLevel.SpaceMaster: return PlayerRank.SpaceMaster;
                case MyPromoteLevel.Moderator: return PlayerRank.Moderator;
                case MyPromoteLevel.Scripter: return PlayerRank.Scripter;
                default: return PlayerRank.Player;
            }
        }

        private static void Save_Postfix(bool __result)
        {
            if (__result)
                _saved.WorldSaved();
        }
    }
}
