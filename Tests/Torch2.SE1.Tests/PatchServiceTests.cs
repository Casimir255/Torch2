using HarmonyLib;
using Torch2.Utils.Services;
using NLog;
using NLog.Config;
using NLog.Targets;
using Xunit;

namespace Torch2.SE1.Tests;

public class PatchServiceTests
{
    [Fact]
    public void FailedPatch_IsLoggedAndTheOthersStillWork()
    {
        var log = new MemoryTarget { Layout = "${level} ${message}" };
        var before = LogManager.Configuration;
        var config = new LoggingConfiguration();
        config.AddRuleForAllLevels(log);
        LogManager.Configuration = config;
        try
        {
            Assert.Equal(1, PatchService.PatchAll(new Harmony("test"), [typeof(Patches)]));
        }
        finally
        {
            LogManager.Configuration = before;
        }

        Assert.Equal("patched", Target.Name());
        var line = Assert.Single(log.Logs, l => l.StartsWith("Error The patch"));
        Assert.Contains("Patches.Missing", line);
    }

    private static class Target
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static string Name() => "original";
    }

    [HarmonyPatch]
    private static class Patches
    {
        [HarmonyPrefix]
        [HarmonyPatch(typeof(Target), "Gone")]
        private static bool Missing() => false;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(Target), nameof(Target.Name))]
        private static void Works(ref string __result) => __result = "patched";
    }
}
