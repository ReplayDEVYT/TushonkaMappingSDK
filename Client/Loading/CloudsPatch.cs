using System.Collections.Generic;
using System.Reflection;
using EFT.Weather;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace mizmii.CustomMapLoader.Loading
{
    // Both renderers use a native ICloudController. Disabled scene controllers have
    // no ambient buffer. Skip only their update so wind, rain and fog can still run.
    internal class CloudsNotRunningPatch : ModulePatch
    {
        private static readonly HashSet<EntityId> Reported = new();

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(WeatherControllerMono), nameof(WeatherControllerMono.ControlClouds));

        [PatchPrefix]
        private static bool Prefix(WeatherControllerMono __instance) =>
            !MapRegistry.IsCustomScene(__instance.gameObject.scene) || IsReady(__instance, __instance.CloudController);

        internal static bool IsReady(MonoBehaviour owner, ICloudController native)
        {
            var clouds = (native as Il2CppObjectBase)?.TryCast<CloudController>();
            // The game's EmptyCloudController is a valid no-op implementation.
            if (native != null && clouds is null)
                return true;

            string problem =
                clouds == null ? "the WeatherController has no CloudController" :
                !clouds.isActiveAndEnabled ? $"the CloudController on '{clouds.name}' is {(clouds.enabled ? "on an inactive object" : "disabled")}" :
                !clouds.IsInitialized ? "the CloudController isn't initialised" :
                clouds.Settings == null ? "the CloudController has no cloud layer" :
                null;
            if (problem == null)
                return true;
            if (Reported.Add(owner.GetEntityId()))
                Plugin.LogSource.LogWarning($"Clouds skipped: {problem}. The rest of the weather still runs. Rebuild the full weather system in the SDK " +
                    "(Tarkov SDK > Generation > Time > Time of Day / Weather...) if the map should have clouds.");
            return false;
        }
    }

    internal class CloudsRsNotRunningPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(WeatherControllerRs), nameof(WeatherControllerRs.ControlClouds));

        [PatchPrefix]
        private static bool Prefix(WeatherControllerRs __instance) =>
            !MapRegistry.IsCustomScene(__instance.gameObject.scene) || CloudsNotRunningPatch.IsReady(__instance, __instance.CloudController);
    }
}
