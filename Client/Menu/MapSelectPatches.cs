using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.UI;
using EFT.UI.Matchmaker;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using JsonType;
using SPTushonka.Reflection.Patching;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace mizmii.CustomMapLoader.Menu
{
    // Map packs as pages of the map select screen (MatchMakerSelectionLocationScreen).
    //
    // Page 0 is Tarkov's: the retail locations and every custom map without a pack. Each installed
    // pack adds a page with its own background in place of the Tarkov map picture (Map/Image, the
    // parent of the location buttons and paths, which are anchored in its 0..1 space, so IconX/IconY
    // place a map's button on its pack's picture just as on Tarkov's). The game's own Map button,
    // cloned into the bottom button row on each side, turns the pages; the page's name is a third
    // line under the screen's caption.
    //
    //  - ShowInternal (the screen's build) shows only the current page's locations (DisplayLocation)
    //    and only the paths between them; the page opens on the selected location's page
    //  - turning the page re-runs the screen's Show, which disposes and rebuilds its buttons
    //  - the marathon event mode has its own locations and keeps Tarkov's page
    internal static class MapPages
    {
        public static int Current;
        public static bool Active;
        public static bool Turning;

        public static bool OnPage(LocationSettings.Location location) =>
            location != null && MenuConfig.PageOf(location.Id) == Current;
    }

    internal class MapSelectShowPatch : ModulePatch
    {
        private static MapPager _pager;

        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MatchMakerSelectionLocationScreen),
                nameof(MatchMakerSelectionLocationScreen.ShowInternal), new[] { typeof(RaidSettings) });

        [PatchPrefix]
        private static void Prefix(MatchMakerSelectionLocationScreen __instance, RaidSettings __0,
            out Il2CppReferenceArray<LocationSettings.LocationPath> __state)
        {
            var raidSettings = __0;
            __state = null;
            try
            {
                // In 48982 the initial OnLocationSelected call is inlined here.
                SingleTimePanelPatch.Restore();
                bool eventMode = (raidSettings.transitionType & ELocationTransition.Event) != 0;
                MapPages.Active = !eventMode && MenuConfig.PageCount > 1;
                if (MapPages.Active && (__instance._pocketMapButton == null || __instance._subCaption == null))
                {
                    // A UI replacement without our button template must still expose every map.
                    MapPages.Active = false;
                    Plugin.LogSource.LogWarning("Map pages: missing navigation controls, showing all locations on the same page");
                }
                if (!MapPages.Active)
                {
                    MapPages.Current = 0;
                    return;
                }
                if (!MapPages.Turning && raidSettings.SelectedLocation != null)
                    MapPages.Current = MenuConfig.PageOf(raidSettings.SelectedLocation.Id);
                MapPages.Current = Mathf.Clamp(MapPages.Current, 0, MenuConfig.PageCount - 1);

                // paths join locations by _Id; keep the ones with both ends on this page
                var settings = __instance._session?.LocationSettings;
                if (settings?.paths == null)
                    return;
                __state = settings.paths;
                settings.paths = __state.Where(p => p != null && p.Source != null && p.Destination != null &&
                    settings.locations.TryGetValue(p.Source, out var source) && MapPages.OnPage(source) &&
                    settings.locations.TryGetValue(p.Destination, out var destination) && MapPages.OnPage(destination)).ToArray();
            }
            catch (Exception e)
            {
                MapPages.Active = false;
                Plugin.LogSource.LogError($"Map pages failed: {e}");
            }
        }

        [PatchPostfix]
        private static void ApplyInitialTime(MatchMakerSelectionLocationScreen __instance) =>
            SingleTimePanelPatch.Apply(__instance, __instance.SelectedLocation);

        // a finalizer runs even when the screen's build throws, so the full path list always comes back
        [PatchFinalizer]
        private static void Finalizer(MatchMakerSelectionLocationScreen __instance,
            Il2CppReferenceArray<LocationSettings.LocationPath> __state)
        {
            if (__state != null)
            {
                var settings = __instance._session?.LocationSettings;
                if (settings != null)
                    settings.paths = __state;
            }
            try
            {
                // The pager has no Unity lifecycle methods. Keep it in managed
                // memory instead of injecting another native MonoBehaviour.
                if (_pager != null && !_pager.Owns(__instance))
                    _pager = null;
                if (MapPages.Active)
                    _pager ??= new MapPager();
                _pager?.Refresh(__instance);
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"Map pages failed: {e}");
            }
        }
    }

    internal class DisplayLocationPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MatchMakerSelectionLocationScreen),
                nameof(MatchMakerSelectionLocationScreen.DisplayLocation), new[] { typeof(LocationSettings.Location) });

        [PatchPostfix]
        private static void Postfix(LocationSettings.Location __0, ref bool __result)
        {
            if (__result && MapPages.Active)
                __result = MapPages.OnPage(__0);
        }
    }

    // A custom map's location icon (menu.json Icon, else its pack's) in place of the white dot the
    // game shows on an available location's button (LocationButton._availableIcon). The dot's sprite is
    // 49 x 49 with the dot itself in the middle 31 px (the rest is transparent glow), so a picture on that
    // Image would fill all 49 px and stretch to square; the icon gets its own child Image instead, fitted
    // into the dot's visible size with its aspect kept, and the dot is hidden while it shows.
    internal class LocationIconPatch : ModulePatch
    {
        private const string IconName = "CustomMapLoader Icon";
        private const float IconSize = 31f;
        // the icon each button last asked for, so a late picture never lands on a reused button
        private static readonly Dictionary<Image, string> Wanted = new Dictionary<Image, string>();

        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(LocationButton), nameof(LocationButton.Show));

        [PatchPostfix]
        private static void Postfix(LocationButton __instance, LocationSettings.Location __0)
        {
            var dot = __instance._availableIcon != null ? __instance._availableIcon.GetComponent<Image>() : null;
            if (dot == null)
                return;
            var icon = MenuConfig.IconOf(__0?.Id);
            Wanted.Remove(dot);
            if (icon == null && dot.transform.Find(IconName) == null)
                return;
            Show(dot, null);
            if (icon == null)
                return;
            Wanted[dot] = icon;
            MenuConfig.GetSprite(icon, sprite =>
            {
                if (!Wanted.TryGetValue(dot, out var wanted) || wanted != icon)
                    return;
                Wanted.Remove(dot);
                if (dot != null)
                    Show(dot, sprite);
            });
        }

        // the icon over the dot, or the dot back when sprite is null
        private static void Show(Image dot, Sprite sprite)
        {
            var existing = dot.transform.Find(IconName);
            var image = existing != null ? existing.GetComponent<Image>() : null;
            if (sprite == null)
            {
                dot.enabled = true;
                if (image != null)
                    image.gameObject.SetActive(false);
                return;
            }
            if (image == null)
            {
                var go = new GameObject(IconName, Il2CppType.Of<RectTransform>(), Il2CppType.Of<Image>());
                go.transform.SetParent(dot.transform, false);
                var rect = go.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = new Vector2(IconSize, IconSize);
                image = go.GetComponent<Image>();
                image.preserveAspect = true;
                image.raycastTarget = false;
            }
            image.sprite = sprite;
            image.gameObject.SetActive(true);
            dot.enabled = false;
        }
    }

    // The page buttons, the page's name and the background, kept on the screen's object
    internal sealed class MapPager
    {
        public bool Owns(MatchMakerSelectionLocationScreen screen) => _screen != null && _screen == screen;

        private MatchMakerSelectionLocationScreen _screen;
        private Image _map;
        private AspectRatioFitter _fitter;
        private Sprite _tarkovMap;
        private float _tarkovAspect = 1f;
        private Vector3 _originalScale;
        private Color _originalTint;
        private DefaultUIButton _previous, _next;
        private TextMeshProUGUI _title;
        private string _background;

        public void Refresh(MatchMakerSelectionLocationScreen screen)
        {
            // built the first time there are pages to turn
            if (_screen == null)
            {
                if (!MapPages.Active)
                    return;
                Build(screen);
            }
            bool active = MapPages.Active;
            _previous.gameObject.SetActive(active);
            _next.gameObject.SetActive(active);
            _title.gameObject.SetActive(active);

            var pack = active ? MenuConfig.PackOfPage(MapPages.Current) : null;
            _title.text = (pack?.Name ?? "Tarkov").ToUpperInvariant() + $"  {MapPages.Current + 1}/{MenuConfig.PageCount}";
            ShowBackground(pack?.Background);
        }

        private void Build(MatchMakerSelectionLocationScreen screen)
        {
            // the picture: the nearest parent of the location buttons with an AspectRatioFitter
            for (var t = screen._locationButtonsContainer; t != null && t != screen.transform; t = t.parent)
                if (t.TryGetComponent(out _fitter) && t.TryGetComponent(out _map))
                    break;
            if (_map == null || _fitter == null)
            {
                Plugin.LogSource.LogWarning("Map pages: keeping the original background because the map picture was not found");
            }
            else
            {
                _tarkovMap = _map.sprite;
                _tarkovAspect = _fitter.aspectRatio;
                _originalScale = _map.rectTransform.localScale;
                _originalTint = _map.color;
            }
            _screen = screen;

            // in the bottom row with the game's own buttons (MAP at -300, NEXT/BACK in the middle, READY
            // at +300), further out on each side; the space above the map is off-screen at 1080p
            _previous = PageButton("MapPagePrevious", "PREVIOUS", -1);
            _next = PageButton("MapPageNext", "NEXT", 1);

            // the page's name as a third line under SELECT LOCATION and the game mode, in their layout group
            _title = UnityEngine.Object.Instantiate(screen._subCaption, screen._subCaption.transform.parent, false);
            _title.name = "MapPageTitle";
            _title.transform.SetAsLastSibling();
            _title.fontSize = 22f;
            _title.alignment = TextAlignmentOptions.Center;
            _title.enableWordWrapping = false;
        }

        private DefaultUIButton PageButton(string name, string text, int direction)
        {
            var template = _screen._pocketMapButton;
            var button = UnityEngine.Object.Instantiate(template, template.transform.parent, false);
            button.name = name;
            button.gameObject.SetActive(true);
            button.OnClick.RemoveAllListeners();
            button.OnClick.AddListener((UnityEngine.Events.UnityAction)(() => Turn(direction)));
            button.SetRawText(text, button.HeaderSize);
            // the inner edge 470 from the centre, growing outwards as the label sizes the button
            var rect = button.GetComponent<RectTransform>();
            var origin = template.GetComponent<RectTransform>().anchoredPosition;
            rect.pivot = new Vector2(direction < 0 ? 1f : 0f, rect.pivot.y);
            rect.anchoredPosition = new Vector2(470f * direction, origin.y);
            return button;
        }

        private void Turn(int direction)
        {
            try
            {
                int count = MenuConfig.PageCount;
                MapPages.Current = ((MapPages.Current + direction) % count + count) % count;
                // a selection left on another page would stay picked out of sight
                var raidSettings = _screen._raidSettings;
                if (raidSettings?.SelectedLocation != null && !MapPages.OnPage(raidSettings.SelectedLocation))
                    raidSettings.SelectedLocation = null;
                var controller = _screen.ScreenController;
                MapPages.Turning = true;
                _screen.Show(controller);
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogError($"Turning the map page failed: {e}");
            }
            finally
            {
                MapPages.Turning = false;
            }
        }

        private void ShowBackground(string background)
        {
            if (_map == null || _fitter == null)
                return;
            _background = background;
            _map.rectTransform.localScale = _originalScale;
            _map.color = _originalTint;
            if (background == null)
            {
                _map.sprite = _tarkovMap;
                _fitter.aspectRatio = _tarkovAspect;
                return;
            }
            MenuConfig.GetSprite(background, sprite =>
            {
                // the page may have turned while the picture loaded
                if (_screen == null || _map == null || _fitter == null || _background != background)
                    return;
                if (sprite == null)
                {
                    _map.sprite = _tarkovMap;
                    _fitter.aspectRatio = _tarkovAspect;
                    return;
                }
                _map.sprite = sprite;
                // The location buttons belong to the same rect. Fit the entire page,
                // including its hit targets, within the space reserved for the world map.
                float aspect = sprite.rect.width / Mathf.Max(1f, sprite.rect.height);
                _fitter.aspectRatio = aspect;
                float scale = Mathf.Min(1f, _tarkovAspect / aspect);
                _map.rectTransform.localScale = new Vector3(_originalScale.x * scale,
                    _originalScale.y * scale, _originalScale.z);
                _map.color = new Color(_originalTint.r, _originalTint.g, _originalTint.b, _originalTint.a * 0.8f);
            });
        }
    }
}
