using System;
using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Shared floor, obstacle and actor clearance for offline and network loot.</summary>
    public static class LootSpawnPlacement
    {
        public const float Clearance = .9f, WallMargin = 1f, MinimumPlayerDistance = 2.5f;
        private static readonly Collider[] overlapBuffer = new Collider[4];

        public static bool TrySelectBatch(Collider floor, IReadOnlyList<Vector3> players, IReadOnlyList<Vector3> pickups,
            int seed, int count, out Vector3[] positions, out Vector3[] candidates, int activeIslandIndex)
        {
            positions = candidates = Array.Empty<Vector3>();
            if (floor == null || players == null || pickups == null || count < 1 || count > 4) return false;
            var reserved = new List<Vector3>(pickups);
            var planned = new Vector3[count];
            var random = new System.Random(seed);
            for (var i = 0; i < count; i++)
            {
                if (!TrySelect(floor, players, reserved, i == 0 ? seed : random.Next(), out planned[i], out candidates, activeIslandIndex))
                    return false;
                reserved.Add(planned[i]);
            }
            positions = planned;
            return true;
        }

        public static bool TrySelect(Collider floor, IReadOnlyList<Vector3> players, IReadOnlyList<Vector3> pickups,
            int seed, out Vector3 position, out Vector3[] candidates)
            => TrySelect(floor, players, pickups, seed, out position, out candidates, -1);

        public static bool TrySelect(Collider floor, IReadOnlyList<Vector3> players, IReadOnlyList<Vector3> pickups,
            int seed, out Vector3 position, out Vector3[] candidates, int activeIslandIndex)
        {
            position = default; candidates = Array.Empty<Vector3>();
            if (floor == null || players == null || pickups == null) return false;
            var bounds = floor.bounds;
            if (bounds.size.x <= 2 * WallMargin || bounds.size.z <= 2 * WallMargin) return false;
            var rng = new System.Random(seed);
            var spots = new List<Vector3>(36);
            var points = new List<LootPoint>(36);
            var actors = new LootPoint[players.Count];
            for (var i = 0; i < players.Count; i++) actors[i] = new LootPoint(players[i].x, players[i].z);

            var useFiveIslands = bounds.size.x >= (float)(ArenaTerrain.BoundsMaxX - ArenaTerrain.BoundsMinX - 1.0)
                && bounds.size.z >= (float)(ArenaTerrain.BoundsMaxZ - ArenaTerrain.BoundsMinZ - 1.0);
            if (useFiveIslands)
            {
                if (activeIslandIndex >= 0 && activeIslandIndex < ArenaTerrain.Islands.Count)
                {
                    var island = ArenaTerrain.Islands[activeIslandIndex];
                    SampleRegion(floor, bounds, (float)island.MinX, (float)island.SizeX, (float)island.MinZ, (float)island.SizeZ,
                        6, 6, island, actors, pickups, rng, spots, points);
                }
                else
                {
                    for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
                    {
                        var island = ArenaTerrain.Islands[i];
                        var rows = i == 0 ? 5 : 4;
                        var cols = i == 0 ? 5 : 4;
                        SampleRegion(floor, bounds, (float)island.MinX, (float)island.SizeX, (float)island.MinZ, (float)island.SizeZ,
                            rows, cols, island, actors, pickups, rng, spots, points);
                    }
                }
            }
            else
            {
                SampleRegion(floor, bounds, bounds.min.x, bounds.size.x, bounds.min.z, bounds.size.z,
                    4, 6, null, actors, pickups, rng, spots, points);
            }

            candidates = spots.ToArray();
            var selected = FairLootSpawnSelector.SelectIndex(points, actors, spots.Count == 0 ? 0 : rng.Next(spots.Count));
            if (selected < 0) return false;
            position = spots[selected]; return true;
        }

        private static void SampleRegion(Collider floor, Bounds floorBounds, float minX, float sizeX, float minZ, float sizeZ,
            int rows, int cols, ArenaTerrain.IslandShape island, LootPoint[] actors, IReadOnlyList<Vector3> pickups, System.Random rng,
            List<Vector3> spots, List<LootPoint> points)
        {
            if (sizeX <= 2 * WallMargin || sizeZ <= 2 * WallMargin) return;
            for (var row = 0; row < rows; row++)
                for (var col = 0; col < cols; col++)
                {
                    var x = minX + WallMargin + (float)((col + .15 + .7 * rng.NextDouble()) / cols) * (sizeX - 2 * WallMargin);
                    var z = minZ + WallMargin + (float)((row + .15 + .7 * rng.NextDouble()) / rows) * (sizeZ - 2 * WallMargin);
                    if (island != null && !island.Contains(x, z, WallMargin)) continue;
                    if (!Physics.Raycast(new Vector3(x, floorBounds.max.y + 10, z), Vector3.down, out var hit,
                        floorBounds.size.y + 11, 1 << 6, QueryTriggerInteraction.Ignore) || hit.collider != floor || hit.normal.y < .9f) continue;
                    var overlapCount = Physics.OverlapBoxNonAlloc(new Vector3(x, hit.point.y + Clearance + .04f, z), Vector3.one * Clearance,
                        overlapBuffer, Quaternion.identity, (1 << 6) | (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore);
                    var obstructed = false;
                    for (var i = 0; i < overlapCount; i++)
                        if (overlapBuffer[i] != floor) { obstructed = true; break; }
                    if (obstructed) continue;
                    var point = new LootPoint(x, z); var clear = true;
                    foreach (var actor in actors)
                        if (actor.DistanceSquared(point) < MinimumPlayerDistance * MinimumPlayerDistance) { clear = false; break; }
                    if (!clear) continue;
                    foreach (var pickup in pickups)
                        if ((new Vector2(pickup.x - x, pickup.z - z)).sqrMagnitude < 4) { clear = false; break; }
                    if (!clear) continue;
                    spots.Add(new Vector3(x, hit.point.y + .3f, z)); points.Add(point);
                }
        }
    }
}
