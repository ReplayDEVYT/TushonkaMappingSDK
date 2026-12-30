using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TarkovSDK.Editor
{
    // Match the native Meta XR Audio 1.103.0 used by the game. The two stock
    // packages depend on removed Unity APIs; resolve their embedded copies.
    public static class TarkovMetaXrPackage
    {
        public const string PackageName = "com.meta.xr.sdk.audio";
        public const string Version = "71.0.0";

        [MenuItem("Tarkov SDK/Install Packages/Meta XR Audio SDK (71.0.0)", priority = 220)]
        private static void InstallMenu() => EditorApplication.delayCall += Install;

        public static void Install()
        {
            if (TarkovAcoustics.Available && TarkovPolybrush.Available)
            {
                Debug.Log("[Tarkov SDK] Meta XR Audio and Polybrush are already available.");
                return;
            }

            var script = Path.GetFullPath("../../Tools/UnityPackages/prepare.py");
            if (!File.Exists(script))
            {
                EditorUtility.DisplayDialog("Tarkov SDK", "Open the project from the full SDK checkout. Missing " + script, "OK");
                return;
            }

            var python = EditorPrefs.GetString("TarkovSDK.Python", "python");
            if (!EditorUtility.DisplayDialog("Tarkov SDK",
                "Download Meta XR Audio and Polybrush from their official registries and prepare them for Unity 6? " +
                "Requires Python 3.12 or newer. Unity will recompile the project.", "Prepare packages", "Cancel"))
                return;
            try
            {
                EditorUtility.DisplayProgressBar("Tarkov SDK", "Preparing editor packages", 0.5f);
                var start = new System.Diagnostics.ProcessStartInfo(python, $"\"{script}\" --project \"{Path.GetFullPath(".")}\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
                };
                using (var process = System.Diagnostics.Process.Start(start))
                {
                    string errors = process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    if (process.ExitCode != 0)
                        throw new InvalidOperationException(errors);
                }
                UnityEditor.PackageManager.Client.Resolve();
            }
            catch (Exception e)
            {
                Debug.LogError("[Tarkov SDK] Failed to prepare packages. See Tools/UnityPackages/README.md. " + e.Message);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
