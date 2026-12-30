using Il2CppSystem.Collections.Generic;
using System.Reflection;
using EFT.UI.Matchmaker;
using HarmonyLib;
using JsonType;
using SPTushonka.Reflection.Patching;

namespace mizmii.CustomMapLoader.Menu
{
    // Time selection (the "SELECT TIME PHASE" bar under the map select screen): the game offers it
    // for the locations in LocationSettings.Location.NightTimeAllowedLocations, its fixed list of
    // retail maps minus Labs. Everywhere else the raid starts at the current time (CURR); the second
    // choice (PAST) starts it 12 hours later (BaseLocalGame.InitWeather), on any map.
    //
    //  - NightTimeAllowedLocations decides whether the bar shows (OnLocationSelected) and whether the
    //    choice survives to the raid (TarkovApplication resets it to CURR for other maps)
    //  - SelectionLocationScreenController.UpdateSelectedDateTime resets it the same way, checking
    //    the AvailableMaps list directly
    //
    // Maps whose menu.json has TimeSelection join both.
    internal class TimeSelectionLocationsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.PropertyGetter(typeof(LocationSettings.Location), nameof(LocationSettings.Location.NightTimeAllowedLocations));

        [PatchPostfix]
        private static void Postfix(ref IEnumerable<string> __result)
        {
            if (MenuConfig.TimeSelectionMaps.Count == 0) return;
            // Return a native collection. The caller enumerates the result in IL2CPP.
            var allowed = __result == null ? new List<string>() : new List<string>(__result);
            foreach (string map in MenuConfig.TimeSelectionMaps)
                if (!allowed.Contains(map))
                    allowed.Add(map);
            __result = allowed;
        }
    }

    internal class KeepSelectedTimePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MatchMakerSelectionLocationScreen.SelectionLocationScreenController),
                nameof(MatchMakerSelectionLocationScreen.SelectionLocationScreenController.UpdateSelectedDateTime),
                System.Type.EmptyTypes);

        [PatchPrefix]
        private static bool Prefix(MatchMakerSelectionLocationScreen.SelectionLocationScreenController __instance)
        {
            var settings = __instance.RaidSettings;
            var mapId = settings?.SelectedLocation?.Id;
            if (MenuConfig.HasTimeSelection(mapId)) return false;
            if (!MenuConfig.CurrentTimeOnly(mapId)) return true;
            settings.SelectedDateTime = EDateTime.CURR;
            return false;
        }
    }

    // The 48982 screen can still offer the 12-hour offset when TimeSelection is
    // false. Only touch the two alternate controls while that SDK map is selected.
    internal class SingleTimePanelPatch : ModulePatch
    {
        private static UnityEngine.GameObject _offsetButton, _offsetTime;
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MatchMakerSelectionLocationScreen), "OnLocationSelected",
                new[] { typeof(LocationSettings.Location) });

        [PatchPrefix]
        internal static void Restore()
        {
            if (_offsetButton != null) _offsetButton.SetActive(true);
            if (_offsetTime != null) _offsetTime.SetActive(true);
            _offsetButton = _offsetTime = null;
        }

        [PatchPostfix]
        internal static void Apply(MatchMakerSelectionLocationScreen __instance, LocationSettings.Location __0)
        {
            if (!MenuConfig.CurrentTimeOnly(__0?.Id)) return;
            var panel = __instance._conditions;
            if (panel == null) return;
            if (_offsetButton != null || _offsetTime != null) return;
            __instance._selectedDateTime = EDateTime.CURR;
            if (__instance._raidSettings != null) __instance._raidSettings.SelectedDateTime = EDateTime.CURR;
            panel._selectedDateTime = EDateTime.CURR;
            if (panel._amTimeToggle != null) panel._amTimeToggle.SetIsOnWithoutNotify(true);
            if (panel._pmTimeToggle != null)
            {
                panel._pmTimeToggle.SetIsOnWithoutNotify(false);
                _offsetButton = Hide(panel._pmTimeToggle.gameObject);
            }
            if (panel._nextPhaseTime != null) _offsetTime = Hide(panel._nextPhaseTime.gameObject);
        }

        private static UnityEngine.GameObject Hide(UnityEngine.GameObject control)
        {
            if (!control.activeSelf) return null;
            control.SetActive(false);
            return control;
        }
    }
}
