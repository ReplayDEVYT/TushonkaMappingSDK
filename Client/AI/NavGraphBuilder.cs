using System;
using System.Collections.Generic;
using System.Diagnostics;
using EFT.Game.Spawning;
using Il2CppInterop.Runtime;
using Native = Il2CppSystem.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace mizmii.CustomMapLoader.AI
{
    // Builds everything AICoversData.RestoreData would normally restore from baked data:
    //   voxel grid -> cover points + ways + core points -> door links, loot and exfil AI points
    //   -> patrol routes for zones without authored ones -> cover cache
    //
    // Generation approach ported from ManimalIcebreaker (CoverScanner, PatrolScanner, DoorScanner,
    // LootScanner and the RestoreData fallback in RaidFixPatches), used with the author's permission.
    internal static class NavGraphBuilder
    {
        // Generate the graph in .NET lists, then hand the game its own native containers.
        internal static Native.List<T> ToNative<T>(this IEnumerable<T> items)
        {
            var result = items is ICollection<T> known ? new Native.List<T>(known.Count) : new Native.List<T>();
            foreach (var item in items)
                result.Add(item);
            return result;
        }

        public static bool Build(AICoversData covers)
        {
            var sw = Stopwatch.StartNew();
            // Unity 6 exposes the native triangulation overload in the game interop.
            // Some 5.x raid paths create AICoversData without its baked children.
            if (covers.AICorePointsHolder == null)
                covers.AICorePointsHolder = UnityEngine.Object.FindObjectOfType<AICorePointHolder>() ??
                                            covers.gameObject.AddComponent<AICorePointHolder>();
            if (covers.Voxels == null)
                covers.Voxels = UnityEngine.Object.FindObjectOfType<AIVoxelesData>() ??
                                covers.gameObject.AddComponent<AIVoxelesData>();
            if (covers.Patrols == null)
                covers.Patrols = UnityEngine.Object.FindObjectOfType<AIPatrolsData>() ??
                                 covers.gameObject.AddComponent<AIPatrolsData>();
            HealHolders(covers);
            EnsureCollections(covers);
            if (!TryNavBounds(covers, out var min, out var max, out var first))
            {
                Plugin.LogSource.LogError("No accessible baked NavMesh found near this map's spawn points or zones. Check the SDK bake and map placement.");
                return false;
            }

            if (!BuildVoxelGrid(covers, min, max))
                return false;

            CoverGenerator.Generate(covers, min, max, first);
            PatrolGenerator.Generate(covers);

            // the last thing RestoreData does; every bot activation reads this cache
            covers._cache = new AICoversDataCache(covers);
            covers._lastId = MaxPointId(covers) + 1;

            Plugin.LogSource.LogInfo($"AI navigation data generated in {sw.ElapsedMilliseconds} ms: {covers.Points.Count} cover points, " +
                                     $"{covers.AICorePointsHolder.CorePoints.Count} core points, {covers.Voxels.VoxelsList.Count} voxels");
            return true;
        }

        // Unity stripped Triangulate in the SPT 5 player. The graph only needs
        // the walkable extent and one real position for the fallback core.
        // Start on all spawn islands, then follow adjacent cells on every floor.
        private static bool TryNavBounds(AICoversData covers, out Vector3 min, out Vector3 max, out Vector3 first)
        {
            const float stride = 12f, height = 8f;
            const float radius = 9.5f; // exceeds the half diagonal of a 12 x 8 x 12 cell
            var pending = new Queue<(int X, int Y, int Z)>();
            var seen = new HashSet<(int, int, int)>();
            void Enqueue(int x, int y, int z)
            {
                if (seen.Add((x, y, z)))
                    pending.Enqueue((x, y, z));
            }
            void Seed(Vector3 pos, float range)
            {
                if (!NavMesh.SamplePosition(pos, out var hit, range, NavMesh.AllAreas))
                    return;
                var p = hit.position;
                Enqueue(Mathf.RoundToInt(p.x / stride), Mathf.RoundToInt(p.y / height), Mathf.RoundToInt(p.z / stride));
            }

            foreach (var spawn in UnityEngine.Object.FindObjectsOfType<SpawnPointMarker>())
                Seed(spawn.transform.position, stride);
            foreach (var zone in UnityEngine.Object.FindObjectsOfType<BotZone>())
                Seed(zone.transform.position, 2f * stride);
            foreach (var core in UnityEngine.Object.FindObjectsOfType<AICorePoint>())
                Seed(core.transform.position, stride);
            // A scene can have a baked surface before the game creates its
            // spawn markers. Only actual hits on the active NavMesh are used.
            try
            {
                foreach (var data in Resources.FindObjectsOfTypeAll<NavMeshData>())
                {
                    if (data == null)
                        continue;
                    var bounds = data.sourceBounds;
                    var range = Mathf.Clamp(bounds.extents.magnitude, stride, 256f);
                    Seed(data.position + data.rotation * bounds.center, range);
                }
            }
            catch (Exception e)
            {
                Plugin.LogSource.LogWarning($"NavMeshData unavailable, sampling from scene markers instead: {e.Message}");
            }
            if (pending.Count == 0)
                Seed(covers.transform.position, 100f);

            bool found = false;
            min = max = first = Vector3.zero;
            while (pending.Count > 0)
            {
                if (seen.Count > 100000)
                    throw new InvalidOperationException("The walkable area exceeds the SDK's AI grid limit.");
                var (x, y, z) = pending.Dequeue();
                if (!NavMesh.SamplePosition(new Vector3(x * stride, y * height, z * stride), out var hit, radius, NavMesh.AllAreas))
                    continue;
                if (!found)
                {
                    min = max = first = hit.position;
                    found = true;
                }
                min = Vector3.Min(min, hit.position);
                max = Vector3.Max(max, hit.position);
                Enqueue(x - 1, y, z);
                Enqueue(x + 1, y, z);
                Enqueue(x, y - 1, z);
                Enqueue(x, y + 1, z);
                Enqueue(x, y, z - 1);
                Enqueue(x, y, z + 1);
            }
            var margin = new Vector3(stride * 0.5f, height * 0.5f, stride * 0.5f);
            min -= margin;
            max += margin;
            return found;
        }

        // Every retail map has an AIDoorsHolder (the baked door links' parent); SDK maps have none. The game
        // doesn't need it, but mods do: Waypoints' DoorLinkPatch (a BotsController.Init postfix) parents the
        // links it makes under FindObjectOfType<AIDoorsHolder>() unchecked, so a custom map with a locked or
        // breachable door failed to start a raid. RestoreData runs inside BotsController.Init, before it.
        public static void EnsureDoorsHolder()
        {
            if (UnityEngine.Object.FindObjectOfType<AIDoorsHolder>() != null)
                return;
            var holder = new GameObject("AIDoorsHolder").AddComponent<AIDoorsHolder>();
            holder.DoorsLinks = new Native.List<NavMeshDoorLink>();
        }

        private static int MaxPointId(AICoversData covers)
        {
            int max = 0;
            foreach (var p in covers.Points)
                if (p.Id > max)
                    max = p.Id;
            return max;
        }

        private static void EnsureCollections(AICoversData covers)
        {
            if (covers.Points == null) covers.Points = new Native.List<GroupPoint>();
            if (covers.Ways == null) covers.Ways = new Native.List<GroupPointWay>();
            if (covers.Pathes == null) covers.Pathes = new Native.List<GroupPointPath>();
        }

        // Holders created by CreateOrFind, or deserialized from SDK stubs, can carry null lists that
        // game code iterates without checks (an AIPlaceInfoHolder with null Places stalls every
        // rogue brain). Initialise the collections the game reads during startup.
        private static void HealHolders(AICoversData covers)
        {
            // IL2CPP exposes fields through the generated properties. Only initialise missing
            // collections; leave any authored core points and routes intact.
            if (covers.AICorePointsHolder != null)
                covers.AICorePointsHolder.CorePoints ??= new Native.List<AICorePoint>();
            if (covers.AIPlaceInfoHolder != null)
                covers.AIPlaceInfoHolder.Places ??= new Native.List<AIPlaceInfo>();
            if (covers.AIManualPointsHolder != null)
                covers.AIManualPointsHolder.ManualPoints ??= new Native.List<GroupPoint>();
            if (covers.AIMinesPositions != null)
            {
                covers.AIMinesPositions.Mines ??= new Native.List<AIMinePoint>();
                covers.AIMinesPositions._minesSimple ??= new Native.List<AIMinePoint>();
                covers.AIMinesPositions._minesPrewarm ??= new Native.List<AIMinePoint>();
            }
            if (covers.AIDangerPlacesHolder != null)
                covers.AIDangerPlacesHolder.PlacesToAvoid ??= new Native.List<AIDangerPlace>();
            if (covers.Patrols != null)
            {
                covers.Patrols.ContainerLootPoints ??= new Native.List<AILootPoint>();
                covers.Patrols.SimpleLootPoints ??= new Native.List<AILootPoint>();
                covers.Patrols.LootPointClusters ??= new Native.List<AILootPointsCluster>();
                covers.Patrols.ExfiltrationPoints ??= new Native.List<AIExfiltrationPoint>();
            }
            if (covers.Voxels != null)
                covers.Voxels.VoxelsList ??= new Native.List<NavGraphVoxelSimple>();
            var doors = UnityEngine.Object.FindObjectOfType<AIDoorsHolder>();
            if (doors != null)
                doors.DoorsLinks ??= new Native.List<NavMeshDoorLink>();
            if (covers.EntranceInfo == null)
                covers.EntranceInfo = UnityEngine.Object.FindObjectOfType<BotZoneEntranceInfo>();
            if (covers.EntranceInfo != null)
                covers.EntranceInfo.EntranceList ??= new Native.List<BotZoneEntrance>();
        }

        private static bool BuildVoxelGrid(AICoversData covers, Vector3 min, Vector3 max)
        {
            var vox = covers.Voxels;
            if (vox == null)
            {
                Plugin.LogSource.LogError("No AIVoxelesData on the map; cannot build AI data.");
                return false;
            }

            min -= new Vector3(10f, 5f, 10f);
            max += new Vector3(10f, 5f, 10f);
            int nx = Mathf.Max(1, Mathf.CeilToInt((max.x - min.x) / 10f));
            int ny = Mathf.Max(1, Mathf.CeilToInt((max.y - min.y) / 5f));
            int nz = Mathf.Max(1, Mathf.CeilToInt((max.z - min.z) / 10f));
            if ((long)nx * ny * nz > 60000)
            {
                // voxel ids are ushort-sized in the game
                Plugin.LogSource.LogError($"Navmesh bounds too large for the AI voxel grid ({nx}x{ny}x{nz} cells). Keep maps within ~2.4 km² and ~150 m of height.");
                return false;
            }

            vox.MinVoxelesValues = min;
            // not a world position: RestoreData sizes the array from these, so they are cell counts
            vox.MaxVoxelesValues = new Vector3(nx, ny, nz);
            vox.MaxX = nx;
            vox.MaxY = ny;
            vox.MaxZ = nz;
            var cells = Il2CppSystem.Array.CreateInstance(Il2CppType.Of<NavGraphVoxelSimple>(), nx, ny, nz);
            vox.VoxelesArray = cells;
            vox.VoxelsList = new Native.List<NavGraphVoxelSimple>(nx * ny * nz);
            int id = 1;
            for (int x = 0; x < nx; x++)
                for (int y = 0; y < ny; y++)
                    for (int z = 0; z < nz; z++)
                    {
                        // cell origin; the baked convention puts the centre at origin + (5, 2.5, 5)
                        var cell = new NavGraphVoxelSimple(min + new Vector3(x * 10f, y * 5f, z * 10f), x, y, z, id++);
                        cell.DoorLinks = new Native.List<NavMeshDoorLink>();
                        cells.SetValue(cell, x, y, z);
                        vox.VoxelsList.Add(cell);
                    }
            Plugin.Verbose($"[AI] voxel grid {nx}x{ny}x{nz} over navmesh bounds {min}..{max}");
            return true;
        }

        // same double-int-cast floor the game uses in GetIndexes, clamped like GetVoxelSafe
        internal static (int, int, int) CellIndex(AIVoxelesData vox, Vector3 pos)
        {
            int ix = Mathf.Clamp((int)((float)(int)(pos.x - vox.MinVoxelesValues.x) / 10f), 0, vox.MaxX - 1);
            int iy = Mathf.Clamp((int)((float)(int)(pos.y - vox.MinVoxelesValues.y) / 5f), 0, vox.MaxY - 1);
            int iz = Mathf.Clamp((int)((float)(int)(pos.z - vox.MinVoxelesValues.z) / 10f), 0, vox.MaxZ - 1);
            return (ix, iy, iz);
        }

        internal static AICorePoint NearestCore(IEnumerable<AICorePoint> cores, Vector3 pos)
        {
            AICorePoint best = null;
            float bestD = float.MaxValue;
            foreach (var c in cores)
            {
                if (c == null)
                    continue;
                float d = (c.Position - pos).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        internal static float PathLength(NavMeshPath path)
        {
            float len = 0f;
            var c = path.corners;
            for (int i = 1; i < c.Length; i++)
                len += Vector3.Distance(c[i - 1], c[i]);
            return len;
        }
    }
}
