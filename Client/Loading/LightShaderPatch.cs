using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace mizmii.CustomMapLoader.Loading
{
    // Unity 6 AreaLight now owns its source material. Only AdvancedLight
    // still expects a serialized shader reference from the map.
    internal class LightShaderPatch : ModulePatch
    {
        private static readonly Dictionary<string, Shader> Found = new Dictionary<string, Shader>();
        private readonly MethodBase _target;

        private LightShaderPatch(MethodBase target)
        {
            _target = target;
        }

        public static LightShaderPatch[] ForAllLights() => new[]
        {
            new LightShaderPatch(AccessTools.Method(typeof(AdvancedLight), "Initialize")),
        };

        protected override MethodBase GetTargetMethod() => _target;

        [PatchPrefix]
        private static bool Prefix(AdvancedLight __instance)
        {
            if (__instance.Shader != null || !MapRegistry.IsCustomScene(__instance.gameObject.scene))
                return true;
            __instance.Shader = Find("CustomLights/Light");
            if (__instance.Shader != null) return true;
            return Disable(__instance);
        }

        private static bool Disable(MonoBehaviour light)
        {
            light.enabled = false;
            return false;
        }

        private static Shader Find(string name)
        {
            if (Found.TryGetValue(name, out var shader) && shader != null)
                return shader;
            shader = Shader.Find(name);
            if (shader == null)
                Plugin.LogSource.LogError($"Shader '{name}' not found; lights that need it are disabled on this map.");
            return Found[name] = shader;
        }
    }
}
