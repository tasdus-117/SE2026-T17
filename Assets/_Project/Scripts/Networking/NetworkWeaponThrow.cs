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
        [Server] public void PublishMovementFacing(Vector3 direction)
        {
            if (AttackPoseActive || direction.sqrMagnitude < .0001f) return;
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
        public void RequestFacing(Vector3 direction)
        {
            if (CanRequest && localFacingSequence < ulong.MaxValue)
                CmdFacing(new ShotIntent { AimX = direction.x, AimZ = direction.z, LifeId = health.LifeId,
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
        public void RequestThrow(float aimY)
        {
            if (CanRequest && localThrowSequence < ulong.MaxValue)
                CmdThrow(new ShotIntent { AimY = aimY, LifeId = health.LifeId, BindingGeneration = health.BindingGeneration,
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
            { facingDirection = new Vector3(x, 0, z); transform.rotation = Quaternion.LookRotation(facingDirection); }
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
            var weapon = health.WeaponMode;
            var kind = health.WeaponKind;
            var chargeFraction = 0f;
            if (kind == WeaponKind.Slipper && chargeStartServerTime > 0 && chargeLifeId == health.LifeId && chargeBinding == health.BindingGeneration)
                chargeFraction = (float)SlipperChargeRules.ChargeFraction(NetworkTime.localTime - chargeStartServerTime);
            ClearThrowCharge();
            var drop = health.ThrowCombatWeapon(); if (!drop.HasValue) return;
            if ((intent.AimX != 0 || intent.AimZ != 0) && CombatAim.TryNormalizeHorizontal(intent.AimX, intent.AimZ, out var dx, out var dz))
            { facingDirection = new Vector3(dx, 0, dz); transform.rotation = Quaternion.LookRotation(facingDirection); }
            var clampedAimY = Ballistics.Finite(intent.AimY) ? Mathf.Clamp(intent.AimY, -0.45f, 0.55f) : 0f;
            attackPoseUntil = NetworkTime.time + .5;
            pendingDrop = drop;
            var origin = MuzzlePosition;
            LastExecution = new AttackExecutedEvent { SessionId = health.SessionId, ShooterNetId = netId, LifeId = health.LifeId,
                Weapon = weapon, Kind = kind, IsThrow = true, StageIndex = health.ServerStageIndex, ChargeFraction = chargeFraction, Outcome = HitOutcome.Missed,
                OriginX = origin.x, OriginY = origin.y, OriginZ = origin.z,
                ImpactX = origin.x + facingDirection.x * 10, ImpactY = origin.y + clampedAimY * 10, ImpactZ = origin.z + facingDirection.z * 10 };
            PublishExecution(sender, intent.Sequence, intent.BindingGeneration);
        }
    }
}
