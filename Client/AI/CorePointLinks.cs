using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using UnityEngine;
using UnityEngine.AI;

namespace mizmii.CustomMapLoader.AI
{
    // BotZone.Init restores patrols by ID; the spawn validator runs immediately
    // afterwards. Waiting until BotOwner.Create leaves both with the SDK's ID 0.
    internal static class CorePointLinks
    {
        internal static void Bind(BotZone zone, BotsController controller)
        {
            var covers = controller.CoversData;
            if (covers == null)
            {
                covers = AICoversData.CreateOrFind(true);
                controller._coversData = covers;
            }
            if (covers == null)
                throw new InvalidOperationException($"No AI cover data available for zone '{zone.name}'.");

            var holder = covers.AICorePointsHolder;
            if ((holder?.CorePoints?.Count ?? 0) == 0 && (covers.Points?.Count ?? 0) == 0)
            {
                // A custom map may reach this stage without a RestoreData call.
                // Use the very same generator, on the controller's actual scene data.
                Plugin.LogSource.LogInfo($"AI graph empty before BotZone.Init for '{zone.name}', generating from the active NavMesh.");
                NavGraphBuilder.EnsureDoorsHolder();
                if (!NavGraphBuilder.Build(covers))
                    return;
                holder = covers.AICorePointsHolder;
            }
            if ((holder?.CorePoints?.Count ?? 0) == 0)
            {
                Plugin.LogSource.LogError($"AI zone '{zone.name}' has no usable core point holder after cover restoration.");
                return;
            }

            var cores = holder.CorePoints.Where(core => core != null && core.Id > 0)
                .Select(core => (Core: core, Position: core.Position, Id: core.Id)).ToArray();
            var known = new HashSet<int>(cores.Select(c => c.Id));
            var path = new NavMeshPath();

            AICorePoint ReachableCore(Vector3 position)
            {
                if (!NavMesh.SamplePosition(position, out var from, 2f, NavMesh.AllAreas))
                    return null;
                // Lateral proximity alone can pick a core across the ceiling.
                var candidates = cores.OrderBy(c =>
                {
                    var delta = c.Position - from.position;
                    return delta.sqrMagnitude + 8f * delta.y * delta.y;
                });
                foreach (var candidate in candidates)
                    if (NavMesh.CalculatePath(from.position, candidate.Position, NavMesh.AllAreas, path) &&
                        path.status == NavMeshPathStatus.PathComplete)
                        return candidate.Core;
                return null;
            }

            int spawnTotal = 0, spawns = 0, patrolTotal = 0, patrols = 0;
            foreach (var marker in zone.SpawnPointMarkers)
            {
                spawnTotal++;
                var point = marker?._spawnPoint;
                if (point == null)
                    continue;
                if (!known.Contains(point.CorePointId))
                {
                    var core = ReachableCore(marker.transform.position);
                    if (core == null)
                        continue;
                    point.CorePointId = core.Id;
                }
                spawns++;
            }

            void BindPatrol(PatrolPoint point)
            {
                patrolTotal++;
                if (point == null)
                    return;
                if (!known.Contains(point.CorePointId))
                {
                    var core = ReachableCore(point.transform.position);
                    if (core == null)
                        return;
                    point.SetCorePoint(core);
                    point._corePointId = core.Id;
                }
                patrols++;
            }

            foreach (var route in zone.PatrolWays)
            {
                if (route == null || route.Points == null)
                    continue;
                foreach (var point in route.Points)
                {
                    BindPatrol(point);
                    if (point == null || point.subPoints == null)
                        continue;
                    foreach (var child in point.subPoints)
                        BindPatrol(child);
                }
            }
            string message = $"AI core links for '{zone.name}': {cores.Length} cores, {spawns}/{spawnTotal} spawn markers, " +
                             $"{patrols}/{patrolTotal} patrol points including subpoints.";
            if (spawns == spawnTotal && patrols == patrolTotal)
                Plugin.LogSource.LogInfo(message);
            else
                Plugin.LogSource.LogWarning(message + " Unreachable points left for native validation.");
        }
    }
}
