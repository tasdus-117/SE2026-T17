#if SMALL_ARENA_FOUR_PLAYER_HARNESS
using System;
using System.Linq;
using Mirror;
using UnityEngine;

namespace SmallArena.Networking.Verification
{
    // Test setup only: compiled into an isolated instrumented build, never the product build.
    public static class FourPlayerHarnessBridge
    {
        // Test setup must use the actual mesh at every capsule footprint point, not its AABB top.
        public static bool TryGroundedPosition(Collider floor, CharacterController shape, Vector3 requested, out Vector3 position, bool checkPlayers = true)
        {
            position = default;
            if (floor == null || shape == null || !floor.enabled) return false;
            var scale = shape.transform.lossyScale;
            var radius = shape.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            var halfHeight = Mathf.Max(radius, shape.height * Mathf.Abs(scale.y) / 2);
            var offset = Vector3.Scale(shape.center, scale);
            var center = requested + offset;
            var bounds = floor.bounds;
            var highest = float.NegativeInfinity; var lowest = float.PositiveInfinity;
            for (var x = -1; x <= 1; x++)
                for (var z = -1; z <= 1; z++)
                {
                    var sample = new Vector3(center.x + x * radius, bounds.max.y + 2, center.z + z * radius);
                    if (!Physics.Raycast(sample, Vector3.down, out var hit, bounds.size.y + 3, 1 << 6, QueryTriggerInteraction.Ignore)
                        || hit.collider != floor || hit.normal.y < .9f) return false;
                    highest = Mathf.Max(highest, hit.point.y); lowest = Mathf.Min(lowest, hit.point.y);
                }
            // Combat fixtures need nearly level feet; steep relief remains a separate gameplay case.
            if (highest - lowest > .15f) return false;
            center.y = highest + halfHeight + .04f;
            var segment = halfHeight - radius;
            foreach (var obstacle in Physics.OverlapCapsule(center + Vector3.up * segment, center - Vector3.up * segment,
                radius, (1 << 6) | (checkPlayers ? 1 << 7 : 0), QueryTriggerInteraction.Ignore))
                if (obstacle != floor && obstacle.gameObject != shape.gameObject) return false;
            position = center - offset;
            return true;
        }

        private static Vector3[] GroundedGrid(Collider floor, CharacterController shape)
        {
            var match = UnityEngine.Object.FindAnyObjectByType<NetworkMatchController>();
            if (match == null) throw new InvalidOperationException("Infrastructure: active stage required for fixture placement.");
            var island = SmallArena.Domain.ArenaTerrain.Islands[match.ActiveIslandIndex];
            var points = new System.Collections.Generic.List<Vector3>();
            for (var x = (float)island.MinX + 1; x < island.MaxX - 1; x += 1)
                for (var z = (float)island.MinZ + 1; z < island.MaxZ - 1; z += 1)
                    if (island.Contains(x, z, 1.5) && TryGroundedPosition(floor, shape, new Vector3(x, 0, z), out var point)) points.Add(point);
            return points.ToArray();
        }

        public static void AtPickup(int slot, uint netId)
        {
            if (!NetworkServer.active || slot < 0 || slot > 3 || !NetworkServer.spawned.TryGetValue(netId, out var identity)
                || !identity.TryGetComponent<NetworkLootItem>(out var item) || item.IsCollected || item.IsFlying || item.IsBullet)
                throw new InvalidOperationException("An authoritative ground weapon and valid owner slot are required.");
            var arena = UnityEngine.Object.FindAnyObjectByType<ArenaObstacles>();
            if (arena == null || arena.FloorCollider == null) throw new InvalidOperationException("Missing arena floor.");
            var actors = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkHealth>()).Where(h => h != null && h.IsLifecycleBound).ToArray();
            var owner = actors.Single(a => a.SlotIndex == slot);
            var shape = owner.GetComponent<CharacterController>();
            Physics.SyncTransforms();
            if (!TryGroundedPosition(arena.FloorCollider, shape, item.transform.position, out var point, false))
                throw new InvalidOperationException("Infrastructure: selected pickup has no supported capsule fixture.");
            if (Vector3.Distance(point, item.transform.position) > 1.5f)
                throw new InvalidOperationException("Infrastructure: grounded pickup fixture exceeds interaction radius.");
            var points = GroundedGrid(arena.FloorCollider, shape);
            foreach (var other in actors.Where(a => a.SlotIndex != slot && Vector3.Distance(a.transform.position, point) < 2))
            {
                var found = false;
                foreach (var candidate in points)
                    {
                        if (Vector3.Distance(candidate, point) < 3 || actors.Any(a => a != other && Vector3.Distance(candidate, a.transform.position) < 2)
                            || !TryGroundedPosition(arena.FloorCollider, other.GetComponent<CharacterController>(), candidate, out var grounded)) continue;
                        other.GetComponent<ArenaNetworkTransform>().ServerTeleport(grounded, Quaternion.identity); found = true; Physics.SyncTransforms(); break;
                    }
                if (!found) throw new InvalidOperationException("No safe space to clear the pickup fixture.");
            }
            if (!TryGroundedPosition(arena.FloorCollider, shape, point, out point))
                throw new InvalidOperationException("Infrastructure: pickup fixture still obstructed after clearing participants.");
            owner.GetComponent<ArenaNetworkTransform>().ServerTeleport(point, Quaternion.identity);
            Physics.SyncTransforms();
        }
        public static void Fall(int slot)
        {
            if (!NetworkServer.active) throw new InvalidOperationException("Authoritative environment fixture required.");
            var gap = SmallArena.Domain.ArenaTerrain.GapMidpoints[0];
            var actor = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkHealth>()).Single(h => h != null && h.SlotIndex == slot);
            actor.GetComponent<ArenaNetworkTransform>().ServerTeleport(new Vector3((float)gap.X, 0, (float)gap.Z), Quaternion.identity);
        }

        public static void Arrange(int attackerSlot, int victimSlot, bool atLoot, float distance = 1.2f)
        {
            if (!NetworkServer.active) throw new InvalidOperationException("Only the authoritative host arranges fixtures.");
            if (attackerSlot != 0 || victimSlot < 1 || victimSlot > 3) throw new ArgumentException("Fixture must distinguish the observed client slot from the host.");
            if (distance < 1.2f || distance > 10) throw new ArgumentOutOfRangeException(nameof(distance));
            var actors = NetworkServer.spawned.Values.Where(i => i != null).Select(i => i.GetComponent<NetworkHealth>())
                .Where(h => h != null && h.IsLifecycleBound).OrderBy(h => h.SlotIndex).ToArray();
            if (actors.Length != 4 || actors.Any(h => !h.CanAct)) throw new InvalidOperationException("Four alive participants required for fixture arrangement.");
            var arena = UnityEngine.Object.FindAnyObjectByType<ArenaObstacles>();
            if (arena == null || arena.FloorCollider == null) throw new InvalidOperationException("Missing production arena floor.");
            var floor = arena.FloorCollider;
            var attacker = actors.Single(a => a.SlotIndex == attackerSlot);
            var target = actors.Single(a => a.SlotIndex == victimSlot);
            var shape = attacker.GetComponent<CharacterController>();
            Physics.SyncTransforms();
            if (atLoot)
            {
                var loot = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).FirstOrDefault(l => l != null);
                if (loot == null) throw new InvalidOperationException("No authoritative loot available.");
                if (!TryGroundedPosition(floor, target.GetComponent<CharacterController>(), loot.transform.position, out var point))
                    throw new InvalidOperationException("Infrastructure: loot fixture has no supported capsule clearance.");
                actors.Single(a => a.SlotIndex == victimSlot).GetComponent<ArenaNetworkTransform>().ServerTeleport(point, Quaternion.identity);
                return;
            }
            var points = GroundedGrid(floor, shape);
            foreach (var point in points)
            {
                if (!TryGroundedPosition(floor, target.GetComponent<CharacterController>(), point + Vector3.forward * distance, out var victim)
                    || Mathf.Abs(victim.y - point.y) > .1f) continue;
                var supported = true;
                for (var d = .25f; d < distance; d += .25f)
                    if (!TryGroundedPosition(floor, shape, point + Vector3.forward * d, out var intermediate)
                        || Mathf.Abs(intermediate.y - point.y) > .15f) { supported = false; break; }
                if (!supported) continue;
                // Cover checks include the offset muzzle and the curved throw path, not only actor capsules.
                if (Physics.CheckBox(point + new Vector3(-.21f, .3f, distance / 2), new Vector3(.7f, .65f, distance / 2 + .3f),
                    Quaternion.identity, 1 << 6, QueryTriggerInteraction.Ignore)) continue;
                var idle = points.Where(p => Vector3.Distance(p, point) > 3 && Vector3.Distance(p, victim) > 3).ToArray();
                if (idle.Length < 2) continue;
                var second = idle.FirstOrDefault(p => Vector3.Distance(p, idle[0]) > 2);
                if (second == default) continue;
                var index = 0;
                foreach (var actor in actors)
                {
                    var destination = actor.SlotIndex == attackerSlot ? point : actor.SlotIndex == victimSlot ? victim : index++ == 0 ? idle[0] : second;
                    actor.GetComponent<ArenaNetworkTransform>().ServerTeleport(destination, Quaternion.identity);
                }
                Physics.SyncTransforms();
                return;
            }
            throw new InvalidOperationException("No obstacle-free four-player fixture found in the actual arena.");
        }
    }
}
#endif
