using HarmonyLib;
using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace InstanceUtils.Services
{
    /// <summary>Applies the changes this program makes to the game's own code.</summary>
    public class PatchService : ServiceBase
    {
        private static readonly Logger _logger = LogManager.GetCurrentClassLogger();

        public Harmony Harmony { get; set; }

        public PatchService()
        {
            Harmony = new Harmony("Torch2");
        }

        public override Task<bool> Init()
        {
            PatchAll(Harmony, Assembly.GetExecutingAssembly().GetTypes());
            return base.Init();
        }

        /// <summary>
        /// Applies every patch in the types. One that fails, usually because a game update changed what it patches, is
        /// logged as an error and doesn't stop the others.
        /// </summary>
        /// <returns>How many patches failed.</returns>
        public static int PatchAll(Harmony harmony, IEnumerable<Type> types)
        {
            var failed = 0;
            foreach (var type in types.Where(t => t.IsDefined(typeof(HarmonyPatch), true)))
            {
                foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    foreach (HarmonyPatch patch in method.GetCustomAttributes(typeof(HarmonyPatch), true))
                    {
                        try
                        {
                            Patch(harmony, method, patch.info);
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            _logger.Error(ex, $"The patch {type.Name}.{method.Name} doesn't work with this version of the game: {ex.Message}");
                        }
                    }
                }
            }

            return failed;
        }

        private static void Patch(Harmony harmony, MethodInfo method, HarmonyMethod info)
        {
            if (info.declaringType == null || info.methodName == null)
                throw new InvalidOperationException("It doesn't say which method it patches.");

            var target = AccessTools.Method(info.declaringType, info.methodName, info.argumentTypes)
                ?? throw new MissingMethodException(info.declaringType.FullName, info.methodName);

            var patch = new HarmonyMethod(method);
            var isPostfix = method.IsDefined(typeof(HarmonyPostfix), false);
            var isTranspiler = method.IsDefined(typeof(HarmonyTranspiler), false);
            harmony.Patch(
                target,
                prefix: isPostfix || isTranspiler ? null : patch,
                postfix: isPostfix ? patch : null,
                transpiler: isTranspiler ? patch : null);
        }
    }
}
