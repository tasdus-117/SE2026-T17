using System;
using System.Collections.Generic;
using System.Linq;

namespace SmallArena.Domain
{
    public enum MatchLifecyclePhase : byte { WaitingForPlayers, Countdown, InProgress, Ended }
    public enum ParticipantLifeState : byte { Alive, Respawning, Eliminated, Disconnected }
    public enum StageWeaponPolicy : byte { None = 0, SlipperOnly = 1, BroomOnly = 2, FishGunOnly = 3, AllWeapons = 4 }

    public sealed class MatchStageDefinition
    {
        public MatchStageDefinition(int stageIndex, int islandIndex, string name, string subtitle,
            double durationSeconds, StageWeaponPolicy weaponPolicy, double weaponSpawnIntervalSeconds, int maxActiveWeapons)
        {
            StageIndex = stageIndex; IslandIndex = islandIndex; Name = name; Subtitle = subtitle;
            DurationSeconds = durationSeconds; WeaponPolicy = weaponPolicy;
            WeaponSpawnIntervalSeconds = weaponSpawnIntervalSeconds; MaxActiveWeapons = maxActiveWeapons;
        }
        public int StageIndex { get; }
        public int IslandIndex { get; }
        public string Name { get; }
        public string Subtitle { get; }
        public double DurationSeconds { get; }
        public StageWeaponPolicy WeaponPolicy { get; }
        public double WeaponSpawnIntervalSeconds { get; }
        public int MaxActiveWeapons { get; }
    }

    public readonly struct WeaponSpawnWeight
    {
        public WeaponSpawnWeight(CombatPickupKind kind, int weight)
        {
            if (weight <= 0) throw new ArgumentOutOfRangeException(nameof(weight));
            Kind = kind;
            Weight = weight;
        }
        public CombatPickupKind Kind { get; }
        public int Weight { get; }
    }

    public static class MatchStageRules
    {
        public const int TotalStages = 5;
        public const int BaseDurationSeconds = 60;
        private const int FinalDurationSeconds = 90;
        public const double PrepDurationSeconds = 10.0;
        public const double BannerDurationSeconds = 4.0;
        // Legacy standalone throw limit; staged matches use per-stage MaxActiveWeapons caps.
        public const int MaxWeaponsPerIsland = 4;

        // Single centralized weighted table for Đảo 5 (AllWeapons) and standalone renewals.
        public static readonly WeaponSpawnWeight[] AllWeaponsSpawnWeights =
        {
            new WeaponSpawnWeight(CombatPickupKind.DamageBuff, 40),
            new WeaponSpawnWeight(CombatPickupKind.Broom, 30),
            new WeaponSpawnWeight(CombatPickupKind.RangedWeapon, 30)
        };

        public static int ThrowSlotsToFree(int activeWeapons) => Math.Max(0, activeWeapons - MaxWeaponsPerIsland + 1);

        public static bool AllowsAttack(int stageIndex, WeaponKind kind, bool isThrow)
        {
            if (stageIndex < 0 || stageIndex >= TotalStages || kind < WeaponKind.Unarmed || kind > WeaponKind.Broom
                || kind == WeaponKind.Unarmed && isThrow || kind == WeaponKind.Slipper && !isThrow) return false;
            return stageIndex == 4 || stageIndex == 0 && kind == WeaponKind.Unarmed
                || stageIndex == 1 && kind == WeaponKind.Slipper
                || stageIndex == 2 && kind == WeaponKind.Broom || stageIndex == 3 && kind == WeaponKind.FishGun;
        }

        public static bool AllowsPickup(int stageIndex, CombatPickupKind kind)
            => (kind == CombatPickupKind.DamageBuff || kind == CombatPickupKind.Broom || kind == CombatPickupKind.RangedWeapon)
                && AllowsAttack(stageIndex, WeaponProfile.KindOf(kind), kind == CombatPickupKind.DamageBuff);

        public static double SpawnIntervalSeconds(int stageIndex, CombatPickupKind kind)
            => !AllowsPickup(stageIndex, kind) ? 0 : ForStage(stageIndex).WeaponSpawnIntervalSeconds;

        public static int ComputeBatchSpawnCount(int stageIndex, int activeCount, int requestedBatchCount)
        {
            if (stageIndex < 0 || stageIndex >= TotalStages || activeCount < 0 || requestedBatchCount <= 0) return 0;
            var remaining = ForStage(stageIndex).MaxActiveWeapons - activeCount;
            return remaining <= 0 ? 0 : Math.Min(requestedBatchCount, remaining);
        }

        public static CombatPickupKind SelectWeightedPickup(Random rng)
            => SelectWeightedPickup(AllWeaponsSpawnWeights, rng);

        public static CombatPickupKind SelectWeightedPickup(IReadOnlyList<WeaponSpawnWeight> weights, Random rng)
        {
            if (weights == null || weights.Count == 0) throw new ArgumentException("At least one spawn weight is required.", nameof(weights));
            if (rng == null) throw new ArgumentNullException(nameof(rng));
            var total = 0;
            for (var i = 0; i < weights.Count; i++)
            {
                if (weights[i].Weight <= 0) throw new ArgumentOutOfRangeException(nameof(weights));
                total += weights[i].Weight;
            }
            var roll = rng.Next(total);
            var cumulative = 0;
            for (var i = 0; i < weights.Count; i++)
            {
                cumulative += weights[i].Weight;
                if (roll < cumulative) return weights[i].Kind;
            }
            return weights[weights.Count - 1].Kind;
        }

        public static bool TrySelectPickupForStage(int stageIndex, Random rng, out CombatPickupKind kind)
        {
            kind = default;
            if (stageIndex < 0 || stageIndex >= TotalStages) return false;
            switch (ForStage(stageIndex).WeaponPolicy)
            {
                case StageWeaponPolicy.SlipperOnly: kind = CombatPickupKind.DamageBuff; return true;
                case StageWeaponPolicy.BroomOnly: kind = CombatPickupKind.Broom; return true;
                case StageWeaponPolicy.FishGunOnly: kind = CombatPickupKind.RangedWeapon; return true;
                case StageWeaponPolicy.AllWeapons: kind = SelectWeightedPickup(rng); return true;
                default: return false;
            }
        }

        public static bool ShowsBanner(MatchLifecyclePhase phase, double prepElapsedSeconds)
            => phase == MatchLifecyclePhase.Countdown && Ballistics.Finite(prepElapsedSeconds)
                && prepElapsedSeconds >= 0 && prepElapsedSeconds < BannerDurationSeconds;

        public static readonly MatchStageDefinition[] Stages =
        {
            new MatchStageDefinition(0, 0, "Đảo 1 — Đảo Tát", "Tay không tát nhau • Tát trúng MẶT thưởng sát thương", BaseDurationSeconds, StageWeaponPolicy.None, 0, 0),
            new MatchStageDefinition(1, 1, "Đảo 2 — Đảo Dép", "Ném dép • Giữ chuột phải tụ lực • Trúng ĐẦU thưởng sát thương", BaseDurationSeconds, StageWeaponPolicy.SlipperOnly, 3.0, 8),
            new MatchStageDefinition(2, 2, "Đảo 3 — Đảo Chổi", "Rượt đập chổi • Đập trúng MÔNG thưởng sát thương", BaseDurationSeconds, StageWeaponPolicy.BroomOnly, 8.0, 6),
            new MatchStageDefinition(3, 3, "Đảo 4 — Đảo Súng", "Bắn súng cá • HEADSHOT sát thương cao nhất", BaseDurationSeconds, StageWeaponPolicy.FishGunOnly, 8.0, 6),
            new MatchStageDefinition(4, 4, "Đảo 5 — Đảo Tổng Lực", $"Tất cả vũ khí cùng xuất hiện • Trận quyết định {FinalDurationSeconds} giây", FinalDurationSeconds, StageWeaponPolicy.AllWeapons, 4.0, 10)
        };

        public static MatchStageDefinition ForStage(int index)
            => Stages[index < 0 ? 0 : index >= Stages.Length ? Stages.Length - 1 : index];
    }
    public sealed class StageWeaponSpawnSchedule
    {
        private readonly Random random;
        private double nextDue = double.PositiveInfinity;
        private int stage = -1;
        private bool hasPendingKind;
        private CombatPickupKind pendingKind;

        public StageWeaponSpawnSchedule() : this(new Random()) { }
        public StageWeaponSpawnSchedule(int seed) : this(new Random(seed)) { }
        private StageWeaponSpawnSchedule(Random rng) { random = rng; }

        public void Reset(int stageIndex, double startsAt)
        {
            stage = stageIndex;
            hasPendingKind = false;
            if (stage < 0 || stage >= MatchStageRules.TotalStages || !Ballistics.Finite(startsAt))
            {
                nextDue = double.PositiveInfinity;
                return;
            }
            var definition = MatchStageRules.ForStage(stage);
            nextDue = definition.WeaponPolicy != StageWeaponPolicy.None && definition.WeaponSpawnIntervalSeconds > 0
                ? startsAt + definition.WeaponSpawnIntervalSeconds
                : double.PositiveInfinity;
        }

        public bool TrySelect(int stageIndex, MatchLifecyclePhase phase, double now, int activeCount, out CombatPickupKind kind)
        {
            kind = default;
            if (stage != stageIndex || stageIndex < 0 || stageIndex >= MatchStageRules.TotalStages
                || phase != MatchLifecyclePhase.InProgress || !Ballistics.Finite(now) || activeCount < 0)
                return false;
            var definition = MatchStageRules.ForStage(stageIndex);
            if (definition.WeaponPolicy == StageWeaponPolicy.None || definition.MaxActiveWeapons <= 0
                || activeCount >= definition.MaxActiveWeapons || now < nextDue)
                return false;
            if (!hasPendingKind)
            {
                if (!MatchStageRules.TrySelectPickupForStage(stageIndex, random, out pendingKind)) return false;
                hasPendingKind = true;
            }
            kind = pendingKind;
            return true;
        }

        public CombatPickupKind SelectPickupKind(int stageIndex)
        {
            if (!MatchStageRules.TrySelectPickupForStage(stageIndex, random, out var kind))
                throw new InvalidOperationException($"Stage {stageIndex} does not permit weapon spawns.");
            return kind;
        }

        public void ConfirmSpawn(CombatPickupKind kind, double now)
        {
            if (stage < 0 || stage >= MatchStageRules.TotalStages || !Ballistics.Finite(now)
                || !MatchStageRules.AllowsPickup(stage, kind))
                return;
            var interval = MatchStageRules.SpawnIntervalSeconds(stage, kind);
            nextDue = interval > 0 ? now + interval : double.PositiveInfinity;
            hasPendingKind = false;
        }
    }

    public readonly struct MatchElimination
    {
        public MatchElimination(string attackerId, string victimId, double time) { AttackerId = attackerId; VictimId = victimId; ServerTime = time; }
        public string AttackerId { get; }
        public string VictimId { get; }
        public double ServerTime { get; }
    }

    public sealed class MatchParticipantRuntime
    {
        internal MatchParticipantRuntime(string sessionId, int connectionId, int slot, OnlineCharacterState character, int lives)
        { SessionId = sessionId; ConnectionId = connectionId; SlotIndex = slot; Character = character; RemainingLives = lives; }
        public string SessionId { get; }
        public string ParticipantId => Character.ParticipantId;
        public int ConnectionId { get; internal set; }
        public string PlayerSessionId { get; internal set; } = "";
        public uint BindingGeneration { get; internal set; }
        public SessionConnectionState ConnectionState { get; internal set; }
        public double GraceDeadline { get; internal set; }
        public int SlotIndex { get; }
        public long LifeId => Character.LifeId;
        public bool IsConnected { get; internal set; } = true;
        public bool IsSpawned { get; internal set; }
        public int RemainingLives { get; internal set; } // -1 means unlimited.
        public ParticipantLifeState LifeState { get; internal set; } = ParticipantLifeState.Alive;
        public OnlineCharacterState Character { get; internal set; }
        public int Kills => Character.Score;
        public int Deaths => Character.Deaths;
        public int Score => Kills - Deaths;
        public long DamageDealt { get; internal set; }
        public int Rank { get; internal set; }
        public bool IsWinner { get; internal set; }
        internal long LastScoredDeathLife { get; set; }
        internal SlapComboState SlapCombo { get; } = new SlapComboState();
        public double RespawnRemainingSeconds(double now) => LifeState == ParticipantLifeState.Respawning
            ? Math.Max(0, Character.RespawnAtSeconds.Value - now) : 0;
    }

    /// <summary>Single authoritative clock domain. No Unity, Mirror, transport objects or geometry.</summary>
    public sealed class MatchSessionRuntime
    {
        private readonly Dictionary<string, MatchParticipantRuntime> participants = new Dictionary<string, MatchParticipantRuntime>(StringComparer.Ordinal);
        private readonly Dictionary<int, MatchParticipantRuntime> connections = new Dictionary<int, MatchParticipantRuntime>();
        private bool sealedRoster;
        private readonly bool lastPlayerVictory;
        private bool permanentDeparture;
        private bool departureEvaluationPending;
        private double lastTime;
        private double spawnDeadline;
        public MatchSessionRuntime(string sessionId, GameplayConfiguration configuration, bool lastPlayerVictory = false)
        {
            if (string.IsNullOrWhiteSpace(sessionId)) throw new ArgumentException("Session required.", nameof(sessionId));
            SessionId = sessionId; Match = new OnlineMatch(configuration);
            this.lastPlayerVictory = lastPlayerVictory;
        }
        public string SessionId { get; }
        public OnlineMatch Match { get; }
        public GameplayConfiguration Configuration => Match.Configuration;
        public MatchLifecyclePhase Phase { get; private set; }
        public double PhaseDeadline { get; private set; }
        public int StageIndex { get; private set; }
        public int StageCount => Configuration.StageCount;
        public MatchStageDefinition CurrentStage => MatchStageRules.ForStage(StageIndex);
        public double CurrentStageDurationSeconds => StageDurationFor(StageIndex);
        public string WinnerParticipantId { get; private set; } = "";
        public event Action<MatchElimination> Eliminated;
        public event Action<int> StageTransitioned;
        public int ActiveBindingCount => connections.Count;
        public int WeaponSpawnPlayerCount
        {
            get
            {
                var count = 0;
                foreach (var p in participants.Values)
                    if (p.IsSpawned && p.ConnectionState != SessionConnectionState.Expired
                        && p.LifeState != ParticipantLifeState.Eliminated) count++;
                return count;
            }
        }
        public IReadOnlyList<MatchParticipantRuntime> Participants => participants.Values.OrderBy(p => p.SlotIndex).ToArray();
        public MatchParticipantRuntime ByConnection(int id) => connections.TryGetValue(id, out var p) ? p : null;
        public MatchParticipantRuntime ByParticipant(string id) => id != null && participants.TryGetValue(id, out var p) ? p : null;
        private void Observe(double now)
        {
            OnlineMatch.RequireTime(now);
            if (now < lastTime) throw new ArgumentOutOfRangeException(nameof(now), "Server time cannot go backwards.");
            lastTime = now;
        }
        public bool AddParticipant(string id, int connectionId, int slot, double now)
        {
            Observe(now);
            if (sealedRoster || Phase != MatchLifecyclePhase.WaitingForPlayers || string.IsNullOrWhiteSpace(id)
                || slot < 0 || slot > 3 || participants.Count >= 4 || participants.ContainsKey(id)
                || connections.ContainsKey(connectionId) || participants.Values.Any(p => p.SlotIndex == slot)) return false;
            var character = OnlineCharacterState.CreateInitial(Match, id, now);
            var p = new MatchParticipantRuntime(SessionId, connectionId, slot, character, Configuration.MaximumLives == 0 ? -1 : Configuration.MaximumLives);
            participants.Add(id, p); connections.Add(connectionId, p); return true;
        }
        public bool LockRoster(double now)
        {
            Observe(now);
            if (sealedRoster || participants.Count == 0 || Phase != MatchLifecyclePhase.WaitingForPlayers) return false;
            spawnDeadline = OnlineMatch.AddDuration(now, Configuration.SpawnGraceSeconds);
            sealedRoster = true; return true;
        }
        public bool BindSpawn(int connectionId, double now)
        {
            Observe(now);
            if (!CanBindSpawn(connectionId, now)) return false;
            var p = ByConnection(connectionId);
            p.IsSpawned = true; return true;
        }
        public bool CanBindSpawn(int connectionId, double now)
        {
            OnlineMatch.RequireTime(now); var p = ByConnection(connectionId);
            return sealedRoster && Phase == MatchLifecyclePhase.WaitingForPlayers && now < spawnDeadline
                && p != null && !p.IsSpawned && p.IsConnected;
        }
        public bool Disconnect(int connectionId, double now)
        {
            Observe(now); var p = ByConnection(connectionId);
            if (p == null) return false;
            connections.Remove(connectionId); p.IsConnected = false; p.IsSpawned = false; p.LifeState = ParticipantLifeState.Disconnected;
            p.ConnectionState = SessionConnectionState.Expired; p.SlapCombo.Reset();
            if (p.Character.TrySetConnection(CharacterConnectionState.Disconnected, out var next)) p.Character = next;
            MarkDeparturePending(); EvaluateElimination(now); return true;
        }
        public bool AssignPlayerSession(int connectionId, string playerSessionId, uint generation)
        {
            var p = ByConnection(connectionId);
            if (p == null || string.IsNullOrEmpty(playerSessionId) || generation == 0) return false;
            p.PlayerSessionId = playerSessionId; p.BindingGeneration = generation; return true;
        }
        public bool RetainConnection(int connectionId, double now, double? graceDeadline = null)
        {
            Observe(now); var p = ByConnection(connectionId);
            if (p == null || !p.IsSpawned || Phase == MatchLifecyclePhase.WaitingForPlayers) return false;
            connections.Remove(connectionId); p.IsConnected = false; p.ConnectionState = SessionConnectionState.DisconnectedGrace;
            p.SlapCombo.Reset();
            p.GraceDeadline = graceDeadline ?? OnlineMatch.AddDuration(now, Configuration.ReconnectGraceSeconds);
            if (p.Character.TrySetConnection(CharacterConnectionState.Disconnected, out var next)) p.Character = next;
            return true;
        }
        public bool ExpireRetainedParticipant(string participantId, double now)
        {
            Observe(now); var p = ByParticipant(participantId);
            if (p == null || p.ConnectionState == SessionConnectionState.Expired) return false;
            if (connections.TryGetValue(p.ConnectionId, out var bound) && ReferenceEquals(bound, p))
                connections.Remove(p.ConnectionId);
            p.IsConnected = p.IsSpawned = false;
            p.ConnectionState = SessionConnectionState.Expired; p.LifeState = ParticipantLifeState.Disconnected; p.SlapCombo.Reset();
            if (p.Character.TrySetConnection(CharacterConnectionState.Disconnected, out var next)) p.Character = next;
            MarkDeparturePending(); EvaluateElimination(now); return true;
        }
        public bool RebindConnection(string participantId, int connectionId, uint generation, double now)
        {
            Observe(now); var p = ByParticipant(participantId);
            if (p == null || p.ConnectionState != SessionConnectionState.DisconnectedGrace || connections.ContainsKey(connectionId)
                || generation <= p.BindingGeneration) return false;
            p.ConnectionId = connectionId; p.BindingGeneration = generation;
            p.ConnectionState = SessionConnectionState.AwaitingBaselineAck; p.SlapCombo.Reset();
            connections.Add(connectionId, p); return true;
        }
        public bool CommitBinding(string participantId, uint generation, double now)
        {
            Observe(now); var p = ByParticipant(participantId);
            if (p == null || p.ConnectionState != SessionConnectionState.AwaitingBaselineAck || p.BindingGeneration != generation) return false;
            p.ConnectionState = SessionConnectionState.Connected; p.IsConnected = true; p.SlapCombo.Reset();
            if (p.Character.TrySetConnection(CharacterConnectionState.Connected, out var next)) p.Character = next;
            if (permanentDeparture && lastPlayerVictory && (Phase == MatchLifecyclePhase.InProgress || Phase == MatchLifecyclePhase.Countdown))
                departureEvaluationPending = true;
            return true;
        }
        public bool CanReceiveDamage(MatchParticipantRuntime p, double now) => p != null && ByParticipant(p.ParticipantId) == p
            && p.IsSpawned && p.ConnectionState != SessionConnectionState.Expired && p.LifeState == ParticipantLifeState.Alive
            && Phase == MatchLifecyclePhase.InProgress && p.Character.CanReceiveDamage(now);
        public void Tick(double now)
        {
            Observe(now);
            if (Phase == MatchLifecyclePhase.Ended || !sealedRoster) return;
            if (Phase == MatchLifecyclePhase.WaitingForPlayers)
            {
                if (now >= spawnDeadline)
                    foreach (var p in Participants.Where(p => p.IsConnected && !p.IsSpawned)) Disconnect(p.ConnectionId, now);
                var connected = Participants.Where(p => p.IsConnected).ToArray();
                if (connected.Length < 2) { End(now); return; }
                if (connected.Any(p => !p.IsSpawned)) return;
                StageIndex = 0;
                Phase = MatchLifecyclePhase.Countdown;
                PhaseDeadline = Configuration.CountdownDurationSeconds == 0 ? now : OnlineMatch.AddDuration(now, Configuration.CountdownDurationSeconds);
                StageTransitioned?.Invoke(StageIndex);
            }
            if (Phase == MatchLifecyclePhase.Countdown)
            {
                if (departureEvaluationPending)
                {
                    EvaluateDeparture(now);
                    if (Phase == MatchLifecyclePhase.Ended) return;
                }
                var activeOrRetained = Participants.Count(p => p.ConnectionState != SessionConnectionState.Expired && p.IsSpawned && (p.IsConnected || now < p.GraceDeadline));
                var connectedSpawned = Participants.Count(p => p.ConnectionState == SessionConnectionState.Connected && p.IsConnected && p.IsSpawned);
                if (activeOrRetained == 0 || (!lastPlayerVictory && activeOrRetained < 2) || (lastPlayerVictory && !permanentDeparture && activeOrRetained < 2))
                { End(now); return; }
                if (now >= PhaseDeadline && connectedSpawned > 0)
                {
                    // Start from the observed transition, never grant gameplay time before all spawns/prep.
                    Match.TryBeginStage(now, CurrentStageDurationSeconds); Phase = MatchLifecyclePhase.InProgress;
                }
            }
            if (Phase == MatchLifecyclePhase.InProgress)
            {
                if (Match.State != OnlineMatchState.Playing) { End(now); return; }
                if (departureEvaluationPending)
                {
                    EvaluateDeparture(now);
                    if (Phase == MatchLifecyclePhase.Ended) return;
                }
                if (!Match.IsGameplayActive(now))
                    AdvanceOrEndStage(now);
            }
            EvaluateElimination(now);
        }
        public bool CanAct(MatchParticipantRuntime p, double now) => p != null && p.SessionId == SessionId
            && ByParticipant(p.ParticipantId) == p && p.IsConnected && p.ConnectionState == SessionConnectionState.Connected && p.IsSpawned && p.LifeState == ParticipantLifeState.Alive
            && Phase == MatchLifecyclePhase.InProgress && p.Character.CanReceiveControl(now);
        public bool TryAttack(string id, long lifeId, double now)
            => TryAttack(id, lifeId, now, false, out _);
        public bool ResetSlapCombo(string id, long lifeId, uint bindingGeneration)
        {
            var p = ByParticipant(id);
            if (p == null || p.LifeId != lifeId || p.BindingGeneration != bindingGeneration
                || p.ConnectionState != SessionConnectionState.Connected) return false;
            p.SlapCombo.Reset();
            return true;
        }
        public bool TryAttack(string id, long lifeId, double now, bool isSecondarySlap, out SlapComboStep comboStep, Func<double, bool> trySpendStamina = null)
        {
            comboStep = SlapComboStep.None;
            Observe(now); var p = ByParticipant(id);
            if (!CanAct(p, now) || !MatchStageRules.AllowsAttack(StageIndex, p.Character.Loadout.Kind, false)) return false;
            var slapEnabled = SlapComboRules.IsEnabled(StageIndex, p.Character.Loadout.Kind);
            if (isSecondarySlap && !slapEnabled) return false;
            if (p.LifeId != lifeId || !p.Character.CanFire(now)) return false;
            double? cooldownOverride = null;
            if (slapEnabled)
            {
                if (!p.SlapCombo.TryAdvance(now, isSecondarySlap, out comboStep, trySpendStamina)) return false;
                if (isSecondarySlap) cooldownOverride = SlapComboRules.CooldownAfter(comboStep);
            }
            else p.SlapCombo.Reset();
            if (!p.Character.TryBeginAttack(lifeId, now, cooldownOverride, out var next)) return false;
            p.Character = next; return true;
        }
        public bool TryCombatPickup(string id, CombatPickupKind kind, double now)
        {
            Observe(now); var p = ByParticipant(id); if (!CanAct(p, now) || !MatchStageRules.AllowsPickup(StageIndex, kind)) return false;
            var next = p.Character.Loadout.Pickup(kind, Configuration.EnableRangedWeapons);
            if (ReferenceEquals(next, p.Character.Loadout)) return false;
            p.Character = p.Character.WithLoadout(next); p.SlapCombo.Reset(); return true;
        }
        public bool ToggleWeapon(string id, double now)
        {
            Observe(now); var p = ByParticipant(id); if (!CanAct(p, now)) return false;
            var next = p.Character.Loadout.Toggle(); if (ReferenceEquals(next, p.Character.Loadout)) return false;
            p.Character = p.Character.WithLoadout(next); p.SlapCombo.Reset(); return true;
        }
        public bool TryThrowWeapon(string id, long life, double now, out CombatWeaponDrop drop)
        {
            drop = default; Observe(now); var p = ByParticipant(id);
            if (!CanAct(p, now) || p.LifeId != life || now < p.Character.NextShotAtSeconds || now < p.Character.ProtectionUntilSeconds
                || !MatchStageRules.AllowsAttack(StageIndex, p.Character.Loadout.Kind, true)) return false;
            var previous = p.Character.Loadout; var next = previous.DropEquipped();
            if (ReferenceEquals(previous, next)) return false;
            var deadline = OnlineMatch.AddDuration(now, WeaponProfile.Melee.Cooldown);
            drop = new CombatWeaponDrop(WeaponProfile.PickupOf(previous.Kind),
                previous.Ammo, previous.Durability, Math.Max(deadline, p.Character.NextShotAtSeconds));
            p.Character = p.Character.WithCombat(next, deadline); p.SlapCombo.Reset(); return true;
        }
        public bool TryRecoverWeapon(string id, CombatWeaponDrop drop, double now)
        {
            Observe(now); var p = ByParticipant(id);
            if (!CanAct(p, now) || !MatchStageRules.AllowsPickup(StageIndex, drop.Kind)
                || !Ballistics.Finite(drop.NextAttackAt) || drop.NextAttackAt < 0) return false;
            var next = p.Character.Loadout.Recover(drop, Configuration.EnableRangedWeapons);
            if (ReferenceEquals(next, p.Character.Loadout)) return false;
            p.Character = p.Character.WithCombat(next, Math.Max(p.Character.NextShotAtSeconds, drop.NextAttackAt)); p.SlapCombo.Reset(); return true;
        }
        public bool RemoveCombatBuff(string id)
        {
            var p = ByParticipant(id); if (p == null) return false;
            var next = p.Character.Loadout.WithoutBuff(); if (ReferenceEquals(next, p.Character.Loadout)) return false;
            p.Character = p.Character.WithLoadout(next); return true;
        }
        public bool TryCombatDamage(string victimId, long victimLifeId, int amount, double now,
            string attackerId, long attackerLifeId, int attackStageIndex, WeaponKind kind, bool isThrow)
        {
            Observe(now);
            return attackerId != null && attackStageIndex == StageIndex && MatchStageRules.AllowsAttack(StageIndex, kind, isThrow)
                && TryDamage(victimId, victimLifeId, amount, now, attackerId, attackerLifeId);
        }

        public bool TryDamage(string id, long lifeId, int amount, double now, string attackerId = null, long attackerLifeId = 0)
        {
            Observe(now); var p = ByParticipant(id);
            if (amount <= 0 || !CanReceiveDamage(p, now)) return false;
            var attacker = ByParticipant(attackerId);
            if (attackerId != null && (attacker == null || !CanAct(attacker, now) || attacker.LifeId != attackerLifeId)) return false;
            var actualDamage = Math.Min(amount, p.Character.Health);
            var hp = amount >= p.Character.Health ? 0 : p.Character.Health - amount;
            if (!p.Character.TryReduceHealth(lifeId, hp, now, out var next)) return false;
            p.Character = next;
            if (attacker != null && attacker != p) attacker.DamageDealt += actualDamage;
            if (hp == 0)
            {
                p.SlapCombo.Reset();
                if (p.RemainingLives > 0) p.RemainingLives--;
                p.LifeState = p.RemainingLives == 0 ? ParticipantLifeState.Eliminated : ParticipantLifeState.Respawning;
                RecordElimination(attackerId, id);
                EvaluateWinCondition(now);
                Eliminated?.Invoke(new MatchElimination(attacker == p ? null : attackerId, id, now));
            }
            return true;
        }
        public bool RecordDamage(string attackerId, string victimId, int amount, double now)
        {
            var victim = ByParticipant(victimId); var attacker = ByParticipant(attackerId);
            return victim != null && TryDamage(victimId, victim.LifeId, amount, now, attackerId, attacker?.LifeId ?? 0);
        }
        public bool RecordElimination(string attackerId, string victimId)
        {
            var victim = ByParticipant(victimId);
            if (Phase != MatchLifecyclePhase.InProgress || victim == null || victim.Character.Health != 0
                || victim.LastScoredDeathLife == victim.LifeId) return false;
            var attacker = ByParticipant(attackerId);
            if (attackerId != null && (attacker == null || !attacker.IsConnected)) return false;
            victim.LastScoredDeathLife = victim.LifeId;
            victim.Character = victim.Character.WithStatistics(victim.Kills, victim.Deaths + 1);
            if (attacker != null && attacker != victim)
                attacker.Character = attacker.Character.WithStatistics(attacker.Kills + 1, attacker.Deaths);
            return true;
        }
        public void EvaluateWinCondition(double now)
        {
            Observe(now);
            if (Phase != MatchLifecyclePhase.InProgress) return;
            if (Configuration.TargetKills > 0 && participants.Values.Any(p => p.Kills >= Configuration.TargetKills)) { End(now); return; }
            if (!Match.IsGameplayActive(now)) AdvanceOrEndStage(now);
            EvaluateElimination(now);
        }
        public IReadOnlyList<MatchParticipantRuntime> ComputeFinalStandings()
        {
            var rows = participants.Values.OrderByDescending(p => p.ParticipantId == WinnerParticipantId)
                .ThenByDescending(p => p.Score).ThenByDescending(p => p.Kills)
                .ThenByDescending(p => p.DamageDealt).ThenBy(p => p.SlotIndex).ToArray();
            for (var n = 0; n < rows.Length; n++) rows[n].Rank = n + 1;
            return rows;
        }
        private double StageDurationFor(int index)
        {
            var configured = Configuration.MatchDurationSeconds;
            if (StageCount <= 1) return configured;
            var official = MatchStageRules.ForStage(index).DurationSeconds;
            // Legacy prefabs authored at 180s use the same schedule as the current 60s default.
            if (Math.Abs(configured - 180.0) < 1e-9
                || Math.Abs(configured - MatchStageRules.BaseDurationSeconds) < 1e-9) return official;
            return configured * (official / MatchStageRules.BaseDurationSeconds);
        }
        private void AdvanceOrEndStage(double now)
        {
            if (StageIndex + 1 >= StageCount) { End(now); return; }
            StageIndex++;
            Match.PauseForStagePrep();
            Phase = MatchLifecyclePhase.Countdown;
            PhaseDeadline = Configuration.CountdownDurationSeconds == 0 ? now : OnlineMatch.AddDuration(now, Configuration.CountdownDurationSeconds);
            foreach (var p in Participants)
            {
                if (p.ConnectionState == SessionConnectionState.Expired || !p.IsSpawned) continue;
                p.Character = p.Character.ResetForStage(now);
                p.SlapCombo.Reset();
                if (p.LifeState != ParticipantLifeState.Eliminated && p.LifeState != ParticipantLifeState.Disconnected)
                    p.LifeState = ParticipantLifeState.Alive;
            }
            StageTransitioned?.Invoke(StageIndex);
            if (Configuration.CountdownDurationSeconds == 0)
            {
                Match.TryBeginStage(now, CurrentStageDurationSeconds);
                Phase = MatchLifecyclePhase.InProgress;
            }
        }
        public bool TryRespawn(string id, long expectedLifeId, double now, bool safeSpawn)
        {
            Observe(now); var p = ByParticipant(id);
            if (p == null || p.LifeState != ParticipantLifeState.Respawning || !p.IsConnected || !p.IsSpawned
                || Phase != MatchLifecyclePhase.InProgress || !Match.IsGameplayActive(now)) return false;
            var state = p.Character;
            if (state.TryMarkRespawnPending(now, out var pending)) state = pending;
            if (!state.TryRespawn(expectedLifeId, now, safeSpawn, out var next)) { p.Character = state; return false; }
            p.Character = next; p.LifeState = ParticipantLifeState.Alive; p.SlapCombo.Reset(); return true;
        }
        public double ClockRemaining(double now) => Phase == MatchLifecyclePhase.InProgress
            ? Math.Max(0, Math.Min(CurrentStageDurationSeconds, Match.DeadlineSeconds.Value - now))
            : Phase == MatchLifecyclePhase.Ended ? 0 : CurrentStageDurationSeconds;
        private void EvaluateElimination(double now)
        {
            if (Phase == MatchLifecyclePhase.InProgress && Configuration.MaximumLives > 0 && participants.Count >= 2
                && participants.Values.Count(p => p.ConnectionState != SessionConnectionState.Expired && p.LifeState != ParticipantLifeState.Eliminated) <= 1) End(now);
        }
        private void MarkDeparturePending()
        {
            if (!lastPlayerVictory || (Phase != MatchLifecyclePhase.InProgress && Phase != MatchLifecyclePhase.Countdown)) return;
            permanentDeparture = true;
            departureEvaluationPending = true;
        }
        private void EvaluateDeparture(double now)
        {
            departureEvaluationPending = false;
            if (!lastPlayerVictory || (Phase != MatchLifecyclePhase.InProgress && Phase != MatchLifecyclePhase.Countdown)) return;
            if (Match.IsTerminal) { End(now); return; }
            // The server room roster contains authenticated humans only. Life state is independent of admission.
            var remaining = participants.Values.Where(p => p.ConnectionState != SessionConnectionState.Expired).ToArray();
            if (remaining.Length == 0) { Match.TryAbort(); End(now); }
            else if (remaining.Length == 1 && remaining[0].IsConnected && remaining[0].ConnectionState == SessionConnectionState.Connected)
                EndWithOutcome(now, remaining[0].ParticipantId);
        }
        // Keep the single-parameter End(double) signature intact for reflection callers and tests.
        private void End(double now) => EndWithOutcome(now, null);
        private void EndWithOutcome(double now, string departureWinner)
        {
            if (Phase == MatchLifecyclePhase.Ended) return;
            departureEvaluationPending = false;
            foreach (var p in participants.Values) p.SlapCombo.Reset();
            if (departureWinner != null) Match.TryFinishForDeparture();
            else if (Match.State == OnlineMatchState.Playing) Match.TryFinishEarly(now); else Match.TryAbort();
            Phase = MatchLifecyclePhase.Ended;
            if (departureWinner != null) WinnerParticipantId = departureWinner;
            var standings = ComputeFinalStandings();
            if (Match.State == OnlineMatchState.Finished && standings.Count > 0)
            {
                WinnerParticipantId = standings[0].ParticipantId;
                standings[0].IsWinner = true;
            }
        }
        public void Teardown(double now)
        {
            Observe(now);
            foreach (var p in Participants) { p.IsConnected = false; p.IsSpawned = false; p.LifeState = ParticipantLifeState.Disconnected; p.ConnectionState = SessionConnectionState.Expired; }
            connections.Clear();
            if (Phase != MatchLifecyclePhase.Ended) Match.TryAbort();
            End(now);
        }
    }
}
