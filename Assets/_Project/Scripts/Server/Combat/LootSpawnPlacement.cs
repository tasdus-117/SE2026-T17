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
        public static bool TrySelect(Collider floor, IReadOnlyList<Vector3> players, IReadOnlyList<Vector3> pickups,
            int seed, out Vector3 position, out Vector3[] candidates)
        {
            position = default; candidates = Array.Empty<Vector3>();
            if (floor == null || players == null || pickups == null) return false;
            var bounds = floor.bounds;
            if (bounds.size.x <= 2 * WallMargin || bounds.size.z <= 2 * WallMargin) return false;
            var rng = new System.Random(seed);
            var spots = new List<Vector3>(24);
            var points = new List<LootPoint>(24);
            var actors = new LootPoint[players.Count];
            for (var i = 0; i < players.Count; i++) actors[i] = new LootPoint(players[i].x, players[i].z);
            for (var row = 0; row < 4; row++)
                for (var col = 0; col < 6; col++)
                {
                    var x = bounds.min.x + WallMargin + (float)((col + .15 + .7 * rng.NextDouble()) / 6) * (bounds.size.x - 2 * WallMargin);
                    var z = bounds.min.z + WallMargin + (float)((row + .15 + .7 * rng.NextDouble()) / 4) * (bounds.size.z - 2 * WallMargin);
                    if (!Physics.Raycast(new Vector3(x, bounds.max.y + 10, z), Vector3.down, out var hit,
                        bounds.size.y + 11, 1 << 6, QueryTriggerInteraction.Ignore) || hit.collider != floor || hit.normal.y < .9f) continue;
                    if (Physics.CheckBox(new Vector3(x, hit.point.y + Clearance + .04f, z), Vector3.one * Clearance,
                        Quaternion.identity, (1 << 6) | (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore)) continue;
                    var point = new LootPoint(x, z); var clear = true;
                    foreach (var actor in actors)
                        if (actor.DistanceSquared(point) < MinimumPlayerDistance * MinimumPlayerDistance) { clear = false; break; }
                    if (!clear) continue;
                    foreach (var pickup in pickups)
                        if ((new Vector2(pickup.x - x, pickup.z - z)).sqrMagnitude < 4) { clear = false; break; }
                    if (!clear) continue;
                    spots.Add(new Vector3(x, hit.point.y + .3f, z)); points.Add(point);
                }
            candidates = spots.ToArray();
            var selected = FairLootSpawnSelector.SelectIndex(points, actors, spots.Count == 0 ? 0 : rng.Next(spots.Count));
            if (selected < 0) return false;
            position = spots[selected]; return true;
        }
    }
}
