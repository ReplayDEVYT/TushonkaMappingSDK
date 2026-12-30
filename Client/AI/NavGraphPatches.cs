using System;
using System.Reflection;
using HarmonyLib;
using mizmii.CustomMapLoader.Loading;
using SPTushonka.Reflection.Patching;

namespace mizmii.CustomMapLoader.AI
{
    // BotsController.Init runs AICoversData.CreateOrFind -> RestoreData -> CachePoints. Retail maps
    // ship baked cover/voxel/patrol data that RestoreData wires up. SDK maps ship none, so on a
    // custom map with empty data we build it from the navmesh instead and skip the original.
    internal class RestoreCoversPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(AICoversData), nameof(AICoversData.RestoreData));
        }

        [PatchPrefix]
        private static bool Prefix(AICoversData __instance, ref bool __result)
        {
            if (!MapRegistry.IsCustomMapActive())
                return true;
            Plugin.LogSource.LogInfo($"AI RestoreData entered for {__instance.name}: {__instance.Points?.Count ?? 0} covers, " +
                                     $"{__instance.AICorePointsHolder?.CorePoints?.Count ?? 0} cores before restore.");
            BotZoneInitPatch.RestoreAll();
            NavGraphBuilder.EnsureDoorsHolder();
            if (!Plugin.GenerateAiData.Value)
                return true;
            // a map that does ship baked data is restored by the game as usual
            if (__instance.Points != null && __instance.Points.Count > 0)
                return true;

            try
            {
                __result = NavGraphBuilder.Build(__instance);
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"AI data generation failed, bots may not move: {e}");
                __result = false;
            }
            return false;
        }
    }

    // The SPT 5 IL2CPP player inlines AICoversData.CachePoints at its call sites.
    // Intercept the actual warm-up call and leave stock maps' exceptions untouched.
    internal class CachePointsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(AICoversDataCache), nameof(AICoversDataCache.PreCache), new[] { typeof(int) });
        }

        [PatchFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception == null || !MapRegistry.IsCustomMapActive())
                return __exception;
            Plugin.LogSource.LogWarning($"AICoversDataCache.PreCache failed on a custom map, continuing with a cold cache: {__exception.Message}");
            return null;
        }
    }
}
