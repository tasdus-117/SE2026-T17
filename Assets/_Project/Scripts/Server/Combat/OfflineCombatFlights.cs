using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Pickups;
using SmallArena.Player;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Server.Combat
{
    /// <summary>Offline flights use authoritative Health directly, without a local transport session.</summary>
    internal sealed class OfflineCombatFlights
    {
        private sealed class Flight
        {
            public WeaponPickup Item;
            public AttackExecutedEvent Action;
            public Vector3 Velocity;
            public double Expires, FlightExpires;
            public float Distance;
            public bool DamagePending = true;
            public readonly Dictionary<Health, long> Lives = new Dictionary<Health, long>(4);
        }
        private readonly CombatController owner;
        private readonly List<Flight> flights = new List<Flight>(64);
        public OfflineCombatFlights(CombatController owner) { this.owner = owner; }
        public bool HasPendingContact
        {
            get
            {
                foreach (var flight in flights) if (flight.DamagePending) return true;
                return false;
            }
        }
        public bool CanLaunch => flights.Count < Ballistics.MaximumRoundObjects;
        public bool CanThrow => CanLaunch && MakeThrowRoom(false);
        private bool MakeThrowRoom(bool reserve)
        {
            if (owner.IsStageBound) return true;
            var active = 0; var grounded = 0;
            foreach (var item in WeaponPickup.ActivePickups)
                if (item != null && item.gameObject.scene == owner.gameObject.scene && !item.IsBullet && !item.IsCollected)
                { active++; if (!item.IsFlying) grounded++; }
            var needed = MatchStageRules.ThrowSlotsToFree(active);
            if (grounded < needed) return false;
            if (!reserve) return true;
            for (var n = 0; n < needed; n++)
            {
                WeaponPickup oldest = null;
                foreach (var item in WeaponPickup.ActivePickups)
                    if (item != null && item.gameObject.scene == owner.gameObject.scene && !item.IsBullet && !item.IsCollected && !item.IsFlying)
                    { oldest = item; break; }
                DestroyItem(oldest);
            }
            return true;
        }
        public void Launch(AttackExecutedEvent action, Vector3 direction, CombatWeaponDrop? drop, bool sprinting = false, bool aimedThrow = false)
        {
            if (action.IsThrow && !MakeThrowRoom(true)) return;
            var origin = new Vector3(action.OriginX, action.OriginY, action.OriginZ);
            var chest = owner.transform.position + new Vector3(0, .25f, 0);
            var arm = origin - chest;
            var muzzle = CombatPhysicsTrace.Trace(owner.transform, chest, arm.normalized, arm.magnitude, action.IsThrow ? .12f : .04f);
            if (muzzle.Contact)
            {
                origin = muzzle.Point;
                action.OriginX = origin.x; action.OriginY = origin.y; action.OriginZ = origin.z;
            }
            var item = WeaponPickup.Create(owner.PickupTemplate, origin, drop?.Kind ?? CombatPickupKind.RangedWeapon, owner.RoundObjectParent);
            if (drop.HasValue) item.ConfigureDropped(drop.Value);
            var isSlipperThrow = action.IsThrow && action.Kind == WeaponKind.Slipper;
            var velocity = ServerCombatFlights.LaunchVelocity(action, sprinting, aimedThrow);
            item.ConfigureFlight(!action.IsThrow, velocity);
            if (action.IsThrow) item.ConfigureThrower(owner);
            var flightLifetime = isSlipperThrow ? SlipperChargeRules.FlightLifetimeSeconds(action.ChargeFraction) : 4.0;
            var flight = new Flight { Item = item, Action = action, Velocity = velocity,
                Expires = Time.timeAsDouble + (action.IsThrow ? 30 : WeaponProfile.Ranged.Range / WeaponProfile.Ranged.ProjectileSpeed),
                FlightExpires = Time.timeAsDouble + flightLifetime };
            owner.CaptureTargetLives(flight.Lives);
            flights.Add(flight);
            if (muzzle.Contact) Impact(flight, muzzle);
        }
        public void Tick(float dt)
        {
            for (var i = flights.Count - 1; i >= 0; i--)
            {
                var f = flights[i];
                if (f.Item == null || f.Item.IsCollected) { Remove(i); continue; }
                if (!f.Item.IsBullet && Time.timeAsDouble >= f.Expires || f.Item.transform.position.y < -10
                    || f.Item.IsFlying && !f.Item.IsBullet && Time.timeAsDouble >= f.FlightExpires)
                {
                    Confirm(f, f.Item.transform.position, null, false);
                    if (!owner.CanSimulate) return;
                    Remove(i); continue;
                }
                if (!f.Item.IsFlying) continue;
                var from = f.Item.transform.position;
                var gravity = f.Item.IsBullet ? Vector3.zero : Vector3.down * 18;
                var step = f.Velocity * dt + gravity * (.5f * dt * dt);
                if (f.Item.IsBullet) step = Vector3.ClampMagnitude(step, Mathf.Max(0, (float)WeaponProfile.Ranged.Range - f.Distance));
                // Allow a small rounding tolerance only on the terminal bullet cast. Keep
                // the flight distance and any reported impact within the simulated step.
                var length = step.magnitude;
                var lastSweep = f.Item.IsBullet && f.Distance + length >= WeaponProfile.Ranged.Range;
                var sweepLength = lastSweep ? length + .00001f : length;
                var trace = CombatPhysicsTrace.Trace(owner.transform, from, step.normalized, sweepLength,
                    f.Item.IsBullet ? .04f : .12f, f.DamagePending);
                if (lastSweep && trace.Contact && Vector3.Distance(from, trace.Point) > length)
                    trace = new CombatPhysicsContact(true, trace.Collider, from + step, trace.Normal);
                f.Velocity += gravity * dt; f.Distance += step.magnitude;
                if (trace.Contact) Impact(f, trace);
                else f.Item.PublishFlight(from + step, f.Velocity, true);
                if (!owner.CanSimulate) return;
                if (f.Item == null) { flights.RemoveAt(i); continue; }
                if (f.Item.IsBullet && f.Distance >= WeaponProfile.Ranged.Range)
                {
                    Confirm(f, from + step, null, false);
                    if (!owner.CanSimulate) return;
                    Remove(i);
                }
            }
        }
        private int Confirm(Flight f, Vector3 point, Health target, bool blocked)
        {
            if (!f.DamagePending) return 0;
            f.DamagePending = false;
            return owner.ConfirmFlight(f.Action, point, target, blocked, f.Velocity);
        }
        private void Impact(Flight f, CombatPhysicsContact trace)
        {
            var target = trace.Collider != null && trace.Collider.gameObject.layer != 6
                ? trace.Collider.GetComponentInParent<Health>() : null;
            if (target != null && (target.IsDead || !owner.MatchesTargetLife(target, f.Lives))) target = null;
            var blocked = target == null;
            var damage = Confirm(f, trace.Point, target, blocked);
            if (!owner.CanSimulate || f.Item == null) return;
            if (f.Item.IsBullet) { DestroyItem(f.Item); f.Item = null; return; }
            if (damage > 0 && target != null && f.Action.IsThrow && f.Action.Kind == WeaponKind.Slipper)
            {
                var remaining = CombatLoadout.DurabilityAfterThrowHit(f.Item.StoredDurability, true);
                if (remaining <= 0)
                {
                    DestroyItem(f.Item);
                    f.Item = null;
                    return;
                }
                f.Item.SetStoredDurability(remaining);
            }
            var settled = blocked && trace.Normal.y > .6f;
            f.Velocity = settled ? Vector3.zero : blocked ? Vector3.ProjectOnPlane(f.Velocity, trace.Normal) : Vector3.down;
            f.Item.PublishFlight(trace.Point + trace.Normal * .015f, f.Velocity, !settled);
        }
        private static void DestroyItem(WeaponPickup item)
        {
            if (item == null) return;
            item.gameObject.SetActive(false); Object.Destroy(item.gameObject);
        }
        private void Remove(int index) { DestroyItem(flights[index].Item); flights.RemoveAt(index); }
        public void Clear() { for (var i = flights.Count - 1; i >= 0; i--) Remove(i); }
    }
}
