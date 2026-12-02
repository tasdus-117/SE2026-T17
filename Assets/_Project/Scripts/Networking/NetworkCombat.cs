using System.Collections.Generic;
using SmallArena.Protocol;
using SmallArena.Domain;
using Mirror;
using UnityEngine;
using System;

namespace SmallArena.Networking
{
    /// <summary>Trusted melee simulation. No input devices, UI, client pose, or client damage values.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkHealth))]
    public sealed partial class NetworkCombat : NetworkBehaviour, ICombatPresentationSource, IDamageSource
    {
        public const float Cooldown = MeleeHitGeometry.Cooldown;
        public const int UnarmedDamage = 1;
        [SyncVar(hook = nameof(DamageChanged))] private int attackDamage = UnarmedDamage;
        public int CurrentDamage => attackDamage;
        public bool CanReceiveWeapon => isServer && health != null && health.CanAct && !health.HasEquippedWeapon
            && (health.IsLifecycleBound || attackDamage == health.BaseDamage);
        public WeaponMode EquippedWeapon => health != null ? health.WeaponMode : WeaponMode.Melee;
        public bool HasEquippedWeapon => health != null && health.HasEquippedWeapon;
        public int RemainingUses => health != null ? health.RemainingWeaponUses : 0;
        public int MaximumUses => HasEquippedWeapon ? EquippedWeapon == WeaponMode.Ranged ? WeaponProfile.Ranged.Magazine : CombatLoadout.ClubDurability : 0;
        public bool CanPresentCombat => health != null && health.CanAct;
        public bool AttackPoseActive => NetworkTime.time < attackPoseUntil;
        public event Action<AttackExecutedEvent> AttackExecuted;
        public event Action<AttackExecutedEvent> ImpactConfirmed;
        private double attackPoseUntil;
        private int executingDamage;
        private WeaponMode executingWeapon;
        public event Action<int> OnDamageChanged;
        private static readonly Vector3 Offset = MeleeHitGeometry.Offset;
        private const float Radius = MeleeHitGeometry.Radius;
        [SyncVar] private double nextAttackTime;
        public double CooldownRemaining => Math.Max(0, nextAttackTime - NetworkTime.time);
        public static readonly Vector3 ShotMuzzleOffset = new Vector3(0, .25f, 0);
        private NetworkHealth health;
        private readonly HashSet<NetworkHealth> damaged = new HashSet<NetworkHealth>();
        private void Awake() => health = GetComponent<NetworkHealth>();
        public override void OnStartServer() { nextAttackTime = 0; attackDamage = UnarmedDamage; }
        public override void OnStartClient() => OnDamageChanged?.Invoke(attackDamage);
        [Server]
        internal void GrantWeapon() { if (CanReceiveWeapon) { if (health.IsLifecycleBound) health.ApplyCombatPickup(CombatPickupKind.DamageBuff); else attackDamage = health.BaseDamage + 1; } }
        [Server] public void PublishDamage(int amount) { if (isServer) attackDamage = amount; }
        [Server] public void ResetForLife()
        {
            if (!isServer) return;
            if (health.IsLifecycleBound) health.RemoveCombatBuff();
            attackDamage = health.BaseDamage;
            if (!health.IsLifecycleBound) nextAttackTime = 0;
        }
        // Bound combat only mirrors the deadline committed by the match runtime.
        [Server] public void PublishRuntimeDeadline(double deadline) { if (isServer) nextAttackTime = deadline; }
        private bool TryBeginAttack()
        {
            // Runtime publication can break the last club and clear its bonus before hit resolution.
            var damage = attackDamage; var weapon = health.WeaponMode;
            if (health.IsLifecycleBound)
            {
                if (!health.TryBeginRuntimeAttack()) return false;
                executingDamage = damage; executingWeapon = weapon; attackPoseUntil = NetworkTime.time + .4;
                return true;
            }
            var now = NetworkTime.localTime;
            if (now < nextAttackTime) return false;
            nextAttackTime = now + health.AttackCooldownSeconds;
            executingDamage = damage; executingWeapon = weapon; attackPoseUntil = NetworkTime.time + .4;
            return true;
        }
        private void DamageChanged(int previous, int current) => OnDamageChanged?.Invoke(current);

        [Server] internal ShotRejection PerformShot(float aimX, float aimZ, out ShotOutcome outcome)
            => PerformAimedShot(aimX, aimZ, 0, out outcome);
        [Server] internal ShotRejection PerformAimedShot(float aimX, float aimZ, float aimDistance, out ShotOutcome outcome)
        {
            LastExecution = default;
            outcome = ShotOutcome.Rejected;
            if (!Ballistics.Finite(aimDistance) || aimDistance < 0 || aimDistance > WeaponProfile.Ranged.Range) return ShotRejection.InvalidAim;
            if (health.WeaponMode == WeaponMode.Ranged) return PerformRanged(aimX, aimZ, aimDistance, out outcome);
            if (!isServer || !health.IsLifecycleBound || !health.CanAct) return ShotRejection.NotPlaying;
            if (!CombatAim.TryNormalizeHorizontal(aimX, aimZ, out var dx, out var dz)) return ShotRejection.InvalidAim;
            if (!TryBeginAttack()) return ShotRejection.Cooldown;
            var origin = transform.position + ShotMuzzleOffset;
            facingDirection = new Vector3(dx, 0, dz);
            transform.rotation = Quaternion.LookRotation(facingDirection);
            var hit = CombatRaycastTrace.Trace(transform, origin, facingDirection, (float)health.ShotRangeMetres);
            var target = hit.Collider != null ? hit.Collider.GetComponentInParent<NetworkHealth>() : null;
            var validTarget = target != null && target != health && target.isServer && target.IsLifecycleBound
                && target.SessionId == health.SessionId && target.LifeId > 0 && target.CanBeDamaged;
            outcome = !hit.Contact ? ShotOutcome.Missed : validTarget ? ShotOutcome.Hit : ShotOutcome.Blocked;
            LastExecution = ResolveExecution(origin, hit.Point, validTarget ? target : null, outcome, executingDamage);
            outcome = ToShotOutcome(LastExecution.Outcome);
            return ShotRejection.None;
        }

        [Server]
        internal void PerformAttack(Vector3 aimDirection)
        {
            // Bound matches use the sealed session roster and its spawn deadline, not transport-wide counts.
            if (!health.IsLifecycleBound)
                foreach (var connection in NetworkServer.connections.Values)
                    if (connection.isAuthenticated && connection.identity == null) return;
            // This arena keeps world +Z facing. Requests cannot extend range or rotate the hitbox.
            if (!isServer || !health.CanAct || health.WeaponMode != WeaponMode.Melee
                || !CombatAim.IsLegacyMeleeDirection(aimDirection.x, aimDirection.y, aimDirection.z)
                || !TryBeginAttack()) return;
            var center = MeleeHitGeometry.Center(transform, Offset);
            LastExecution = ResolveExecution(transform.position + ShotMuzzleOffset, center, null, ShotOutcome.Missed, executingDamage);
            var hits = Physics.OverlapSphere(center, MeleeHitGeometry.CandidateRadius(Radius), (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore);
            damaged.Clear();
            foreach (var hit in hits)
            {
                if (!health.CanAct) break;
                if (hit == null || !MeleeHitGeometry.InReach(transform.position, Vector3.forward, hit.bounds.center)
                    || !MeleeHitGeometry.TouchesSphere(hit, center, Radius)) continue;
                var target = hit.GetComponentInParent<NetworkHealth>();
                if (target == null || target == health || !target.isServer || !target.CanBeDamaged || !damaged.Add(target)) continue;
                if (Physics.Linecast(center - Vector3.forward * Offset.z, hit.bounds.center, 1 << 6, QueryTriggerInteraction.Ignore)) continue;
                var execution = ResolveExecution(transform.position + ShotMuzzleOffset, hit.bounds.center, target, ShotOutcome.Hit, executingDamage);
                if (execution.Damage > 0) LastExecution = execution;
            }
            facingDirection = Vector3.forward;
            PublishExecution(connectionToClient, 0, health.BindingGeneration);
        }
    }
}
