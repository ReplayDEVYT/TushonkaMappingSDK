using System;
using EFT.Interactive;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace mizmii.CustomMapLoader.Loading
{
    // A switch animates by its own CustomProgressCurve (doors use the game's EFTHardSettings.DoorCurve),
    // and InteractionState.InitSmoothOpen reads its keys unchecked. Switches the SDK made before it set
    // that curve have an empty one: interacting threw IndexOutOfRangeException before the switch changed
    // state, so it made no sound and never reached its door or lamps. An empty curve now falls back to
    // the door curve; rebuilt maps carry their own.
    internal static class SwitchCurveFix
    {
        // The native getter shares code with bot and UI accessors. Repair the serialized
        // input once on SDK scenes without intercepting any shared native method.
        public static void Install() => SceneManager.sceneLoaded += Repair;
        private static void Repair(Scene scene, LoadSceneMode mode)
        {
            if (!MapRegistry.IsCustomScene(scene)) return;
            try
            {
                var roots = scene.GetRootGameObjects();
                foreach (var root in roots)
                    foreach (var item in root.GetComponentsInChildren<Switch>(true))
                    {
                        var curve = item.CustomProgressCurve;
                        if (curve == null || curve.length == 0)
                            item.CustomProgressCurve = EFTHardSettings.Instance.DoorCurve;
                    }
                RestoreHandleCurves(roots);
            }
            catch (Exception ex) { Plugin.LogSource.LogWarning($"Switch curves on {scene.name}: {ex.Message}"); }
        }

        // Some earlier SDK scenes have empty animated pivots alongside intact
        // ones. Reuse the map's own timing only for matching, childless pivots.
        // Never rotate a rendered handle or invent a curve when none was authored.
        private static void RestoreHandleCurves(System.Collections.Generic.IEnumerable<GameObject> roots)
        {
            var pivots = new System.Collections.Generic.List<DoorHandle>();
            foreach (var root in roots)
                foreach (var handle in root.GetComponentsInChildren<DoorHandle>(true))
                    if (!handle.pos && handle.transform.childCount == 0 && handle.GetComponent<Renderer>() == null)
                        pivots.Add(handle);

            var authored = pivots.FindAll(h => h.OpenAnimation != null && h.OpenAnimation.length > 1 &&
                h.LockedAnimation != null && h.LockedAnimation.length > 1 &&
                Quaternion.Dot(h.DefaultRotation, h.DefaultRotation) > .99f &&
                Quaternion.Dot(h.OpenRotation, h.OpenRotation) > .99f);
            int repaired = 0;
            foreach (var item in pivots)
            {
                if ((item.OpenAnimation != null && item.OpenAnimation.length != 0) ||
                    (item.LockedAnimation != null && item.LockedAnimation.length != 0) ||
                    Quaternion.Dot(item.OpenRotation, item.OpenRotation) != 0f)
                    continue;
                var reference = authored.Find(h => h.name == item.name &&
                    Quaternion.Angle(h.DefaultRotation, item.transform.localRotation) < .1f);
                if (reference == null) continue;
                item.DefaultRotation = reference.DefaultRotation;
                item.OpenRotation = reference.OpenRotation;
                item.OpenAnimation = reference.OpenAnimation;
                item.LockedAnimation = reference.LockedAnimation;
                repaired++;
            }
            if (repaired > 0) Plugin.LogSource.LogInfo($"Restored {repaired} empty door handle curves from this scene.");
        }
    }
}
