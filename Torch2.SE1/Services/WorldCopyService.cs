using HarmonyLib;
using Torch2.API.Models.SE1;
using NLog;
using Sandbox;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game.World;
using System;
using System.IO;
using System.Threading.Tasks;
using VRage;
using VRageMath;

namespace Torch2.SE1.Services
{
    /// <summary>Gives the manager clean copies of the running world for its backups.</summary>
    public class WorldCopyService
    {
        private static readonly Logger _logger = LogManager.GetCurrentClassLogger();

        // The game holds this whenever it writes a world's files, so nothing can save while we hold it.
        private static readonly FastResourceLock _savingLock =
            AccessTools.Field(typeof(MySessionSnapshot), "m_savingLock")?.GetValue(null) as FastResourceLock;

        public async Task CopyAsync(WorldCopyRequest request)
        {
            if (_savingLock == null)
                throw new InvalidOperationException("This version of the game saves worlds in a way that backups don't know yet.");

            var folder = await SaveAsync(request.World).ConfigureAwait(false);

            // The lock belongs to a thread, so it is taken and released without anything asynchronous in between.
            await Task.Run(() =>
            {
                _savingLock.AcquireExclusive();
                try
                {
                    SE1WorldCopy.Copy(folder, request.Destination);
                }
                finally
                {
                    _savingLock.ReleaseExclusive();
                }
            }).ConfigureAwait(false);
            _logger.Info($"Saved and copied {request.World} for a backup");
        }

        /// <summary>Shows a message to every player and returns how many there are.</summary>
        public Task<int> AnnounceAsync(string message) => OnGameThread(() =>
        {
            var players = MySession.Static?.Players?.GetOnlinePlayerCount() ?? 0;
            if (players > 0 && MyMultiplayer.Static != null)
            {
                var chat = new ScriptedChatMsg { Author = "Server", Text = message, Font = "Red", Color = Color.Red };
                MyMultiplayerBase.SendScriptedChatMessage(ref chat);
            }

            return players;
        });

        /// <returns>The world's folder.</returns>
        private static async Task<string> SaveAsync(string world)
        {
            var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var folder = await OnGameThread(() =>
            {
                var session = MySession.Static;
                if (session == null || !session.Ready)
                    throw new InvalidOperationException("The world isn't loaded.");
                if (!string.Equals(Path.GetFileName(session.CurrentPath.TrimEnd('\\', '/')), world, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The server is running another world than '{world}'.");
                if (!session.Save(out var snapshot))
                    throw new InvalidOperationException("The game couldn't save the world. The console has the details.");

                snapshot.SaveParallel(null, null, () => saved.TrySetResult(snapshot.SavingSuccess));
                return session.CurrentPath;
            }).ConfigureAwait(false);

            if (!await saved.Task.ConfigureAwait(false))
                throw new InvalidOperationException("The game couldn't write the world to disk. The console has the details.");
            return folder;
        }

        private static Task<T> OnGameThread<T>(Func<T> action)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var game = MySandboxGame.Static ?? throw new InvalidOperationException("The game isn't running.");
            game.Invoke(() =>
            {
                try
                {
                    result.TrySetResult(action());
                }
                catch (Exception ex)
                {
                    result.TrySetException(ex);
                }
            }, "Torch2 backups");
            return result.Task;
        }
    }
}
