using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TarkovSDK.Editor
{
    // These scripts are still used by 2022 authoring scenes and the SDK preview.
    // They have no matching runtime component in 48982. Remove only from the copy
    // Unity serializes for an SDK map, never from the mapper's open scene.
    internal sealed class TarkovSceneBuildProcessor : IProcessSceneWithReport
    {
        internal static bool BuildingMap { get; set; }
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (!BuildingMap) return;
            int removed = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (script is EFT.Weather.TodLightSetter || script is SnowWetRenderer ||
                        script is WinterEventVisual)
                    {
                        Object.DestroyImmediate(script);
                        removed++;
                    }
                }
            }

            if (removed != 0)
                Debug.Log($"[Tarkov SDK] {scene.name}: omitted {removed} legacy weather component(s) from the bundle.");
        }
    }
}
