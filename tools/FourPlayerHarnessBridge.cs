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
        public static void AtPickup(int slot, uint netId)
        {
            if (!NetworkServer.active || slot < 0 || slot > 3 || !NetworkServer.spawned.TryGetValue(netId, out var identity)
                || !identity.TryGetComponent<NetworkLootItem>(out var item) || item.IsCollected || item.IsFlying || item.IsBullet)
                throw new InvalidOperationException("An authoritative ground weapon and valid owner slot are required.");
            var arena = UnityEngine.Object.FindAnyObjectByType<ArenaObstacles>();
            if (arena == null || arena.FloorCollider == null) throw new InvalidOperationException("Missing arena floor.");
            var bounds = arena.FloorCollider.bounds;
            var point = new Vector3(item.transform.position.x, bounds.max.y + 1.04f, item.transform.position.z);
            var actors = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkHealth>()).Where(h => h != null && h.IsLifecycleBound).ToArray();
            foreach (var other in actors.Where(a => a.SlotIndex != slot && Vector3.Distance(a.transform.position, point) < 2))
            {
                var found = false;
                for (var x = bounds.min.x + 2; x < bounds.max.x - 1 && !found; x += 1)
                    for (var z = bounds.min.z + 2; z < bounds.max.z - 1 && !found; z += 1)
                    {
                        var candidate = new Vector3(x, point.y, z);
                        if (Vector3.Distance(candidate, point) < 3 || actors.Any(a => a != other && Vector3.Distance(candidate, a.transform.position) < 2)
                            || Physics.CheckCapsule(candidate + Vector3.up * .5f, candidate - Vector3.up * .5f, .49f, 1 << 6, QueryTriggerInteraction.Ignore)) continue;
                        other.GetComponent<ArenaNetworkTransform>().ServerTeleport(candidate, Quaternion.identity); found = true;
                    }
                if (!found) throw new InvalidOperationException("No safe space to clear the pickup fixture.");
            }
            actors.Single(a => a.SlotIndex == slot).GetComponent<ArenaNetworkTransform>().ServerTeleport(point, Quaternion.identity);
            Physics.SyncTransforms();
        }
        public static void Arrange(int attackerSlot, int victimSlot, bool atLoot)
        {
            if (!NetworkServer.active) throw new InvalidOperationException("Only the authoritative host arranges fixtures.");
            if (attackerSlot != 0 || victimSlot < 1 || victimSlot > 3) throw new ArgumentException("Fixture must distinguish the observed client slot from the host.");
            var actors = NetworkServer.spawned.Values.Where(i => i != null).Select(i => i.GetComponent<NetworkHealth>())
                .Where(h => h != null && h.IsLifecycleBound).OrderBy(h => h.SlotIndex).ToArray();
            if (actors.Length != 4 || actors.Any(h => !h.CanAct)) throw new InvalidOperationException("Four alive participants required for fixture arrangement.");
            var arena = UnityEngine.Object.FindAnyObjectByType<ArenaObstacles>();
            if (arena == null || arena.FloorCollider == null) throw new InvalidOperationException("Missing production arena floor.");
            var floor = arena.FloorCollider.bounds;
            var y = floor.max.y + 1.04f;
            Physics.SyncTransforms();
            Func<Vector3, bool> clear = p => p.x > floor.min.x + 1 && p.x < floor.max.x - 1
                && p.z > floor.min.z + 1 && p.z < floor.max.z - 1
                && !Physics.CheckCapsule(p + Vector3.up * .5f, p - Vector3.up * .5f, .49f, 1 << 6, QueryTriggerInteraction.Ignore);
            if (atLoot)
            {
                var loot = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).FirstOrDefault(l => l != null);
                if (loot == null) throw new InvalidOperationException("No authoritative loot available.");
                var point = new Vector3(loot.transform.position.x, y, loot.transform.position.z);
                if (!clear(point)) throw new InvalidOperationException("Loot fixture has no capsule clearance.");
                actors.Single(a => a.SlotIndex == victimSlot).GetComponent<ArenaNetworkTransform>().ServerTeleport(point, Quaternion.identity);
                return;
            }
            var points = (from x in Enumerable.Range(0, 7) from z in Enumerable.Range(0, 7)
                select new Vector3(floor.min.x + 2 + x * (floor.size.x - 4) / 6, y,
                    floor.min.z + 2 + z * (floor.size.z - 4) / 6)).Where(clear).ToArray();
            foreach (var point in points)
            {
                var victim = point + Vector3.forward * 1.2f;
                if (!clear(victim)) continue;
                // Cover checks include the offset muzzle and the curved throw path, not only actor capsules.
                if (Physics.CheckBox(point + new Vector3(-.21f, .3f, .6f), new Vector3(.7f, .65f, .9f),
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
                return;
            }
            throw new InvalidOperationException("No obstacle-free four-player fixture found in the actual arena.");
        }
    }
}
#endif
