using System;
using System.Collections;
using System.Reflection;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Comfort.Common;
using Diz.Resources;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using Effects = Il2CppSystems.Effects.Effects;
using LoadToken = Diz.DependencyManager.DependencyGraph<Diz.Resources.IEasyBundle>.Token;
using NativeEnumerator = Il2CppSystem.Collections.IEnumerator;

namespace mizmii.CustomMapLoader.Loading
{
    // Older SDK scenes lack the Effects component reference instantiated by
    // LevelSettings.Start. Use the game's standard prefab, never the event variant.
    internal sealed class LevelEffectsPatch : ModulePatch
    {
        private const string BundleKey = "assets/systems/effects/particlesystems/effects.bundle";

        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(LevelSettings), nameof(LevelSettings.Start));

        [PatchPostfix]
        private static void Postfix(LevelSettings __instance, ref NativeEnumerator __result)
        {
            if (__result == null || !MapRegistry.IsCustomScene(__instance.gameObject.scene) ||
                __instance.DisableEffects || __instance.EffectContainerPrefab != null)
                return;

            try
            {
                foreach (var effect in Resources.FindObjectsOfTypeAll<Effects>())
                    if (AssignPrefab(__instance, effect))
                        return;

                var graph = Singleton<IEasyAssets>.Instance?.System;
                if (graph == null || !graph.Nodes.ContainsKey(BundleKey))
                {
                    Plugin.LogSource.LogError($"LevelSettings: missing effects dependency '{BundleKey}'.");
                    return;
                }
                // Retain through the game's dependency graph, including particle
                // shaders and audio. Release the token when this scene unloads.
                var lease = Plugin.Attach<LevelEffectsLease>(__instance.gameObject);
                lease.Token = graph.Retain(BundleKey, null);
                __result = AwaitPrefab(__instance, lease.Token, __result).WrapToIl2Cpp();
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"LevelSettings: could not request the standard effects prefab: {ex}");
            }
        }

        private static IEnumerator AwaitPrefab(LevelSettings settings, LoadToken token, NativeEnumerator original)
        {
            var job = token.LoadingJob;
            float deadline = Time.realtimeSinceStartup + 30f;
            while (settings != null && !job.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (settings == null)
                yield break;

            try
            {
                if (job.IsCompletedSuccessfully && settings.EffectContainerPrefab == null)
                {
                    var assets = Singleton<IEasyAssets>.Instance.System.GetNode(BundleKey).Data.Assets;
                    foreach (var asset in assets)
                    {
                        var prefab = asset?.TryCast<GameObject>();
                        if (prefab != null && prefab.name == "Effects" && AssignPrefab(settings, prefab.GetComponent<Effects>()))
                            break;
                    }
                }
                if (settings.EffectContainerPrefab == null)
                    Plugin.LogSource.LogError($"LevelSettings: '{BundleKey}' did not supply Effects.prefab ({job.Status}). {job.Exception}");
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"LevelSettings: could not bind the standard effects prefab: {ex}");
            }

            // Keep the original coroutine, including its yields and errors.
            while (original.MoveNext())
                yield return original.Current;
        }

        private static bool AssignPrefab(LevelSettings settings, Effects effect)
        {
            if (effect == null || effect.gameObject.scene.IsValid() || effect.gameObject.name != "Effects")
                return false;
            settings.EffectContainerPrefab = effect;
            Plugin.LogSource.LogInfo($"LevelSettings: bound Effects.prefab for {settings.gameObject.scene.name}.");
            return true;
        }
    }

    internal sealed class LevelEffectsLease : MonoBehaviour
    {
        public LevelEffectsLease(IntPtr ptr) : base(ptr) { }
        internal LoadToken Token;

        private void OnDestroy()
        {
            if (Token != null && Token.Active)
                Token.Release();
            Token = null;
        }
    }
}
