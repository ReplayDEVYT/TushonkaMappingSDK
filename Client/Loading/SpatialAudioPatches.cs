using System.IO;
using System.Reflection;
using Il2CppSystem.Threading.Tasks;
using Audio.SpatialSystem;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace mizmii.CustomMapLoader.Loading
{
    // Retail maps ship a configured SpatialAudioSystem (in their sound scene) plus a baked .audiobakedata
    // file. A map built with the SDK's spatial audio has both: its system and rooms in its scenes, its bake
    // in bundles/maps/<id>_audio/ (SpatialAudioDataPathPatch finds it), and the game initialises it as on
    // any map. A map without one gets the blank system the game creates, whose OcclusionSettings and
    // poolsConfig are null and whose Initialize throws, aborting the raid load: Initialize is skipped then,
    // the system stays uninitialised and sounds play without room/portal occlusion.
    //
    // Approach for maps without spatial audio from ManimalIcebreaker's RaidFixPatches
    // (Patch_SpatialAudioInit and Patch_OcclusionWhenUninitialized), used with the author's permission.
    internal class SpatialAudioInitPatch : ModulePatch
    {
        private static SpatialAudioSystem _withoutBake;

        internal static bool HasNoBake(SpatialAudioSystem system) =>
            _withoutBake != null && _withoutBake == system && !system.Initialized &&
            MapRegistry.IsCustomMapActive();

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(SpatialAudioSystem), nameof(SpatialAudioSystem.Initialize),
                new[] { typeof(Il2CppSystem.Threading.CancellationToken), typeof(Il2CppSystem.IProgress<float>) });
        }

        [PatchPrefix]
        private static bool Prefix(SpatialAudioSystem __instance, ref Task __result)
        {
            _withoutBake = null;
            if (!MapRegistry.IsCustomMapActive())
            {
                Plugin.Verbose("SpatialAudioSystem.Initialize: not a custom map, running the original");
                return true;
            }
            var info = __instance._locationInfo;
            var bake = info != null && !string.IsNullOrEmpty(info.relativeBakeDataPath)
                ? MapRegistry.FindAudioFile(Path.GetFileName(info.relativeBakeDataPath)) : null;
            if (bake != null && __instance.OcclusionSettings != null && __instance.poolsConfig != null)
            {
                Plugin.Verbose($"Custom map: spatial audio from {Path.GetFileName(bake)} ({info.roomsCount} rooms, {info.portalsCount} portals)");
                return true;
            }
            _withoutBake = __instance;
            Plugin.LogSource.LogInfo("Custom map has no usable spatial bake. Using audio without baked occlusion.");
            __result = Task.CompletedTask;
            return false;
        }
    }

    // The local-game start coroutine in 5.0.1 calls Sync even when initialization
    // completed without a bake. Its data containers do not exist on that path.
    // Leave the native operation intact for every other instance.
    internal sealed class SpatialAudioSyncPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(SpatialAudioSystem), nameof(SpatialAudioSystem.Sync), System.Type.EmptyTypes);

        [PatchPrefix]
        private static bool Prefix(SpatialAudioSystem __instance) =>
            !SpatialAudioInitPatch.HasNoBake(__instance);
    }

    // The game reads the bake from StreamingAssets/<relativeBakeDataPath>; an SDK map's is in its audio folder
    internal class SpatialAudioDataPathPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Constructor(typeof(SpatialAudioDataLoader), new[] { typeof(string), typeof(UnityEngine.MonoBehaviour) });

        [PatchPostfix]
        private static void Postfix(SpatialAudioDataLoader __instance, string __0)
        {
            if (File.Exists(__instance._fullPath) || !MapRegistry.IsCustomMapActive())
                return;
            var file = MapRegistry.FindAudioFile(Path.GetFileName(__0));
            if (file != null)
                __instance._fullPath = file;
        }
    }

    // IL2CPP inlines the two coroutine factories into StartInternal and ReadFile. Redirect
    // the serialized path before those callers capture it in the coroutine's state.
    internal class MetaAcousticPathPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MetaXRAcousticMap), nameof(MetaXRAcousticMap.StartInternal),
                new[] { typeof(bool) });

        [PatchPrefix]
        private static void Prefix(MetaXRAcousticMap __instance)
        {
            var file = Sidecar(__instance, __instance.relativeFilePath);
            if (file != null)
                __instance.relativeFilePath = Relative(file);
        }

        internal static string Relative(string file) =>
            Path.GetRelativePath(UnityEngine.Application.dataPath, file).Replace(Path.DirectorySeparatorChar, '/');

        internal static string Sidecar(UnityEngine.MonoBehaviour component, string original)
        {
            // ReadFile can run during Awake, before Scene.isLoaded becomes true.
            if (string.IsNullOrEmpty(original) ||
                (!MapRegistry.IsCustomScene(component.gameObject.scene) && !MapRegistry.IsCustomMapActive()))
                return null;
            // Meta XR resolves RelativeFilePath from the game's Data directory.
            // Using StreamingAssets here adds one extra ".." and misses every sidecar.
            var path = Path.Combine(UnityEngine.Application.dataPath, original);
            if (File.Exists(path) && !MapRegistry.IsCustomScene(component.gameObject.scene))
                return null;
            var file = MapRegistry.FindAudioFile(Path.GetFileName(original));
            if (file == null || (File.Exists(path) && !string.Equals(Path.GetFullPath(path),
                    Path.GetFullPath(file), System.StringComparison.OrdinalIgnoreCase)))
                return null;
            return file;
        }
    }

    internal sealed class MetaGeometryPathPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MetaXRAcousticGeometry), nameof(MetaXRAcousticGeometry.ReadFile),
                System.Type.EmptyTypes);

        [PatchPrefix]
        private static bool Prefix(MetaXRAcousticGeometry __instance, ref bool __result)
        {
            var file = MetaAcousticPathPatch.Sidecar(__instance, __instance.relativeFilePath);
            if (file == null)
                return true;
            var relative = MetaAcousticPathPatch.Relative(file);
            __instance.relativeFilePath = relative;
            var cached = __instance._cachedFilePath;
            if (!string.IsNullOrEmpty(cached))
                __instance._cachedFilePath = Path.IsPathRooted(cached) ? file : relative;

            // The Windows native file reader reports 2001 for valid non-ASCII paths.
            // Use the game's own memory loader so it still applies the mesh flags and transform.
            if (System.Array.Exists(file.ToCharArray(), c => c > 127))
            {
                try
                {
                    __result = __instance.LoadGeometryFromBytes(File.ReadAllBytes(file), file);
                    if (__result)
                        return false;
                }
                catch (System.Exception ex)
                {
                    Plugin.LogSource.LogWarning($"Meta acoustics: {Path.GetFileName(file)} memory read failed ({ex.GetType().Name})");
                }
            }
            return true;
        }
    }

    // BetterAudio still routes impacts and gunshots through ProcessSourceOcclusion, which throws on
    // an uninitialised system (and the effect replays the failing sound every frame). Return -1,
    // the game's own "no occlusion" result, until the system is initialised. Real maps initialise,
    // so this never changes their behaviour.
    internal class OcclusionWhenUninitializedPatch : ModulePatch
    {
        private readonly MethodBase _target;

        public OcclusionWhenUninitializedPatch(MethodBase target)
        {
            _target = target;
        }

        protected override MethodBase GetTargetMethod() => _target;

        public static OcclusionWhenUninitializedPatch[] ForAllOverloads()
        {
            var patches = new System.Collections.Generic.List<OcclusionWhenUninitializedPatch>();
            foreach (var method in typeof(SpatialAudioSystem).GetMethods(BindingFlags.Public | BindingFlags.Instance))
                if (method.Name == nameof(SpatialAudioSystem.ProcessSourceOcclusion) && method.ReturnType == typeof(int))
                    patches.Add(new OcclusionWhenUninitializedPatch(method));
            return patches.ToArray();
        }

        [PatchPrefix]
        private static bool Prefix(SpatialAudioSystem __instance, ref int __result)
        {
            if (__instance.Initialized || !MapRegistry.IsCustomMapActive())
                return true;
            __result = -1;
            return false;
        }
    }

    // IL2CPP inlines ProcessInteractiveObjectOcclusion at each call site. Guard the shared
    // CheckOcclusion implementation for interactive objects (breakable windows, doors). For a window
    // the throw comes from PlayHitSound inside WindowBreaker.BreakByHit, after the impact effect but
    // before the glass breaks: only the first shot cracked it, later shots just spawned particles.
    // Skipped until the system is initialised; the sound then plays unoccluded.
    internal class InteractiveOcclusionWhenUninitializedPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(InteractiveObjectOccluder), nameof(InteractiveObjectOccluder.CheckOcclusion),
                new[] { typeof(string), typeof(BetterSource), typeof(UnityEngine.Vector3), typeof(EOcclusionTest) });

        [PatchPrefix]
        private static bool Prefix(InteractiveObjectOccluder __instance, ref bool __result)
        {
            var system = __instance?._audioSystem;
            if ((system != null && system.Initialized) || !MapRegistry.IsCustomMapActive())
                return true;
            __result = false;
            return false;
        }
    }
}
