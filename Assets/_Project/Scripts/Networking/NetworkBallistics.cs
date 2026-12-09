using System;
using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Networking
{
    public sealed partial class NetworkCombat
    {
        public Func<Vector3, Vector3, float, BallisticTraceResult> ServerTrace;
        public AttackExecutedEvent LastExecution { get; private set; }
        public static event Action<AttackExecutedEvent> AttackObserved;
        public static event Action<AttackExecutedEvent> ImpactObserved;
        public event Action<HitConfirmedMessage> HitConfirmed;
        private readonly System.Collections.Generic.HashSet<ulong> confirmedSequences = new System.Collections.Generic.HashSet<ulong>();
        private long confirmedLife;
        private uint confirmedBinding;
        public bool CanReceivePickup(CombatPickupKind kind)
        {
            if (!isServer || health == null || !health.CanAct) return false;
            if (WeaponProfile.IsMeleePickup(kind)) return CanReceiveWeapon;
            return health.IsLifecycleBound && health.RangedWeaponsEnabled && !health.HasEquippedWeapon
                && kind == CombatPickupKind.RangedWeapon;
        }
        [Server] public bool ApplyPickup(CombatPickupKind kind)
        {
            if (!CanReceivePickup(kind)) return false;
            if (kind == CombatPickupKind.DamageBuff) { GrantWeapon(); return true; }
            return health.ApplyCombatPickup(kind);
        }
        private ShotRejection PerformRanged(float x, float z, float aimDistance, out ShotOutcome outcome)
        {
            outcome = ShotOutcome.Rejected;
            if (!isServer || !health.IsLifecycleBound || !health.CanAct) return ShotRejection.NotPlaying;
            if (!CombatAim.TryNormalizeHorizontal(x, z, out var dx, out var dz)) return ShotRejection.InvalidAim;
            if (health.Ammunition <= 0) return ShotRejection.NoAmmo;
            if (ServerLaunch == null || ServerCanLaunch?.Invoke() != true) return ShotRejection.NotPlaying;
            if (!TryBeginAttack()) return ShotRejection.Cooldown;
            facingDirection = new Vector3(dx, 0, dz);
            transform.rotation = Quaternion.LookRotation(facingDirection);
            var origin = MuzzlePosition;
            var direction = aimDistance > 0
                ? (transform.position + ShotMuzzleOffset + facingDirection * aimDistance - origin).normalized : facingDirection;
            LastExecution = ResolveExecution(origin, origin + direction * (float)health.ShotRangeMetres, null, ShotOutcome.Missed, 0);
            outcome = ShotOutcome.None; return ShotRejection.None;
        }
        private AttackExecutedEvent ResolveExecution(Vector3 origin, Vector3 impact, NetworkHealth target, ShotOutcome outcome, int damage, Vector3 incoming = default)
        {
            var result = new AttackExecutedEvent { SessionId = health.SessionId, ShooterNetId = netId, LifeId = health.LifeId,
                Weapon = executingWeapon, Kind = executingKind, OriginX = origin.x, OriginY = origin.y, OriginZ = origin.z,
                ImpactX = impact.x, ImpactY = impact.y, ImpactZ = impact.z,
                Outcome = outcome == ShotOutcome.Blocked ? HitOutcome.BlockedByObstacle : HitOutcome.Missed };
            if (outcome != ShotOutcome.Hit || target == null) return result;
            var hp = target.CurrentHealth; var targetLife = target.LifeId;
            if (!target.TakeDamageFrom(health, damage)) return result;
            result.TargetNetId = target.netId; result.TargetLifeId = targetLife; result.Damage = hp - target.CurrentHealth;
            result.Outcome = target.CurrentHealth == 0 ? HitOutcome.Elimination : damage > health.BaseDamage ? HitOutcome.Buffed : HitOutcome.Normal;
            if (!target.IsDead && result.Damage > 0)
            {
                var direction = incoming.sqrMagnitude > .000001f ? incoming : target.transform.position - transform.position;
                if (Vector3.ProjectOnPlane(direction, Vector3.up).sqrMagnitude < .000001f) direction = facingDirection;
                target.ApplyCombatImpulse(direction);
            }
            return result;
        }
        private static ShotOutcome ToShotOutcome(HitOutcome value) => value == HitOutcome.BlockedByObstacle ? ShotOutcome.Blocked
            : value == HitOutcome.Missed ? ShotOutcome.Missed : ShotOutcome.Hit;
        [Server] public void PublishExecution(NetworkConnectionToClient sender, ulong sequence, uint generation)
        {
            var value = LastExecution; value.Sequence = ++executionSequence; value.BindingGeneration = generation; value.ServerTime = NetworkTime.time;
            // Capture damage before a throw removes its buff, or a later weapon switch changes it.
            value.Damage = value.IsThrow ? 1 : value.Weapon == WeaponMode.Ranged ? executingDamage : value.Damage;
            LastExecution = value;
            if (value.ContactAt > value.ServerTime)
            {
                CapturePendingTargetLives();
                pendingAttack = value;
            }
            if (value.IsThrow || value.Weapon == WeaponMode.Ranged)
            {
                ServerLaunch(value, pendingDrop); pendingDrop = null;
                if (!value.IsThrow) health.ApplyCombatImpulse(new Vector3(value.OriginX-value.ImpactX, 0, value.OriginZ-value.ImpactZ), true);
            }
            RpcAttackExecuted(value);
            if (!value.IsThrow && value.Weapon == WeaponMode.Melee && value.ContactAt <= value.ServerTime && sender != null)
                TargetHitConfirmed(sender, new HitConfirmedMessage { Attack = value });
        }
        [Server] public void PublishImpact(AttackExecutedEvent launch, Vector3 point, NetworkHealth target, bool blocked, Vector3 incoming = default)
        {
            var result = ResolveExecution(new Vector3(launch.OriginX, launch.OriginY, launch.OriginZ), point, target,
                blocked ? ShotOutcome.Blocked : target != null ? ShotOutcome.Hit : ShotOutcome.Missed, launch.Damage, incoming);
            result.Sequence = launch.Sequence; result.BindingGeneration = launch.BindingGeneration; result.IsThrow = launch.IsThrow;
            result.Weapon = launch.Weapon; result.ServerTime = NetworkTime.time;
            result.Kind = launch.Kind;
            result.ContactAt = launch.ContactAt;
            RpcImpact(result);
            if (connectionToClient != null) TargetHitConfirmed(connectionToClient, new HitConfirmedMessage { Attack = result });
        }
        [ClientRpc(channel = Channels.Reliable)] private void RpcImpact(AttackExecutedEvent value)
        { if (isClient && health.SessionId == value.SessionId && health.LifeId == value.LifeId && health.BindingGeneration == value.BindingGeneration && health.MatchPhase == MatchLifecyclePhase.InProgress) ImpactObserved?.Invoke(value); }
        [ClientRpc(channel = Channels.Reliable)] private void RpcAttackExecuted(AttackExecutedEvent value)
        { if (isClient && health.SessionId == value.SessionId && health.LifeId == value.LifeId && health.BindingGeneration == value.BindingGeneration && health.MatchPhase == MatchLifecyclePhase.InProgress) { AttackObserved?.Invoke(value); AttackExecuted?.Invoke(value); } }
        [TargetRpc(channel = Channels.Reliable)] private void TargetHitConfirmed(NetworkConnectionToClient sender, HitConfirmedMessage message)
        {
            var value = message.Attack;
            if (!isLocalPlayer || !health.IsBindingReady || health.SessionId != value.SessionId || health.LifeId != value.LifeId
                || health.BindingGeneration != value.BindingGeneration || health.MatchPhase != MatchLifecyclePhase.InProgress
                || NetworkManager.singleton is ArenaNetworkManager manager && !manager.ClientBaselineReady) return;
            if (confirmedLife != value.LifeId || confirmedBinding != value.BindingGeneration)
            { confirmedSequences.Clear(); confirmedLife = value.LifeId; confirmedBinding = value.BindingGeneration; }
            // Flight impacts may arrive in a different order from action acceptance.
            if (!confirmedSequences.Add(value.Sequence)) return;
            HitConfirmed?.Invoke(message);
            ImpactConfirmed?.Invoke(value);
        }
    }
}
