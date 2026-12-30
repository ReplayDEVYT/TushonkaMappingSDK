using System;
using Comfort.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using BindingFlags = Il2CppSystem.Reflection.BindingFlags;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace mizmii.CustomMapLoader.Loading
{
    // Ambient sounds of SDK maps: plain AudioSources (the SDK's Ambient Sounds window, or any
    // source under "SDK_Ambience" or tagged in its name). Their object name carries tags:
    //
    //   [Outdoor] [Indoor]            the game's outdoor/indoor ambience mixers, which the game
    //                                 crossfades as the player goes in and out of buildings
    //   [Nature] [Technical]          the game's environment sound mixers (birds, machinery)
    //   [Day] [Night] [Rain] [Clear]  fade with daylight (sun visibility) and rain intensity
    //   [RainLight] [RainMedium]      play only while the rain is that intense (the game's
    //   [RainHeavy]                   PrecipitationController.IntensityType: Low, Med, High)
    //
    // Untagged sources under SDK_Ambience go to the outdoor mixer when 2D, the nature mixer when 3D.
    // Routed through the game's mixers they follow its volume settings.
    //
    // Maps can also carry the game's own AmbientAudioSystem (the SDK builds it as on Customs). The game
    // starts it; the SDK can't reference the game's mixer, so objects name their mixer group instead,
    // " @GroupName" at the end of the name, resolved here before the system's components start.
    internal static class AmbientAudio
    {
        private const string RootName = "SDK_Ambience";
        private const string MixerTag = " @";

        internal static T FindAttached<T>(Component owner) where T : MonoBehaviour =>
            ClassInjector.IsTypeRegisteredInIl2Cpp<T>() ? owner.GetComponent<T>() : null;

        public static void Setup(Scene scene)
        {
            int mixers = ResolveMixerTags(scene);
            bool system = false;
            foreach (var root in scene.GetRootGameObjects())
                system |= root.GetComponentInChildren<Audio.AmbientSubsystem.AmbientAudioSystem>(true) != null;
            if (system)
                Plugin.Verbose($"{scene.name}: the game's ambient audio system, {mixers} mixer group(s) assigned");

            int count = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                bool underRoot = root.name == RootName;
                foreach (var source in root.GetComponentsInChildren<AudioSource>(true))
                {
                    if (!underRoot && !HasTag(source.name))
                        continue;
                    if (FindAttached<AmbientSoundFader>(source) == null)
                    {
                        Plugin.Attach<AmbientSoundFader>(source.gameObject);
                        count++;
                    }
                }
            }
            // the game's own ambient players (random sound events): started by the AmbientAudioSystem
            // when they're in one of its groups, by AmbientPlayerStarter otherwise
            int players = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var player in root.GetComponentsInChildren<Audio.AmbientSubsystem.BaseAmbientSoundPlayer>(true))
                    if (player.GetComponentInParent<Audio.AmbientSubsystem.AmbientSoundPlayerGroup>(true) == null && FindAttached<AmbientPlayerStarter>(player) == null)
                    {
                        Plugin.Attach<AmbientPlayerStarter>(player.gameObject);
                        players++;
                    }
            if (count + players > 0 || system)
            {
                Plugin.Verbose($"{scene.name}: {count} ambient sound(s), {players} ambient sound player(s)");
                if (!ClassInjector.IsTypeRegisteredInIl2Cpp<AmbientMixerDriver>() || UnityEngine.Object.FindFirstObjectByType<AmbientMixerDriver>() == null)
                    Plugin.Attach<AmbientMixerDriver>(new GameObject("SDK_AmbientMixerDriver"));
            }
        }

        // "Name @GroupName": the object's AudioSource and any empty AudioMixerGroup field of its
        // components get the game's mixer group of that name
        private static int ResolveMixerTags(Scene scene)
        {
            if (!MonoBehaviourSingleton<BetterAudio>.Instantiated || MonoBehaviourSingleton<BetterAudio>.Instance.Master == null)
                return 0;
            System.Collections.Generic.Dictionary<string, AudioMixerGroup> groups = null;
            int assigned = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    int tag = t.name.LastIndexOf(MixerTag, StringComparison.Ordinal);
                    if (tag < 0)
                        continue;
                    var groupName = t.name.Substring(tag + MixerTag.Length).Trim();
                    if (groups == null)
                    {
                        groups = new System.Collections.Generic.Dictionary<string, AudioMixerGroup>(StringComparer.OrdinalIgnoreCase);
                        foreach (var g in MonoBehaviourSingleton<BetterAudio>.Instance.Master.FindMatchingGroups(string.Empty))
                            if (!groups.ContainsKey(g.name))
                                groups[g.name] = g;
                    }
                    if (!groups.TryGetValue(groupName, out var group))
                    {
                        Plugin.LogSource.LogWarning($"{scene.name}: '{t.name}' names mixer group '{groupName}', which the game doesn't have");
                        continue;
                    }
                    var source = t.GetComponent<AudioSource>();
                    if (source != null && source.outputAudioMixerGroup == null)
                        source.outputAudioMixerGroup = group;
                    foreach (var behaviour in t.GetComponents<MonoBehaviour>())
                    for (var type = behaviour != null ? behaviour.GetIl2CppType() : null; type != null && type != Il2CppType.Of<MonoBehaviour>(); type = type.BaseType)
                        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                            if (field.FieldType == Il2CppType.Of<AudioMixerGroup>() && field.GetValue(behaviour) == null)
                                    field.SetValue(behaviour, group);
                    assigned++;
                }
            return assigned;
        }

        private static bool HasTag(string name) =>
            name.IndexOf("[Outdoor]", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("[Indoor]", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("[Nature]", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("[Technical]", StringComparison.OrdinalIgnoreCase) >= 0;

        internal static AudioMixerGroup MixerFor(string objectName, float spatialBlend)
        {
            var audio = MonoBehaviourSingleton<BetterAudio>.Instance;
            var n = objectName.ToLowerInvariant();
            return n.Contains("[indoor]") ? audio.AmbientInMixer
                : n.Contains("[outdoor]") ? audio.AmbientOutMixer
                : n.Contains("[technical]") ? audio.EnvTechnicalSoundsGroup
                : n.Contains("[nature]") ? audio.EnvNatureSoundsGroup
                : spatialBlend < 0.5f ? audio.AmbientOutMixer : audio.EnvNatureSoundsGroup;
        }
    }

    // Starts one of the game's ambient sound players (e.g. SeasonAmbientSoundPlayer: random clips from
    // a SoundBank at random intervals). On retail maps the game's AmbientAudioSystem assigns its mixer
    // and tells it the season; a season player stays silent until it knows the season.
    internal class AmbientPlayerStarter : MonoBehaviour
    {
        public AmbientPlayerStarter(IntPtr pointer) : base(pointer) { }

        private bool _routed;

        private void Update()
        {
            if (!_routed && MonoBehaviourSingleton<BetterAudio>.Instantiated)
            {
                var source = GetComponent<AudioSource>();
                if (source != null && source.outputAudioMixerGroup == null)
                    source.outputAudioMixerGroup = AmbientAudio.MixerFor(name, source.spatialBlend);
                _routed = true;
            }
            var seasons = Seasons.Controller;
            if (!_routed || seasons == null)
                return;
            foreach (var dependent in GetComponents<Audio.AmbientSubsystem.ISeasonDependent>())
                dependent.SetSeasonStatus(seasons.Status);
            Destroy(this);
        }
    }

    // BetterAudio mutes the ambient mixers ("AmbientInVolume", "AmbientOutVolume" at -80 dB) when a
    // raid starts. On retail maps the game's spatial audio opens them per room the player is in,
    // blending outdoor ambience in through doors and windows (EnvironmentSoundBlendSystem). A map with
    // the SDK's spatial audio and the game's ambient system works the same way, and this steps aside
    // once the spatial audio is initialised. Without them, this opens the mixers from the map's indoor
    // triggers: the outdoor mixer outdoors, the indoor one indoors, crossfaded.
    //
    // Without the game's AmbientAudioSystem it also applies the headphones template and opens the
    // day/night mixers (the SDK's [Day]/[Night] tags fade the sources instead). With it, the system
    // does both, and this tells it which room the player is in: the game's MyPlayerRoomChangedEvent,
    // which its wind, rain and reverb follow, with a stand-in room for indoors and outdoors.
    internal class AmbientMixerDriver : MonoBehaviour
    {
        public AmbientMixerDriver(IntPtr pointer) : base(pointer) { }

        private const float FadeSpeed = 1.5f; // per second, linear volume
        private float _outdoor = -1f;
        private bool _templateApplied;
        private int _templateAttempts;
        private int _roomSent = -1; // -1 none yet, 0 outdoor, 1 indoor
        private int _nextNativeCheck;

        private void Update()
        {
            if (!MonoBehaviourSingleton<BetterAudio>.Instantiated)
                return;
            // the map's own spatial audio rooms: the game sends the real room events, and its blend system
            // (when the map has one) drives the ambient mixers
            bool native = MonoBehaviourSingleton<Audio.SpatialSystem.SpatialAudioSystem>.Instantiated
                && MonoBehaviourSingleton<Audio.SpatialSystem.SpatialAudioSystem>.Instance.Initialized;
            if (native && Time.frameCount >= _nextNativeCheck)
            {
                _nextNativeCheck = Time.frameCount + 60;
                if (FindFirstObjectByType<Audio.AmbientSubsystem.EnvironmentSoundBlendSystem>() != null)
                {
                    Plugin.Verbose("Ambient audio: the map's spatial audio and blend system drive the ambience");
                    Destroy(gameObject);
                    return;
                }
            }
            var audio = MonoBehaviourSingleton<BetterAudio>.Instance;
            var mixer = audio.Master;
            if (mixer == null)
                return;
            var system = MonoBehaviourSingleton<Audio.AmbientSubsystem.AmbientAudioSystem>.Instantiated
                ? MonoBehaviourSingleton<Audio.AmbientSubsystem.AmbientAudioSystem>.Instance
                : null;

            // BetterAudio applies the headphones template (which sets "AmbientVolume", the parent of
            // both ambient mixers, and the environment levels) only when the game's AmbientAudioSystem
            // reports it has started; without one it's applied here once the raid is up
            if (system == null && !_templateApplied && Singleton<EFT.GameWorld>.Instantiated && Singleton<EFT.GameWorld>.Instance.MainPlayer != null)
            {
                try
                {
                    audio.ApplyCurrentHeadphonesTemplate();
                    _templateApplied = true;
                    Plugin.Verbose("Ambient audio: headphones template applied");
                }
                catch (Exception e)
                {
                    if (++_templateAttempts >= 10)
                    {
                        _templateApplied = true;
                        Plugin.LogSource.LogWarning($"Ambient audio: could not apply the headphones template ({e.Message}); ambience may be silent");
                    }
                }
            }

            var environment = EFT.EnvironmentEffect.EnvironmentManager.Instance;
            bool outdoor = environment == null || environment.Environment == EnvironmentType.Outdoor;
            float target = outdoor ? 1f : 0f;
            _outdoor = _outdoor < 0f ? target : Mathf.MoveTowards(_outdoor, target, Time.deltaTime * FadeSpeed);

            if (!native && system != null && system.Initialized && _roomSent != (outdoor ? 0 : 1))
            {
                try
                {
                    var room = outdoor ? _outside ??= CreateRoom(true) : _inside ??= CreateRoom(false);
                    EFT.GlobalEvents.GlobalEventsController.CreateEvent<EFT.GlobalEvents.AudioEvents.MyPlayerRoomChangedEvent>()
                        .Invoke(room, room.ID, room.Type, OutdoorId, Audio.SpatialSystem.Data.EPlayerRoomInteractionState.Enter);
                }
                catch (Exception e)
                {
                    Plugin.LogSource.LogWarning($"Ambient audio: room change failed: {e.Message}");
                }
                _roomSent = outdoor ? 0 : 1;
            }

            // written every frame: the game resets them when the raid starts
            mixer.SetFloat("AmbientOutVolume", ToDb(Mathf.Lerp(0.3f, 1f, _outdoor))); // outside is still faintly heard indoors
            mixer.SetFloat("AmbientInVolume", ToDb(1f - _outdoor));
            if (system == null)
            {
                mixer.SetFloat("AmbientOutDayVolume", 0f);
                mixer.SetFloat("AmbientOutNightVolume", 0f);
                mixer.SetFloat("AmbientInDayVolume", 0f);
                mixer.SetFloat("AmbientInNightVolume", 0f);
            }
        }

        private static float ToDb(float volume) => Mathf.Log10(Mathf.Clamp(volume, 0.0001f, 1f)) * 20f;

        // IL2CPP events require native room instances. For maps without a bake keep two inactive
        // rooms with the driver for the lifetime of the scene, without registering trigger areas.
        private const short OutdoorId = -100;
        private SpatialAudioRoom _outside, _inside;

        private SpatialAudioRoom CreateRoom(bool outdoor)
        {
            var owner = new GameObject(outdoor ? "SDK outdoor" : "SDK indoor");
            owner.SetActive(false);
            owner.transform.SetParent(transform, false);
            var room = owner.AddComponent<SpatialAudioRoom>();
            room.Name = owner.name;
            room._iD = outdoor ? OutdoorId : (short)-101;
            room.Outdoor = outdoor;
            room._type = outdoor ? Audio.SpatialSystem.EAudioRoomTypeMask.Outdoor : Audio.SpatialSystem.EAudioRoomTypeMask.IndoorGeneric;
            room.AmbientData = new Audio.AmbientSubsystem.RoomAmbientData();
            room.Colliders = new Il2CppReferenceArray<BoxCollider>(0);
            room._colliderCache = new Il2CppStructArray<Audio.SpatialSystem.AudioRoomAreaColliderCache>(0);
            room.allPortals = new Il2CppSystem.Collections.Generic.List<ISpatialPortal>();
            room.Areas = new Il2CppSystem.Collections.Generic.List<Audio.SpatialSystem.AudioTriggerArea>();
            room.roomConnections = new Il2CppSystem.Collections.Generic.List<SpatialAudioRoom.RoomConnection>();
            room.IsInitialized = true;
            return room;
        }
    }

    internal class AmbientSoundFader : MonoBehaviour
    {
        public AmbientSoundFader(IntPtr pointer) : base(pointer) { }

        private AudioSource _source;
        private float _volume;
        private bool _day, _night, _rain, _clear, _routed;
        private ERainIntensity? _rainBand; // [RainLight] [RainMedium] [RainHeavy]

        private void Awake()
        {
            _source = GetComponent<AudioSource>();
            _volume = _source.volume;
            var n = name.ToLowerInvariant();
            _day = n.Contains("[day]");
            _night = n.Contains("[night]");
            _rain = n.Contains("[rain]");
            _clear = n.Contains("[clear]");
            _rainBand = n.Contains("[rainlight]") ? ERainIntensity.Low
                : n.Contains("[rainmedium]") ? ERainIntensity.Med
                : n.Contains("[rainheavy]") ? ERainIntensity.High
                : (ERainIntensity?)null;
            _source.volume = 0f; // faded in once the time of day and weather are known
        }

        private void Update()
        {
            if (!_routed)
                Route();

            float factor = 1f;
            if (_day || _night)
            {
                float sun = TODSkyProvider.IsAvailable && TODSkyProvider.Instance != null ? TODSkyProvider.Instance.SunVisibility : 1f;
                factor *= _day ? sun : 1f - sun;
            }
            if (_rain || _clear)
            {
                float rain = Mathf.Clamp01(RainController.Intensity);
                factor *= _rain ? rain : 1f - rain;
            }
            // one loop per rain intensity: crossfades as the rain changes
            if (_rainBand.HasValue)
                factor *= EFT.CameraControl.PrecipitationController.IntensityType == _rainBand.Value ? 1f : 0f;
            _source.volume = Mathf.MoveTowards(_source.volume, _volume * factor, Time.deltaTime * 0.5f);
        }

        private void Route()
        {
            if (!MonoBehaviourSingleton<BetterAudio>.Instantiated)
                return;
            _routed = true;
            if (_source.outputAudioMixerGroup != null)
                return;
            _source.outputAudioMixerGroup = AmbientAudio.MixerFor(name, _source.spatialBlend);
        }
    }
}
