using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT.Game.Spawning;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using mizmii.CustomMapLoader.Loading;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using Object = UnityEngine.Object;

namespace mizmii.CustomMapLoader.AI
{
    // Older SDK scenes serialised BotZone's public PatrolWays, SpawnPointMarkers
    // and UnSpawnPoints. The new game reads underscore-prefixed backing fields.
    // Link existing objects before EFT builds its spawn collection and caches
    // the zone's ISpawnPoint array. EFT still creates any genuinely absent IDs.
    internal sealed class ZoneSpawnCollectionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(SpawnPointsCollection), nameof(SpawnPointsCollection.CreateFromScene));

        [PatchPrefix]
        private static void Prefix(Il2CppReferenceArray<SpawnPointParams> parameters)
        {
            if (MapRegistry.IsCustomMapActive())
                BotZoneInitPatch.RestoreAll(parameters);
        }
    }

    internal sealed class BotZoneInitPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotZone), nameof(BotZone.Init));

        [PatchPrefix]
        private static void Prefix(BotZone __instance, EFT.BotsController botsController)
        {
            if (!MapRegistry.IsCustomMapActive())
                return;
            // Some raid modes rebuild marker lists when fixing spawn parameters.
            if (NeedsRepair(__instance))
                RestoreAll();
            if (Plugin.GenerateAiData.Value)
                CorePointLinks.Bind(__instance, botsController);
            Plugin.LogSource.LogInfo($"AI zone '{__instance.name}' before Init: {__instance._spawnPointMarkers?.Count ?? 0} markers, " +
                                     $"{__instance._patrolWays?.Length ?? 0} patrol routes, {__instance._unSpawnPoints?.Length ?? 0} unspawn points.");
        }

        private static bool NeedsRepair(BotZone zone) =>
            zone._spawnPointMarkers == null || zone._spawnPointMarkers.Count == 0 ||
            zone._patrolWays == null || zone._patrolWays.Length == 0 || zone._unSpawnPoints == null;

        internal static void RestoreAll(Il2CppReferenceArray<SpawnPointParams> parameters = null)
        {
            var zones = Object.FindObjectsOfType<BotZone>();
            if (!zones.Any(NeedsRepair))
                return;
            if (parameters == null && Singleton<IBotGame>.Instantiated)
                parameters = Singleton<IBotGame>.Instance?.Location?.SpawnPointParams;
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            if (parameters != null)
                foreach (var p in parameters)
                    if (p != null && !string.IsNullOrEmpty(p.Id))
                        names[p.Id] = p.BotZoneName;

            var markers = Object.FindObjectsOfType<SpawnPointMarker>();
            foreach (var zone in zones)
            {
                if (!NeedsRepair(zone))
                    continue;
                if (zone._spawnPointMarkers == null || zone._spawnPointMarkers.Count == 0)
                {
                    var assigned = new List<SpawnPointMarker>();
                    foreach (var marker in markers)
                    {
                        var point = marker._spawnPoint;
                        if (point == null)
                            continue;
                        bool belongs;
                        if (point.Id != null && names.TryGetValue(point.Id, out var zoneName))
                            belongs = string.Equals(zoneName, zone.name, StringComparison.OrdinalIgnoreCase);
                        else if (point.BotZone != null)
                            belongs = point.BotZone == zone;
                        else
                            belongs = marker.GetComponentInParent<BotZone>() == zone;
                        if (!belongs)
                            continue;
                        point.BotZone = zone;
                        assigned.Add(marker);
                    }
                    zone._spawnPointMarkers = assigned.ToNative();
                    zone._spawnPoints = null; // invalidate the result of an early SpawnPoints getter
                    zone.HasPmcBotSpawns = assigned.Any(m => (m._spawnPoint.Categories & ESpawnCategoryMask.BotPmc) != 0);
                    zone.HasSeason01BotSpawns = assigned.Any(m => (m._spawnPoint.Categories & ESpawnCategoryMask.Season01) != 0);
                }
                if (zone._unSpawnPoints == null || zone._unSpawnPoints.Length == 0)
                    zone._unSpawnPoints = zone.GetComponentsInChildren<UnspawnPoint>(true).ToArray();
                if (zone._patrolWays == null || zone._patrolWays.Length == 0)
                {
                    var routes = zone.GetComponentsInChildren<PatrolWay>(true);
                    foreach (var route in routes)
                    {
                        if (route.Points == null || route.Points.Count == 0)
                            route.EditorInitPoints();
                        foreach (var point in route.Points)
                            if (point != null)
                                point.subPoints ??= new Il2CppSystem.Collections.Generic.List<PatrolPoint>();
                    }
                    zone._patrolWays = routes.ToArray();
                }
                Plugin.LogSource.LogInfo($"Restored AI links for '{zone.name}': {zone._spawnPointMarkers.Count}/{markers.Length} markers, " +
                                         $"{zone._patrolWays.Length} patrol routes, {names.Count} exported parameters.");
            }
        }
    }
}
