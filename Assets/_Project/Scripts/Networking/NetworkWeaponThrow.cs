using System;
using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Networking
{
    public sealed partial class NetworkCombat
    {
        [SyncVar] private Vector3 facingDirection = Vector3.forward;
        public Vector3 FacingDirection => facingDirection;
        private long facingLife;
        private uint facingBinding;
        private bool hasViewFacing;
        private bool HasViewFacing => hasViewFacing && facingLife == health.LifeId && facingBinding == health.BindingGeneration;
        private Vector3 lastRequestedFacing;
        private double lastFacingRequest = double.NegativeInfinity;
        private long requestedFacingLife;
        private uint requestedFacingBinding;
        public bool HasThrowTarget { get; private set; }
        public const float MaximumAimSlope = 32f;
        private void SetAttackFacing(Vector3 direction)
        {
            if (HasViewFacing) return;
            facingDirection = direction;
            transform.rotation = Quaternion.LookRotation(direction);
        }
        [Server] public void PublishMovementFacing(Vector3 direction)
        {
            if (HasViewFacing || AttackPoseActive || direction.sqrMagnitude < .0001f) return;
            facingDirection = new Vector3(direction.x, 0, direction.z).normalized;
            transform.rotation = Quaternion.LookRotation(facingDirection);
        }
        public Func<bool> ServerCanLaunch, ServerCanThrow;
        public Action<AttackExecutedEvent, CombatWeaponDrop?> ServerLaunch;
        private readonly ShotRequestGate facingGate = new ShotRequestGate(), throwGate = new ShotRequestGate(), chargeGate = new ShotRequestGate();
        private ulong localFacingSequence, localThrowSequence, localChargeSequence, executionSequence;
        private double chargeStartServerTime;
        private long chargeLifeId;
        private uint chargeBinding;
        private CombatWeaponDrop? pendingDrop;
        [Server] public void ClearThrowCharge() { chargeStartServerTime = 0; chargeLifeId = 0; chargeBinding = 0; }
        public Vector3 MuzzlePosition => transform.position + ShotMuzzleOffset + Vector3.Cross(Vector3.up, facingDirection) * -.42f + facingDirection * .65f;
        private bool CanRequest => isActiveAndEnabled && isLocalPlayer && isClient && NetworkClient.ready && health != null && health.CanAct
            && (!(NetworkManager.singleton is ArenaNetworkManager manager) || manager.ClientBaselineReady);
        public void RequestFacing(Vector3 direction, bool throttle = false)
        {
            if (!CanRequest || localFacingSequence == ulong.MaxValue
                || !CombatAim.TryNormalizeHorizontal(direction.x, direction.z, out var x, out var z)) return;
            direction = new Vector3(x, 0, z);
            var elapsed = Time.unscaledTimeAsDouble - lastFacingRequest;
            if (throttle && requestedFacingLife == health.LifeId && requestedFacingBinding == health.BindingGeneration
                && (elapsed < .05 || elapsed < .2 && Vector3.Angle(lastRequestedFacing, direction) < 1f)) return;
            lastFacingRequest = Time.unscaledTimeAsDouble; lastRequestedFacing = direction;
            requestedFacingLife = health.LifeId; requestedFacingBinding = health.BindingGeneration;
            CmdFacing(new ShotIntent { AimX = x, AimZ = z, LifeId = health.LifeId,
                BindingGeneration = health.BindingGeneration, Timestamp = NetworkTime.predictedTime, Sequence = ++localFacingSequence });
        }
        public void RequestBeginThrowCharge()
        {
            if (CanRequest && health.WeaponKind == WeaponKind.Slipper && localChargeSequence < ulong.MaxValue)
                CmdBeginThrowCharge(new ShotIntent { LifeId = health.LifeId, BindingGeneration = health.BindingGeneration,
                    Timestamp = NetworkTime.predictedTime, Sequence = ++localChargeSequence });
        }
        public void RequestCancelThrowCharge()
        {
            if (CanRequest && localChargeSequence < ulong.MaxValue)
                CmdCancelThrowCharge(new ShotIntent { LifeId = health.LifeId, BindingGeneration = health.BindingGeneration,
                    Timestamp = NetworkTime.predictedTime, Sequence = ++localChargeSequence });
        }
        public void RequestThrow() => RequestThrow(0f);
        public void RequestThrow(float aimY) => RequestThrow(new Vector3(0, aimY, 0), 0);
        public void RequestThrow(Vector3 aim, float distance)
        {
            if (CanRequest && localThrowSequence < ulong.MaxValue)
                CmdThrow(new ShotIntent { AimX = aim.x, AimY = aim.y, AimZ = aim.z, AimDistance = distance, LifeId = health.LifeId, BindingGeneration = health.BindingGeneration,
                    Timestamp = NetworkTime.predictedTime, Sequence = ++localThrowSequence });
        }
        private bool ValidOwner(NetworkConnectionToClient sender) => sender != null && sender.isAuthenticated && sender == connectionToClient
            && sender.identity == netIdentity && NetworkServer.connections.TryGetValue(sender.connectionId, out var current) && ReferenceEquals(current, sender);
        private bool ValidAction(ShotIntent intent, NetworkConnectionToClient sender, ShotRequestGate gate) => isActiveAndEnabled && ValidOwner(sender)
            && health.IsLifecycleBound && health.CanAct && health.AcceptsBinding(intent.BindingGeneration)
            && gate.Process(health.LifeId, intent.LifeId, intent.Sequence, intent.Timestamp, NetworkTime.localTime,
                health.BindingGeneration, intent.BindingGeneration, health.IsBindingReady) == ShotRejection.None;
        [Command(channel = Channels.Reliable)] private void CmdFacing(ShotIntent intent, NetworkConnectionToClient sender = null)
        {
            if (ValidAction(intent, sender, facingGate) && CombatAim.TryNormalizeHorizontal(intent.AimX, intent.AimZ, out var x, out var z))
            {
                hasViewFacing = true; facingLife = health.LifeId; facingBinding = health.BindingGeneration;
                facingDirection = new Vector3(x, 0, z); transform.rotation = Quaternion.LookRotation(facingDirection);
            }
        }
        [Command(channel = Channels.Reliable)] private void CmdBeginThrowCharge(ShotIntent intent, NetworkConnectionToClient sender = null)
        {
            if (!ValidAction(intent, sender, chargeGate) || health.WeaponKind != WeaponKind.Slipper
                || !health.AllowsStageAttack(health.WeaponKind, true) || chargeLifeId != 0) return;
            chargeStartServerTime = NetworkTime.localTime;
            chargeLifeId = health.LifeId;
            chargeBinding = health.BindingGeneration;
        }
        [Command(channel = Channels.Reliable)] private void CmdCancelThrowCharge(ShotIntent intent, NetworkConnectionToClient sender = null)
        {
            if (ValidAction(intent, sender, chargeGate) && chargeLifeId == intent.LifeId && chargeBinding == intent.BindingGeneration)
                ClearThrowCharge();
        }
        [Command(channel = Channels.Reliable)] private void CmdThrow(ShotIntent intent, NetworkConnectionToClient sender = null)
        {
            if (!ValidAction(intent, sender, throwGate) || ServerLaunch == null || ServerCanThrow?.Invoke() != true) return;
            if (!Ballistics.Finite(intent.AimDistance) || intent.AimDistance < 0 || intent.AimDistance > WeaponProfile.Ranged.Range
                || intent.AimDistance > 0 && (!Ballistics.Finite(intent.AimY)
                    || !CombatAim.TryNormalizeHorizontal(intent.AimX, intent.AimZ, out _, out _))) return;
            var weapon = health.WeaponMode;
            var kind = health.WeaponKind;
            var chargeFraction = 0f;
            if (kind == WeaponKind.Slipper && chargeStartServerTime > 0 && chargeLifeId == health.LifeId && chargeBinding == health.BindingGeneration)
                chargeFraction = (float)SlipperChargeRules.ChargeFraction(NetworkTime.localTime - chargeStartServerTime);
            ClearThrowCharge();
            var drop = health.ThrowCombatWeapon(); if (!drop.HasValue) return;
            var throwDirection = facingDirection;
            if ((intent.AimX != 0 || intent.AimZ != 0) && CombatAim.TryNormalizeHorizontal(intent.AimX, intent.AimZ, out var dx, out var dz))
            { throwDirection = new Vector3(dx, 0, dz); SetAttackFacing(throwDirection); }
            var clampedAimY = Ballistics.Finite(intent.AimY) ? Mathf.Clamp(intent.AimY, -0.45f, 0.55f) : 0f;
            attackPoseUntil = NetworkTime.time + .5;
            pendingDrop = drop;
            var origin = MuzzlePosition;
            HasThrowTarget = intent.AimDistance > 0;
            var target = HasThrowTarget
                ? transform.position + ShotMuzzleOffset + new Vector3(throwDirection.x, Mathf.Clamp(intent.AimY, -MaximumAimSlope, MaximumAimSlope), throwDirection.z).normalized * intent.AimDistance
                : origin + throwDirection * 10 + Vector3.up * clampedAimY * 10;
            LastExecution = new AttackExecutedEvent { SessionId = health.SessionId, ShooterNetId = netId, LifeId = health.LifeId,
                Weapon = weapon, Kind = kind, IsThrow = true, StageIndex = health.ServerStageIndex, ChargeFraction = chargeFraction, Outcome = HitOutcome.Missed,
                OriginX = origin.x, OriginY = origin.y, OriginZ = origin.z,
                ImpactX = target.x, ImpactY = target.y, ImpactZ = target.z };
            PublishExecution(sender, intent.Sequence, intent.BindingGeneration);
        }
    }
}
