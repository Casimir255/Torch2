using HarmonyLib;
using Torch2.API.Links;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using NLog;
using ParallelTasks;
using Sandbox.Engine.Networking;
using Sandbox.Engine.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using VRage;
using VRage.GameServices;

namespace Torch2.SE1.Patches
{
    /// <summary>
    /// Loads Steam mods from the manager, which downloads each one once for all its servers. Whatever the manager can't
    /// give, and everything on a server without a manager, is still downloaded by the game itself.
    /// </summary>
    public static class SharedModsPatch
    {
        private const string Steam = "Steam";

        private static readonly Logger _logger = LogManager.GetCurrentClassLogger();
        private static readonly Dictionary<ulong, string> _paths = new Dictionary<ulong, string>();

        // The game only lets its own workshop classes set this.
        private static readonly Action<MyWorkshopItem, string> _setFolder = CreateFolderSetter();

        /// <summary>Null on a server that no manager started.</summary>
        public static LinkClient Manager { get; set; }

        /// <summary>
        /// Must run after the game's folders are set. Patching this class starts it, and it reads those folders then.
        /// </summary>
        public static void Apply(Harmony harmony)
        {
            if (Manager == null)
                return;

            var download = AccessTools.Method(typeof(MyWorkshop), nameof(MyWorkshop.DownloadModsBlockingUGC));
            var update = AccessTools.Method(typeof(MyWorkshop), "UpdateMod", new[] { typeof(MyWorkshopItem) });
            if (download == null || update == null || _setFolder == null)
            {
                _logger.Warn("This version of the game loads mods in a way that Torch2 doesn't know yet, so this server downloads its own copies.");
                return;
            }

            harmony.Patch(update, new HarmonyMethod(typeof(SharedModsPatch), nameof(UpdateMod_Prefix)));
            harmony.Patch(download, new HarmonyMethod(typeof(SharedModsPatch), nameof(DownloadModsBlockingUGC_Prefix)));
        }

        private static void DownloadModsBlockingUGC_Prefix(List<MyWorkshopItem> mods, MyWorkshop.CancelToken cancelToken)
        {
            lock (_paths)
                _paths.Clear();
            var wanted = mods.Where(IsFromSteam)
                .Select(mod => new ModVersion { Id = mod.Id, Updated = mod.TimeUpdated.ToUnixTimestamp() }).ToList();
            if (wanted.Count == 0)
                return;

            try
            {
                using (var cancel = new CancellationTokenSource())
                {
                    var request = Manager.RequestAsync(SE1Requests.GetMods, wanted, cancel.Token);
                    while (!((IAsyncResult)request).AsyncWaitHandle.WaitOne(50))
                    {
                        if (cancelToken != null && cancelToken.Cancel)
                            cancel.Cancel();

                        // The game does this too while it waits for a download, to stay connected to Steam.
                        if (MyFakes.FORCE_NO_WORKER)
                            MyGameService.Update();
                    }

                    var files = request.GetAwaiter().GetResult().Deserialize<List<ModFiles>>(MachineProtocol.JsonOptions);
                    lock (_paths)
                    {
                        foreach (var mod in files.Where(f => Directory.Exists(f.Path) || File.Exists(f.Path)))
                            _paths[mod.Id] = mod.Path;
                        _logger.Info($"Loading {_paths.Count} of {wanted.Count} Steam mods from the manager's shared copy");
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.Warn($"The manager couldn't give the mods, so the game downloads them itself. {ex.Message}");
            }
        }

        private static bool UpdateMod_Prefix(MyWorkshopItem mod, ref MyGameServiceCallResult __result)
        {
            string path;
            lock (_paths)
            {
                if (!IsFromSteam(mod) || !_paths.TryGetValue(mod.Id, out path))
                    return true;
            }

            _setFolder(mod, path);
            __result = MyGameServiceCallResult.OK;
            return false;
        }

        private static bool IsFromSteam(MyWorkshopItem mod) => mod.ServiceName == Steam;

        private static Action<MyWorkshopItem, string> CreateFolderSetter()
        {
            var setter = AccessTools.PropertySetter(typeof(MyWorkshopItem), nameof(MyWorkshopItem.Folder));
            return setter == null ? null : (Action<MyWorkshopItem, string>)Delegate.CreateDelegate(typeof(Action<MyWorkshopItem, string>), setter);
        }
    }
}
