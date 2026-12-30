using System;
using UnityEditor;
using UnityEngine;

namespace TarkovSDK.Editor
{
    // Use in a disposable checkout. As with Build Map in the inspector, Prepare
    // saves the map scenes. The asset's deploy flag is never honored by CI.
    public static class TarkovBatchBuild
    {
        public static void Build()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Run with -batchmode -quit.");

            var args = Environment.GetCommandLineArgs();
            string Option(string name)
            {
                int i = Array.IndexOf(args, name);
                if (i < 0) return null;
                if (i + 1 == args.Length || args[i + 1].StartsWith("-"))
                    throw new ArgumentException("Missing value for " + name);
                return args[i + 1];
            }

            var path = Option("-sdkMap") ?? throw new ArgumentException("Specify -sdkMap Assets/Maps/<id>/<id>.asset");
            var asset = AssetDatabase.LoadAssetAtPath<TarkovMapDefinition>(path);
            if (asset == null)
                throw new ArgumentException("Not a Map Definition: " + path);

            var map = UnityEngine.Object.Instantiate(asset);
            try
            {
                map.DeployToGame = false;
                map.SptRoot = Option("-sdkRoot") ?? map.SptRoot;
                map.OutputFolder = Option("-sdkOutput") ?? map.OutputFolder;
                map.CreatePackage = Array.IndexOf(args, "-sdkPackage") >= 0;
                if (!TarkovMapBuilder.Build(map))
                    throw new InvalidOperationException("Failed to build " + path + ". See the Unity log.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(map);
            }
        }
    }
}
