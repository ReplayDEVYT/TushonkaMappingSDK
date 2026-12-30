using System.Collections.Generic;
using System.Reflection;
using EFT.Weather;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace mizmii.CustomMapLoader.Loading
{
    // The mono renderer still uses TOD_Scattering for regular fog. The render
    // stack renderer controls its own IScattering and has no TOD density field.
    internal class WeatherFogDensityPatch : ModulePatch
    {
        private static readonly Dictionary<EntityId, float> BaseDensity = new();

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(WeatherControllerMono), nameof(WeatherControllerMono.ControlScattering));

        [PatchPostfix]
        private static void Postfix(WeatherControllerMono __instance, float __0)
        {
            if (!MapRegistry.IsCustomScene(__instance.gameObject.scene) || WindowsManager.InstanceIsActive())
                return;
            var scattering = __instance._scatteringFog;
            if (scattering == null)
                return;
            var id = scattering.GetEntityId();
            if (!BaseDensity.TryGetValue(id, out var baseDensity))
                BaseDensity[id] = baseDensity = scattering.GlobalDensity;
            scattering.GlobalDensity = Mathf.Max(baseDensity, __0);
        }
    }
}
