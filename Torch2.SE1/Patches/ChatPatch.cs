using HarmonyLib;
using NLog;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.Gui;
using Sandbox.Game.World;
using System;
using VRage.Network;

namespace Torch2.SE1.Patches
{
    /// <summary>Sees chat messages before the game passes them on, so plugins can handle commands and block messages.</summary>
    public static class ChatPatch
    {
        private static readonly Logger _logger = LogManager.GetCurrentClassLogger();

        /// <summary>Gets the sender, the text and the channel. Returns true when nobody else should get the message.</summary>
        public static Func<ulong, string, ChatChannel, bool> Received { get; set; }

        /// <summary>Only used on servers with plugins, so others keep the game's own code.</summary>
        public static void Apply(Harmony harmony)
        {
            var received = AccessTools.Method(typeof(MyMultiplayerBase), "OnChatMessageReceived_Server", new[] { typeof(ChatMsg) });
            if (received == null)
            {
                _logger.Error("This version of the game handles chat in a way that Torch2 doesn't know yet. Plugins can't see it, and their commands don't work in it.");
                return;
            }

            harmony.Patch(received, new HarmonyMethod(typeof(ChatPatch), nameof(OnChatMessageReceived_Server_Prefix)));
        }

        private static bool OnChatMessageReceived_Server_Prefix(ChatMsg msg)
        {
            try
            {
                // The author in the message is whatever the player's game says. The sender can't be faked.
                var sender = MyEventContext.Current.Sender.Value;
                if (Received == null || sender == 0 || sender == MyMultiplayer.Static?.ServerId || MySession.Static == null)
                    return true;
                return !Received(sender, msg.Text ?? "", (ChatChannel)msg.Channel);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Couldn't show a chat message to the plugins");
                return true;
            }
        }
    }
}
