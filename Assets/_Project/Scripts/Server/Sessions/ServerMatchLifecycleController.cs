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
        [SerializeField] private bool enableRangedWeapons = false;
        [SerializeField] private GameObject matchStatePrefab = null;
        [SerializeField, Min(1)] private float matchDurationSeconds = 180;
        [SerializeField, Min(0)] private float countdownSeconds = 3;
        [SerializeField, Min(.01f)] private float respawnSeconds = 3;
        [SerializeField, Min(0)] private int maximumLives = 0;
        [SerializeField, Min(.01f)] private float spawnGraceSeconds = 10;
        [SerializeField, Min(0)] private int targetKills = 5;
        [SerializeField, Min(.01f)] private float postMatchSeconds = 10;
        private ArenaNetworkManager manager;
        private GameplayConfiguration configuration;
        private NetworkMatchController replicated;
        private Collider arenaFloor;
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
                targetKills: targetKills, postMatchDurationSeconds: postMatchSeconds, spawnGraceSeconds: spawnGraceSeconds, enableRangedWeapons: enableRangedWeapons || manager.EnableRangedCombat);
            Session = new MatchSessionRuntime(id, config);
            Session.Eliminated += Eliminated;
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
                    if (arena.isServer) { arenaFloor = arena.FloorCollider; break; }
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
                (amount, attacker) => Damage(p, amount, attacker), () => BeginAttack(p));
            health.BindCombat(kind => { var ok = Session != null && Session.TryCombatPickup(p.ParticipantId, kind, ServerNow); if (ok) Publish(); return ok; },
                () => { var ok = Session != null && Session.ToggleWeapon(p.ParticipantId, ServerNow); if (ok) Publish(); return ok; },
                () => { var ok = Session != null && Session.RemoveCombatBuff(p.ParticipantId); if (ok) Publish(); return ok; });
            player.GetComponent<NetworkCombat>().ServerTrace = (origin, direction, range) => ServerBallisticsResolver.Trace(health, origin, direction, range);
            health.BindWeaponTransfer(() =>
            {
                if (Session == null || !Session.TryThrowWeapon(p.ParticipantId, p.LifeId, ServerNow, out var drop)) return null;
                Publish(); return (CombatWeaponDrop?)drop;
            }, drop => { var ok = Session != null && Session.TryRecoverWeapon(p.ParticipantId, drop, ServerNow); if (ok) Publish(); return ok; });
            var combat = player.GetComponent<NetworkCombat>();
            combat.ServerCanLaunch = () => combatFlights.CanLaunch;
            combat.ServerLaunch = (action, drop) => combatFlights.Launch(health, action, drop);
            health.BindDamageEligibility(() => !manager.IsDedicatedDraining && Session != null && Session.CanReceiveDamage(p, ServerNow));
            EnsureState(); Publish();
        }
        private bool BeginAttack(MatchParticipantRuntime participant)
        {
            // Sample the monotonic server clock once for both eligibility and commit.
            var now = ServerNow;
            if (manager.IsDedicatedDraining || Session == null || !Session.TryAttack(participant.ParticipantId, participant.LifeId, now)) return false;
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
        {
            var cc = actor.GetComponent<CharacterController>();
            if (arenaFloor == null || !arenaFloor.enabled) { position = default; return false; }
            Physics.SyncTransforms();
            var bounds = arenaFloor.bounds;
            var scale = actor.transform.lossyScale;
            var radius = cc.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            var halfHeight = Mathf.Max(radius, cc.height * Mathf.Abs(scale.y) / 2);
            var centerOffset = Vector3.Scale(cc.center, scale);
            var markers = NetworkManager.startPositions;
            for (var n = 0; n < markers.Count; n++)
            {
                var marker = markers[(slot + n) % markers.Count];
                if (marker == null) continue;
                var x = marker.position.x + centerOffset.x; var z = marker.position.z + centerOffset.z;
                // Validate the entire footprint, not just a center ray hitting any Environment object.
                if (x - radius <= bounds.min.x || x + radius >= bounds.max.x
                    || z - radius <= bounds.min.z || z + radius >= bounds.max.z) continue;
                var origin = new Vector3(x, bounds.max.y + 2, z);
                if (!Physics.Raycast(origin, Vector3.down, out var floor, bounds.size.y + 3, 1 << 6, QueryTriggerInteraction.Ignore)
                    || floor.collider != arenaFloor || floor.normal.y < .7f) continue;
                position = new Vector3(x, floor.point.y + halfHeight + .04f, z) - centerOffset;
                var candidate = position;
                if (actors.Values.Any(a => a != null && a != actor && a.CanAct
                    && Vector3.Distance(candidate, a.transform.position) < Session.Configuration.MinimumSafeSpawnDistanceMetres)) continue;
                var center = position + centerOffset;
                var segment = halfHeight - radius;
                if (Physics.OverlapCapsule(center + Vector3.up * segment, center - Vector3.up * segment, radius,
                    (1 << 6) | (1 << 7), QueryTriggerInteraction.Ignore).Any(c => c.gameObject != actor.gameObject && c != arenaFloor)) continue;
                return true;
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
                actor.GetComponent<CharacterController>().enabled = p.ConnectionState != SessionConnectionState.Expired && p.LifeState == ParticipantLifeState.Alive;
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
            Session.ExpireRetainedParticipant(participant, ServerNow); connections.Remove(p.ConnectionId);
            actors.Remove(p.ConnectionId); publishedLives.Remove(p.ConnectionId); nextSpawnAttempt.Remove(p.ConnectionId); Publish();
        }
        public void PublishNow() => Publish();
        private void Close()
        {
            combatFlights?.Clear();
            if (Session != null) { Session.Eliminated -= Eliminated; Session.Teardown(ServerNow); }
            Session = null; connections.Clear(); actors.Clear(); publishedLives.Clear(); nextSpawnAttempt.Clear();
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
