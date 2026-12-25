using System;
using System.Collections.Generic;
using SmallArena.Core;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Pickups;
using SmallArena.Player;
using SmallArena.Protocol;
using SmallArena.Server.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmallArena.Server.Simulation
{
    /// <summary>Runs the exact 5-stage MatchSessionRuntime offline with 1 local player + 3 AI bots (zero sockets).</summary>
    [DisallowMultipleComponent]
    public sealed class OfflineMatchCoordinator : MonoBehaviour, IMatchHudState
    {
        public sealed class Combatant
        {
            public int SlotIndex;
            public int ConnectionId;
            public string ParticipantId;
            public GameObject Root;
            public Health Health;
            public CombatController Combat;
            public OfflineBotBrain BotBrain;
            public CharacterController Controller;
            public IMatchGameplayParticipant[] GameplayParticipants;
            public IMatchGameplayParticipant[] InputParticipants;
            public bool Placed;
            public double NextPlacementAttempt;
            public bool PermissionsInitialized;
            public bool LastCanAct;
            public bool LastInputAllowed;
        }

        private GameManager gameManager;
        private Collider arenaFloor;
        private ArenaObstacles arenaObstacles;
        private WeaponPickup pickupTemplate;
        private OfflineLootRespawnController lootController;
        private readonly List<Combatant> combatants = new List<Combatant>(4);
        private readonly List<Health> combatHealth = new List<Health>(4);
        private readonly Dictionary<Health, Combatant> byHealth = new Dictionary<Health, Combatant>(4);
        private readonly List<MatchScoreEntry> scores = new List<MatchScoreEntry>(4);
        private readonly List<MatchKillFeedEntry> feed = new List<MatchKillFeedEntry>(5);
        private readonly System.Random spawnRandom = new System.Random();

        private double lastTime;
        private double clockOffset;
        private double sampledAt;
        private double cachedClock;
        private ulong stateRevision;
        private bool initialized;
        private bool completed;

        public static OfflineMatchCoordinator Active => MatchHudRegistry.OfflineState as OfflineMatchCoordinator;
        public MatchSessionRuntime Session { get; private set; }
        public IReadOnlyList<Combatant> Combatants => combatants;
        public double MatchNow => lastTime = Math.Max(lastTime, Time.timeAsDouble + clockOffset);

        // IMatchHudState (shared 100% with Online HUD views)
        public string SessionId => Session != null ? Session.SessionId : "";
        public MatchLifecyclePhase Phase => Session != null ? Session.Phase : MatchLifecyclePhase.WaitingForPlayers;
        public ulong StateRevision => stateRevision;
        public int StageIndex => Session != null ? Session.StageIndex : 0;
        public int StageCount => Session != null ? Session.StageCount : MatchStageRules.TotalStages;
        public MatchStageDefinition CurrentStage => MatchStageRules.ForStage(StageIndex);
        public string StageName => CurrentStage.Name;
        public string StageSubtitle => CurrentStage.Subtitle;
        public int ActiveIslandIndex => CurrentStage.IslandIndex;
        public double DisplayClock => Phase == MatchLifecyclePhase.InProgress
            ? Math.Max(0, cachedClock - Math.Max(0, MatchNow - sampledAt)) : cachedClock;
        public double PrepElapsedSeconds => Phase == MatchLifecyclePhase.Countdown && Session != null
            ? Math.Max(0, Session.Configuration.CountdownDurationSeconds - CountdownRemaining) : 0;
        public double CountdownRemaining => Phase == MatchLifecyclePhase.Countdown && Session != null
            ? Math.Max(0, Session.PhaseDeadline - MatchNow) : 0;
        public double PostMatchRemaining => 0;
        public string WinnerParticipantId => Session != null ? Session.WinnerParticipantId : "";
        public IReadOnlyList<MatchScoreEntry> Scores => scores;
        public IReadOnlyList<MatchKillFeedEntry> Feed => feed;
        public double FeedClockNow => MatchNow;
        public bool IsOfflineMatch => true;
        public bool IsLocalBound => initialized && Session != null;
        public string LocalParticipantId => combatants.Count > 0 ? combatants[0].ParticipantId : "";
        public ParticipantLifeState LocalLifeState
        {
            get
            {
                var p = Session?.ByParticipant(LocalParticipantId);
                return p != null ? p.LifeState : ParticipantLifeState.Alive;
            }
        }
        public double LocalRespawnRemainingSeconds
        {
            get
            {
                var p = Session?.ByParticipant(LocalParticipantId);
                return p != null ? p.RespawnRemainingSeconds(MatchNow) : 0;
            }
        }
        public string DisplayNameFor(int slotIndex) => slotIndex == 0 ? "You" : $"Bot {slotIndex}";
        public void RequestReplay() => SceneManager.LoadScene("Arena_MVP", LoadSceneMode.Single);

        public void Initialize(GameManager manager, GameObject playerRoot, GameObject botTemplate,
            WeaponPickup initialPickup, Collider floor, MonoBehaviour legacyHud)
        {
            if (initialized) return;
            gameManager = manager;
            arenaFloor = floor;
            arenaObstacles = FindAnyObjectByType<ArenaObstacles>();
            pickupTemplate = initialPickup;
            initialized = true;
            completed = false;
            lastTime = Time.timeAsDouble;
            clockOffset = 0;

            if (legacyHud != null) legacyHud.gameObject.SetActive(false);

            var config = new GameplayConfiguration(
                maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                matchDurationSeconds: MatchStageRules.ForStage(0).DurationSeconds,
                respawnDelaySeconds: 4, minimumSafeSpawnDistanceMetres: 1.5,
                countdownDurationSeconds: 10, maximumLives: 0, targetKills: 0,
                postMatchDurationSeconds: 10, spawnGraceSeconds: 10,
                enableRangedWeapons: true, stageCount: MatchStageRules.TotalStages);

            Session = new MatchSessionRuntime("offline", config);
            Session.Eliminated += OnEliminated;
            Session.StageTransitioned += OnStageTransitioned;

            RegisterCombatant(0, playerRoot, isBot: false, isRuntimeSpawned: false);
            RegisterCombatant(1, botTemplate, isBot: true, isRuntimeSpawned: false);
            for (var slot = 2; slot <= 3; slot++)
            {
                var clone = Instantiate(botTemplate, botTemplate.transform.parent);
                clone.name = $"Bot {slot}";
                clone.SetActive(true);
                RegisterCombatant(slot, clone, isBot: true, isRuntimeSpawned: true);
            }

            lootController = playerRoot.GetComponent<OfflineLootRespawnController>();
            if (lootController != null)
            {
                lootController.Configure(arenaFloor, pickupTemplate);
                lootController.ConfigureStageMode(() => Phase, () => CurrentStage, () => Session.Match.StartedAtSeconds ?? MatchNow,
                    () => MatchNow, () => Session.WeaponSpawnPlayerCount);
                lootController.ClearForStageTransition();
            }

            var now = MatchNow;
            for (var i = 0; i < combatants.Count; i++)
                Session.AddParticipant(combatants[i].ParticipantId, combatants[i].ConnectionId, combatants[i].SlotIndex, now);
            Session.LockRoster(now);
            for (var i = 0; i < combatants.Count; i++)
                Session.BindSpawn(combatants[i].ConnectionId, now);

            TeleportAllToActiveIsland();
            SyncParticipantPermissions();
            PublishScores(now);
            MatchHudRegistry.RegisterOffline(this);
        }

        private void RegisterCombatant(int slot, GameObject root, bool isBot, bool isRuntimeSpawned)
        {
            var health = root.GetComponent<Health>();
            var controller = root.GetComponent<CharacterController>();
            OfflineBotBrain brain = null;
            CombatController combat;
            IMatchGameplayParticipant[] gameplayParticipants = null;
            IMatchGameplayParticipant[] inputParticipants = null;

            if (isBot)
            {
                var hitMove = root.GetComponent<OfflineHitMovement>();
                if (hitMove != null) hitMove.enabled = false;
                if (root.GetComponent<FallDamage>() == null) root.AddComponent<FallDamage>();
                brain = root.GetComponent<OfflineBotBrain>() ?? root.AddComponent<OfflineBotBrain>();
                combat = root.GetComponent<CombatController>() ?? root.AddComponent<CombatController>();
                combat.ConfigureBotDriver(pickupTemplate, arenaFloor != null ? arenaFloor.transform : null, brain);
                brain.Configure(this, slot, isRuntimeSpawned, health, combat);
                var visual = root.GetComponentInChildren<IOfflineVisualRefresh>();
                visual?.RefreshOfflineSources();
            }
            else
            {
                combat = root.GetComponent<CombatController>() ?? root.AddComponent<CombatController>();
                combat.TargetLayerMaskValue = (1 << 7) | (1 << 8);
                combat.ConfigurePickupTemplate(pickupTemplate, arenaFloor != null ? arenaFloor.transform : null);
                var components = root.GetComponents<MonoBehaviour>();
                var gameplayList = new List<IMatchGameplayParticipant>(4);
                var inputList = new List<IMatchGameplayParticipant>(2);
                for (var i = 0; i < components.Length; i++)
                {
                    if (!(components[i] is IMatchGameplayParticipant participant) || participant is OfflineLootRespawnController) continue;
                    if (participant is ICombatInputSource) inputList.Add(participant);
                    else gameplayList.Add(participant);
                }
                gameplayParticipants = gameplayList.ToArray();
                inputParticipants = inputList.ToArray();
            }

            health.DamageAuthority = RouteDamage;
            health.CombatDamageAuthority = RouteCombatDamage;
            combat.BindRuntime(Session, "offline/" + slot, () => MatchNow, combatHealth);
            health.ResetForStage(Session.Configuration.MaxHealth);

            var entry = new Combatant
            {
                SlotIndex = slot,
                ConnectionId = slot + 1,
                ParticipantId = "offline/" + slot,
                Root = root,
                Health = health,
                Combat = combat,
                BotBrain = brain,
                Controller = controller,
                GameplayParticipants = gameplayParticipants,
                InputParticipants = inputParticipants
            };
            combatants.Add(entry);
            byHealth[health] = entry; combatHealth.Add(health);
        }

        public void AdvanceClockForTesting(double seconds)
        {
            if (seconds > 0) clockOffset += seconds;
            TickMatch(MatchNow);
        }

        private void Update()
        {
            if (!initialized || Session == null) return;
            TickMatch(MatchNow);
        }

        private void TickMatch(double now)
        {
            var previousPhase = Session.Phase;
            var previousStage = Session.StageIndex;
            Session.Tick(now);

            var changed = previousPhase != Session.Phase || previousStage != Session.StageIndex;
            if (Session.Phase != MatchLifecyclePhase.Ended)
                for (var i = 0; i < combatants.Count; i++)
                {
                    var c = combatants[i];
                    if (c.Placed || now < c.NextPlacementAttempt) continue;
                    c.NextPlacementAttempt = now + Session.Configuration.SpawnRetryIntervalSeconds;
                    if (!TryFindSpawnPosition(c.Health, out var position, null)) continue;
                    TeleportCombatant(c, position, enableController: true);
                    c.Placed = true; changed = true;
                }

            if (Session.Phase == MatchLifecyclePhase.InProgress)
            {
                for (var i = 0; i < combatants.Count; i++)
                {
                    var c = combatants[i];
                    var p = Session.ByParticipant(c.ParticipantId);
                    if (p == null || p.LifeState != ParticipantLifeState.Respawning || p.RespawnRemainingSeconds(now) > 0)
                        continue;

                    if (TryFindSpawnPosition(c.Health, out var position, null)
                        && Session.TryRespawn(p.ParticipantId, p.LifeId, now, true))
                    {
                        TeleportCombatant(c, position, enableController: true);
                        c.Combat?.ResetForLife();
                        c.Health.ResetForRespawn(Time.timeAsDouble, Session.Configuration.MaxHealth);
                        changed = true;
                    }
                }
            }

            SyncParticipantPermissions();
            if (changed || now - sampledAt >= 0.2) PublishScores(now);

            if (Session.Phase == MatchLifecyclePhase.Ended && !completed)
            {
                completed = true;
                lootController?.ClearForStageTransition();
                for (var i = 0; i < combatants.Count; i++) combatants[i].Combat?.ClearFlights();
                PublishScores(now);
                var won = Session.WinnerParticipantId == LocalParticipantId;
                gameManager?.CompleteOfflineMatch(won);
            }
        }

        private bool RouteDamage(Health attacker, Health victim, int amount) => RouteDamageCore(attacker, victim, amount, null);
        private bool RouteCombatDamage(Health attacker, Health victim, int amount, AttackExecutedEvent action)
            => RouteDamageCore(attacker, victim, amount, action);
        private bool RouteDamageCore(Health attacker, Health victim, int amount, AttackExecutedEvent? action)
        {
            if (!initialized || Session == null || !byHealth.TryGetValue(victim, out var victimEntry)) return false;
            var now = MatchNow;
            var vp = Session.ByParticipant(victimEntry.ParticipantId);
            if (vp == null) return false;
            MatchParticipantRuntime ap = null;
            if (attacker != null && byHealth.TryGetValue(attacker, out var attackerEntry))
                ap = Session.ByParticipant(attackerEntry.ParticipantId);

            var accepted = action.HasValue
                ? ap != null && action.Value.SessionId == Session.SessionId
                    && Session.TryCombatDamage(vp.ParticipantId, vp.LifeId, amount, now, ap.ParticipantId,
                        action.Value.LifeId, action.Value.StageIndex, action.Value.Kind, action.Value.IsThrow)
                : Session.TryDamage(vp.ParticipantId, vp.LifeId, amount, now, ap?.ParticipantId, ap?.LifeId ?? 0);
            if (!accepted)
                return false;

            var died = vp.LifeState != ParticipantLifeState.Alive;
            victim.ApplyRuntimeHealth(vp.Character.Health, Session.Configuration.MaxHealth, died);
            if (died)
            {
                victimEntry.Combat?.ResetForLife();
                if (victimEntry.Controller != null) victimEntry.Controller.enabled = false;
            }
            SyncParticipantPermissions();
            PublishScores(now);
            return true;
        }

        private void OnEliminated(MatchElimination elimination)
        {
            if (Session == null) return;
            var attacker = Session.ByParticipant(elimination.AttackerId);
            var victim = Session.ByParticipant(elimination.VictimId);
            if (victim == null) return;
            if (feed.Count == 5) feed.RemoveAt(0);
            feed.Add(new MatchKillFeedEntry
            {
                AttackerId = attacker?.ParticipantId ?? "",
                VictimId = victim.ParticipantId,
                AttackerSlot = attacker?.SlotIndex ?? -1,
                VictimSlot = victim.SlotIndex,
                ServerTime = MatchNow
            });
            stateRevision++;
        }

        private void OnStageTransitioned(int stageIndex)
        {
            lootController?.ClearForStageTransition();
            for (var i = 0; i < combatants.Count; i++)
            {
                combatants[i].Combat?.ClearFlights();
                combatants[i].Combat?.ResetForLife();
                combatants[i].Health?.ResetForStage(Session.Configuration.MaxHealth);
            }
            TeleportAllToActiveIsland();
            SyncParticipantPermissions();
            PublishScores(MatchNow);
        }

        private void TeleportAllToActiveIsland()
        {
            var reserved = new List<Vector3>(4);
            for (var i = 0; i < combatants.Count; i++)
            {
                var c = combatants[i];
                c.Placed = false; c.NextPlacementAttempt = 0;
                if (c.Controller != null) c.Controller.enabled = false;
                if (TryFindSpawnPosition(c.Health, out var position, reserved))
                {
                    reserved.Add(position);
                    TeleportCombatant(c, position, enableController: true);
                    c.Placed = true;
                }
            }
        }

        private static void TeleportCombatant(Combatant c, Vector3 position, bool enableController)
        {
            if (c.Controller != null) c.Controller.enabled = false;
            c.Root.GetComponent<IOfflineMovement>()?.ResetMotionForTeleport();
            c.Root.transform.SetPositionAndRotation(position, Quaternion.identity);
            if (c.Controller != null) c.Controller.enabled = enableController;
            Physics.SyncTransforms();
        }

        private void SyncParticipantPermissions()
        {
            if (Session == null) return;
            var inProgress = Session.Phase == MatchLifecyclePhase.InProgress;
            lootController?.SetGameplayAllowed(inProgress);

            for (var i = 0; i < combatants.Count; i++)
            {
                var c = combatants[i];
                var p = Session.ByParticipant(c.ParticipantId);
                var alive = c.Placed && p != null && p.LifeState == ParticipantLifeState.Alive && !c.Health.IsDead;
                var canAct = inProgress && alive;

                if (c.Controller != null && c.Controller.enabled != alive) c.Controller.enabled = alive;
                if (c.BotBrain != null)
                {
                    if (!c.PermissionsInitialized || c.LastCanAct != canAct)
                    {
                        c.LastCanAct = canAct;
                        c.BotBrain.SetGameplayAllowed(canAct);
                        c.Combat?.SetGameplayAllowed(canAct);
                        c.PermissionsInitialized = true;
                    }
                }
                else
                {
                    var inputAllowed = c.Placed && Session.Phase != MatchLifecyclePhase.Ended;
                    if (!c.PermissionsInitialized || c.LastCanAct != canAct)
                    {
                        c.LastCanAct = canAct;
                        var gp = c.GameplayParticipants;
                        if (gp != null)
                            for (var j = 0; j < gp.Length; j++) gp[j].SetGameplayAllowed(canAct);
                    }
                    if (!c.PermissionsInitialized || c.LastInputAllowed != inputAllowed)
                    {
                        c.LastInputAllowed = inputAllowed;
                        var ip = c.InputParticipants;
                        if (ip != null)
                            for (var j = 0; j < ip.Length; j++) ip[j].SetGameplayAllowed(inputAllowed);
                    }
                    c.PermissionsInitialized = true;
                }
            }
        }

        private void PublishScores(double now)
        {
            if (Session == null) return;
            sampledAt = now;
            cachedClock = Session.ClockRemaining(now);
            var standings = Session.ComputeFinalStandings();
            scores.Clear();
            for (var i = 0; i < standings.Count; i++)
            {
                var p = standings[i];
                scores.Add(new MatchScoreEntry
                {
                    ParticipantId = p.ParticipantId,
                    SlotIndex = p.SlotIndex,
                    Rank = p.Rank,
                    Kills = p.Kills,
                    Deaths = p.Deaths,
                    DamageDealt = p.DamageDealt,
                    LifeId = p.LifeId,
                    LifeState = p.LifeState,
                    IsConnected = true,
                    ConnectionState = SessionConnectionState.Connected
                });
            }
            stateRevision++;
        }

        public bool TryFindSpawnPosition(Health actor, out Vector3 position, List<Vector3> batchReserved)
        {
            position = default;
            if (actor == null || arenaFloor == null || !arenaFloor.enabled) return false;
            var cc = actor.GetComponent<CharacterController>();
            if (cc == null) return false;
            Physics.SyncTransforms();
            var bounds = arenaFloor.bounds;
            var scale = actor.transform.lossyScale;
            var radius = cc.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            var halfHeight = Mathf.Max(radius, cc.height * Mathf.Abs(scale.y) / 2f);
            var centerOffset = Vector3.Scale(cc.center, scale);
            var minDistance = Session != null ? Session.Configuration.MinimumSafeSpawnDistanceMetres : 1.5;

            var islandIndex = ActiveIslandIndex;
            if (islandIndex < 0 || islandIndex >= ArenaTerrain.Islands.Count) islandIndex = 0;
            var island = ArenaTerrain.Islands[islandIndex];
            const double edgeMargin = 1.25;

            bool ValidateCandidate(float x, float z, double requiredDistance, out Vector3 resolved)
            {
                resolved = default;
                if (x - radius <= bounds.min.x || x + radius >= bounds.max.x
                    || z - radius <= bounds.min.z || z + radius >= bounds.max.z) return false;
                var origin = new Vector3(x, bounds.max.y + 2f, z);
                if (!Physics.Raycast(origin, Vector3.down, out var floorHit, bounds.size.y + 3f, 1 << 6, QueryTriggerInteraction.Ignore)
                    || floorHit.collider != arenaFloor || floorHit.normal.y < 0.7f) return false;
                // The lower hemisphere needs radius / normal.y of vertical lift on a slope.
                var slopeLift = radius * (1f / floorHit.normal.y - 1f);
                resolved = new Vector3(x, floorHit.point.y + halfHeight + slopeLift + 0.04f, z) - centerOffset;
                if (batchReserved != null)
                {
                    for (var i = 0; i < batchReserved.Count; i++)
                        if (Vector3.Distance(resolved, batchReserved[i]) < requiredDistance) return false;
                }
                else
                {
                    for (var i = 0; i < combatants.Count; i++)
                    {
                        var other = combatants[i].Health;
                        if (other != null && other != actor && !other.IsDead
                            && Vector3.Distance(resolved, other.transform.position) < requiredDistance)
                            return false;
                    }
                }
                var center = resolved + centerOffset;
                if (arenaObstacles != null && arenaObstacles.BlocksSpawnClearance(
                    new Bounds(center, new Vector3(radius * 2, halfHeight * 2, radius * 2)))) return false;
                var segment = halfHeight - radius;
                var overlaps = Physics.OverlapCapsule(center + Vector3.up * segment, center - Vector3.up * segment, radius,
                    (1 << 6) | (1 << 7) | (1 << 8), QueryTriggerInteraction.Ignore);
                for (var i = 0; i < overlaps.Length; i++)
                    if (overlaps[i] != null && overlaps[i].gameObject != actor.gameObject && overlaps[i] != arenaFloor)
                        return false;
                return true;
            }

            for (var attempt = 0; attempt < 96; attempt++)
            {
                var x = (float)(island.MinX + edgeMargin + spawnRandom.NextDouble() * Math.Max(0.1, island.SizeX - 2 * edgeMargin));
                var z = (float)(island.MinZ + edgeMargin + spawnRandom.NextDouble() * Math.Max(0.1, island.SizeZ - 2 * edgeMargin));
                if (!island.Contains(x, z, edgeMargin)) continue;
                if (ValidateCandidate(x + centerOffset.x, z + centerOffset.z, minDistance, out position)) return true;
            }

            // Relaxed fallback at island center if dense cover/actors blocked all 96 samples.
            for (var attempt = 0; attempt < 32; attempt++)
            {
                var angle = attempt * (Math.PI * 2.0 / 32.0);
                var r = (attempt % 4) * 1.1;
                var x = (float)(island.CenterX + Math.Cos(angle) * r);
                var z = (float)(island.CenterZ + Math.Sin(angle) * r);
                if (ValidateCandidate(x + centerOffset.x, z + centerOffset.z, 0.5, out position)) return true;
            }

            position = default;
            return false;
        }

        private void Cleanup()
        {
            MatchHudRegistry.UnregisterOffline(this);
            if (Session != null)
            {
                Session.Eliminated -= OnEliminated;
                Session.StageTransitioned -= OnStageTransitioned;
                Session.Teardown(MatchNow);
                Session = null;
            }
            for (var i = 0; i < combatants.Count; i++)
            {
                if (combatants[i].Health != null)
                { combatants[i].Health.DamageAuthority = null; combatants[i].Health.CombatDamageAuthority = null; }
                combatants[i].Combat?.BindRuntime(null, null, null);
                combatants[i].Combat?.ClearFlights();
            }
            combatants.Clear();
            byHealth.Clear(); combatHealth.Clear();
            initialized = false;
        }

        private void OnDisable() => Cleanup();
        private void OnDestroy() => Cleanup();
    }
}
