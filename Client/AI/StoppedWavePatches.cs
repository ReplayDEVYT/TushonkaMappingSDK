using System.Reflection;
using EFT;
using HarmonyLib;
using mizmii.CustomMapLoader.Loading;
using SPTushonka.Reflection.Patching;

namespace mizmii.CustomMapLoader.AI
{
    // ActivateBotsByWave awaits profile creation. A disconnect can finish Stop()
    // before that await resumes. Both branches would then use the disposed
    // spawn system or put a new retry on a cancelled service.
    internal static class WaveLifetime
    {
        internal static bool CanSubmit(BotSpawner spawner)
        {
            if (!spawner._gameEnd || spawner._spawnSystem != null)
                return true;

            // The active world may already belong to a different raid. Check
            // the owner of this particular callback, never the active scene.
            var id = spawner.BotGame?.Location?.Id;
            return string.IsNullOrEmpty(id) || !MapRegistry.MapIds.Contains(id);
        }
    }

    internal sealed class StoppedZoneWavePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotSpawner), nameof(BotSpawner.TryToSpawnInZoneAndDelay));

        [PatchPrefix]
        private static bool Prefix(BotSpawner __instance) => WaveLifetime.CanSubmit(__instance);
    }

    internal sealed class StoppedFreeWavePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotSpawner), nameof(BotSpawner.TrySpawnFreeAndDelay));

        [PatchPrefix]
        private static bool Prefix(BotSpawner __instance) => WaveLifetime.CanSubmit(__instance);
    }
}
