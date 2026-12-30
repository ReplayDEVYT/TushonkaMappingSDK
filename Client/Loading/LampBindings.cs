using System;
using System.Collections.Generic;
using EFT.GameTriggers;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine.SceneManagement;

namespace mizmii.CustomMapLoader.Loading
{
    // The editor keeps references so a duplicated/prefab group can be rewired.
    // Retail HandlerLamp.Start resolves IDs. Ask the game for each group's ID
    // after Awake, when its final scene path is known, and before Start.
    internal static class LampBindings
    {
        public static void Install() => SceneManager.sceneLoaded += OnLoaded;

        private static void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!MapRegistry.IsCustomScene(scene)) return;
            int bound = 0;
            foreach (var root in scene.GetRootGameObjects())
            foreach (var handler in root.GetComponentsInChildren<HandlerLamp>(true))
            {
                try
                {
                    if (BindGroups(handler)) bound++;
                }
                catch (Exception ex)
                {
                    Plugin.LogSource.LogWarning($"Lamp groups for {handler.name} in {scene.name}: {ex.Message}");
                }
            }
            if (bound > 0) Plugin.LogSource.LogInfo($"Bound lamp groups on {bound} trigger handlers in {scene.name}.");
        }

        private static bool BindGroups(HandlerLamp handler)
        {
            if (handler._controlledLampGroupIDs is { Length: > 0 }) return false;
            var groups = handler._controlledLampGroups;
            if (groups == null || groups.Length == 0) return false;

            var ids = new List<ulong>(groups.Length);
            foreach (var group in groups)
            {
                if (group == null) continue;
                var id = group.GetSceneId();
                if (!ids.Contains(id)) ids.Add(id);
            }
            if (ids.Count == 0) return false;

            // Keep the native representation unambiguous. In particular a
            // toggle must not run twice via both an ID and a direct reference.
            handler._controlledLampGroupIDs = new Il2CppStructArray<ulong>(ids.ToArray());
            handler._controlledLampGroups = new Il2CppReferenceArray<ControlledLampGroup>(0);
            return true;
        }
    }
}
