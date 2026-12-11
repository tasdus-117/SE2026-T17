using System;
using System.Collections.Generic;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Pickups;
using SmallArena.Server.Combat;
using UnityEngine;

namespace SmallArena.Player
{
    /// <summary>Offline physics adapter for the same loadout rules used by the server.</summary>
    [DisallowMultipleComponent]
    public sealed class CombatController : MonoBehaviour, IDamageSource, IMatchEndParticipant,
        IMatchGameplayParticipant, IShotIntentSink, ICombatPresentationSource
    {
        [SerializeField] private MonoBehaviour inputHandler = null;
        [SerializeField] private float hitSphereRadius = MeleeHitGeometry.Radius;
        [SerializeField] private Vector3 hitSphereOffset = MeleeHitGeometry.Offset;
        [SerializeField] private LayerMask targetLayerMask = 1 << 8;
        private bool matchEnded, gameplayAllowed;
        private double nextAttackAt, poseUntil;
        private ulong sequence;
        private ICombatInputSource inputSource;
        private ISprintStateSource sprintSource;
        private NetworkIdentity netIdentity;
        private Health health;
        private CombatLoadout loadout = CombatLoadout.Empty;
        private OfflineCombatFlights flights;
        private AttackExecutedEvent pendingMelee;
        private bool pendingLegacy;
        internal WeaponPickup PickupTemplate { get; private set; }
        internal Transform RoundObjectParent { get; private set; }
        public void ConfigurePickupTemplate(WeaponPickup template, Transform parent = null)
        { PickupTemplate = template; RoundObjectParent = parent; }
        private readonly HashSet<Health> damagedTargets = new HashSet<Health>();
        public int CurrentDamage => loadout.Mode == WeaponMode.Ranged ? WeaponProfile.Ranged.Damage : WeaponProfile.Melee.Damage + loadout.DamageBonus;
        public bool IsCombatReady => isActiveAndEnabled && !matchEnded;
        internal bool CanSimulate => isActiveAndEnabled && netIdentity == null && gameplayAllowed && !matchEnded
            && (health == null || !health.IsDead);
        public bool CanInteract => CanSimulate;
        private bool InputAllowed => !(inputSource is IWeaponInputSource input) || input.CanCollectGameplayInput;
        public bool CanPunch => CanInteract && InputAllowed && loadout.HasAmmunition && Time.timeAsDouble >= nextAttackAt;
        public bool CanSubmit => CanInteract && InputAllowed;
        public double RequestIntervalSeconds => loadout.Profile.Cooldown;
        public WeaponMode EquippedWeapon => loadout.Mode;
        public WeaponKind EquippedKind => loadout.Kind;
        public bool HasEquippedWeapon => loadout.HasWeapon;
        public int RemainingUses => loadout.RemainingUses;
        public int MaximumUses => loadout.MaximumUses;
        public double CooldownRemaining => Math.Max(0, nextAttackAt - Time.timeAsDouble);
        public bool CanPresentCombat => CanInteract;
        public bool AttackPoseActive => CanInteract && Time.timeAsDouble < poseUntil;
        public event Action<int> OnDamageChanged;
        public event Action Invalidated;
        public event Action<AttackExecutedEvent> AttackExecuted;
        public event Action<AttackExecutedEvent> ImpactConfirmed;
        // Compatibility: damage 2 equips a finite club, never a permanent buff.
        public void SetDamage(int newDamage)
        {
            if (!matchEnded && isActiveAndEnabled && newDamage == 2) SetLoadout(loadout.Pickup(CombatPickupKind.DamageBuff, true));
        }
        public bool TryApplyPickup(CombatPickupKind kind)
        {
            if (!CanInteract) return false;
            var next = loadout.Pickup(kind, true);
            if (ReferenceEquals(next, loadout)) return false;
            SetLoadout(next); return true;
        }
        public bool TryRecoverWeapon(CombatWeaponDrop drop)
        {
            if (!CanInteract || !Ballistics.Finite(drop.NextAttackAt) || drop.NextAttackAt < 0) return false;
            var next = loadout.Recover(drop, true);
            if (ReferenceEquals(next, loadout)) return false;
            nextAttackAt = Math.Max(nextAttackAt, drop.NextAttackAt);
            SetLoadout(next); return true;
        }
        private void SetLoadout(CombatLoadout value)
        {
            var previous = CurrentDamage; loadout = value;
            if (previous != CurrentDamage) OnDamageChanged?.Invoke(CurrentDamage);
        }
        public void EndMatch() { matchEnded = true; StopActions(); }
        public void SetGameplayAllowed(bool allowed) { gameplayAllowed = allowed; if (!allowed) StopActions(); }
        private void StopActions() { poseUntil = 0; pendingMelee = default; flights?.Clear(); Invalidated?.Invoke(); }
        private void Reset() => BindInput();
        private void Awake() { BindInput(); flights = new OfflineCombatFlights(this); }
        private void OnEnable() { if (health != null) health.OnDeath += StopActions; }
        private void OnDisable() { if (health != null) health.OnDeath -= StopActions; StopActions(); }
        private void BindInput()
        {
            netIdentity = GetComponent<NetworkIdentity>(); health = GetComponent<Health>();
            if (inputHandler == null)
                foreach (var component in GetComponents<MonoBehaviour>())
                    if (component is ICombatInputSource) { inputHandler = component; break; }
            inputSource = inputHandler as ICombatInputSource;
            sprintSource = GetComponent<ISprintStateSource>();
        }
        private void Update()
        {
            if (netIdentity != null || inputHandler == null || inputSource == null) return;
            var interact = inputSource.ConsumeInteractPressed();
            var weaponInput = inputSource as IWeaponInputSource;
            var throwPressed = weaponInput != null && weaponInput.ConsumeThrowPressed();
            var attack = weaponInput != null ? weaponInput.ConsumeKeyboardAttackPressed() : inputSource.ConsumePunchPressed();
            var aim = transform.forward;
            if (weaponInput != null && weaponInput.TryReadAim(out var x, out var z)) aim = new Vector3(x, 0, z);
            // G then E: an unarmed same-frame press keeps the pickup, matching reliable online Commands.
            if (throwPressed) TryThrow(aim.x, aim.z);
            if (interact && CanInteract) TryCollectNearbyPickup();
            if (attack) SubmitAttack(aim.x, aim.z, weaponInput == null);
        }
        private void FixedUpdate()
        {
            if (!CanSimulate) { flights?.Clear(); pendingMelee = default; return; }
            flights?.Tick(Time.fixedDeltaTime);
            if (pendingMelee.Sequence != 0 && Time.timeAsDouble >= pendingMelee.ContactAt)
            {
                var value = pendingMelee; pendingMelee = default;
                var direction = new Vector3(value.ImpactX-value.OriginX, 0, value.ImpactZ-value.OriginZ).normalized;
                var resolved=ResolveMelee(value, direction, (float)WeaponProfile.For(value.Kind).Range, pendingLegacy);
                ImpactConfirmed?.Invoke(resolved);
            }
        }
        public void SubmitAim(float worldX, float worldZ)
            => SubmitAttack(worldX, worldZ, false);
        private void SubmitAttack(float worldX, float worldZ, bool legacyMelee)
        {
            if (!CanPunch || !CombatAim.TryNormalizeHorizontal(worldX, worldZ, out var x, out var z)) return;
            var weapon = loadout.Mode;
            var kind = loadout.Kind; var profile = loadout.Profile;
            if (weapon == WeaponMode.Ranged && !flights.CanLaunch) return;
            var damage = CurrentDamage; var direction = new Vector3(x, 0, z);
            transform.rotation = Quaternion.LookRotation(direction);
            nextAttackAt = Time.timeAsDouble + profile.Cooldown;
            poseUntil = Time.timeAsDouble + WeaponProfile.PoseSeconds(kind);
            SetLoadout(loadout.Consume());
            var origin = transform.position + new Vector3(0, .25f, 0);
            var action = CreateAction(weapon, origin, origin + direction * (float)profile.Range, damage, false);
            action.Kind = kind;
            if (weapon == WeaponMode.Ranged)
            {
                var muzzle = origin - Vector3.Cross(Vector3.up, direction) * .42f + direction * .65f;
                action.OriginX = muzzle.x; action.OriginZ = muzzle.z;
                flights.Launch(action, direction, null); health?.ApplyCombatImpulse(-direction, true); AttackExecuted?.Invoke(action); return;
            }
            if (WeaponProfile.Windup(kind) > 0)
            {
                action.ContactAt = action.ServerTime + WeaponProfile.Windup(kind);
                pendingMelee = action; pendingLegacy = legacyMelee; AttackExecuted?.Invoke(action); return;
            }
            action = ResolveMelee(action, direction, (float)profile.Range, legacyMelee);
            AttackExecuted?.Invoke(action);
            ImpactConfirmed?.Invoke(action);
        }
        private AttackExecutedEvent ResolveMelee(AttackExecutedEvent action, Vector3 direction, float range, bool legacyMelee)
        {
            if (!CanSimulate) return action;
            var origin = transform.position + new Vector3(0, .25f, 0); var damage = action.Damage;
            if (!legacyMelee)
            {
                var trace = CombatRaycastTrace.Trace(transform, origin, direction, range);
                var target = trace.Collider != null && trace.Collider.gameObject.layer != 6
                    ? trace.Collider.GetComponentInParent<Health>() : null;
                if (target != null && target.IsDead) target = null;
                action = ResolveImpact(action, trace.Point, target, trace.Contact && target == null);
                return action;
            }
            var center = MeleeHitGeometry.Center(transform, Quaternion.Inverse(transform.rotation) * (Vector3.up * hitSphereOffset.y + direction * hitSphereOffset.z));
            var radius = hitSphereRadius * range / MeleeHitGeometry.Reach;
            var hits = Physics.OverlapSphere(center, MeleeHitGeometry.CandidateRadius(radius), targetLayerMask, QueryTriggerInteraction.Ignore);
            damagedTargets.Clear();
            foreach (var hit in hits)
            {
                if (!CanInteract) break;
                if (hit.transform.IsChildOf(transform) || !MeleeHitGeometry.InReach(transform.position, direction, hit.bounds.center, range)
                    || !MeleeHitGeometry.TouchesSphere(hit, center, radius)) continue;
                var target = hit.GetComponentInParent<Health>();
                if (target == null || !damagedTargets.Add(target)) continue;
                if (Physics.Linecast(origin, hit.bounds.center, 1 << 6, QueryTriggerInteraction.Ignore)) continue;
                action.Damage = damage;
                var resolved = ResolveImpact(action, hit.bounds.center, target, false);
                if (resolved.Damage > 0) action = resolved;
            }
            return action;
        }
        public bool TryThrow(float worldX, float worldZ)
        {
            if (!CanInteract || !InputAllowed || !loadout.HasWeapon || Time.timeAsDouble < nextAttackAt || !flights.CanLaunch
                || !CombatAim.TryNormalizeHorizontal(worldX, worldZ, out var x, out var z)) return false;
            var direction = new Vector3(x, 0, z); var old = loadout;
            transform.rotation = Quaternion.LookRotation(direction);
            nextAttackAt = Time.timeAsDouble + WeaponProfile.Melee.Cooldown;
            var drop = new CombatWeaponDrop(WeaponProfile.PickupOf(old.Kind),
                old.Ammo, old.Durability, nextAttackAt);
            SetLoadout(old.DropEquipped()); poseUntil = Time.timeAsDouble + .5;
            var origin = transform.position + new Vector3(0, .25f, 0) - Vector3.Cross(Vector3.up, direction) * .42f + direction * .65f;
            var action = CreateAction(old.Mode, origin, origin + direction * 10, 1, true);
            action.Kind = old.Kind;
            var sprinting = sprintSource != null && sprintSource.IsSprinting;
            flights.Launch(action, direction, drop, sprinting); AttackExecuted?.Invoke(action); return true;
        }
        private AttackExecutedEvent CreateAction(WeaponMode weapon, Vector3 origin, Vector3 end, int damage, bool isThrow) => new AttackExecutedEvent
        {
            SessionId = "offline", LifeId = 1, Sequence = ++sequence, Weapon = weapon, Damage = damage, IsThrow = isThrow,
            ServerTime = Time.timeAsDouble, OriginX = origin.x, OriginY = origin.y, OriginZ = origin.z,
            ImpactX = end.x, ImpactY = end.y, ImpactZ = end.z, Outcome = HitOutcome.Missed
        };
        private AttackExecutedEvent ResolveImpact(AttackExecutedEvent action, Vector3 point, Health target, bool blocked, Vector3 incoming = default)
        {
            var damage = action.Damage;
            action.ImpactX = point.x; action.ImpactY = point.y; action.ImpactZ = point.z;
            action.Damage = 0; action.Outcome = blocked ? HitOutcome.BlockedByObstacle : HitOutcome.Missed;
            if (target != null && target != health && !target.IsDead)
            {
                var previous = target.CurrentHealth;
                if (!target.TakeDamage(damage)) return action;
                action.Damage = previous - target.CurrentHealth;
                action.Outcome = target.IsDead ? HitOutcome.Elimination : damage > 1 ? HitOutcome.Buffed : HitOutcome.Normal;
                var direction = incoming.sqrMagnitude > .000001f ? incoming : target.transform.position - transform.position;
                if (Vector3.ProjectOnPlane(direction, Vector3.up).sqrMagnitude < .000001f) direction = transform.forward;
                if (!target.IsDead && action.Damage > 0) target.ApplyCombatImpulse(direction);
            }
            return action;
        }
        internal void ConfirmFlight(AttackExecutedEvent action, Vector3 point, Health target, bool blocked, Vector3 incoming)
        {
            if (!CanSimulate) return;
            var resolved=ResolveImpact(action, point, target, blocked, incoming);
            ImpactConfirmed?.Invoke(resolved);
        }
        private void TryCollectNearbyPickup()
        {
            var nearby = Physics.OverlapSphere(transform.position, 1.5f, LayerMask.GetMask("Pickup"), QueryTriggerInteraction.Collide);
            foreach (var collider in nearby)
            {
                var pickup = collider.GetComponentInParent<WeaponPickup>();
                if (pickup != null && pickup.TryCollect(this, transform.position)) break;
            }
        }
    }
}
