using System;
using Comfort.Common;
using EFT;
using EFT.Weather;
using Il2CppInterop.Runtime.Attributes;
using RenderStackStructure.PbrSkyStructure;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace mizmii.CustomMapLoader.Loading
{
    // The additive scripts scene can arrive after BaseLocalGame has given the
    // raid clock to the map's original TOD_Time. Its PBR sky then stays at the
    // donor's serialized hour. Bind only the sky moved into this legacy map.
    internal sealed class LegacySkyClock : MonoBehaviour
    {
        public LegacySkyClock(IntPtr ptr) : base(ptr) { }

        private Sky_Rs _sky;
        private WeatherControllerRs _weather;
        private TODSkySimple _simple;
        private SimpleTimeOfDay _driver;
        private bool _freeze;
        private bool _started;
        private Il2CppSystem.DateTime _start;
        private float _nextCheck;

        [HideFromIl2Cpp]
        internal static void Bind(GameObject root, Scene target)
        {
            var sky = root.GetComponentInChildren<Sky_Rs>();
            if (sky == null || !sky.isActiveAndEnabled || sky._todTime == null || sky._light == null)
                return;
            var clock = Plugin.Attach<LegacySkyClock>(root);
            clock._sky = sky;
            clock._weather = root.GetComponent<RenderStackController>()._weatherController;
            foreach (var obj in target.GetRootGameObjects())
            {
                var simple = obj.GetComponentInChildren<TODSkySimple>();
                if (simple != null && simple.isActiveAndEnabled)
                {
                    clock._simple = simple;
                    clock._driver = simple.GetComponent<SimpleTimeOfDay>();
                    clock._freeze = clock._driver != null && clock._driver.Freeze;
                    break;
                }
                if (obj.name == "SDK_Weather")
                {
                    var authored = obj.GetComponentInChildren<TOD_Time>(true);
                    clock._freeze = authored != null && authored.LockCurrentTime;
                }
            }
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextCheck || _sky == null || !_sky.isActiveAndEnabled ||
                _sky._sky == null || _sky._todTime == null || _sky.Cycle == null)
                return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world == null || world.GameDateTime == null || !MapRegistry.MapIds.Contains(world.LocationId))
                return;

            var clock = world.GameDateTime;
            var now = _freeze && _started ? _start : clock.Calculate();
            var time = _sky._todTime;
            var rebind = time.GameDateTime?.Pointer != clock.Pointer;
            if (rebind)
                time.GameDateTime = clock;
            time.LockCurrentTime = _freeze;

            // The simple wizard rig and the native graphics profile both
            // contain a directional light. Keep the one the PBR sky drives.
            if (!_started)
            {
                _start = now;
                if (_driver != null)
                    _driver.UseNativeSun(_sky._light);
                RenderSettings.sun = _sky._light;
            }
            if (_simple != null && _simple.Cycle != null && (!_started || Drifted(_simple.Cycle, now)))
                _simple.Cycle.DateTime = now;

            if (!_started || rebind || Drifted(_sky.Cycle, now))
            {
                _sky.Cycle.DateTime = now;
                if (_weather != null && _weather.isActiveAndEnabled)
                    _weather.UpdateDateTime(now);
            }

            // Sky_Rs.Cycle and the native renderer's baseline can diverge
            // when the weather system initialized before the raid clock.
            // Preserve cloud cover, volume overrides and all light settings.
            var volume = _sky._sky.VolumeValue;
            if (volume != null)
            {
                var settings = volume.Baseline;
                var cycle = settings.Cycle;
                if (Drifted(cycle.Year, cycle.Month, cycle.Day, cycle.Hour, now))
                {
                    settings.Cycle = new Cycle((float)now.TimeOfDay.TotalHours, now.Month, now.Day, now.Year);
                    volume.Baseline = settings;
                }
            }
            _started = true;
            _nextCheck = Time.unscaledTime + 0.5f;
        }

        private static bool Drifted(TOD_CycleParameters cycle, Il2CppSystem.DateTime now) =>
            Drifted(cycle.Year, cycle.Month, cycle.Day, cycle.Hour, now);

        private static bool Drifted(int year, int month, int day, float hour, Il2CppSystem.DateTime now) =>
            year != now.Year || month != now.Month || day != now.Day ||
            Math.Abs(hour - now.TimeOfDay.TotalHours) > 10d / 3600d;
    }
}
