using System;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Server.Simulation;
using SmallArena.Server.Combat;
using UnityEngine;

namespace SmallArena.Server.Sessions
{
    /// <summary>Owns runtime bindings and geometry; the pure domain owns time, life and phase rules.</summary>
    [RequireComponent(typeof(ArenaNetworkManager)), DisallowMultipleComponent]
    public sealed class ServerMatchLifecycleController : MonoBehaviour
    {
        [SerializeField] private bool enableRangedWeapons = true;
        [SerializeField] private GameObject matchStatePrefab = null;
        [SerializeField, Min(1)] private float matchDurationSeconds = MatchStageRules.BaseDurationSeconds;
        [SerializeField, Min(0)] private float countdownSeconds = 10;
        [SerializeField, Min(.01f)] private float respawnSeconds = 4;
        [SerializeField, Min(0)] private int maximumLives = 0;
        [SerializeField, Min(.01f)] private float spawnGraceSeconds = 10;
        [SerializeField, Min(0)] private int targetKills = 0;
        [SerializeField, Min(.01f)] private float postMatchSeconds = 10;
        [SerializeField, Range(1, MatchStageRules.TotalStages)] private int stageCount = MatchStageRules.TotalStages;
        private ArenaNetworkManager manager;
        private GameplayConfiguration configuration;
        private NetworkMatchController replicated;
        private Collider arenaFloor;
        private ArenaObstacles arenaObstacles;
        private double postMatchDeadline;
        private double lastServerTime;
        private ServerCombatFlights combatFlights;
        // Unity's unscaled clock samples fixed time inside physics callbacks. Keep one
        // monotonic timeline across fixed-step, frame, Command and teardown callbacks.
        private double ServerNow => lastServerTime = Math.Max(lastServerTime, NetworkTime.localTime);
        private readonly Dictionary<int, NetworkConnectionToClient> connections = new Dictionary<int, NetworkConnectionToClient>();
        private readonly Dictionary<int, NetworkHealth> actors = new Dictionary<int, NetworkHealth>();
        private readonly Dictionary<int, long> publishedLives = new Dictionary<int, long>();
        private readonly Dictionary<int, double> nextSpawnAttempt = new Dictionary<int, double>();
        private readonly HashSet<int> pendingStageSpawns = new HashSet<int>();
        private readonly System.Random spawnRandom = new System.Random();
        public MatchSessionRuntime Session { get; private set; }
        public NetworkMatchController ReplicatedState => replicated;
        public Collider ArenaFloor => arenaFloor;
        public double ReconnectGraceSeconds => Session?.Configuration.ReconnectGraceSeconds ?? configuration?.ReconnectGraceSeconds ?? 15;
        public double PostMatchDeadline => postMatchDeadline;
        public void Configure(GameplayConfiguration value, GameObject statePrefab, Collider floor = null)
        {
            if (Session != null) throw new InvalidOperationException("Configure before starting a session.");
            configuration = value ?? throw new ArgumentNullException(nameof(value)); matchStatePrefab = statePrefab;
            arenaFloor = floor;
            var arena = floor != null ? FindAnyObjectByType<ArenaObstacles>() : null;
            arenaObstacles = arena != null && arena.FloorCollider == floor ? arena : null;
        }
        private void OnEnable()
        {
            manager = GetComponent<ArenaNetworkManager>();
            combatFlights = new ServerCombatFlights(this, GetComponent<ArenaLootSpawner>(), GetComponent<ServerLootRespawnController>());
            manager.ServerPlayerSpawned += Spawned;
            manager.ServerDisconnected += Disconnected;
            manager.ServerStopped += Close;
            manager.ServerSceneLoaded += SceneLoaded;
            manager.ServerCanBindParticipant = CanBind;
        }
        private bool CanBind(NetworkConnectionToClient connection) => Session == null ||
            connections.TryGetValue(connection.connectionId, out var expected)
            && ReferenceEquals(expected, connection) && Session.CanBindSpawn(connection.connectionId, ServerNow);
        public void BeginSession(string id, LobbyMember[] members)
        {
            if (!NetworkServer.active || Session != null) throw new InvalidOperationException("One active server session required.");
            var config = configuration ?? new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1,
                shotRangeMetres: 1.8, matchDurationSeconds: matchDurationSeconds, respawnDelaySeconds: respawnSeconds,
                minimumSafeSpawnDistanceMetres: 1.5, countdownDurationSeconds: countdownSeconds, maximumLives: maximumLives,
                targetKills: targetKills, postMatchDurationSeconds: postMatchSeconds, spawnGraceSeconds: spawnGraceSeconds,
                enableRangedWeapons: enableRangedWeapons || manager.EnableRangedCombat, stageCount: stageCount);
            Session = new MatchSessionRuntime(id, config, lastPlayerVictory: manager.RoomEnabled);
            Session.Eliminated += Eliminated;
            Session.StageTransitioned += StageTransitioned;
            foreach (var member in members)
            {
                if (!NetworkServer.connections.TryGetValue(member.ConnectionId, out var conn)
                    || !Session.AddParticipant(id + "/" + member.SlotIndex, member.ConnectionId, member.SlotIndex, ServerNow))
                    throw new InvalidOperationException("Roster must contain unique connected participants.");
                connections.Add(member.ConnectionId, conn);
            }
            Session.LockRoster(ServerNow);
            foreach (var conn in connections.Values.ToArray()) if (conn.identity != null) Spawned(conn, conn.identity.gameObject);
        }
        private void SceneLoaded(string scene)
        {
            if (Session != null && (scene == "Arena_MVP" || scene.EndsWith("Arena_MVP.unity")))
            {
                foreach (var arena in FindObjectsByType<ArenaObstacles>())
                    if (arena.isServer) { arenaFloor = arena.FloorCollider; arenaObstacles = arena; break; }
                EnsureState();
            }
        }
        private void EnsureState()
        {
            if (replicated != null || matchStatePrefab == null) return;
            var instance = Instantiate(matchStatePrefab);
            NetworkServer.Spawn(instance);
            replicated = instance.GetComponent<NetworkMatchController>();
        }
        private void Spawned(NetworkConnectionToClient conn, GameObject player)
        {
            if (Session == null || !connections.TryGetValue(conn.connectionId, out var expected) || expected != conn
                || !Session.BindSpawn(conn.connectionId, ServerNow)) return;
            var p = Session.ByConnection(conn.connectionId);
            var binding = manager.ServerPlayerSession?.Invoke(conn);
            if (binding != null) Session.AssignPlayerSession(conn.connectionId, binding.PlayerSessionId, binding.BindingGeneration);
            var health = player.GetComponent<NetworkHealth>();
            actors.Add(conn.connectionId, health);
            health.BindRuntime(() => !manager.IsDedicatedDraining && Session != null && Session.CanAct(p, ServerNow),
                (amount, attacker) => Damage(p, amount, attacker), () => BeginAttack(p),
                (bool isSecondarySlap, out SlapComboStep step) => BeginAttack(p, isSecondarySlap, out step));
            health.BindCombat(kind => { var ok = Session != null && Session.TryCombatPickup(p.ParticipantId, kind, ServerNow); if (ok) Publish(); return ok; },
                () => { var ok = Session != null && Session.ToggleWeapon(p.ParticipantId, ServerNow); if (ok) Publish(); return ok; },
                () => { var ok = Session != null && Session.RemoveCombatBuff(p.ParticipantId); if (ok) Publish(); return ok; });
            player.GetComponent<NetworkCombat>().ServerTrace = (origin, direction, range) => ServerBallisticsResolver.Trace(health, origin, direction, range);
            health.BindWeaponTransfer(() =>
            {
                if (Session == null || !Session.TryThrowWeapon(p.ParticipantId, p.LifeId, ServerNow, out var drop)) return null;
                Publish(); return (CombatWeaponDrop?)drop;
            }, drop => { var ok = Session != null && Session.TryRecoverWeapon(p.ParticipantId, drop, ServerNow); if (ok) Publish(); return ok; });
            health.BindStageRuntime(Session, (amount, attacker, action) =>
            {
                if (manager.IsDedicatedDraining || Session == null || action.SessionId != Session.SessionId
                    || !attacker.AcceptsBinding(action.BindingGeneration)
                    || !Session.TryCombatDamage(p.ParticipantId, p.LifeId, amount, ServerNow, attacker.ParticipantId,
                        action.LifeId, action.StageIndex, action.Kind, action.IsThrow)) return false;
                Publish(); return true;
            });
            var combat = player.GetComponent<NetworkCombat>();
            combat.ServerCanLaunch = () => combatFlights.CanLaunch;
            combat.ServerCanThrow = () => combatFlights.CanThrow;
            combat.ServerLaunch = (action, drop) => combatFlights.Launch(health, action, drop);
            health.BindDamageEligibility(() => !manager.IsDedicatedDraining && Session != null && Session.CanReceiveDamage(p, ServerNow));
            if (IsFiveIslandFloor(arenaFloor) && TryFindSpawnPosition(health, p.SlotIndex, out var spawnPosition, null))
            {
                var controller = player.GetComponent<CharacterController>();
                controller.enabled = false;
                player.GetComponent<ServerPlayerMovement>().ClearRuntimeInput();
                player.transform.SetPositionAndRotation(spawnPosition, Quaternion.identity);
                Physics.SyncTransforms();
                player.GetComponent<NetworkTransformReliable>().ServerTeleport(spawnPosition, Quaternion.identity);
                controller.enabled = true;
                Physics.SyncTransforms();
            }
            EnsureState(); Publish();
        }
        private bool BeginAttack(MatchParticipantRuntime participant)
            => BeginAttack(participant, false, out _);
        private bool BeginAttack(MatchParticipantRuntime participant, bool isSecondarySlap, out SlapComboStep comboStep)
        {
            comboStep = SlapComboStep.None;
            // Sample the monotonic server clock once for both eligibility and commit.
            var now = ServerNow;
            ServerPlayerMovement movement = null;
            if (isSecondarySlap && actors.TryGetValue(participant.ConnectionId, out var actor) && actor != null)
                movement = actor.GetComponent<ServerPlayerMovement>();
            if (manager.IsDedicatedDraining || Session == null || !Session.TryAttack(participant.ParticipantId, participant.LifeId, now, isSecondarySlap, out comboStep,
                    movement != null ? (System.Func<double, bool>)movement.TrySpendStamina : null)) return false;
            Publish();
            return true;
        }
        private bool Damage(MatchParticipantRuntime participant, int amount, NetworkHealth attacker)
        {
            if (manager.IsDedicatedDraining || Session == null || !Session.TryDamage(participant.ParticipantId, participant.LifeId, amount, ServerNow,
                attacker?.ParticipantId, attacker?.LifeId ?? 0)) return false;
            Publish(); return true;
        }
        private void Eliminated(MatchElimination elimination)
        { if (replicated != null) replicated.PublishElimination(elimination, Session); }
        private void StageTransitioned(int stageIndex)
        {
            combatFlights?.Clear();
            GetComponent<ServerLootRespawnController>()?.ClearForStageTransition();
            nextSpawnAttempt.Clear();
            pendingStageSpawns.Clear();
            if (Session == null || arenaFloor == null || !arenaFloor.enabled
                || stageIndex == 0 && !IsFiveIslandFloor(arenaFloor)) return;
            var reserved = new List<Vector3>(4);
            foreach (var p in Session.Participants)
            {
                if (p.ConnectionState == SessionConnectionState.Expired || !p.IsSpawned
                    || !actors.TryGetValue(p.ConnectionId, out var actor) || actor == null) continue;
                actor.PublishPlacementReady(false);
                actor.GetComponent<CharacterController>().enabled = false;
                actor.GetComponent<ServerPlayerMovement>().ClearRuntimeInput();
                actor.GetComponent<NetworkCombat>()?.ResetForLife();
                if (!PlaceOnStageIsland(actor, p.SlotIndex, reserved)) pendingStageSpawns.Add(p.ConnectionId);
            }
        }
        private bool PlaceOnStageIsland(NetworkHealth actor, int slot, List<Vector3> reserved)
        {
            if (!TryFindSpawnPosition(actor, slot, out var position, reserved)) return false;
            reserved?.Add(position);
            actor.transform.SetPositionAndRotation(position, Quaternion.identity);
            Physics.SyncTransforms();
            actor.GetComponent<NetworkTransformReliable>().ServerTeleport(position, Quaternion.identity);
            actor.GetComponent<CharacterController>().enabled = true;
            actor.PublishPlacementReady(true);
            Physics.SyncTransforms();
            return true;
        }
        private static bool IsFiveIslandFloor(Collider floor)
        {
            if (floor == null) return false;
            var bounds = floor.bounds;
            return bounds.size.x >= (float)(ArenaTerrain.BoundsMaxX - ArenaTerrain.BoundsMinX - 1.0)
                && bounds.size.z >= (float)(ArenaTerrain.BoundsMaxZ - ArenaTerrain.BoundsMinZ - 1.0);
        }
        private void FixedUpdate()
        {
            if (!NetworkServer.active) return;
            if (manager.IsDedicatedDraining) combatFlights?.Clear();
            else combatFlights?.Tick(Time.fixedDeltaTime);
        }
        private void Update()
        {
            if (!NetworkServer.active || manager.IsDedicatedDraining || Session == null) return;
            var now = ServerNow;
            Session.Tick(now);
            foreach (var p in Session.Participants)
            {
                if (!pendingStageSpawns.Contains(p.ConnectionId) || !p.IsSpawned || !p.IsConnected
                    || Session.Phase == MatchLifecyclePhase.Ended
                    || nextSpawnAttempt.TryGetValue(p.ConnectionId, out var retryAt) && now < retryAt
                    || !actors.TryGetValue(p.ConnectionId, out var actor) || actor == null) continue;
                nextSpawnAttempt[p.ConnectionId] = now + Session.Configuration.SpawnRetryIntervalSeconds;
                if (PlaceOnStageIsland(actor, p.SlotIndex, null))
                { pendingStageSpawns.Remove(p.ConnectionId); nextSpawnAttempt.Remove(p.ConnectionId); }
            }
            foreach (var p in Session.Participants)
            {
                if (p.ConnectionState == SessionConnectionState.Expired && connections.TryGetValue(p.ConnectionId, out var conn))
                { connections.Remove(p.ConnectionId); conn.Disconnect(); }
                if (p.LifeState != ParticipantLifeState.Respawning || p.RespawnRemainingSeconds(now) > 0
                    || !p.IsConnected || p.ConnectionState != SessionConnectionState.Connected
                    || Session.Phase != MatchLifecyclePhase.InProgress
                    || nextSpawnAttempt.TryGetValue(p.ConnectionId, out var retryAt) && now < retryAt
                    || !actors.TryGetValue(p.ConnectionId, out var actor) || actor == null) continue;
                nextSpawnAttempt[p.ConnectionId] = now + Session.Configuration.SpawnRetryIntervalSeconds;
                if (TrySpawnPosition(actor, p.SlotIndex, out var position) && Session.Match.IsGameplayActive(now))
                {
                    var controller = actor.GetComponent<CharacterController>();
                    controller.enabled = false;
                    actor.GetComponent<ServerPlayerMovement>().ClearRuntimeInput();
                    actor.transform.SetPositionAndRotation(position, Quaternion.identity);
                    Physics.SyncTransforms();
                    actor.GetComponent<NetworkTransformReliable>().ServerTeleport(position, Quaternion.identity);
                    // Keep the participant dead throughout the discontinuous pose commit. Only then
                    // publish the new life and allow the next authoritative physics step.
                    if (Session.TryRespawn(p.ParticipantId, p.LifeId, now, true))
                    {
                        // Retry throttling belongs to the pending life. A successful spawn
                        // must not delay a later life's first eligible attempt.
                        nextSpawnAttempt.Remove(p.ConnectionId);
                        controller.enabled = true; Physics.SyncTransforms();
                    }
                }
            }
            Publish();
            if (Session != null && Session.Phase == MatchLifecyclePhase.Ended
                && (Session.Match.State == OnlineMatchState.Aborted || now >= postMatchDeadline)
                && manager.RoomEnabled) GetComponent<ServerLobbyController>()?.ReturnToLobby();
        }
        private bool TrySpawnPosition(NetworkHealth actor, int slot, out Vector3 position)
            => TryFindSpawnPosition(actor, slot, out position, null);

        private bool TryFindSpawnPosition(NetworkHealth actor, int slot, out Vector3 position, List<Vector3> batchReserved)
        {
            var cc = actor.GetComponent<CharacterController>();
            if (arenaFloor == null || !arenaFloor.enabled) { position = default; return false; }
            Physics.SyncTransforms();
            var bounds = arenaFloor.bounds;
            var scale = actor.transform.lossyScale;
            var radius = cc.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            var halfHeight = Mathf.Max(radius, cc.height * Mathf.Abs(scale.y) / 2);
            var centerOffset = Vector3.Scale(cc.center, scale);
            var minDistance = Session != null ? Session.Configuration.MinimumSafeSpawnDistanceMetres : 1.5;

            bool ValidateCandidate(float x, float z, out Vector3 resolved)
            {
                resolved = default;
                if (x - radius <= bounds.min.x || x + radius >= bounds.max.x
                    || z - radius <= bounds.min.z || z + radius >= bounds.max.z) return false;
                var origin = new Vector3(x, bounds.max.y + 2, z);
                if (!Physics.Raycast(origin, Vector3.down, out var floor, bounds.size.y + 3, 1 << 6, QueryTriggerInteraction.Ignore)
                    || floor.collider != arenaFloor || floor.normal.y < .7f) return false;
                // The lower hemisphere needs radius / normal.y of vertical lift on a slope.
                var slopeLift = radius * (1f / floor.normal.y - 1f);
                resolved = new Vector3(x, floor.point.y + halfHeight + slopeLift + .04f, z) - centerOffset;
                var candidate = resolved;
                if (batchReserved != null)
                {
                    for (var i = 0; i < batchReserved.Count; i++)
                        if (Vector3.Distance(candidate, batchReserved[i]) < minDistance) return false;
                }
                else if (actors.Values.Any(a => a != null && a != actor && a.CanAct
                    && Vector3.Distance(candidate, a.transform.position) < minDistance)) return false;
                var center = resolved + centerOffset;
                if (arenaObstacles != null && arenaObstacles.BlocksSpawnClearance(
                    new Bounds(center, new Vector3(radius * 2, halfHeight * 2, radius * 2)))) return false;
                var segment = halfHeight - radius;
                if (Physics.OverlapCapsule(center + Vector3.up * segment, center - Vector3.up * segment, radius,
                    (1 << 6) | (1 << 7), QueryTriggerInteraction.Ignore).Any(c => c.gameObject != actor.gameObject && c != arenaFloor)) return false;
                return true;
            }

            if (Session != null && IsFiveIslandFloor(arenaFloor))
            {
                var islandIndex = Session.CurrentStage.IslandIndex;
                var island = ArenaTerrain.Islands[islandIndex < 0 || islandIndex >= ArenaTerrain.Islands.Count ? 0 : islandIndex];
                const double edgeMargin = 1.25;
                for (var attempt = 0; attempt < 96; attempt++)
                {
                    var x = (float)(island.MinX + edgeMargin + spawnRandom.NextDouble() * Math.Max(0.1, island.SizeX - 2 * edgeMargin));
                    var z = (float)(island.MinZ + edgeMargin + spawnRandom.NextDouble() * Math.Max(0.1, island.SizeZ - 2 * edgeMargin));
                    if (!island.Contains(x, z, edgeMargin)) continue;
                    if (ValidateCandidate(x + centerOffset.x, z + centerOffset.z, out position)) return true;
                }
                position = default;
                return false;
            }

            var markers = NetworkManager.startPositions;
            for (var n = 0; n < markers.Count; n++)
            {
                var marker = markers[(slot + n) % markers.Count];
                if (marker == null) continue;
                if (ValidateCandidate(marker.position.x + centerOffset.x, marker.position.z + centerOffset.z, out position)) return true;
            }
            position = default; return false;
        }
        private void Publish()
        {
            if (Session == null) return;
            if (Session.Phase == MatchLifecyclePhase.Ended && postMatchDeadline == 0)
                postMatchDeadline = ServerNow + Session.Configuration.PostMatchDurationSeconds;
            foreach (var p in Session.Participants)
            {
                if (!actors.TryGetValue(p.ConnectionId, out var actor) || actor == null) continue;
                var outcome = Session.Phase != MatchLifecyclePhase.Ended ? PlayerMatchResult.Playing
                    : Session.WinnerParticipantId == "" ? PlayerMatchResult.Draw
                    : Session.WinnerParticipantId == p.ParticipantId ? PlayerMatchResult.Victory : PlayerMatchResult.Defeat;
                actor.PublishRuntime(p, Session.Configuration, Session.Phase, outcome);
                actor.PublishBinding(p.BindingGeneration, p.ConnectionState == SessionConnectionState.Connected, p.ConnectionState);
                var lifeChanged = !publishedLives.TryGetValue(p.ConnectionId, out var life) || life != p.LifeId;
                if (lifeChanged || p.LifeState != ParticipantLifeState.Alive) actor.GetComponent<NetworkCombat>().ResetForLife();
                publishedLives[p.ConnectionId] = p.LifeId;
                actor.GetComponent<CharacterController>().enabled = !pendingStageSpawns.Contains(p.ConnectionId) && p.ConnectionState != SessionConnectionState.Expired && p.LifeState == ParticipantLifeState.Alive;
                if (!actor.CanAct && !actor.IsRetainedBody) actor.GetComponent<ServerPlayerMovement>().ClearRuntimeInput();
            }
            if (replicated != null) replicated.Publish(Session, ServerNow, postMatchDeadline);
        }
        private void Disconnected(NetworkConnectionToClient connection)
        {
            if (Session == null || !connections.TryGetValue(connection.connectionId, out var expected) || expected != connection) return;
            Session.Disconnect(connection.connectionId, ServerNow);
            connections.Remove(connection.connectionId); actors.Remove(connection.connectionId); publishedLives.Remove(connection.connectionId);
            Publish();
        }
        public void Retain(NetworkConnectionToClient connection, double graceDeadline)
        {
            if (Session == null || !connections.TryGetValue(connection.connectionId, out var expected) || expected != connection) return;
            Session.RetainConnection(connection.connectionId, ServerNow, graceDeadline); connections.Remove(connection.connectionId); Publish();
        }
        public bool Rebind(NetworkConnectionToClient connection, NetworkHealth actor, uint generation)
        {
            if (Session == null || actor == null) return false;
            var p = Session.ByParticipant(actor.ParticipantId); if (p == null) return false;
            var old = p.ConnectionId;
            if (!Session.RebindConnection(p.ParticipantId, connection.connectionId, generation, ServerNow)) return false;
            var publishedLife = publishedLives.TryGetValue(old, out var priorLife) ? priorLife : p.LifeId;
            actors.Remove(old); publishedLives.Remove(old); nextSpawnAttempt.Remove(old);
            if (pendingStageSpawns.Remove(old)) pendingStageSpawns.Add(connection.connectionId);
            publishedLives[connection.connectionId] = publishedLife;
            actors[connection.connectionId] = actor; connections[connection.connectionId] = connection; Publish(); return true;
        }
        public void CommitReconnect(string participant, uint generation)
        {
            if (Session?.CommitBinding(participant, generation, ServerNow) == true)
            { if (actors.TryGetValue(Session.ByParticipant(participant).ConnectionId, out var actor)) actor.GetComponent<ServerPlayerMovement>().ResetForBinding(); Publish(); }
        }
        public void ExpireReconnect(string participant)
        {
            var p = Session?.ByParticipant(participant); if (p == null) return;
            var ownsConnection = Session.ByConnection(p.ConnectionId) == p;
            if (!Session.ExpireRetainedParticipant(participant, ServerNow)) return;
            if (ownsConnection) connections.Remove(p.ConnectionId);
            if (actors.TryGetValue(p.ConnectionId, out var actor) && (actor == null || actor.ParticipantId == participant))
            {
                actors.Remove(p.ConnectionId); publishedLives.Remove(p.ConnectionId); nextSpawnAttempt.Remove(p.ConnectionId);
            }
            Publish();
        }
        public void PublishNow() => Publish();
        private void Close()
        {
            combatFlights?.Clear();
            if (Session != null) { Session.Eliminated -= Eliminated; Session.StageTransitioned -= StageTransitioned; Session.Teardown(ServerNow); }
            Session = null; pendingStageSpawns.Clear(); connections.Clear(); actors.Clear(); publishedLives.Clear(); nextSpawnAttempt.Clear();
            postMatchDeadline = 0;
            arenaFloor = null;
            if (replicated != null && NetworkServer.active) NetworkServer.Destroy(replicated.gameObject);
            replicated = null;
        }
        public void ResetForLobby()
        {
            if (!NetworkServer.active) return;
            Close();
            if (manager.IsDedicatedServer)
                foreach (var identity in NetworkServer.spawned.Values.ToArray())
                    if (identity != null && identity.GetComponent<NetworkLootItem>() != null) NetworkServer.Destroy(identity.gameObject);
        }
        private void OnDisable()
        {
            if (manager != null)
            {
                manager.ServerPlayerSpawned -= Spawned; manager.ServerDisconnected -= Disconnected;
                manager.ServerStopped -= Close; manager.ServerSceneLoaded -= SceneLoaded;
                manager.ServerCanBindParticipant = null;
            }
            Close();
        }
    }
}
