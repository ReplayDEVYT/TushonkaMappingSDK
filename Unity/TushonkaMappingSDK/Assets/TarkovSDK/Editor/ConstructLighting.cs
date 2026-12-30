#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using TarkovSDK.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Only run on the isolated authoring copy. The caller owns saving and export.
public static class ConstructLighting
{
    const string Root = "Assets/Maps/sp_construct";
    const string Model = Root + "/Construct.glb";
    const string Generated = Root + "/Lighting501";
    const string Solid = "Tarkov/p0/Reflective/Bumped Specular SMap";
    const string GeneratedSolid = "Tarkov/p0/Bumped Specular";
    const string Cutout = "Tarkov/p0/Cutout/Bumped Diffuse";
    const string OldRig = "EditorOnly_ConstructWeather2022";

    public static void Migrate(Scene scene)
    {
        if (!scene.isLoaded || scene.name != "sp_construct" || !scene.path.StartsWith(Root + "/", StringComparison.Ordinal))
            throw new ArgumentException("Expected the loaded sp_construct authoring scene.");
        var oldActive = SceneManager.GetActiveScene();
        if (oldActive != scene && !SceneManager.SetActiveScene(scene))
            throw new InvalidOperationException("Cannot activate " + scene.path);
        try
        {
            var root = scene.GetRootGameObjects().Single(go => go.name == "Construct");
            if (!AssetDatabase.IsValidFolder(Generated))
                AssetDatabase.CreateFolder(Root, "Lighting501");
            var terrain = LayerMask.NameToLayer("Terrain");
            if (terrain != 11) throw new InvalidOperationException("Expected EFT Terrain on layer 11.");
            var edits = new Dictionary<Material, Material>();
            var meshes = new Dictionary<Mesh, Mesh>();
            int paired = 0, solid = 0, cutout = 0, remapped = 0, layers = 0, checkedMeshes = 0;
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                var mesh = filter.sharedMesh;
                var path = AssetDatabase.GetAssetPath(mesh);
                if (path != Model && !path.StartsWith(Generated + "/", StringComparison.Ordinal)) continue;
                checkedMeshes++;
                var materials = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    var src = materials[i];
                    // A scene saved with the previous conversion can be run
                    // again without importing or overwriting its original GLB.
                    if (src && src.shader && src.shader.name == Solid &&
                        AssetDatabase.GetAssetPath(src).StartsWith(Generated + "/material_", StringComparison.Ordinal))
                    {
                        ApplyDryFinish(src);
                        EditorUtility.SetDirty(src);
                        solid++;
                        continue;
                    }
                    if (!src || !src.shader || src.shader.name != "glTF/PbrMetallicRoughness" ||
                        AssetDatabase.GetAssetPath(src) != Model) continue;
                    if (!edits.TryGetValue(src, out var dst))
                    {
                        dst = Convert(src, ref paired, ref solid, ref cutout);
                        edits.Add(src, dst);
                    }
                    materials[i] = dst;
                    remapped++;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
                bool decalsOnly = materials.Length > 0 && materials.All(m => m && m.shader && m.shader.name == Cutout);
                if (decalsOnly) renderer.shadowCastingMode = ShadowCastingMode.Off;

                // Match world_geometry.001. Keep separate HighPoly/LowPoly
                // colliders, trigger layers, brush entities and sky props intact.
                if (!decalsOnly && renderer.gameObject.layer == 0 && !renderer.GetComponent<Collider>() &&
                    renderer.name.StartsWith("world_geometry.", StringComparison.Ordinal) &&
                    renderer.transform.localScale.magnitude < 4f &&
                    materials.Any(m => m && m.shader && (m.shader.name == Solid || m.shader.name == GeneratedSolid)))
                {
                    renderer.gameObject.layer = terrain;
                    layers++;
                    EditorUtility.SetDirty(renderer.gameObject);
                }
                if (materials.Any(m => m && m.shader && m.shader.name.StartsWith("Tarkov/p0/", StringComparison.Ordinal)) &&
                    !mesh.HasVertexAttribute(VertexAttribute.Tangent))
                {
                    if (!meshes.TryGetValue(mesh, out var copy))
                    {
                        if (!mesh.HasVertexAttribute(VertexAttribute.Normal) || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0))
                            throw new InvalidOperationException("Missing source normals or UVs on " + mesh.name);
                        // Keep the imported mesh used for collisions untouched.
                        var clone = Object.Instantiate(mesh);
                        clone.name = mesh.name;
                        clone.RecalculateTangents();
                        if (!clone.HasVertexAttribute(VertexAttribute.Tangent) || clone.vertexCount != mesh.vertexCount ||
                            clone.subMeshCount != mesh.subMeshCount)
                            throw new InvalidOperationException("Cannot rebuild tangent frame for " + mesh.name);
                        copy = Store(clone, Generated + "/mesh_" + LocalId(mesh) + ".asset");
                        meshes.Add(mesh, copy);
                    }
                    filter.sharedMesh = copy;
                    Record(filter);
                }
                Record(renderer);
            }
            if (checkedMeshes == 0) throw new InvalidOperationException("No Construct.glb geometry found.");
            MigrateSky(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[ConstructLighting] renderers={checkedMeshes} materialSlots={remapped} paired={paired} " +
                $"generatedSolids={solid} cutouts={cutout} rebuiltTangents={meshes.Count} visualLayers={layers}");
        }
        finally
        {
            if (oldActive != scene && oldActive.isLoaded) SceneManager.SetActiveScene(oldActive);
        }
    }

    static long LocalId(Object value)
    {
        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string _, out long id))
            throw new InvalidOperationException("Missing imported asset id for " + value.name);
        return id;
    }

    static T Store<T>(T value, string path) where T : Object
    {
        // Unity 6 checks the root object's name on import. Use the same
        // deterministic local ID on creation and on an in-place refresh.
        value.name = System.IO.Path.GetFileNameWithoutExtension(path);
        var prior = AssetDatabase.LoadAssetAtPath<T>(path);
        if (!prior)
        {
            AssetDatabase.CreateAsset(value, path);
            return value;
        }
        EditorUtility.CopySerialized(value, prior);
        Object.DestroyImmediate(value);
        EditorUtility.SetDirty(prior);
        return prior;
    }

    static void Record(Component component)
    {
        EditorUtility.SetDirty(component);
        if (PrefabUtility.IsPartOfPrefabInstance(component))
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
    }

    static Material Convert(Material src, ref int paired, ref int solid, ref int cutout)
    {
        var texture = src.GetTexture("baseColorTexture");
        var scale = src.GetTextureScale("baseColorTexture");
        var offset = src.GetTextureOffset("baseColorTexture");
        var color = src.GetColor("baseColorFactor");
        var normal = src.HasProperty("normalTexture") ? src.GetTexture("normalTexture") : null;
        bool decal = src.renderQueue >= 2450 || src.IsKeywordEnabled("_ALPHABLEND_ON") || src.IsKeywordEnabled("_ALPHATEST_ON");
        var pair = AssetDatabase.LoadAssetAtPath<Material>(Root + "/Materials/" + src.name + ".mat");
        if (!decal && texture && pair && pair.shader && pair.shader.name == Solid &&
            pair.GetTexture("_MainTex") == texture && pair.GetTextureScale("_MainTex") == scale &&
            pair.GetTextureOffset("_MainTex") == offset && pair.GetColor("_Color") == color &&
            (!normal || pair.GetTexture("_BumpMap") == normal))
        {
            paired++;
            return pair;
        }
        // Same texture channels and alpha policy as TarkovModelConverter.
        // No changes to the GLB importer, original materials or shared shader assets.
        var shader = Shader.Find(decal ? Cutout : GeneratedSolid);
        if (!shader) throw new InvalidOperationException("Missing SDK shader for " + src.name);
        var m = new Material(shader) { name = src.name };
        m.SetColor("_Color", color);
        if (texture) m.SetTexture("_MainTex", texture);
        m.SetTextureScale("_MainTex", scale);
        m.SetTextureOffset("_MainTex", offset);
        if (normal)
        {
            m.SetTexture("_BumpMap", normal);
            m.SetTextureScale("_BumpMap", src.GetTextureScale("normalTexture"));
            m.SetTextureOffset("_BumpMap", src.GetTextureOffset("normalTexture"));
        }
        if (decal)
        {
            m.SetFloat("_Cutoff", .35f);
            cutout++;
        }
        else
        {
            ApplyDryFinish(m);
            solid++;
        }
        return Store(m, Generated + "/material_" + LocalId(src) + ".mat");
    }

    static void ApplyDryFinish(Material m)
    {
        // No captured environment is supplied with Construct. The SDK's
        // generated placeholder cube should not become a night-time emitter.
        // Keep authored SMap materials intact and only adapt our new solids.
        var shader = Shader.Find(GeneratedSolid);
        if (!shader) throw new InvalidOperationException("Missing " + GeneratedSolid);
        if (m.shader != shader) m.shader = shader;
        // P0 uses albedo alpha for gloss. These opaque GLB textures do not
        // carry a gloss mask, so retain the SDK_Default_Gloss strength here.
        m.SetFloat("_SpecPower", .2f);
        m.SetFloat("_Shininess", .078125f);
        m.SetColor("_SpecColor", new Color(.18f, .18f, .18f, 1f));
        if (m.HasProperty("_Cube") || m.HasProperty("_ReflectColor"))
            throw new InvalidOperationException("Unexpected reflection input on " + m.name);
    }

    static void MigrateSky(Scene scene)
    {
        var roots = scene.GetRootGameObjects();
        var level = roots.SelectMany(g => g.GetComponentsInChildren<LevelSettings>(true)).Single();
        var legacy = roots.SingleOrDefault(g => g.name == "SDK_Weather" || g.name == OldRig);
        if (legacy && legacy.activeSelf) throw new InvalidOperationException("Unexpected active legacy sky.");
        if (legacy)
        {
            // Preserve the complete authoring rig for inspection. Only the native
            // graphics scene may supply a live weather controller in the player.
            legacy.name = OldRig;
            legacy.tag = "EditorOnly";
            EditorUtility.SetDirty(legacy);
        }
        var simple = TarkovLightingRig.Find(scene);
        if (!simple)
        {
            // ExistingSun() also looks under inactive roots. Never take the light
            // off the old Sky Dome, which still references it from TOD_Components.
            var anchor = new GameObject("Sun");
            anchor.transform.SetAsFirstSibling();
            anchor.transform.rotation = Quaternion.Euler(50, -30, 0);
            var light = anchor.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, .796f, .6f);
            light.intensity = 1.2f;
            simple = TarkovLightingRig.Create(scene).GetComponent<EFT.Weather.TODSkySimple>();
            if (simple.LightSource != light) throw new InvalidOperationException("Unexpected SDK sun selection.");
        }
        // Factory-style ambient harmonics need the sun transform. Direct light
        // and shadows come from the single native RenderStack sun.
        var marker = simple.LightSource;
        marker.cullingMask = 0;
        marker.shadows = LightShadows.None;
        marker.enabled = false;
        Record(marker);
        foreach (var list in roots.SelectMany(g => g.GetComponentsInChildren<SceneLights>(true)))
        {
            if (list._lights == null) continue;
            list._lights = list._lights.Where(l => l && (!legacy || !l.transform.IsChildOf(legacy.transform))).ToArray();
            Record(list);
        }
        level.PrismPresetPrefab = null;
        level.AmbientMode = AmbientMode.Flat;
        level.SkyColor = new Color(.03f, .03f, .03f);
        level.AmbientIntensity = .6f;
        level.DirectionLightShadowForUnshadowedShaders = .832f;
        level.skybox = TarkovLightingRig.DefaultSkybox();
        RenderSettings.sun = null;
        RenderSettings.skybox = level.skybox;
        RenderSettings.ambientMode = level.AmbientMode;
        RenderSettings.ambientLight = level.SkyColor;
        RenderSettings.ambientIntensity = level.AmbientIntensity;
        Record(level);
        var directions = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true))
            .Where(l => l.enabled && l.type == LightType.Directional && l.cullingMask != 0 && l.gameObject.activeInHierarchy
                && (!legacy || !l.transform.IsChildOf(legacy.transform))).ToArray();
        foreach (var sun in directions)
            Debug.Log("Construct501 directional " + AnimationUtility.CalculateTransformPath(sun.transform, null));
        int lights = directions.Length;
        if (!simple.AmbientLight || !simple.enabled || !simple.gameObject.activeInHierarchy || lights != 0)
            throw new InvalidOperationException($"Ambient={simple.AmbientLight!=null} enabled={simple.enabled} active={simple.gameObject.activeInHierarchy} directional={lights}");
        foreach (var obsolete in simple.GetComponents<EFT.Weather.TodLightSetter>())
            Object.DestroyImmediate(obsolete);
        Debug.Log("[ConstructLighting] Factory ambient enabled, legacy weather editor-only, real sun supplied by RenderStack.");
    }
}
#endif
