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
            if (!isServer || health == null || !health.CanAct || !health.AllowsStagePickup(kind)) return false;
            if (WeaponProfile.IsMeleePickup(kind)) return CanReceiveWeapon;
            return health.IsLifecycleBound && health.RangedWeaponsEnabled && !health.HasEquippedWeapon
                && kind == CombatPickupKind.RangedWeapon;
        }
        [Server] public bool ApplyPickup(CombatPickupKind kind)
        {
            if (!CanReceivePickup(kind)) return false;
            if (!health.IsLifecycleBound && kind == CombatPickupKind.DamageBuff) { GrantWeapon(); return true; }
            return health.ApplyCombatPickup(kind);
        }
        private ShotRejection PerformRanged(float x, float y, float z, float aimDistance, out ShotOutcome outcome)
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
            var dir3D = new Vector3(dx, y, dz).normalized;
            var direction = aimDistance > 0
                ? (transform.position + ShotMuzzleOffset + dir3D * aimDistance - origin).normalized : dir3D;
            LastExecution = ResolveExecution(origin, origin + direction * (float)health.ShotRangeMetres, null, ShotOutcome.Missed, 0);
            outcome = ShotOutcome.None; return ShotRejection.None;
        }
        private AttackExecutedEvent ResolveExecution(Vector3 origin, Vector3 impact, NetworkHealth target, ShotOutcome outcome, int damage, Vector3 incoming = default, WeaponKind? kindOverride = null, bool isThrow = false, int? attackStageIndex = null, SlapComboStep comboStep = SlapComboStep.None)
        {
            var activeKind = kindOverride ?? executingKind;
            var result = new AttackExecutedEvent { SessionId = health.SessionId, ShooterNetId = netId, LifeId = health.LifeId,
                Weapon = executingWeapon, Kind = activeKind, ComboStep = comboStep, IsThrow = isThrow, StageIndex = attackStageIndex ?? health.ServerStageIndex,
                BindingGeneration = health.BindingGeneration, OriginX = origin.x, OriginY = origin.y, OriginZ = origin.z,
                ImpactX = impact.x, ImpactY = impact.y, ImpactZ = impact.z,
                Outcome = outcome == ShotOutcome.Blocked ? HitOutcome.BlockedByObstacle : HitOutcome.Missed };
            if (outcome != ShotOutcome.Hit || target == null) return result;
            var hitDir = incoming.sqrMagnitude > .000001f ? incoming : impact - origin;
            var victimForward = target.TryGetComponent<NetworkCombat>(out var targetCombat) && targetCombat.FacingDirection.sqrMagnitude > .000001f
                ? targetCombat.FacingDirection : target.transform.forward;
            var feetY = target.TryGetComponent<CharacterController>(out var cc)
                ? target.transform.position.y + cc.center.y - cc.height * .5f : target.transform.position.y - 1f;
            var height = cc != null && cc.height > .01f ? cc.height : 2f;
            var zone = HitZoneResolver.Evaluate(activeKind, isThrow, impact.y, feetY, height, hitDir.x, hitDir.z, victimForward.x, victimForward.z);
            var totalDamage = damage + HitZoneResolver.BonusDamage(activeKind, isThrow, zone);
            var hp = target.CurrentHealth; var targetLife = target.LifeId;
            if (!target.TakeCombatDamageFrom(health, totalDamage, result)) return result;
            result.TargetNetId = target.netId; result.TargetLifeId = targetLife; result.Damage = hp - target.CurrentHealth;
            result.HitZone = zone;
            result.Outcome = target.CurrentHealth == 0 ? HitOutcome.Elimination
                : totalDamage > health.BaseDamage || zone != HitZone.Body ? HitOutcome.Buffed : HitOutcome.Normal;
            if (!target.IsDead && result.Damage > 0)
            {
                var direction = incoming.sqrMagnitude > .000001f ? incoming : target.transform.position - transform.position;
                if (Vector3.ProjectOnPlane(direction, Vector3.up).sqrMagnitude < .000001f) direction = facingDirection;
                if (comboStep != SlapComboStep.None)
                {
                    SlapComboRules.KnockbackFor(comboStep, out var kbSpeed, out var kbDuration);
                    target.ApplyCombatImpulse(direction, false, (float)kbSpeed, (float)kbDuration);
                }
                else target.ApplyCombatImpulse(direction);
            }
            return result;
        }
        private static ShotOutcome ToShotOutcome(HitOutcome value) => value == HitOutcome.BlockedByObstacle ? ShotOutcome.Blocked
            : value == HitOutcome.Missed ? ShotOutcome.Missed : ShotOutcome.Hit;
        [Server] public void PublishExecution(NetworkConnectionToClient sender, ulong sequence, uint generation)
        {
            var value = LastExecution; value.Sequence = ++executionSequence; value.BindingGeneration = generation; value.ServerTime = NetworkTime.time;
            // Capture damage before a throw removes its buff, or a later weapon switch changes it.
            value.Damage = value.IsThrow
                ? (value.Kind == WeaponKind.Slipper ? SlipperChargeRules.BaseThrowDamage(value.ChargeFraction) : 1)
                : value.Weapon == WeaponMode.Ranged ? executingDamage : value.Damage;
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
        [Server] public int PublishImpact(AttackExecutedEvent launch, Vector3 point, NetworkHealth target, bool blocked, Vector3 incoming = default)
        {
            if (!health.CanAct || launch.SessionId != health.SessionId || launch.LifeId != health.LifeId
                || !health.AcceptsBinding(launch.BindingGeneration) || launch.StageIndex != health.ServerStageIndex) return 0;
            var result = ResolveExecution(new Vector3(launch.OriginX, launch.OriginY, launch.OriginZ), point, target,
                blocked ? ShotOutcome.Blocked : target != null ? ShotOutcome.Hit : ShotOutcome.Missed, launch.Damage, incoming, launch.Kind, launch.IsThrow, launch.StageIndex, launch.ComboStep);
            result.Sequence = launch.Sequence; result.BindingGeneration = launch.BindingGeneration; result.IsThrow = launch.IsThrow;
            result.Weapon = launch.Weapon; result.ServerTime = NetworkTime.time;
            result.Kind = launch.Kind;
            result.ComboStep = launch.ComboStep;
            result.ChargeFraction = launch.ChargeFraction;
            result.ContactAt = launch.ContactAt;
            RpcImpact(result);
            if (connectionToClient != null) TargetHitConfirmed(connectionToClient, new HitConfirmedMessage { Attack = result });
            return result.Damage;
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
