using System.Collections.Generic;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Round-owned simulation; no renderer, input, camera or client physics participates.</summary>
    public sealed class ServerCombatFlights
    {
        private sealed class Flight
        {
            public NetworkLootItem Item;
            public NetworkHealth Attacker;
            public AttackExecutedEvent Action;
            public Vector3 Velocity;
            public double Expires, FlightExpires;
            public float Distance;
            public bool DamagePending = true;
            public readonly Dictionary<uint, long> Lives = new Dictionary<uint, long>(4);
        }
        private readonly List<Flight> flights = new List<Flight>(64);
        private readonly ServerMatchLifecycleController lifecycle;
        private readonly ArenaLootSpawner spawner;
        private readonly ServerLootRespawnController loot;
        public ServerCombatFlights(ServerMatchLifecycleController lifecycle, ArenaLootSpawner spawner, ServerLootRespawnController loot)
        { this.lifecycle = lifecycle; this.spawner = spawner; this.loot = loot; }
        public bool CanLaunch => NetworkServer.active && lifecycle.Session?.Phase == MatchLifecyclePhase.InProgress
            && spawner != null && spawner.LootPrefab != null && flights.Count < Ballistics.MaximumRoundObjects;
        public bool CanThrow => CanLaunch && MakeThrowRoom(false);
        private bool MakeThrowRoom(bool reserve)
        {
            var active = 0; var grounded = 0;
            foreach (var identity in NetworkServer.spawned.Values)
                if (identity.TryGetComponent<NetworkLootItem>(out var item) && !item.IsBullet && !item.IsCollected)
                { active++; if (!item.IsFlying) grounded++; }
            var needed = MatchStageRules.ThrowSlotsToFree(active);
            if (grounded < needed) return false;
            if (!reserve) return true;
            for (var n = 0; n < needed; n++)
            {
                NetworkLootItem oldest = null;
                foreach (var identity in NetworkServer.spawned.Values)
                    if (identity.TryGetComponent<NetworkLootItem>(out var item) && !item.IsBullet && !item.IsCollected && !item.IsFlying
                        && (oldest == null || item.netId < oldest.netId)) oldest = item;
                if (oldest != null) NetworkServer.Destroy(oldest.gameObject);
            }
            return true;
        }
        public void Launch(NetworkHealth attacker, AttackExecutedEvent action, CombatWeaponDrop? drop)
        {
            if (action.IsThrow && !MakeThrowRoom(true)) return;
            var rawDir = new Vector3(action.ImpactX - action.OriginX, action.IsThrow ? 0 : action.ImpactY - action.OriginY, action.ImpactZ - action.OriginZ);
            var direction = rawDir.sqrMagnitude > .000001f ? rawDir.normalized : attacker.transform.forward;
            var origin = new Vector3(action.OriginX, action.OriginY, action.OriginZ);
            var radius = action.IsThrow ? .12f : .04f;
            var chest = attacker.transform.position + NetworkCombat.ShotMuzzleOffset;
            var arm = origin - chest;
            var muzzleCheck = ServerBallisticsResolver.Trace(attacker, chest, arm.normalized, arm.magnitude, radius);
            if (muzzleCheck.Contact) origin = new Vector3(muzzleCheck.X, muzzleCheck.Y, muzzleCheck.Z);
            var item = Object.Instantiate(spawner.LootPrefab, origin, Quaternion.identity).GetComponent<NetworkLootItem>();
            item.ConfigureKind(drop?.Kind ?? CombatPickupKind.RangedWeapon);
            var sprinting = action.IsThrow && attacker != null
                && attacker.TryGetComponent<SmallArena.Server.Simulation.ServerPlayerMovement>(out var movement)
                && movement.IsSprinting;
            var isSlipperThrow = action.IsThrow && action.Kind == WeaponKind.Slipper;
            var launchSpeed = action.IsThrow
                ? (float)(isSlipperThrow ? SlipperChargeRules.ThrowSpeed(action.ChargeFraction, sprinting) : SprintRules.ThrowSpeed(sprinting))
                : (float)WeaponProfile.Ranged.ProjectileSpeed;
            var aimPitch = action.IsThrow ? Mathf.Clamp((action.ImpactY - action.OriginY) / 10f, -0.45f, 0.55f) : 0f;
            var upSpeed = action.IsThrow
                ? (float)(isSlipperThrow ? SlipperChargeRules.UpwardSpeed(action.ChargeFraction) : SprintRules.ThrowUpwardSpeed) + aimPitch * launchSpeed * 0.45f
                : 0f;
            var velocity = direction * launchSpeed + (action.IsThrow ? Vector3.up * upSpeed : Vector3.zero);
            item.ConfigureFlight(!action.IsThrow, action.SessionId, attacker.netId, action.Sequence, drop?.Ammo ?? 0, drop?.Durability ?? 0, drop?.NextAttackAt ?? 0, velocity);
            var now = NetworkTime.time;
            var flightLifetime = isSlipperThrow ? SlipperChargeRules.FlightLifetimeSeconds(action.ChargeFraction) : 4.0;
            var flight = new Flight { Item = item, Attacker = attacker, Action = action, Velocity = velocity,
                Expires = now + (action.IsThrow ? 30 : WeaponProfile.Ranged.Range / WeaponProfile.Ranged.ProjectileSpeed), FlightExpires = now + flightLifetime };
            foreach (var identity in NetworkServer.spawned.Values)
                if (identity.TryGetComponent<NetworkHealth>(out var target) && target.SessionId == action.SessionId) flight.Lives[target.netId] = target.LifeId;
            flights.Add(flight);
            NetworkServer.Spawn(item.gameObject);
            if (drop.HasValue && WeaponProfile.IsMeleePickup(drop.Value.Kind)) loot.TransferToThrow(attacker, item);
            if (muzzleCheck.Contact) Impact(flight, muzzleCheck);
        }
        public void Tick(float dt)
        {
            for (var i = flights.Count - 1; i >= 0; i--)
            {
                var f = flights[i];
                if (f.Item == null) { flights.RemoveAt(i); continue; }
                if (lifecycle.Session == null || lifecycle.Session.SessionId != f.Action.SessionId || lifecycle.Session.Phase != MatchLifecyclePhase.InProgress
                    || !lifecycle.Session.Match.IsGameplayActive(NetworkTime.localTime)) { Remove(i); continue; }
                if (!CurrentAttacker(f)) f.DamagePending = false;
                // Bullet lifetime is its simulated travel budget. A wall-clock deadline can
                // expire before the final fixed step (30 / 24 is not a multiple of .02),
                // skipping valid endpoint contact during ordinary or delayed physics ticks.
                if (!f.Item.IsBullet && NetworkTime.time >= f.Expires || f.Item.transform.position.y < -10
                    || f.Item.IsFlying && !f.Item.IsBullet && NetworkTime.time >= f.FlightExpires)
                { if (f.Item.IsBullet) Confirm(f, null, f.Item.transform.position, false); Remove(i); continue; }
                if (!f.Item.IsFlying) continue;
                var from = f.Item.transform.position;
                var gravity = f.Item.IsBullet ? Vector3.zero : Vector3.down * 18;
                var step = f.Velocity * dt + gravity * (.5f * dt * dt);
                if (f.Item.IsBullet) step = Vector3.ClampMagnitude(step, Mathf.Max(0, (float)WeaponProfile.Ranged.Range - f.Distance));
                var trace = ServerBallisticsResolver.Trace(f.Attacker, from, step.normalized, step.magnitude,
                    f.Item.IsBullet ? .04f : .12f, f.DamagePending);
                f.Velocity += gravity * dt; f.Distance += step.magnitude;
                if (trace.Contact) Impact(f, trace);
                else f.Item.PublishFlight(from + step, f.Velocity, true);
                if (flights.Count == 0 || lifecycle.Session == null || lifecycle.Session.Phase != MatchLifecyclePhase.InProgress) return;
                if (f.Item != null && f.Item.IsBullet && f.Distance >= (float)WeaponProfile.Ranged.Range) { Confirm(f, null, from + step, false); Remove(i); }
            }
        }
        private static bool CurrentAttacker(Flight f) => f.Attacker != null && f.Attacker.CanAct && f.Attacker.SessionId == f.Action.SessionId
            && f.Attacker.LifeId == f.Action.LifeId && f.Attacker.AcceptsBinding(f.Action.BindingGeneration);
        private int Confirm(Flight f, NetworkHealth target, Vector3 point, bool blocked)
        {
            if (!f.DamagePending) return 0;
            f.DamagePending = false;
            return CurrentAttacker(f) ? f.Attacker.GetComponent<NetworkCombat>().PublishImpact(f.Action, point, target, blocked, f.Velocity) : 0;
        }
        private void Impact(Flight f, BallisticTraceResult trace)
        {
            var point = new Vector3(trace.X, trace.Y, trace.Z); NetworkHealth target = null;
            if (NetworkServer.spawned.TryGetValue(trace.TargetNetId, out var identity) && identity.TryGetComponent(out NetworkHealth candidate)
                && candidate != f.Attacker && candidate.SessionId == f.Action.SessionId && candidate.CanBeDamaged
                && f.Lives.TryGetValue(candidate.netId, out var life) && candidate.LifeId == life && life == trace.TargetLifeId) target = candidate;
            var damage = Confirm(f, target, point, trace.Blocked || target == null);
            if (f.Item == null) return;
            if (f.Item.IsBullet) { NetworkServer.Destroy(f.Item.gameObject); return; }
            if (damage > 0 && target != null && f.Action.IsThrow && f.Action.Kind == WeaponKind.Slipper)
            {
                var remaining = CombatLoadout.DurabilityAfterThrowHit(f.Item.StoredDurability, true);
                if (remaining <= 0)
                {
                    loot?.ThrownItemLost(f.Item);
                    NetworkServer.Destroy(f.Item.gameObject);
                    return;
                }
                f.Item.SetStoredDurability(remaining);
            }
            var normal = new Vector3(trace.NormalX, trace.NormalY, trace.NormalZ);
            var settled = trace.Blocked && normal.y > .6f;
            f.Velocity = settled ? Vector3.zero : trace.Blocked ? Vector3.ProjectOnPlane(f.Velocity, normal) : Vector3.down;
            f.Item.PublishFlight(point + normal * .015f, f.Velocity, !settled);
        }
        private void Remove(int index)
        {
            var item = flights[index].Item;
            if (item != null) { loot?.ThrownItemLost(item); if (NetworkServer.active) NetworkServer.Destroy(item.gameObject); }
            flights.RemoveAt(index);
        }
        public void Clear() { for (var i = flights.Count - 1; i >= 0; i--) Remove(i); }
    }
}
