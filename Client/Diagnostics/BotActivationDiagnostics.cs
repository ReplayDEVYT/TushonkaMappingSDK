using System;
using System.Reflection;
using EFT;
using HarmonyLib;
using mizmii.CustomMapLoader.Loading;
using SPTushonka.Reflection.Patching;

namespace mizmii.CustomMapLoader.Diagnostics
{
    // The catch block is native code in IL2CPP. Observe the final state without changing it.
    internal sealed class BotActivationDiagnostics : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotOwner), nameof(BotOwner.Activate), Type.EmptyTypes);

        [PatchPostfix]
        private static void Postfix(BotOwner __instance)
        {
            if (!Plugin.RaidDiagnostics.Value || __instance == null || !MapRegistry.IsCustomMapActive()) return;
            if (__instance.BotState == EBotState.ActiveFail)
                Plugin.LogSource.LogWarning("Custom map: bot activation ended in ActiveFail.");
        }
    }
}
