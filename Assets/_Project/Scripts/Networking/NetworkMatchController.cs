using System;
using Mirror;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    public struct MatchScoreEntry
    {
        public string ParticipantId;
        public int SlotIndex, Rank, Kills, Deaths;
        public int Score => Kills - Deaths;
        public long DamageDealt;
        public long LifeId;
        public ParticipantLifeState LifeState;
        public bool IsConnected;
        public SessionConnectionState ConnectionState;
    }
    public struct MatchKillFeedEntry
    {
        public string AttackerId, VictimId;
        public int AttackerSlot, VictimSlot;
        public double ServerTime;
    }
    public interface IMatchHudState
    {
        string SessionId { get; }
        MatchLifecyclePhase Phase { get; }
        ulong StateRevision { get; }
        int StageIndex { get; }
        int StageCount { get; }
        MatchStageDefinition CurrentStage { get; }
        string StageName { get; }
        string StageSubtitle { get; }
        int ActiveIslandIndex { get; }
        double DisplayClock { get; }
        double CountdownRemaining { get; }
        double PrepElapsedSeconds { get; }
        double PostMatchRemaining { get; }
        string WinnerParticipantId { get; }
        System.Collections.Generic.IReadOnlyList<MatchScoreEntry> Scores { get; }
        System.Collections.Generic.IReadOnlyList<MatchKillFeedEntry> Feed { get; }
        double FeedClockNow { get; }
        bool IsOfflineMatch { get; }
        bool IsLocalBound { get; }
        string LocalParticipantId { get; }
        ParticipantLifeState LocalLifeState { get; }
        double LocalRespawnRemainingSeconds { get; }
        string DisplayNameFor(int slotIndex);
        void RequestReplay();
    }

    public static class MatchHudRegistry
    {
        public static IMatchHudState OfflineState { get; private set; }
        public static event Action OfflineChanged;
        public static void RegisterOffline(IMatchHudState state) { OfflineState = state; OfflineChanged?.Invoke(); }
        public static void UnregisterOffline(IMatchHudState state)
        {
            if (ReferenceEquals(OfflineState, state)) { OfflineState = null; OfflineChanged?.Invoke(); }
        }
    }

    /// <summary>Read-only client projection of a server-owned session. No client phase/timer mutation.</summary>
    public sealed class NetworkMatchController : NetworkBehaviour, IMatchHudState
    {
        [SyncVar] private string sessionId = "";
        [SyncVar(hook = nameof(PhaseChanged))] private MatchLifecyclePhase phase;
        private void PhaseChanged(MatchLifecyclePhase previous, MatchLifecyclePhase current)
        {
            if (NetworkManager.singleton is ArenaNetworkManager manager) manager.ObserveClientMatchPhase(current);
        }
        public override void OnStartClient()
        {
            base.OnStartClient();
            PhaseChanged(phase, phase);
        }
        [SyncVar] private double matchClock;
        [SyncVar] private double phaseDeadline;
        [SyncVar] private double prepDuration;
        [SyncVar] private double sampledAt;
        [SyncVar] private string winnerId = "";
        [SyncVar] private double postMatchDeadline;
        [SyncVar] private ulong stateRevision;
        [SyncVar] private int stageIndex;
        [SyncVar] private int stageCount = MatchStageRules.TotalStages;
        public ulong StateRevision => stateRevision;
        public int StageIndex => stageIndex;
        public int StageCount => stageCount > 0 ? stageCount : MatchStageRules.TotalStages;
        public MatchStageDefinition CurrentStage => MatchStageRules.ForStage(stageIndex);
        public string StageName => CurrentStage.Name;
        public string StageSubtitle => CurrentStage.Subtitle;
        public int ActiveIslandIndex => CurrentStage.IslandIndex;
        private readonly SyncList<MatchScoreEntry> scores = new SyncList<MatchScoreEntry>();
        private readonly SyncList<MatchKillFeedEntry> feed = new SyncList<MatchKillFeedEntry>();
        public System.Collections.Generic.IReadOnlyList<MatchScoreEntry> Scores => scores;
        public System.Collections.Generic.IReadOnlyList<MatchKillFeedEntry> Feed => feed;
        public string WinnerParticipantId => winnerId;
        public double PostMatchRemaining => phase == MatchLifecyclePhase.Ended
            ? Math.Max(0, Math.Min(postMatchDeadline - sampledAt, postMatchDeadline - NetworkTime.time)) : 0;
        public string SessionId => sessionId;
        public MatchLifecyclePhase Phase => phase;
        public double MatchClock => matchClock;
        public double PrepDurationSeconds => prepDuration;
        public double PrepElapsedSeconds => phase == MatchLifecyclePhase.Countdown ? Math.Max(0, prepDuration - CountdownRemaining) : prepDuration;
        public double CountdownRemaining => phase == MatchLifecyclePhase.Countdown ? Math.Max(0, phaseDeadline - NetworkTime.time) : 0;
        public double DisplayClock => phase == MatchLifecyclePhase.InProgress
            ? Math.Max(0, matchClock - Math.Max(0, NetworkTime.time - sampledAt)) : matchClock;
        public double FeedClockNow => NetworkTime.time;
        public bool IsOfflineMatch => false;
        private NetworkHealth LocalHealth => NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<NetworkHealth>() : null;
        public bool IsLocalBound => LocalHealth != null && LocalHealth.IsLifecycleBound;
        public string LocalParticipantId => LocalHealth != null ? LocalHealth.ParticipantId : "";
        public ParticipantLifeState LocalLifeState => LocalHealth != null ? LocalHealth.LifeState : ParticipantLifeState.Alive;
        public double LocalRespawnRemainingSeconds => LocalHealth != null ? LocalHealth.RespawnRemainingSeconds : 0;
        public string DisplayNameFor(int slotIndex)
        {
            if (NetworkManager.singleton is ArenaNetworkManager manager && manager.CurrentRoom.Members != null)
                foreach (var member in manager.CurrentRoom.Members)
                    if (member.SlotIndex == slotIndex && !string.IsNullOrWhiteSpace(member.DisplayName)) return member.DisplayName;
            return $"Player {slotIndex + 1}";
        }
        public void RequestReplay() { }
        [Server] public void Publish(MatchSessionRuntime session, double now, double returnDeadline = 0)
        {
            if (!isServer) return;
            stateRevision++;
            sessionId = session.SessionId; phase = session.Phase;
            stageIndex = session.StageIndex; stageCount = session.StageCount;
            phaseDeadline = session.PhaseDeadline; prepDuration = session.Configuration.CountdownDurationSeconds; matchClock = session.ClockRemaining(now); sampledAt = now;
            winnerId = session.WinnerParticipantId; postMatchDeadline = returnDeadline;
            var standings = session.ComputeFinalStandings();
            for (var i = 0; i < standings.Count; i++)
            {
                var p = standings[i];
                var row = new MatchScoreEntry { ParticipantId = p.ParticipantId, SlotIndex = p.SlotIndex,
                    Rank = p.Rank, Kills = p.Kills, Deaths = p.Deaths, DamageDealt = p.DamageDealt,
                    LifeState = p.LifeState, LifeId = p.LifeId, IsConnected = p.IsConnected, ConnectionState = p.ConnectionState };
                if (i >= scores.Count) scores.Add(row); else if (!scores[i].Equals(row)) scores[i] = row;
            }
        }
        [Server] public void PublishElimination(MatchElimination elimination, MatchSessionRuntime session)
        {
            if (!isServer) return;
            var attacker = session.ByParticipant(elimination.AttackerId); var victim = session.ByParticipant(elimination.VictimId);
            if (victim == null) return;
            if (feed.Count == 5) feed.RemoveAt(0);
            feed.Add(new MatchKillFeedEntry { AttackerId = attacker?.ParticipantId ?? "", VictimId = victim.ParticipantId,
                AttackerSlot = attacker?.SlotIndex ?? -1, VictimSlot = victim.SlotIndex, ServerTime = elimination.ServerTime });
        }
    }
}
