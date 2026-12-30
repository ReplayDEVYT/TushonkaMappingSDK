using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.Weather;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TarkovSDK.Editor
{
    // Only the root's name crosses the bundle boundary. The installed client
    // provides the matching RenderStack, cameras, weather and directional light.
    public static class TarkovRenderStack
    {
        private const string Prefix = "SDK_RenderStack_";
        public const string FactoryDay = Prefix + "FactoryDay";
        public const string DynamicSky = Prefix + "DynamicSky";
        private const string Change = "Select RenderStack profile";
        private static readonly string[] Labels = { "Outdoor (Dynamic Sky)", "Factory Day (FactoryStaticSky)" };

        internal static string Popup(string value)
        {
            int index = EditorGUILayout.Popup("RenderStack", value == FactoryDay ? 1 : 0, Labels);
            return index == 1 ? FactoryDay : DynamicSky;
        }

        internal static bool IsMarker(GameObject go) => go.name.StartsWith(Prefix, StringComparison.Ordinal);

        public static string Current(Scene scene)
        {
            var roots = scene.GetRootGameObjects().Where(IsMarker).ToArray();
            return roots.Length == 1 && MarkerError(roots[0]) == null ? roots[0].name : null;
        }

        private static string MarkerError(GameObject go)
        {
            if (go.name != FactoryDay && go.name != DynamicSky)
                return $"Unknown RenderStack marker '{go.name}'. Choose a supported profile.";
            if (go.transform.parent != null || !go.activeSelf || go.CompareTag("EditorOnly") ||
                (go.hideFlags & HideFlags.DontSave) != 0)
                return $"'{go.name}' must be an active, saved root in the first scene.";
            if (go.transform.childCount != 0 || go.GetComponents<Component>().Length != 1)
                return $"'{go.name}' must be empty. Move other objects and components out of the marker.";
            return null;
        }

        private static GameObject[] Markers(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(g => g.GetComponentsInChildren<Transform>(true))
            .Where(t => t.name.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(t => t.gameObject).ToArray();

        internal static bool IsArchived(GameObject root) => root.CompareTag("EditorOnly") && !root.activeSelf;

        private static IEnumerable<GameObject> LegacyRoots(Scene scene) => scene.GetRootGameObjects()
            .Where(root => !IsArchived(root) && (root.name == TarkovWeatherBuilder.RootName ||
                root.GetComponentInChildren<TODSkySimple>(true) != null ||
                root.GetComponentInChildren<TOD_Sky>(true) != null));

        internal static bool HasLegacy(Scene scene) => LegacyRoots(scene).Any();

        // Check before Gather moves any roots or Prepare saves a partially converted map.
        internal static string MapError(IList<Scene> scenes)
        {
            var markers = scenes.SelectMany(Markers).ToArray();
            if (markers.Length == 0) return null; // Legacy maps can still be opened and exported.
            if (markers.Length != 1 || markers[0].scene != scenes[0])
                return "Keep exactly one RenderStack marker in the first map scene.";
            if (scenes.Any(HasLegacy))
                return "A legacy sky still exists alongside RenderStack. Use Time of Day / Weather to migrate it.";
            return MarkerError(markers[0]);
        }

        public static string Error(Scene scene)
        {
            var markers = Markers(scene);
            if (markers.Length != 1)
                return "Select exactly one RenderStack profile in the first map scene.";
            string problem = MarkerError(markers[0]);
            if (problem != null) return problem;
            if (HasLegacy(scene))
                return "A legacy sky still exists alongside RenderStack. Use Time of Day / Weather to migrate it.";
            return null;
        }

        // Preserve the entire old hierarchy for rollback. Never archive an
        // arbitrary map root that happens to contain someone else's weather.
        public static GameObject Select(Scene scene, string marker, bool replaceLegacy = false)
        {
            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("Open a map scene before choosing a profile.");
            if (marker != FactoryDay && marker != DynamicSky)
                throw new ArgumentException("Unsupported RenderStack profile.", nameof(marker));

            var existing = Markers(scene);
            if (existing.Length > 1)
                throw new InvalidOperationException("Remove duplicate RenderStack markers before switching profiles.");
            var current = existing.SingleOrDefault();
            if (current != null && MarkerError(current) is string issue)
                throw new InvalidOperationException(issue);

            var legacy = LegacyRoots(scene).ToArray();
            if (legacy.Length != 0 && !replaceLegacy)
                throw new InvalidOperationException("Use Time of Day / Weather to migrate this legacy sky explicitly.");
            foreach (var root in legacy)
                if ((root.name != TarkovWeatherBuilder.RootName &&
                    (root.name != "Weather" || root.GetComponent<TODSkySimple>() == null)) ||
                    root.GetComponentInChildren<LevelSettings>(true) != null ||
                    root.GetComponentInChildren<LocationScene>(true) != null)
                    throw new InvalidOperationException($"Separate the legacy sky on '{root.name}' from map content before migrating.");

            if (current != null && current.name == marker && legacy.Length == 0)
                return current;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Change);
            foreach (var root in legacy)
            {
                Undo.RecordObject(root, Change);
                root.SetActive(false);
                root.tag = "EditorOnly";
                root.name = "EditorOnly_Legacy_" + root.name;
            }

            if (current == null)
            {
                current = new GameObject(marker);
                SceneManager.MoveGameObjectToScene(current, scene);
                Undo.RegisterCreatedObjectUndo(current, Change);
            }
            else
            {
                Undo.RecordObject(current, Change);
                current.name = marker;
            }

            foreach (var level in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<LevelSettings>(true)))
            {
                if (level.skybox == null) continue;
                Undo.RecordObject(level, Change);
                level.skybox = null;
                EditorUtility.SetDirty(level);
            }
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            return current;
        }

        internal static void Prepare(Scene scene, bool first, TarkovScenePreparer.Report report)
        {
            var markers = Markers(scene);
            if (!first)
            {
                if (markers.Length != 0)
                    report.Errors.Add($"{scene.name}: move the RenderStack marker into the first map scene.");
                return;
            }
            if (markers.Length == 0)
            {
                if (HasLegacy(scene))
                {
                    report.Warnings.Add($"{scene.name}: legacy lighting retained. Use Time of Day / Weather to migrate to RenderStack.");
                    return;
                }
                Select(scene, DynamicSky);
                report.Warnings.Add($"{scene.name}: added Outdoor (Dynamic Sky). Change the profile in Time of Day / Weather.");
            }
            string issue = Error(scene);
            if (issue != null)
                report.Errors.Add($"{scene.name}: {issue}");
        }
    }
}
