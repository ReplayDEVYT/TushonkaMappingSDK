using System;
using System.Collections.Generic;
using System.Reflection;
using EFT.AssetsManager;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace mizmii.CustomMapLoader.Loading
{
    // Serves custom map bundles straight from the plugin folder.
    //
    // BundlesManager.BundleLoadOperation.Run checks the loaded-bundle dictionary (_bundles) before
    // anything else and only falls back to downloading from StreamingAssets on a miss. Loading our
    // file with AssetBundle.LoadFromFile and inserting it under the requested key makes that first
    // lookup hit, so nothing is written into EscapeFromTarkov_Data and no manifest entry is needed.
    // Scenes are then loaded by name, which works for any loaded bundle.
    //
    // Approach from ManimalIcebreaker's IcebreakerBundleHost (used with the author's permission).
    internal class BundleHostPatch : ModulePatch
    {
        // one AssetBundle per file, shared by every spelling of its key: the preset is requested
        // lowercased, scene bundles are requested as written in the preset
        private static readonly Dictionary<string, AssetBundle> Loaded =
            new Dictionary<string, AssetBundle>(StringComparer.OrdinalIgnoreCase);

        protected override MethodBase GetTargetMethod()
        {
            // In 48982 the native callers inline LoadBundleAsync and call Run directly.
            return AccessTools.DeclaredMethod(typeof(BundlesManager.BundleLoadOperation),
                nameof(BundlesManager.BundleLoadOperation.Run),
                new[] { typeof(BundlesManager), typeof(string), typeof(bool) });
        }

        [PatchPrefix]
        private static void Prefix(BundlesManager __0, string __1)
        {
            string bundleName = __1;
            try
            {
                if (!MapRegistry.TryGetBundleFile(bundleName, out var file))
                    return;
                var bundles = __0._bundles;
                if (bundles.ContainsKey(bundleName))
                    return;

                // a cached bundle the game has since unloaded compares equal to null
                if (!Loaded.TryGetValue(file, out var bundle) || bundle == null)
                {
                    var started = Time.realtimeSinceStartup;
                    bundle = AssetBundle.LoadFromFile(file);
                    if (bundle == null)
                    {
                        Plugin.LogSource.LogError($"Failed to load bundle '{bundleName}' from {file}");
                        return;
                    }
                    Loaded[file] = bundle;
                    if (bundle.isStreamedSceneAssetBundle)
                        MapRegistry.RegisterScenes(bundle);
                    Plugin.Verbose($"Loaded '{bundleName}' from the plugin folder in {(Time.realtimeSinceStartup - started) * 1000f:F0} ms");
                }

                // Run increments the counter on cache hits, including this first request.
                // The constructor starts at one, so reset it before handing over to the game.
                bundles[bundleName] = new BundlesManager.AssetBundleReference(bundle) { Counter = 0 };
            }
            catch (Exception e)
            {
                // fall through to the game's own loader instead of breaking the raid
                Plugin.LogSource.LogError($"Serving '{bundleName}' failed: {e}");
            }
        }
    }
}
