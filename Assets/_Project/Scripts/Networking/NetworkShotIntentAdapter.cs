using System;
using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Networking
{
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkHealth), typeof(NetworkCombat))]
    public sealed class NetworkShotIntentAdapter : NetworkBehaviour, IShotAimPointSink, IAimedShotSink
    {
        private NetworkHealth health;
        private NetworkCombat combat;
        private NetworkPlayerPresentationAdapter presentation;
        private readonly ShotRequestGate gate = new ShotRequestGate();
        private ulong sequence;
        private readonly ShotFeedbackState feedback = new ShotFeedbackState();
        private long life;
        private uint binding;
        private string session;
        private bool available;
        public event Action Invalidated;
        public ShotRejection Rejection { get { RefreshFeedback(); return feedback.Rejection; } }
        public ShotOutcome Outcome { get { RefreshFeedback(); return feedback.Outcome; } }
        public bool CanSubmit => isActiveAndEnabled && isLocalPlayer && isClient && NetworkClient.ready
            && NetworkClient.connection != null && NetworkClient.connection.isAuthenticated
            && (!(NetworkManager.singleton is ArenaNetworkManager manager) || manager.ClientBaselineReady)
            && health != null && health.IsLifecycleBound && health.CanAct && presentation != null
            && presentation.Current != null && presentation.SessionId == health.SessionId
            && presentation.Current.LifeId == health.LifeId && presentation.Current.Phase == health.MatchPhase;
        public double RequestIntervalSeconds => health != null ? health.AttackCooldownSeconds : double.NaN;
        private void Awake() { health = GetComponent<NetworkHealth>(); combat = GetComponent<NetworkCombat>(); presentation = GetComponent<NetworkPlayerPresentationAdapter>(); }
        private void OnEnable() { health.OnLifecycleChanged += Invalidate; }
        private void OnDisable() { health.OnLifecycleChanged -= Invalidate; Invalidate(); }
        public override void OnStopLocalPlayer() => Invalidate();
        public override void OnStopClient() => Invalidate();
        public override void OnStartAuthority() => Invalidate();
        public override void OnStopAuthority() => Invalidate();
        private void Update()
        {
            if (available != CanSubmit || life != health.LifeId || session != health.SessionId || binding != health.BindingGeneration) Invalidate();
        }
        private void Invalidate()
        {
            if (life != health.LifeId || session != health.SessionId || binding != health.BindingGeneration)
            { sequence = 0; life = health.LifeId; session = health.SessionId; binding = health.BindingGeneration; gate.Reset(); ClearFeedback(); }
            RefreshFeedback();
            available = CanSubmit;
            Invalidated?.Invoke();
        }
        private void RefreshFeedback()
        {
            feedback.SetContext(isActiveAndEnabled && isClient ? health.SessionId : "", health.LifeId, health.MatchPhase, health.LifeState);
            feedback.Tick(NetworkTime.localTime);
        }
        internal void ClearFeedback() => feedback.SetContext("", 0, MatchLifecyclePhase.WaitingForPlayers, ParticipantLifeState.Disconnected);
        public bool IsSlipperEquipped => health != null && health.WeaponKind == WeaponKind.Slipper;
        public bool IsRangedEquipped => health != null && health.WeaponMode == WeaponMode.Ranged;
        public void SubmitAim(float worldX, float worldZ) => Submit(worldX, 0f, worldZ, 0, false);
        public void SubmitAim3D(float worldX, float worldY, float worldZ, float aimDistance = 0f) => Submit(worldX, worldY, worldZ, aimDistance, false);
        public void SubmitSecondarySlap(float worldX, float worldY, float worldZ) => Submit(worldX, worldY, worldZ, 0f, true);
        public void SubmitAimPoint(float worldX, float worldZ)
        {
            var origin = transform.position + NetworkCombat.ShotMuzzleOffset;
            var x = (double)worldX - origin.x; var z = (double)worldZ - origin.z;
            Submit((float)x, 0f, (float)z, (float)Math.Min(WeaponProfile.Ranged.Range, Math.Sqrt(x * x + z * z)), false);
        }
        private void Submit(float worldX, float worldY, float worldZ, float aimDistance, bool isSecondarySlap)
        {
            if (!CanSubmit || sequence == ulong.MaxValue) return;
            if (!Ballistics.Finite(aimDistance) || aimDistance < 0 || aimDistance > WeaponProfile.Ranged.Range
                || !CombatAim.TryNormalizeHorizontal(worldX, worldZ, out var dx, out var dz)) return;
            var limit = IsRangedEquipped && aimDistance > 0 ? NetworkCombat.MaximumAimSlope : .6f;
            var clampedY = Ballistics.Finite(worldY) ? Mathf.Clamp(worldY, -limit, limit) : 0f;
            CmdSubmitShot(new ShotIntent { AimX = dx, AimY = clampedY, AimZ = dz, Timestamp = NetworkTime.predictedTime,
                Sequence = ++sequence, LifeId = health.LifeId, BindingGeneration = health.BindingGeneration, AimDistance = aimDistance,
                IsSecondarySlap = isSecondarySlap });
        }
        [Command(channel = Channels.Reliable, requiresAuthority = true)]
        private void CmdSubmitShot(ShotIntent intent, NetworkConnectionToClient sender = null)
        {
            if (sender == null || !sender.isAuthenticated || sender != connectionToClient || sender.identity != netIdentity
                || !NetworkServer.connections.TryGetValue(sender.connectionId, out var active) || !ReferenceEquals(active, sender)) return;
            ShotRejection rejection;
            if (!health.AcceptsBinding(intent.BindingGeneration)) rejection = ShotRejection.WrongBinding;
            else if (!health.IsLifecycleBound || intent.LifeId != health.LifeId || health.LifeState != ParticipantLifeState.Alive)
                rejection = ShotRejection.WrongLife;
            else if (health.MatchPhase != MatchLifecyclePhase.InProgress || !health.CanAct) rejection = ShotRejection.NotPlaying;
            else rejection = gate.Process(health.LifeId, intent.LifeId, intent.Sequence, intent.Timestamp, NetworkTime.localTime,
                health.BindingGeneration, intent.BindingGeneration, health.IsBindingReady);
            var outcome = ShotOutcome.Rejected;
            if (rejection == ShotRejection.None)
            {
                rejection = combat.PerformAimedShot(intent.AimX, intent.AimY, intent.AimZ, intent.AimDistance, intent.IsSecondarySlap, out outcome);
                if (rejection == ShotRejection.None) combat.PublishExecution(sender, intent.Sequence, intent.BindingGeneration);
            }
            TargetFeedback(sender, health.SessionId, intent.LifeId, intent.Sequence, intent.BindingGeneration, outcome, rejection);
        }
        [TargetRpc(channel = Channels.Reliable)]
        private void TargetFeedback(NetworkConnectionToClient target, string sessionId, long lifeId, ulong request, uint generation, ShotOutcome outcome, ShotRejection rejection)
        {
            if (health.BindingGeneration != generation || !isLocalPlayer || presentation == null || presentation.Current == null
                || health.LifeState != ParticipantLifeState.Alive || health.MatchPhase == MatchLifecyclePhase.Ended
                || health.SessionId != sessionId || health.LifeId != lifeId) return;
            RefreshFeedback();
            feedback.Receive(sessionId, lifeId, request, outcome, rejection, NetworkTime.localTime);
        }
    }
}
