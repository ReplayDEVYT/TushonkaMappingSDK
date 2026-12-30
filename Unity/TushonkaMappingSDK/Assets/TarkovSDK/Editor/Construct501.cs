// Editor-only conversion of the versioned sp_construct sample in a Unity 6 worktree.
using System;
using System.IO;
using System.Linq;
using EFT.Animals;
using EFT.Game.Spawning;
using EFT.Vehicle;
using TarkovSDK;
using TarkovSDK.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class Construct501
{
    const string MapPath = "Assets/Maps/sp_construct/sp_construct";
    static T[] All<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

    [Serializable] sealed class BakeStamp
    {
        public string Hash;
        public string Baked;
        public string[] Scenes;
    }

    public static void Build()
    {
        if (!Application.isBatchMode || !Application.unityVersion.StartsWith("6000."))
            throw new InvalidOperationException("Run the sample migration in a Unity 6 batch worktree.");
        if (!TarkovAcoustics.Available)
            throw new InvalidOperationException("Run Tools/UnityPackages/prepare.py before converting Construct. Missing Meta XR Audio would strip its acoustic geometry.");
        if (AssetDatabase.LoadAssetAtPath<GameObject>(MapPath.Substring(0, MapPath.LastIndexOf('/')) + "/Construct.glb") == null)
            throw new InvalidDataException("Resolve the Construct sample's Git LFS objects first.");
        var def = AssetDatabase.LoadAssetAtPath<TarkovMapDefinition>(MapPath + ".asset");
        if (!def || def.MapId != "sp_construct" || def.DeployToGame)
            throw new InvalidOperationException("Expected SDK sp_construct with deployment disabled.");
        var scene = EditorSceneManager.OpenScene(MapPath + ".unity", OpenSceneMode.Single);
        // The Raider group and the BTR crew query the Boss category in ZoneMain.
        // Preserve the original player and Scav flags and the four authored locations.
        var shared = All<SpawnPointMarker>(scene).Where(m =>
            m._spawnPoint?.Sides == EFT.EPlayerSideMask.Savage &&
            (m._spawnPoint.Name == "Spawn_Bot_1" || m._spawnPoint.Name == "Spawn_Bot_2")).ToArray();
        if (shared.Length != 2) throw new InvalidDataException("Expected both shared Redone spawn markers.");
        foreach (var marker in shared)
        {
            marker._spawnPoint.Categories |= ESpawnCategoryMask.Boss;
            EditorUtility.SetDirty(marker);
        }
        int legacy = 0, text = 0;
        foreach (var script in All<MonoBehaviour>(scene))
        {
            if (!script) continue;
            if (script is EFT.Weather.TodLightSetter || script is SnowWetRenderer || script is WinterEventVisual)
            {
                Object.DestroyImmediate(script);
                legacy++;
            }
            else if (script.GetType().Name == "MetaXRAcousticGeometry" &&
                     script.GetComponents<MonoBehaviour>().Any(s => s && s.GetType().Namespace == "TMPro"))
            {
                Object.DestroyImmediate(script);
                text++;
            }
        }
        Debug.Log($"Construct501 legacy={legacy} proceduralText={text}");
        ConstructLighting.Migrate(scene);
        Physics.SyncTransforms();

        foreach (var spawner in All<BirdsSpawner>(scene))
        foreach (var path in spawner._paths)
        {
            if (!path) continue;
            int rise=0;
            while (TarkovBirds.Blocked(path).Count > 0 && rise < 60)
            {
                path.transform.position += Vector3.up;
                Physics.SyncTransforms();
                rise++;
            }
            if (TarkovBirds.Blocked(path).Count > 0) throw new InvalidDataException("Obstructed bird loop");
            if (rise > 0) EditorUtility.SetDirty(path.transform);
            Debug.Log($"Construct501 flight={path.name} clearance={rise}m");
        }

        // Called artillery is moved to the flare at run time. Give planned
        // fire its own static target, preserving both original functions.
        var zones = All<TarkovMortarZone>(scene);
        if (zones.Length == 1 && zones[0].Active && zones[0].Planned && zones[0].CalledStrikeTemplate)
        {
            var zone = zones[0];
            var planned = Object.Instantiate(zone, zone.transform.parent);
            planned.name = "Planned mortar target";
            planned.Id = zone.Id + 1;
            planned.CalledStrikeTemplate = false;
            zone.Planned = false;
            EditorUtility.SetDirty(zone);
            EditorUtility.SetDirty(planned);
        }
        foreach (var config in All<MapPathConfig>(scene))
        {
            // The authored bidirectional shuttle has only two passenger stops.
            // Regenerating it as a through-route makes the return leg slide.
            foreach (var route in config.PathsConfiguration.pathsConfigurations.Where(x=>x.active))
            {
                var events = TarkovBtrSim.Check(config, route, TarkovBtr.Settings(config, false)?.MoveSpeed ?? 8f);
                var slides = events.Count(e => e.Kind == TarkovBtrSim.EventKind.Slide);
                var errors = events.Count(e => e.Kind == TarkovBtrSim.EventKind.Problem);
                var turns = events.Count(e => e.Kind == TarkovBtrSim.EventKind.Turn);
                Debug.Log($"Construct501 BTR {route.id} slides={slides} turns={turns} errors={errors}");
                if (slides > 0 || errors > 0) throw new InvalidDataException("Invalid shuttle motion");
            }
        }
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Cannot save converted scene");
        AssetDatabase.SaveAssets();
        StaticOcclusionCulling.Clear();
        StaticOcclusionCulling.Compute();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene) || !TarkovCulling.HasBake(def))
            throw new InvalidDataException("Missing occlusion data");
        var stamp = new BakeStamp { Hash=TarkovCulling.StaticHash(def), Baked=DateTime.UtcNow.ToString("u"), Scenes=new[] {scene.path} };
        File.WriteAllText(MapPath + "_Occlusion.json", JsonUtility.ToJson(stamp,true));
        AssetDatabase.ImportAsset(MapPath + "_Occlusion.json");
        Debug.Log("Construct501 bake=" + stamp.Hash);
        TarkovBatchBuild.Build();
    }
}
