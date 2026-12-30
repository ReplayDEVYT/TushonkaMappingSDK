using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using BepInEx.Configuration;
using BepInEx.Logging;
using mizmii.CustomMapLoader.AI;
using mizmii.CustomMapLoader.Features;
using mizmii.CustomMapLoader.Loading;
using mizmii.CustomMapLoader.Menu;

namespace mizmii.CustomMapLoader
{
    [BepInPlugin("com.mizmii.custommaploader", "CustomMapLoader", "1.10.0")]
    // loaded after SAIN when it is installed, so SainLocationPatch can find it; never required
    [BepInDependency("me.sol.sain", BepInDependency.DependencyFlags.SoftDependency)]
    // after Fika when it is installed, so FikaForceTransitEnterPatch can find its host transit controller; never required
    [BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BasePlugin
    {
        public static ManualLogSource LogSource;

        public static ConfigEntry<bool> GenerateAiData;
        public static ConfigEntry<bool> VerboseLogging;
        public static ConfigEntry<string> SainMapType;
#if SDK_DIAGNOSTICS
        public static ConfigEntry<bool> RaidDiagnostics;
        public static ConfigEntry<bool> AudioProbe;
#endif

        public override void Load()
        {
            LogSource = Log;
            AddComponent<MapDispatcher>();

            GenerateAiData = Config.Bind("AI", "Generate AI navigation data", true,
                "On custom maps without baked AI data, generate cover points, voxels, door links and patrols from the navmesh at raid start.");
            VerboseLogging = Config.Bind("Debug", "Verbose logging", false,
                "Log every bundle served and per-stage AI generation counts.");
#if SDK_DIAGNOSTICS
            RaidDiagnostics = Config.Bind("Debug", "Raid diagnostics", false,
                "On custom maps, log the lighting, camera, material and bot state 8 and 30 seconds into the raid.");

            AudioProbe = Config.Bind("Debug", "Audio probe", false,
                "On custom maps, log every playing positional sound near the listener once a second (distance, volume, rolloff, spatializer, mixer).");
#endif
            SainMapType = Config.Bind("Compatibility", "SAIN map type", "Customs",
                "With SAIN installed: the retail map SAIN treats custom maps as, for its per-map settings (Customs, Factory, Labs, Woods, Reserve, Shoreline, Interchange, Lighthouse, Streets, GroundZero ...).");

            MapRegistry.Init(typeof(Plugin).Assembly.Location);
            if (MapRegistry.MapIds.Count == 0)
            {
                LogSource.LogWarning($"No custom maps found under {MapRegistry.BundleRoot}. Build a map in the Unity SDK and deploy it here.");
            }
            else
            {
                Verbose($"Custom maps: {string.Join(", ", MapRegistry.MapIds)}");
            }

            MenuConfig.Load();
            FeatureConfig.Load();
            LegacyRenderStack.Install();
            ShaderSwap.Install();
#if SDK_DIAGNOSTICS
            Diagnostics.RaidDiagnostics.Install();
            Diagnostics.AudioProbe.Install();
#endif
            Enable(new BundleHostPatch());
            Enable(new SpatialAudioInitPatch());
            Enable(new SpatialAudioSyncPatch());
            Enable(new SpatialAudioDataPathPatch());
            Enable(new AmbientBlendExitDelayPatch());
            Enable(new LegacyAmbientBlendPatch());
            Enable(new BtrMapPathPatch());
            Enable(new BtrOnceRoutePatch());
            Enable(new SniperImmuneItemsPatch());
            Enable(new SniperImitatorEffectsPatch());
            Enable(new MetaAcousticPathPatch());
            Enable(new MetaGeometryPathPatch());
            Enable(new SceneSingletonPatch());
            Enable(new StationaryControllerPatch());
            Enable(new AmbientLightShaderPatch());
            foreach (var patch in LightShaderPatch.ForAllLights())
                Enable(patch);
            Enable(new LevelSettingsFixPatch());
            Enable(new LevelEffectsPatch());
            Enable(new SupportSettingsAwakePatch());
            Enable(new SupportSettingsDestroyPatch());
            Enable(new SupportRenderStackPatch());
            Enable(new SimpleTimeOfDayPatch());
            SwitchCurveFix.Install();
            LampBindings.Install();
            Enable(new PhysicsPropAwakePatch());
            Enable(new PhysicsPropPushPatch());
            Enable(new PhysicsPropExplosionPatch());
            Enable(new CloudsNotRunningPatch());
            Enable(new CloudsRsNotRunningPatch());
            Enable(new TimeSelectionLocationsPatch());
            Enable(new KeepSelectedTimePatch());
            Enable(new SingleTimePanelPatch());
            Enable(new MapSelectShowPatch());
            Enable(new DisplayLocationPatch());
            Enable(new LocationIconPatch());
            Enable(new WeatherFogDensityPatch());
#if SDK_DIAGNOSTICS
            if (RaidDiagnostics.Value) Enable(new Diagnostics.BotActivationDiagnostics());
#endif
            Enable(new CameraEffectsPatch());
            foreach (var patch in OcclusionWhenUninitializedPatch.ForAllOverloads())
                Enable(patch);
            Enable(new InteractiveOcclusionWhenUninitializedPatch());
            Enable(new RestoreCoversPatch());
            Enable(new CachePointsPatch());
            Enable(new StartCorePointPatch());
            Enable(new ZoneSpawnCollectionPatch());
            Enable(new BotZoneInitPatch());
            Enable(new StoppedZoneWavePatch());
            Enable(new StoppedFreeWavePatch());
            Enable(new NullClipPatch());
            Enable(new NullClipQueuedPatch());
            Enable(new BarbedWireSoundPatch());
            Enable(new RaidFeaturesStartPatch());
            Enable(new MountedGunsSpawnLootPatch());
            Enable(new ForceTransitEnterPatch());
            if (FikaForceTransitEnterPatch.Available())
                Enable(new FikaForceTransitEnterPatch());
            if (FikaBtrRunOverPatch.Available())
                Enable(new FikaBtrRunOverPatch());
            if (SainLocationPatch.Available())
                Enable(new SainLocationPatch());
            LogSource.LogInfo($"CustomMapLoader started with {MapRegistry.MapIds.Count} map(s), {_enabled} patches enabled, {_failed} failed.");
        }

        private static int _enabled, _failed;

        // one failing patch must not stop the others from attaching
        private static void Enable(SPTushonka.Reflection.Patching.ModulePatch patch)
        {
            try
            {
                patch.Enable();
                _enabled++;
            }
            catch (Exception e)
            {
                _failed++;
                LogSource.LogError($"Failed to enable {patch.GetType().Name}: {e}");
            }
        }

        internal static void OnMainThread(Action action) => MapDispatcher.Post(action);
        internal static void NextFrame(Action action) => MapDispatcher.Post(action);

        public static T Attach<T>(GameObject owner) where T : MonoBehaviour
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp<T>())
                ClassInjector.RegisterTypeInIl2Cpp<T>();
            return owner.AddComponent<T>();
        }

        internal static void Verbose(string message)
        {
            if (VerboseLogging != null && VerboseLogging.Value)
                LogSource.LogInfo(message);
        }
    }
}
