using EFT.Weather;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TarkovSDK.Editor
{
    // Existing 2022 scenes can still be inspected and built without migration.
    public static class TarkovLightingRig
    {
        public static TODSkySimple Find(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (TarkovRenderStack.IsArchived(root)) continue;
                var sky = root.GetComponentInChildren<TODSkySimple>(true);
                if (sky != null) return sky;
            }
            return null;
        }

        public static GameObject Create(Scene scene) =>
            TarkovRenderStack.Select(scene, TarkovRenderStack.FactoryDay);

        // Unity's procedural sky, bundled with the map (retail maps use their own cubemap skyboxes,
        // which the SDK cannot reference); LevelSettings.skybox sets it in game
        public static Material DefaultSkybox()
        {
            const string path = "Assets/TarkovSDK/Materials/SDK_Skybox.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null)
                return material;
            var shader = Shader.Find("Skybox/Procedural");
            if (shader == null)
                return null;
            System.IO.Directory.CreateDirectory("Assets/TarkovSDK/Materials");
            material = new Material(shader) { name = "SDK_Skybox" };
            material.SetFloat("_SunSize", 0.03f);
            material.SetFloat("_AtmosphereThickness", 1f);
            material.SetColor("_SkyTint", new Color(0.5f, 0.5f, 0.5f));
            material.SetColor("_GroundColor", new Color(0.37f, 0.35f, 0.34f));
            material.SetFloat("_Exposure", 1f);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
    }
}
