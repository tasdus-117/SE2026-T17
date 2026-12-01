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
        public event Action<HitConfirmedMessage> HitConfirmed;
        private ulong confirmedSequence;
        private long confirmedLife;
        private uint confirmedBinding;
        public bool CanReceivePickup(CombatPickupKind kind)
        {
            if (!isServer || health == null || !health.CanAct) return false;
            if (kind == CombatPickupKind.DamageBuff) return CanReceiveWeapon;
            return health.IsLifecycleBound && health.RangedWeaponsEnabled && (kind == CombatPickupKind.RangedWeapon ? !health.OwnsRangedWeapon
                : kind == CombatPickupKind.Ammo && health.OwnsRangedWeapon && health.Ammunition < WeaponProfile.Ranged.Magazine * 2);
        }
        [Server] public bool ApplyPickup(CombatPickupKind kind)
        {
            if (!CanReceivePickup(kind)) return false;
            if (kind == CombatPickupKind.DamageBuff) { GrantWeapon(); return true; }
            return health.ApplyCombatPickup(kind);
        }
        private ShotRejection PerformRanged(float x, float z, out ShotOutcome outcome)
        {
            outcome = ShotOutcome.Rejected;
            if (!isServer || !health.IsLifecycleBound || !health.CanAct) return ShotRejection.NotPlaying;
            if (!CombatAim.TryNormalizeHorizontal(x, z, out var dx, out var dz)) return ShotRejection.InvalidAim;
            if (health.Ammunition <= 0) return ShotRejection.NoAmmo;
            if (ServerTrace == null) return ShotRejection.NotPlaying;
            if (!TryBeginAttack()) return ShotRejection.Cooldown;
            var origin = transform.position + ShotMuzzleOffset;
            var trace = ServerTrace(origin, new Vector3(dx, 0, dz), (float)health.ShotRangeMetres);
            NetworkHealth target = null;
            if (NetworkServer.spawned.TryGetValue(trace.TargetNetId, out var identity))
            {
                var candidate = identity.GetComponent<NetworkHealth>();
                if (candidate != null && candidate.LifeId == trace.TargetLifeId && candidate.SessionId == health.SessionId) target = candidate;
            }
            LastExecution = ResolveExecution(origin, new Vector3(trace.X, trace.Y, trace.Z), target,
                trace.Blocked ? ShotOutcome.Blocked : target != null ? ShotOutcome.Hit : ShotOutcome.Missed, attackDamage);
            outcome = ToShotOutcome(LastExecution.Outcome); return ShotRejection.None;
        }
        private AttackExecutedEvent ResolveExecution(Vector3 origin, Vector3 impact, NetworkHealth target, ShotOutcome outcome, int damage)
        {
            var result = new AttackExecutedEvent { SessionId = health.SessionId, ShooterNetId = netId, LifeId = health.LifeId,
                Weapon = health.WeaponMode, OriginX = origin.x, OriginY = origin.y, OriginZ = origin.z,
                ImpactX = impact.x, ImpactY = impact.y, ImpactZ = impact.z,
                Outcome = outcome == ShotOutcome.Blocked ? HitOutcome.BlockedByObstacle : HitOutcome.Missed };
            if (outcome != ShotOutcome.Hit || target == null) return result;
            var hp = target.CurrentHealth; var targetLife = target.LifeId;
            if (!target.TakeDamageFrom(health, damage)) return result;
            result.TargetNetId = target.netId; result.TargetLifeId = targetLife; result.Damage = hp - target.CurrentHealth;
            result.Outcome = target.CurrentHealth == 0 ? HitOutcome.Elimination : damage > health.BaseDamage ? HitOutcome.Buffed : HitOutcome.Normal;
            return result;
        }
        private static ShotOutcome ToShotOutcome(HitOutcome value) => value == HitOutcome.BlockedByObstacle ? ShotOutcome.Blocked
            : value == HitOutcome.Missed ? ShotOutcome.Missed : ShotOutcome.Hit;
        [Server] public void PublishExecution(NetworkConnectionToClient sender, ulong sequence, uint generation)
        {
            var value = LastExecution; value.Sequence = sequence; value.BindingGeneration = generation;
            RpcAttackExecuted(value); TargetHitConfirmed(sender, new HitConfirmedMessage { Attack = value });
        }
        [ClientRpc(channel = Channels.Reliable)] private void RpcAttackExecuted(AttackExecutedEvent value)
        { if (isClient && health.SessionId == value.SessionId && health.LifeId == value.LifeId && health.BindingGeneration == value.BindingGeneration && health.MatchPhase == MatchLifecyclePhase.InProgress) AttackObserved?.Invoke(value); }
        [TargetRpc(channel = Channels.Reliable)] private void TargetHitConfirmed(NetworkConnectionToClient sender, HitConfirmedMessage message)
        {
            var value = message.Attack;
            if (!isLocalPlayer || !health.IsBindingReady || health.SessionId != value.SessionId || health.LifeId != value.LifeId
                || health.BindingGeneration != value.BindingGeneration || health.MatchPhase != MatchLifecyclePhase.InProgress
                || NetworkManager.singleton is ArenaNetworkManager manager && !manager.ClientBaselineReady) return;
            if (confirmedLife != value.LifeId || confirmedBinding != value.BindingGeneration)
            { confirmedSequence = 0; confirmedLife = value.LifeId; confirmedBinding = value.BindingGeneration; }
            if (value.Sequence <= confirmedSequence) return;
            confirmedSequence = value.Sequence; HitConfirmed?.Invoke(message);
        }
    }
}
