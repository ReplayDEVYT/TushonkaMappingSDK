using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace TarkovSDK.Editor
{
    public class TarkovTimeOfDayWindow : EditorWindow
    {
        private string _gameData;
        private string _python;
        private bool _tools;

        [MenuItem("Tarkov SDK/Generation/Time/Time of Day \u2215 Weather...", priority = 109)]
        public static void Open()
        {
            var window = GetWindow<TarkovTimeOfDayWindow>(true, "Time of Day / Weather");
            window.minSize = new Vector2(460f, 340f);
        }

        private void OnEnable()
        {
            _gameData = EditorPrefs.GetString("TarkovSDK.GameData", "");
            _python = EditorPrefs.GetString("TarkovSDK.Python", "python");
        }

        private void OnGUI()
        {
            var scene = SceneManager.GetActiveScene();
            var active = TarkovRenderStack.Current(scene);
            bool legacy = TarkovRenderStack.HasLegacy(scene);
            EditorGUILayout.LabelField(scene.name, EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("The map stores one profile marker in its first scene. CustomMapLoader supplies the sky, weather and sun from the installed game at raid start.", MessageType.Info);
            if (legacy)
                EditorGUILayout.HelpBox("Selecting a profile archives the old rig as inactive EditorOnly content. You can undo the migration.", MessageType.Warning);

            DrawOption(scene, active, legacy, TarkovRenderStack.DynamicSky, "Outdoor (Dynamic Sky)",
                "Use the outdoor sky with changing light, clouds and atmospheric scattering.");
            DrawOption(scene, active, legacy, TarkovRenderStack.FactoryDay, "Factory Day (FactoryStaticSky)",
                "Use the daytime Factory rendering profile and its directional light. This selection does not set the raid clock.");

            if (active == TarkovRenderStack.DynamicSky)
            {
                EditorGUILayout.Space();
                if (GUILayout.Button(TarkovRainCover.FindInMap(scene) != null ? "Regenerate Rain Cover" : "Generate Rain Cover"))
                    TarkovRainCover.GenerateMenu();
            }

            // The ambient mixer extractor shares the game and Python paths.
            EditorGUILayout.Space();
            _tools = EditorGUILayout.Foldout(_tools, "Ambient audio extraction paths");
            if (_tools)
            {
                EditorGUI.BeginChangeCheck();
                _gameData = EditorGUILayout.TextField("EscapeFromTarkov_Data", _gameData);
                _python = EditorGUILayout.TextField("Python", _python);
                if (EditorGUI.EndChangeCheck())
                {
                    EditorPrefs.SetString("TarkovSDK.GameData", _gameData);
                    EditorPrefs.SetString("TarkovSDK.Python", _python);
                }
            }
        }

        private static void DrawOption(Scene scene, string active, bool legacy, string profile, string title, string info)
        {
            EditorGUILayout.Space();
            bool selected = active == profile && !legacy;
            using (new EditorGUI.DisabledScope(selected))
            {
                if (GUILayout.Button(selected ? title + " (selected)" : title))
                {
                    if (legacy && !EditorUtility.DisplayDialog("Migrate lighting",
                        "Archive the existing weather hierarchy, including its children, and clear the old LevelSettings skybox?",
                        "Migrate", "Cancel"))
                        return;
                    try
                    {
                        Selection.activeGameObject = TarkovRenderStack.Select(scene, profile, legacy);
                    }
                    catch (System.InvalidOperationException ex)
                    {
                        EditorUtility.DisplayDialog("RenderStack", ex.Message, "OK");
                    }
                }
            }
            EditorGUILayout.LabelField(info, EditorStyles.wordWrappedMiniLabel);
        }

        // runs Tools/WeatherExtract/extract_weather.py into Assets/TarkovSDK/Weather/Extracted with the
        // game folder and Python saved by this window; extraArgs e.g. "--mixer-only"
        public static bool RunExtractor(string progress, string extraArgs = "")
        {
            var gameData = EditorPrefs.GetString("TarkovSDK.GameData", "");
            var python = EditorPrefs.GetString("TarkovSDK.Python", "python");
            var script = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "Tools", "WeatherExtract", "extract_weather.py"));
            if (!File.Exists(script))
            {
                EditorUtility.DisplayDialog("Tarkov SDK", $"Extractor not found at {script}.", "OK");
                return false;
            }
            var output = Path.GetFullPath(TarkovWeatherBuilder.ExtractedFolder);
            Directory.CreateDirectory(output);
            var start = new ProcessStartInfo(python, $"\"{script}\" \"{gameData}\" \"{output}\" {extraArgs}")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            start.EnvironmentVariables["TARKOV_UNITY_DATA"] = EditorApplication.applicationContentsPath;
            start.EnvironmentVariables["TARKOV_SDK_ASSEMBLIES"] = Path.GetFullPath("Library/ScriptAssemblies");
            try
            {
                EditorUtility.DisplayProgressBar("Tarkov SDK", progress, 0.5f);
                using var process = Process.Start(start);
                string stdout = process.StandardOutput.ReadToEnd();
                string stderr = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    Debug.LogError($"[Tarkov SDK] Extraction failed:\n{stderr}\n{stdout}");
                    return false;
                }
                Debug.Log($"[Tarkov SDK] {stdout}");
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Tarkov SDK] Could not run '{python}': {e.Message}. Install Python 3 and run: pip install UnityPy TypeTreeGeneratorAPI " +
                               "(set the game folder and Python in Tarkov SDK > Generation > Time > Time of Day / Weather...)");
                return false;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.Refresh();
            }
        }
    }
}
