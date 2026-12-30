using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace mizmii.CustomMapLoader.Loading
{
    // Prepare missing components on SDK cameras before EffectsController caches them.
    // Do not patch graphics setters: several are empty IL2CPP methods sharing one
    // native body with unrelated game code. The render stack owns these settings.
    // Frostbite fix from ManimalIcebreaker's RaidFixPatches, used with permission.
    internal class CameraEffectsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EffectsController), nameof(EffectsController.Awake));
        }

        [PatchPrefix]
        private static void Prefix(EffectsController __instance)
        {
            var camera = __instance.gameObject;
            if (!MapRegistry.IsCustomScene(camera.scene) || camera.GetComponent<Camera>() == null)
                return;

            // FrostbiteEffect.Awake only caches a component reference; Init disables it straight away
            if (camera.GetComponent<FrostbiteEffect>() == null)
            {
                camera.AddComponent<FrostbiteEffect>();
                Plugin.Verbose("Added FrostbiteEffect to the fallback camera");
            }
            GraphicsModsCompat.PrepareCamera(camera);
            WeatherActivation.CopyCameraEffects(camera);
        }
    }
}
