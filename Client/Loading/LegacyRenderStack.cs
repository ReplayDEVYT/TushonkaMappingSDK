using System;
using System.Reflection;
using HarmonyLib;
using RenderStackStructure.Core;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace mizmii.CustomMapLoader.Loading
{
    // Unity 2022 SDK scenes predate the native RenderStack and LevelSettings.Common.
    // Both supported setups come from the installed game. Unmarked scenes
    // without LevelSettings.Common keep the legacy outdoor fallback.
    internal static class LegacyRenderStack
    {
        // Only built-in script scenes can supply the native RenderStack. A map
        // selects one of these two roots, never an arbitrary path or build index.
        private const string DynamicPath = "Assets/Content/Locations/Sandbox/Sandbox_Scripts.unity";
        private const string FactoryDayPath = "Assets/Content/Locations/Factory_Rework/Factory_Rework_Day_Scripts.unity";
        private const string DynamicRoot = "SDK_RenderStack_DynamicSky";
        private const string FactoryDayRoot = "SDK_RenderStack_FactoryDay";
        private static string _supportPath;
        private static LevelSettings _owner;
        private static Scene _support;
        private static bool _pending;
        private static bool _active;

        internal static void Install()
        {
            SceneManager.sceneLoaded += OnLoaded;
            SceneManager.sceneUnloaded += OnUnloaded;
        }

        private static string ProfilePath(GameObject root) => root.activeSelf
            ? root.name == FactoryDayRoot ? FactoryDayPath : root.name == DynamicRoot ? DynamicPath : null
            : null;

        internal static bool HasProfile(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
                if (ProfilePath(root) != null)
                    return true;
            return false;
        }

        internal static bool Prepare(Scene scene)
        {
            LevelSettings level = null;
            string requested = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<RenderStackController>(true) != null)
                    return false;
                var profile = ProfilePath(root);
                if (profile != null)
                {
                    if (requested != null)
                    {
                        Plugin.LogSource.LogError($"Multiple RenderStack markers in '{scene.name}'. Keep one profile in the SDK.");
                        return true;
                    }
                    requested = profile;
                }
                if (level == null)
                    level = root.GetComponentInChildren<LevelSettings>(true);
            }
            if (level == null || (level.Common != null && requested == null) || _pending || _active)
                return false;
            var path = requested ?? DynamicPath;
            if (SceneManager.GetSceneByPath(path).IsValid())
                return false;
            _supportPath = path;
            _owner = level;
            _pending = true;
            try
            {
                if (SceneManager.LoadSceneAsync(path, LoadSceneMode.Additive) != null)
                {
                    Plugin.LogSource.LogInfo($"Requested native RenderStack for '{scene.name}' from {path}.");
                    return true;
                }
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogError($"Could not request the native graphics setup: {ex.Message}");
            }
            _owner = null;
            _pending = false;
            _supportPath = null;
            return false;
        }

        internal static bool Owns(Scene scene) =>
            (_pending || _active) && string.Equals(scene.path, _supportPath, StringComparison.OrdinalIgnoreCase);

        internal static void Bind(LevelSettings source)
        {
            if (_owner == null || source == null)
                return;
            _owner.Common ??= source.Common;
            _owner.HysteresisFilter ??= source.HysteresisFilter;
            _owner._volumeRenderConfig ??= source._volumeRenderConfig;
            _owner.StaticSkyAtmosphere ??= source.StaticSkyAtmosphere;
            _owner.StaticSkyDomeMaterial ??= source.StaticSkyDomeMaterial;
            if (_supportPath == FactoryDayPath && _owner.skybox == null && source.skybox != null)
            {
                _owner.skybox = source.skybox;
                if (SceneManager.GetActiveScene() == _owner.gameObject.scene)
                    RenderSettings.skybox = source.skybox;
            }
        }

        internal static void PrepareStack(RenderStackController setup)
        {
            if (_owner == null || !Owns(setup.gameObject.scene))
                return;
            var source = setup._levelSettings;
            if (source == null)
                return;
            Bind(source);
            setup._levelSettings = _owner;
            // This runs during graphics initialization. Only keep the two
            // graphics roots, with no imported world colliders.
            FilterRoots(setup.gameObject.scene);
        }

        private static void FilterRoots(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponent<LevelSettings>() == null && root.GetComponent<RenderStackController>() == null)
                {
                    if (root.activeSelf)
                        root.SetActive(false);
                    continue;
                }
                foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
            }
        }

        private static void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!_pending || !Owns(scene))
                return;
            _pending = false;
            _active = true;
            _support = scene;
            if (_owner == null || !_owner.gameObject.scene.isLoaded)
            {
                Release();
                return;
            }
            FilterRoots(scene);
            // Keep the controller, weather and late update on the map lifetime.
            // An additive unload from sceneUnloaded alone is a frame too late:
            // shadows can still read the player camera after its destruction.
            var target = _owner.gameObject.scene;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponent<RenderStackController>() == null)
                    continue;
                SceneManager.MoveGameObjectToScene(root, target);
                // Passage owns its clock, atmosphere and solar lighting in Passage.Runtime.
                if (_supportPath == FactoryDayPath)
                {
                    // The native static sky owns its direction. Do not feed it
                    // the outdoor PBR clock or activate the legacy TOD rig.
                    var sky = root.GetComponent<Sky_Rs>();
                    if (sky != null && sky.LightObject != null && SceneManager.GetActiveScene() == target)
                        RenderSettings.sun = sky.LightObject;
                }
                else if (!target.name.Equals("passazh", StringComparison.OrdinalIgnoreCase) &&
                    !target.name.Equals("passage", StringComparison.OrdinalIgnoreCase))
                    LegacySkyClock.Bind(root, target);
                Plugin.Verbose($"Bound native graphics lifetime to '{target.name}'.");
            }
            var graphics = _owner.Common;
            var stack = RenderStackInstance.IsInitialized ? RenderStackInstance.Instance : null;
            Plugin.LogSource.LogInfo($"Native graphics: camera={graphics?.CameraPrefab?.name}, optic={graphics?.OpticCameraPrefab?.name}, profile={stack?.Profile?.name}, renderers={stack?.Renderers?.Count}, skybox={_owner.skybox?.name}, dome={_owner.StaticSkyDomeMaterial?.name}.");
        }

        private static void OnUnloaded(Scene scene)
        {
            if (_active && scene.Equals(_support))
            {
                _active = false;
                _support = default;
                _supportPath = null;
                _owner = null;
            }
            else if ((_pending || _active) && (_owner == null || !_owner.gameObject.scene.isLoaded))
                Release();
        }

        private static void Release()
        {
            _owner = null;
            if (_active && _support.IsValid() && _support.isLoaded)
                SceneManager.UnloadSceneAsync(_support);
        }
    }

    internal sealed class SupportRenderStackPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(RenderStackController), nameof(RenderStackController.Initialize));

        [PatchPrefix]
        private static void Prefix(RenderStackController __instance) =>
            LegacyRenderStack.PrepareStack(__instance);
    }

    // Only the SDK level may own Singleton<LevelSettings>. The additive helper
    // supplies references. It must not publish or release a second singleton.
    internal sealed class SupportSettingsAwakePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(LevelSettings), nameof(LevelSettings.Awake));

        [PatchPrefix]
        private static bool Prefix(LevelSettings __instance)
        {
            if (!LegacyRenderStack.Owns(__instance.gameObject.scene))
                return true;
            __instance.enabled = false;
            LegacyRenderStack.Bind(__instance);
            return false;
        }
    }

    internal sealed class SupportSettingsDestroyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(LevelSettings), nameof(LevelSettings.OnDestroy));

        [PatchPrefix]
        private static bool Prefix(LevelSettings __instance) =>
            !LegacyRenderStack.Owns(__instance.gameObject.scene);
    }
}
