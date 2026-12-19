using System.Collections.Generic;
using SmallArena.Protocol;
using SmallArena.Domain;
using Mirror;
using UnityEngine;
using System;

namespace SmallArena.Networking
{
    // Local adapter seam shared by Client input and offline Server simulation without an assembly cycle.
    public interface IAimTargetSource
    {
        bool TryReadAimTarget(out Vector3 target);
    }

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
        public WeaponKind EquippedKind => health != null ? health.WeaponKind : WeaponKind.Unarmed;
        public int StageIndex => health != null ? health.StageIndex : 0;
        [SyncVar] private AttackExecutedEvent pendingAttack = default;
        public AttackExecutedEvent PendingAttack => pendingAttack;
        public bool HasEquippedWeapon => health != null && health.HasEquippedWeapon;
        public int RemainingUses => health != null ? health.RemainingWeaponUses : 0;
        public int MaximumUses => HasEquippedWeapon ? EquippedWeapon == WeaponMode.Ranged ? WeaponProfile.Ranged.Magazine
            : EquippedKind == WeaponKind.Slipper ? CombatLoadout.SlipperDurability : CombatLoadout.ClubDurability : 0;
        public bool CanPresentCombat => this != null && isActiveAndEnabled && health != null && health.CanAct;
        public bool AttackPoseActive => NetworkTime.time < attackPoseUntil;
        public event Action<AttackExecutedEvent> AttackExecuted;
        public event Action<AttackExecutedEvent> ImpactConfirmed;
        private double attackPoseUntil;
        private int executingDamage;
        private WeaponMode executingWeapon;
        private WeaponKind executingKind;
        private SlapComboStep executingComboStep;
        private float executingRange;
        private int pendingDamage;
        private float pendingRange;
        private bool pendingLegacy;
        private readonly List<MeleeHitGeometry.SlapArcContact> slapContacts = new List<MeleeHitGeometry.SlapArcContact>(8);
        private readonly Dictionary<uint, (long Life, uint Binding)> pendingTargetLives = new Dictionary<uint, (long, uint)>(4);
        private void CapturePendingTargetLives()
        {
            pendingTargetLives.Clear();
            foreach (var identity in NetworkServer.spawned.Values)
                if (identity.TryGetComponent<NetworkHealth>(out var target) && target.SessionId == health.SessionId)
                    pendingTargetLives[target.netId] = (target.LifeId, target.BindingGeneration);
        }
        private bool IsPendingTarget(NetworkHealth target, AttackExecutedEvent action) => target != null
            && target.SessionId == action.SessionId && pendingTargetLives.TryGetValue(target.netId, out var accepted)
            && target.LifeId == accepted.Life
            && (action.ComboStep == SlapComboStep.None || target.BindingGeneration == accepted.Binding);
        private readonly ShotRequestGate slapResetGate = new ShotRequestGate();
        private ulong localSlapResetSequence;
        public void RequestResetSlapCombo()
        {
            if (CanRequest && SlapComboRules.IsEnabled(StageIndex, EquippedKind) && localSlapResetSequence < ulong.MaxValue)
                CmdResetSlapCombo(new ShotIntent { LifeId = health.LifeId, BindingGeneration = health.BindingGeneration,
                    Timestamp = NetworkTime.predictedTime, Sequence = ++localSlapResetSequence });
        }
        [Command(channel = Channels.Reliable)]
        private void CmdResetSlapCombo(ShotIntent intent, NetworkConnectionToClient sender = null)
        {
            if (!ValidAction(intent, sender, slapResetGate)) return;
            health.ResetRuntimeSlapCombo();
        }
        public event Action<int> OnDamageChanged;
        private static readonly Vector3 Offset = MeleeHitGeometry.Offset;
        private const float Radius = MeleeHitGeometry.Radius;
        [SyncVar] private double nextAttackTime;
        public double CooldownRemaining => Math.Max(0, nextAttackTime - NetworkTime.time);
        public static readonly Vector3 ShotMuzzleOffset = new Vector3(0, .25f, 0);
        private NetworkHealth health;
        private readonly HashSet<NetworkHealth> damaged = new HashSet<NetworkHealth>();
        private void Awake() => health = GetComponent<NetworkHealth>();
        public override void OnStartServer()
        {
            nextAttackTime = 0; attackDamage = UnarmedDamage;
            health.OnLifecycleChanged += InvalidatePending;
        }
        private void InvalidatePending()
        {
            if (pendingAttack.Sequence != 0 && (!health.CanAct || health.SessionId != pendingAttack.SessionId
                || health.LifeId != pendingAttack.LifeId || !health.AcceptsBinding(pendingAttack.BindingGeneration)))
                pendingAttack = default;
            if (!health.CanAct || health.WeaponKind != WeaponKind.Slipper) ClearThrowCharge();
        }
        public override void OnStartClient() => OnDamageChanged?.Invoke(attackDamage);
        [Server]
        internal void GrantWeapon() { if (CanReceiveWeapon) { if (health.IsLifecycleBound) health.ApplyCombatPickup(CombatPickupKind.DamageBuff); else attackDamage = health.BaseDamage + 1; } }
        [Server] public void PublishDamage(int amount) { if (isServer) attackDamage = amount; }
        [Server] public void ResetForLife()
        {
            if (!isServer) return;
            ClearThrowCharge();
            if (health.IsLifecycleBound) health.RemoveCombatBuff();
            attackDamage = health.BaseDamage;
            if (!health.IsLifecycleBound) nextAttackTime = 0;
        }
        // Bound combat only mirrors the deadline committed by the match runtime.
        [Server] public void PublishRuntimeDeadline(double deadline) { if (isServer) nextAttackTime = deadline; }
        private bool TryBeginAttack(bool isSecondarySlap = false)
        {
            if (!isServer || !isActiveAndEnabled) return false;
            // Runtime publication can break the last club and clear its bonus before hit resolution.
            var damage = attackDamage; var weapon = health.WeaponMode;
            var kind = health.WeaponKind; var range = (float)health.ShotRangeMetres;
            var step = SlapComboStep.None;
            if (health.IsLifecycleBound)
            {
                if (!health.TryBeginRuntimeAttack(isSecondarySlap, out step)) return false;
            }
            else
            {
                var now = NetworkTime.localTime;
                if (now < nextAttackTime || isSecondarySlap) return false;
                nextAttackTime = now + health.AttackCooldownSeconds;
            }
            executingComboStep = step;
            executingDamage = step != SlapComboStep.None && isSecondarySlap ? SlapComboRules.BaseDamage(step) : damage;
            executingWeapon = weapon; executingKind = kind;
            executingRange = step != SlapComboStep.None ? (float)SlapComboRules.ReachFor(step, range) : range;
            attackPoseUntil = NetworkTime.time + (step != SlapComboStep.None ? SlapComboRules.PoseSeconds(step) : WeaponProfile.PoseSeconds(kind));
            return true;
        }
        private void DamageChanged(int previous, int current) => OnDamageChanged?.Invoke(current);

        [Server] internal ShotRejection PerformShot(float aimX, float aimZ, out ShotOutcome outcome)
            => PerformAimedShot(aimX, 0f, aimZ, 0, false, out outcome);
        [Server] internal ShotRejection PerformAimedShot(float aimX, float aimZ, float aimDistance, out ShotOutcome outcome)
            => PerformAimedShot(aimX, 0f, aimZ, aimDistance, false, out outcome);
        [Server] internal ShotRejection PerformAimedShot(float aimX, float aimY, float aimZ, float aimDistance, out ShotOutcome outcome)
            => PerformAimedShot(aimX, aimY, aimZ, aimDistance, false, out outcome);
        [Server] internal ShotRejection PerformAimedShot(float aimX, float aimY, float aimZ, float aimDistance, bool isSecondarySlap, out ShotOutcome outcome)
        {
            LastExecution = default;
            outcome = ShotOutcome.Rejected;
            if (!isActiveAndEnabled) return ShotRejection.NotPlaying;
            if (!Ballistics.Finite(aimDistance) || aimDistance < 0 || aimDistance > WeaponProfile.Ranged.Range) return ShotRejection.InvalidAim;
            var limit = health.WeaponMode == WeaponMode.Ranged && aimDistance > 0 ? MaximumAimSlope : .6f;
            var clampedY = Ballistics.Finite(aimY) ? Mathf.Clamp(aimY, -limit, limit) : 0f;
            if (health.WeaponMode == WeaponMode.Ranged)
                return isSecondarySlap ? ShotRejection.NotPlaying : PerformRanged(aimX, clampedY, aimZ, aimDistance, out outcome);
            if (!isServer || !health.IsLifecycleBound || !health.CanAct) return ShotRejection.NotPlaying;
            if (!CombatAim.TryNormalizeHorizontal(aimX, aimZ, out var dx, out var dz)) return ShotRejection.InvalidAim;
            if (!TryBeginAttack(isSecondarySlap)) return ShotRejection.Cooldown;
            var origin = transform.position + ShotMuzzleOffset;
            SetAttackFacing(new Vector3(dx, 0, dz));
            var rayDirection = new Vector3(dx, clampedY, dz).normalized;
            var windup = executingComboStep != SlapComboStep.None ? SlapComboRules.WindupSeconds(executingComboStep) : WeaponProfile.Windup(executingKind);
            if (windup > 0)
            {
                LastExecution = ResolveExecution(origin, origin + rayDirection * executingRange, null, ShotOutcome.Missed, 0, default, executingKind, false, health.ServerStageIndex, executingComboStep);
                var scheduled = LastExecution; scheduled.ContactAt = NetworkTime.time + windup;
                LastExecution = scheduled; pendingDamage = executingDamage; pendingRange = executingRange;
                pendingLegacy = false;
                outcome = ShotOutcome.None; return ShotRejection.None;
            }
            if (MeleeHitGeometry.UsesFrontArc(executingKind, executingComboStep))
            {
                LastExecution = ResolveMeleeArcExecution(origin, rayDirection, executingKind, executingComboStep, executingRange, executingDamage, health.ServerStageIndex, false, default);
                outcome = ToShotOutcome(LastExecution.Outcome);
                return ShotRejection.None;
            }
            var hit = CombatRaycastTrace.Trace(transform, origin, rayDirection, executingRange);
            var target = hit.Collider != null ? hit.Collider.GetComponentInParent<NetworkHealth>() : null;
            var validTarget = target != null && target != health && target.isServer && target.IsLifecycleBound
                && target.SessionId == health.SessionId && target.LifeId > 0 && target.CanBeDamaged;
            outcome = !hit.Contact ? ShotOutcome.Missed : validTarget ? ShotOutcome.Hit : ShotOutcome.Blocked;
            LastExecution = ResolveExecution(origin, hit.Point, validTarget ? target : null, outcome, executingDamage, rayDirection);
            outcome = ToShotOutcome(LastExecution.Outcome);
            return ShotRejection.None;
        }

        private AttackExecutedEvent ResolveMeleeArcExecution(Vector3 origin, Vector3 rayDirection, WeaponKind kind, SlapComboStep step, float range,
            int damage, int stageIndex, bool checkPendingLives, AttackExecutedEvent scheduled)
        {
            MeleeHitGeometry.ResolveMeleeArc(transform, origin, rayDirection, kind, step, range, (1 << 7) | (1 << 8),
                slapContacts, out var blocked, out var blockedPoint);
            var result = ResolveExecution(origin, blocked ? blockedPoint : origin + rayDirection * range, null,
                blocked ? ShotOutcome.Blocked : ShotOutcome.Missed, 0, rayDirection, kind, false, stageIndex, step);
            damaged.Clear();
            var anyHit = false;
            var multiTarget = step == SlapComboStep.DoubleClap;
            for (var i = 0; i < slapContacts.Count; i++)
            {
                if (!health.CanAct) break;
                var contact = slapContacts[i];
                var victim = contact.Collider != null ? contact.Collider.GetComponentInParent<NetworkHealth>() : null;
                if (victim == null || victim == health || !victim.isServer || !victim.IsLifecycleBound
                    || victim.SessionId != health.SessionId || victim.LifeId <= 0 || !victim.CanBeDamaged
                    || !damaged.Add(victim)) continue;
                if (checkPendingLives && !IsPendingTarget(victim, scheduled)) continue;
                var push = victim.transform.position - transform.position; push.y = 0f;
                if (push.sqrMagnitude < 0.000001f) push = new Vector3(rayDirection.x, 0f, rayDirection.z);
                var hitResult = ResolveExecution(origin, contact.Point, victim, ShotOutcome.Hit, damage, push,
                    kind, false, stageIndex, step);
                if (hitResult.Damage > 0)
                {
                    if (!anyHit) { result = hitResult; anyHit = true; }
                    if (!multiTarget) break;
                }
            }
            return result;
        }

        [Server]
        internal void PerformAttack(Vector3 aimDirection)
        {
            // Bound matches use the sealed session roster and its spawn deadline, not transport-wide counts.
            if (!health.IsLifecycleBound)
                foreach (var connection in NetworkServer.connections.Values)
                    if (connection.isAuthenticated && connection.identity == null) return;
            // This arena keeps world +Z facing. Requests cannot extend range or rotate the hitbox.
            if (!isServer || !isActiveAndEnabled || !health.CanAct || health.WeaponMode != WeaponMode.Melee
                || !CombatAim.IsLegacyMeleeDirection(aimDirection.x, aimDirection.y, aimDirection.z)
                || !TryBeginAttack()) return;
            if (WeaponProfile.Windup(executingKind) > 0)
            {
                facingDirection = Vector3.forward;
                var origin = transform.position + ShotMuzzleOffset;
                LastExecution = ResolveExecution(origin, origin + Vector3.forward * executingRange, null, ShotOutcome.Missed, 0);
                var scheduled = LastExecution; scheduled.ContactAt = NetworkTime.time + WeaponProfile.Windup(executingKind);
                LastExecution = scheduled; pendingDamage = executingDamage; pendingRange = executingRange; pendingLegacy = true;
                PublishExecution(connectionToClient, 0, health.BindingGeneration); return;
            }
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

        private void FixedUpdate()
        {
            if (!isServer || pendingAttack.Sequence == 0) return;
            var value = pendingAttack;
            if (health == null || !health.CanAct || health.SessionId != value.SessionId || health.LifeId != value.LifeId
                || !health.AcceptsBinding(value.BindingGeneration)) { pendingAttack = default; return; }
            if (NetworkTime.time < value.ContactAt) return;
            pendingAttack = default;
            var origin = transform.position + ShotMuzzleOffset;
            var rayDirection = new Vector3(value.ImpactX - value.OriginX, value.ImpactY - value.OriginY, value.ImpactZ - value.OriginZ).normalized;
            var direction = new Vector3(value.ImpactX - value.OriginX, 0, value.ImpactZ - value.OriginZ).normalized;
            if (rayDirection.sqrMagnitude < .000001f) rayDirection = direction;
            if (pendingLegacy)
            {
                var center = origin + direction * Offset.z;
                var radius = Radius * pendingRange / MeleeHitGeometry.Reach;
                var hits = Physics.OverlapSphere(center, MeleeHitGeometry.CandidateRadius(radius), (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore);
                damaged.Clear(); var result = value; result.Damage = 0;
                foreach (var collider in hits)
                {
                    if (!health.CanAct) break;
                    var victim = collider.GetComponentInParent<NetworkHealth>();
                    if (victim == null || victim == health || !victim.isServer || !victim.CanBeDamaged || !damaged.Add(victim)
                        || !IsPendingTarget(victim, value)
                        || !MeleeHitGeometry.InReach(transform.position, direction, collider.bounds.center, pendingRange)
                        || !MeleeHitGeometry.TouchesSphere(collider, center, radius)
                        || Physics.Linecast(origin, collider.bounds.center, 1 << 6, QueryTriggerInteraction.Ignore)) continue;
                    var push = victim.transform.position - transform.position; push.y = 0;
                    if (push.sqrMagnitude < .000001f) push = direction;
                    var hitResult = ResolveExecution(origin, collider.bounds.center, victim, ShotOutcome.Hit, pendingDamage, push, value.Kind, false, value.StageIndex);
                    if (hitResult.Damage > 0) result = hitResult;
                }
                result.Sequence = value.Sequence; result.BindingGeneration = value.BindingGeneration; result.Kind = value.Kind;
                result.ServerTime = NetworkTime.time; result.ContactAt = value.ContactAt;
                RpcImpact(result);
                if (connectionToClient != null) TargetHitConfirmed(connectionToClient, new HitConfirmedMessage { Attack = result });
                return;
            }
            if (MeleeHitGeometry.UsesFrontArc(value.Kind, value.ComboStep))
            {
                var arcResult = ResolveMeleeArcExecution(origin, rayDirection, value.Kind, value.ComboStep, pendingRange, pendingDamage, value.StageIndex, true, value);
                arcResult.Sequence = value.Sequence; arcResult.BindingGeneration = value.BindingGeneration;
                arcResult.Kind = value.Kind; arcResult.ComboStep = value.ComboStep;
                arcResult.ServerTime = NetworkTime.time; arcResult.ContactAt = value.ContactAt;
                RpcImpact(arcResult);
                if (connectionToClient != null) TargetHitConfirmed(connectionToClient, new HitConfirmedMessage { Attack = arcResult });
                return;
            }
            var hit = CombatRaycastTrace.Trace(transform, origin, rayDirection, pendingRange);
            var target = hit.Collider != null ? hit.Collider.GetComponentInParent<NetworkHealth>() : null;
            value.OriginX = origin.x; value.OriginY = origin.y; value.OriginZ = origin.z;
            value.Damage = pendingDamage;
            var impulseDirection = target != null ? target.transform.position - transform.position : direction;
            impulseDirection.y = 0;
            if (impulseDirection.sqrMagnitude < .000001f) impulseDirection = direction;
            // Contact can run after a respawn. An accepted swing may still hit a
            // retained same-life body, but must not resolve onto its replacement life.
            var validTarget = IsPendingTarget(target, value);
            PublishImpact(value, hit.Point, validTarget ? target : null, hit.Contact && !validTarget, impulseDirection);
        }
        public override void OnStopServer() { health.OnLifecycleChanged -= InvalidatePending; pendingAttack = default; pendingTargetLives.Clear(); attackPoseUntil = 0; ClearThrowCharge(); }
        private void OnDisable() { if (isServer) { pendingAttack = default; pendingTargetLives.Clear(); ClearThrowCharge(); } attackPoseUntil = 0; }
    }
}
