using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Combat;
using SmallArena.Server.Simulation;
using UnityEngine;

namespace SmallArena.Server.Sessions
{
    [DisallowMultipleComponent]
    public sealed class ServerReconnectController : MonoBehaviour
    {
        private sealed class Key { public long Value; }
        private sealed class Binding
        {
            public RetainedPlayerSession Session;
            public NetworkConnectionToClient Connection, Reservation;
            public NetworkIdentity Actor;
            public bool SnapshotSent, VoluntaryLeave;
            public MatchBaselineSnapshot LastSnapshot;
            public int MemberConnectionId;
            public string ParticipantId => Actor != null ? Actor.GetComponent<NetworkHealth>().ParticipantId : "";
        }
        public const double VoluntaryLeaveConfirmTimeoutSeconds = 2.0;
        private readonly Dictionary<string, Binding> bindings = new Dictionary<string, Binding>();
        private readonly Dictionary<NetworkConnectionToClient, double> pendingVoluntaryDisconnects = new Dictionary<NetworkConnectionToClient, double>();
        private readonly ConditionalWeakTable<NetworkConnectionToClient, Key> keys = new ConditionalWeakTable<NetworkConnectionToClient, Key>();
        private long nextKey;
        private double clock;
        private double Now => clock = Math.Max(clock, NetworkTime.localTime);
        private ArenaNetworkManager manager;
        private ServerLobbyController lobby;
        private ServerMatchLifecycleController lifecycle;
        private RetainedSessionTracker tracker;
        public RetainedSessionTracker Tracker => tracker;
        private long ConnectionKey(NetworkConnectionToClient connection) => keys.GetValue(connection, _ => new Key { Value = ++nextKey }).Value;
        private Binding Find(NetworkConnectionToClient connection) => bindings.Values.FirstOrDefault(b => ReferenceEquals(b.Connection, connection));
        private void OnEnable()
        {
            manager = GetComponent<ArenaNetworkManager>(); lobby = GetComponent<ServerLobbyController>(); lifecycle = GetComponent<ServerMatchLifecycleController>();
            manager.ServerStarted += Open; manager.ServerStopped += Close; manager.ServerDisconnected += TerminalDisconnect;
            manager.ServerPlayerSpawned += Spawned;
            manager.ServerTryRetainConnection = Retain; manager.ServerHasRetainedSlots = () => bindings.Values.Any(b => b.Session.State == SessionConnectionState.DisconnectedGrace || b.Session.State == SessionConnectionState.AwaitingBaselineAck);
            manager.ServerResumeRequested = Resume; manager.ServerBaselineAcknowledged = Acknowledge;
            manager.ServerVoluntaryLeave = Voluntary; manager.ServerVoluntaryLeaveConfirmed = ConfirmVoluntaryLeave;
            manager.ServerPlayerSession = connection => Find(connection)?.Session;
        }
        private void Open() { tracker = new RetainedSessionTracker(lifecycle != null ? lifecycle.ReconnectGraceSeconds : 15); }
        public void Register(NetworkConnectionToClient connection)
        {
            if (tracker == null || Find(connection) != null) return;
            var record = tracker.Register(manager.CurrentRoomCode, manager.RoomInstanceId, ConnectionKey(connection), out var token, lobby.Room.IdentityFor(connection.connectionId)?.UserId);
            var binding = new Binding { Session = record, Connection = connection, Reservation = connection, MemberConnectionId = connection.connectionId };
            bindings.Add(record.PlayerSessionId, binding); lobby.Room.AssignSession(connection.connectionId, record.PlayerSessionId);
            connection.Send(new SessionCredentialMessage { Value = new SessionCredentialAssignedMessage { RoomCode = record.RoomCode,
                RoomInstanceId = record.RoomInstanceId, PlayerSessionId = record.PlayerSessionId, ReconnectToken = token, UserId = record.UserId,
                Port = manager.transport is PortTransport port ? port.Port : (ushort)7777,
                GraceSeconds = lifecycle != null ? lifecycle.ReconnectGraceSeconds : 15 } });
        }
        private void Spawned(NetworkConnectionToClient connection, GameObject actor)
        {
            var binding = Find(connection); if (binding == null) return;
            binding.Actor = actor.GetComponent<NetworkIdentity>();
            actor.GetComponent<NetworkHealth>().PublishBinding(binding.Session.BindingGeneration, true, SessionConnectionState.Connected);
        }
        private bool Retain(NetworkConnectionToClient connection)
        {
            var binding = Find(connection);
            if (!NetworkServer.active || manager.IsDedicatedDraining || !connection.isAuthenticated || connection == NetworkServer.localConnection || binding == null || tracker == null || binding.Session.State == SessionConnectionState.Expired) return false;
            var p = binding.Actor != null ? lifecycle?.Session?.ByParticipant(binding.ParticipantId) : null;
            var eligible = p != null && p.IsSpawned && lifecycle.Session.Phase != MatchLifecyclePhase.WaitingForPlayers
                || binding.Session.State == SessionConnectionState.AwaitingBaselineAck && Now < binding.Session.GraceDeadline;
            if (!tracker.Disconnect(binding.Session, ConnectionKey(connection), Now, eligible, false, lifecycle != null ? lifecycle.ReconnectGraceSeconds : 15)) return false;
            lifecycle?.Retain(connection, binding.Session.GraceDeadline);
            if (binding.Actor != null)
            {
                binding.Actor.GetComponent<ServerPlayerMovement>().ClearRuntimeInput();
                binding.Actor.GetComponent<NetworkHealth>().PublishBinding(p?.BindingGeneration ?? binding.Session.BindingGeneration, false, SessionConnectionState.DisconnectedGrace);
                NetworkServer.RemovePlayerForConnection(connection, RemovePlayerOptions.KeepActive);
            }
            // KeepActive detaches the avatar; this now destroys only other owned objects and
            // removes the dead connection from every observer table. Numeric IDs may be reused.
            NetworkServer.DestroyPlayerForConnection(connection);
            binding.Connection = null; binding.SnapshotSent = false;
            lobby.Room.Retain(binding.MemberConnectionId); lobby.PublishRoomState(); return true;
        }
        private void Resume(NetworkConnectionToClient connection, ReconnectAttemptRequest request)
        {
            if (request.Version != ReconnectProtocol.Version)
            { manager.BeginResumeAdmission(connection); Reject(connection, ReconnectRejectedReason.ProtocolMismatch); return; }
            var existing = Find(connection);
            var duplicate = existing != null && existing.Session.State == SessionConnectionState.AwaitingBaselineAck
                && existing.Session.RequestId == request.RequestId;
            if (tracker == null || !(duplicate || manager.BeginResumeAdmission(connection)) || request.Version != ReconnectProtocol.Version
                || request.ReconnectToken == null || request.ReconnectToken.Length != 43 || request.PlayerSessionId == null || request.PlayerSessionId.Length != 32
                || request.RequestId == null || request.RequestId.Length != 32 || request.RoomInstanceId != manager.RoomInstanceId)
            { Reject(connection, ReconnectRejectedReason.InvalidToken); return; }
            var reason = tracker.BeginResume(request.RoomCode, request.RoomInstanceId, request.PlayerSessionId, request.ReconnectToken,
                request.RequestId, ConnectionKey(connection), Now, out var record, request.UserId);
            if (reason != ReconnectRejectedReason.None) { Reject(connection, reason); return; }
            var binding = bindings[record.PlayerSessionId];
            if (duplicate)
            { if (binding.LastSnapshot != null) connection.Send(new ReconnectBaselineMessage { Value = binding.LastSnapshot }); return; }
            binding.Connection = connection; binding.SnapshotSent = false;
            // Mirror omits SceneMessage for its offline scene. A retained client may still be in Arena.
            if (lifecycle?.Session == null && (string.IsNullOrEmpty(NetworkManager.networkSceneName) || NetworkManager.networkSceneName == manager.offlineScene))
                connection.Send(new SceneMessage { sceneName = "Assets/_Project/Scenes/MainMenu.unity", sceneOperation = SceneOperation.Normal });
        }
        private void Reject(NetworkConnectionToClient connection, ReconnectRejectedReason reason)
        {
            // Unknown ID, wrong room and wrong token share one wire response; never log proof.
            var wire = reason == ReconnectRejectedReason.SessionNotFound || reason == ReconnectRejectedReason.RoomMismatch
                ? ReconnectRejectedReason.InvalidToken : reason;
            connection.Send(new ReconnectRejectedMessage { Reason = wire });
            StartCoroutine(DisconnectAfterFlush(connection));
        }
        private System.Collections.IEnumerator DisconnectAfterFlush(NetworkConnectionToClient connection)
        {
            yield return new WaitForSecondsRealtime(.25f);
            if (NetworkServer.active && NetworkServer.connections.TryGetValue(connection.connectionId, out var current) && ReferenceEquals(current, connection)) connection.Disconnect();
        }
        private void FlushPendingVoluntaryDisconnects(double now)
        {
            if (pendingVoluntaryDisconnects.Count == 0) return;
            foreach (var entry in pendingVoluntaryDisconnects.ToArray())
            {
                var connection = entry.Key;
                var live = NetworkServer.active && NetworkServer.connections.TryGetValue(connection.connectionId, out var current)
                    && ReferenceEquals(current, connection);
                if (!live) { pendingVoluntaryDisconnects.Remove(connection); continue; }
                if (now >= entry.Value)
                {
                    pendingVoluntaryDisconnects.Remove(connection);
                    connection.Disconnect();
                }
            }
        }
        private void Update()
        {
            if (!NetworkServer.active || tracker == null) return;
            var now = Now;
            FlushPendingVoluntaryDisconnects(now);
            if (manager.IsDedicatedDraining)
            {
                // Clean up voluntarily departed peers even while draining so shutdown can complete cleanly.
                foreach (var binding in bindings.Values.ToArray())
                    if (binding.Session.State == SessionConnectionState.Expired) Expire(binding);
                return;
            }
            foreach (var record in tracker.Due(now))
            {
                var binding = bindings[record.PlayerSessionId];
                if (record.State == SessionConnectionState.AwaitingBaselineAck && now < record.GraceDeadline && binding.Connection != null)
                    binding.Connection.Disconnect(); // OnServerDisconnect releases the claim without extending grace.
                else Expire(binding);
            }
            foreach (var binding in bindings.Values.ToArray())
            {
                if (binding.Session.State == SessionConnectionState.Expired) { Expire(binding); continue; }
                if (binding.Session.State != SessionConnectionState.AwaitingBaselineAck || binding.Connection == null
                    || !binding.Connection.isReady || NetworkServer.isLoadingScene) continue;
                var context = lifecycle?.Session?.SessionId ?? lobby.SessionId;
                if (binding.SnapshotSent && binding.Session.SnapshotContext == context) continue;
                if (!binding.SnapshotSent && binding.Connection.identity == null && binding.Actor != null)
                {
                    if (lifecycle?.Session != null && !lifecycle.Rebind(binding.Connection, binding.Actor.GetComponent<NetworkHealth>(), binding.Session.BindingGeneration))
                    { Expire(binding); continue; }
                    lobby.BindResumedConnection(binding.Reservation, binding.Connection);
                    manager.TransferSpawnReservation(binding.Reservation, binding.Connection); binding.Reservation = binding.Connection;
                    binding.Actor.GetComponent<NetworkPlayer>().SetConnectionId(binding.Connection.connectionId);
                    binding.Actor.GetComponent<NetworkHealth>().PublishBinding(binding.Session.BindingGeneration, false, SessionConnectionState.AwaitingBaselineAck);
                    if (!NetworkServer.AddPlayerForConnection(binding.Connection, binding.Actor.gameObject)) { Expire(binding); continue; }
                }
                if (!lobby.Room.Rebind(binding.Session.PlayerSessionId, binding.Connection.connectionId)
                    && binding.MemberConnectionId != binding.Connection.connectionId) { Expire(binding); continue; }
                lobby.BindResumedConnection(binding.Reservation, binding.Connection); binding.Reservation = binding.Connection;
                binding.MemberConnectionId = binding.Connection.connectionId;
                lobby.PublishRoomState();
                var snapshot = Snapshot(binding);
                using (var writer = NetworkWriterPool.Get())
                {
                    NetworkMessages.Pack(new ReconnectBaselineMessage { Value = snapshot }, writer);
                    if (writer.Position > Math.Min(8192, manager.transport.GetMaxPacketSize(Channels.Reliable))) { Reject(binding.Connection, ReconnectRejectedReason.BaselineTimeout); continue; }
                }
                if (!tracker.PrepareSnapshot(binding.Session, ConnectionKey(binding.Connection), snapshot.SnapshotId, snapshot.MatchSessionId, snapshot.StateRevision, now)) continue;
                binding.Connection.Send(new ReconnectBaselineMessage { Value = snapshot }); binding.LastSnapshot = snapshot; binding.SnapshotSent = true;
            }
        }
        private MatchBaselineSnapshot Snapshot(Binding binding)
        {
            lifecycle?.PublishNow();
            var session = lifecycle?.Session; var match = lifecycle?.ReplicatedState;
            var arena = NetworkServer.spawned.Values.Select(i => i.GetComponent<ArenaObstacles>()).FirstOrDefault(a => a != null);
            var loot = GetComponent<ServerLootRespawnController>();
            var participants = session == null ? Array.Empty<BaselineParticipant>() : session.Participants.Select(p =>
            {
                var actor = NetworkServer.spawned.Values.FirstOrDefault(i => i.TryGetComponent<NetworkHealth>(out var h) && h.ParticipantId == p.ParticipantId && h.SessionId == session.SessionId);
                var pose = actor != null ? actor.transform.position : Vector3.zero;
                return new BaselineParticipant { PlayerSessionId = p.PlayerSessionId, ParticipantId = p.ParticipantId, DisplayName = lobby.Room.Members.FirstOrDefault(m => m.PlayerSessionId == p.PlayerSessionId).DisplayName ?? "Player " + (p.SlotIndex + 1),
                    Slot = p.SlotIndex, ConnectionId = p.ConnectionId, NetId = actor != null ? actor.netId : 0, X = pose.x, Y = pose.y, Z = pose.z,
                    RotationY = actor != null ? actor.transform.eulerAngles.y : 0, CurrentHp = p.Character.Health, MaxHp = session.Configuration.MaxHealth,
                    FacingX = actor != null ? actor.GetComponent<NetworkCombat>().FacingDirection.x : 0,
                    FacingZ = actor != null ? actor.GetComponent<NetworkCombat>().FacingDirection.z : 1,
                    Weapon = p.Character.Loadout.Mode, WeaponKind = p.Character.Loadout.Kind,
                    PendingAttack = actor != null ? actor.GetComponent<NetworkCombat>().PendingAttack : default,
                    Ammunition = p.Character.Loadout.Ammo, OwnsRangedWeapon = p.Character.Loadout.OwnsRanged, DamageBonus = p.Character.Loadout.DamageBonus,
                    Durability = p.Character.Loadout.Durability,
                    LifeId = p.LifeId, Kills = p.Kills, Deaths = p.Deaths, DamageDealt = p.DamageDealt, Rank = p.Rank, RemainingLives = p.RemainingLives,
                    Damage = actor != null ? actor.GetComponent<NetworkCombat>().CurrentDamage : 1, NextShotAt = p.Character.NextShotAtSeconds,
                    ProtectionUntil = p.Character.ProtectionUntilSeconds, RespawnAt = p.Character.RespawnAtSeconds ?? 0,
                    LifeState = p.LifeState, ConnectionState = p.ConnectionState, IsAlive = p.LifeState == ParticipantLifeState.Alive && p.Character.Health > 0,
                    IsDisconnectedGrace = p.ConnectionState == SessionConnectionState.DisconnectedGrace };
            }).ToArray();
            return new MatchBaselineSnapshot { Version = ReconnectProtocol.Version, RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId,
                MatchSessionId = session?.SessionId ?? lobby.SessionId, PlayerSessionId = binding.Session.PlayerSessionId, ParticipantId = binding.ParticipantId,
                SnapshotId = Guid.NewGuid().ToString("N"), BindingGeneration = binding.Session.BindingGeneration, StateRevision = match != null ? match.StateRevision : 0,
                ServerSampleTime = Now, GraceDeadline = binding.Session.GraceDeadline, ConfigurationRevision = session?.Configuration.Revision ?? GameplayConfiguration.SupportedRevision,
                MatchPhase = session?.Phase ?? MatchLifecyclePhase.WaitingForPlayers, RemainingSeconds = session?.ClockRemaining(Now) ?? 0,
                PhaseDeadline = session?.PhaseDeadline ?? 0, PrepDurationSeconds = session?.Configuration.CountdownDurationSeconds ?? 0, PostMatchDeadline = lifecycle?.PostMatchDeadline ?? 0, WinnerId = session?.WinnerParticipantId ?? "",
                IsLobby = session == null, LocalNetId = binding.Actor != null ? binding.Actor.netId : 0, MatchNetId = match != null ? match.netId : 0,
                ObstaclesNetId = arena != null ? arena.netId : 0, HasObstacleSeed = arena != null && arena.HasObstacleSeed, ObstacleSeed = arena != null ? arena.ObstacleSeed : 0,
                StageIndex = session?.StageIndex ?? 0, StageCount = session?.StageCount ?? MatchStageRules.TotalStages,
                Obstacles = arena != null ? ReconnectSnapshotWorld.Capture(arena.Layout) : Array.Empty<BaselineObstacle>(), ObstacleHash = arena != null ? ReconnectSnapshotWorld.Hash(arena.Layout) : "",
                Participants = participants, LootState = (int)(loot?.State ?? LootLifecycleState.Cancelled), LootCarrierId = loot?.CarrierId ?? "", LootRemaining = loot?.RemainingSeconds ?? 0,
                Loot = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).Where(i => i != null).Select(i => new BaselineLoot
                { NetId = i.netId, X = i.transform.position.x, Y = i.transform.position.y, Z = i.transform.position.z, IsCollected = i.IsCollected, Kind = i.Kind,
                    IsFlying = i.IsFlying, IsBullet = i.IsBullet, IsDroppedWeapon = i.IsDroppedWeapon, ActorNetId = i.FlightActor, Sequence = i.FlightSequence,
                    VelocityX = i.FlightVelocity.x, VelocityY = i.FlightVelocity.y, VelocityZ = i.FlightVelocity.z,
                    Ammunition = i.StoredAmmo, Durability = i.StoredDurability, NextAttackAt = i.StoredDeadline, StartedAt = i.FlightStarted }).ToArray(),
                Room = lobby.Room.Members.Select(m => new BaselineRoomMember { PlayerSessionId = m.PlayerSessionId, ConnectionId = m.ConnectionId,
                    Slot = m.SlotIndex, IsHost = !manager.IsDedicatedServer && m.IsHost, IsReady = m.IsReady, IsDisconnectedGrace = m.IsDisconnectedGrace }).ToArray() };
        }
        private void Acknowledge(NetworkConnectionToClient connection, MatchBaselineAckMessage ack)
        {
            if (manager.IsDedicatedDraining) return;
            var binding = Find(connection);
            if (binding == null || !ReferenceEquals(connection.identity, binding.Actor) && lifecycle?.Session != null
                || ack.PlayerSessionId != binding.Session.PlayerSessionId || ack.MatchSessionId != (lifecycle?.Session?.SessionId ?? lobby.SessionId)) return;
            if (!tracker.Acknowledge(binding.Session, ConnectionKey(connection), ack.BindingGeneration, ack.SnapshotId, ack.MatchSessionId, ack.StateRevision, Now)) return;
            lifecycle?.CommitReconnect(binding.ParticipantId, ack.BindingGeneration);
            if (binding.Actor != null) binding.Actor.GetComponent<NetworkHealth>().PublishBinding(ack.BindingGeneration, true, SessionConnectionState.Connected);
            lobby.Room.CommitBinding(binding.Session.PlayerSessionId); lobby.PublishRoomState();
            connection.Send(new ReconnectCommitMessage { Value = ack });
        }
        private bool Voluntary(NetworkConnectionToClient connection)
        {
            if (connection == null) return false;
            if (pendingVoluntaryDisconnects.ContainsKey(connection)) return true;
            var binding = Find(connection);
            if (binding == null || tracker == null || binding.Session.State == SessionConnectionState.Expired) return false;
            binding.VoluntaryLeave = true;
            tracker.Expire(binding.Session);
            lifecycle?.ExpireReconnect(binding.ParticipantId);
            if (binding.Actor != null) binding.Actor.GetComponent<NetworkHealth>().PublishBinding(binding.Session.BindingGeneration, false, SessionConnectionState.Expired);
            return true;
        }
        private void ConfirmVoluntaryLeave(NetworkConnectionToClient connection)
        {
            if (connection == null || !pendingVoluntaryDisconnects.Remove(connection)) return;
            if (NetworkServer.active && NetworkServer.connections.TryGetValue(connection.connectionId, out var current) && ReferenceEquals(current, connection))
                connection.Disconnect();
        }
        private void TerminalDisconnect(NetworkConnectionToClient connection)
        {
            if (connection != null) pendingVoluntaryDisconnects.Remove(connection);
            var binding = Find(connection); if (binding != null) Expire(binding);
        }
        private void Expire(Binding binding)
        {
            if (binding.Session.State == SessionConnectionState.Expired && binding.Connection == null && binding.Actor == null) return;
            var participant = binding.ParticipantId; var connection = binding.Connection;
            tracker.Expire(binding.Session); lifecycle?.ExpireReconnect(participant);
            if (binding.Actor != null && NetworkServer.active) NetworkServer.Destroy(binding.Actor.gameObject);
            binding.Actor = null; binding.Connection = null; manager.ReleaseRetainedSpawn(binding.Reservation);
            lobby.ForgetConnection(binding.Reservation); lobby.Room.RemoveSession(binding.Session.PlayerSessionId); bindings.Remove(binding.Session.PlayerSessionId); lobby.PublishRoomState();
            if (connection != null && NetworkServer.connections.TryGetValue(connection.connectionId, out var current) && ReferenceEquals(current, connection))
            {
                if (binding.VoluntaryLeave)
                {
                    // Session is invalidated immediately; keep transport open up to a bounded deadline until VoluntaryLeaveConfirm or peer disconnect.
                    connection.isAuthenticated = connection.isReady = false;
                    pendingVoluntaryDisconnects[connection] = Now + VoluntaryLeaveConfirmTimeoutSeconds;
                }
                else connection.Disconnect();
            }
        }
        private void Close()
        {
            foreach (var binding in bindings.Values)
                if (binding.Actor != null && binding.Actor.connectionToClient == null && NetworkServer.active)
                    NetworkServer.Destroy(binding.Actor.gameObject);
            tracker?.Clear(); bindings.Clear();
            if (!NetworkServer.active) pendingVoluntaryDisconnects.Clear();
        }
        public void ResetForIdle()
        {
            if (tracker?.ReservedCount > 0) throw new InvalidOperationException("Cannot reset retained or connected sessions.");
            Close(); Open();
        }
        private void OnDisable()
        {
            if (manager != null)
            {
                manager.ServerStarted -= Open; manager.ServerStopped -= Close; manager.ServerDisconnected -= TerminalDisconnect; manager.ServerPlayerSpawned -= Spawned;
                manager.ServerTryRetainConnection = null; manager.ServerHasRetainedSlots = null; manager.ServerResumeRequested = null;
                manager.ServerBaselineAcknowledged = null; manager.ServerVoluntaryLeave = null; manager.ServerVoluntaryLeaveConfirmed = null; manager.ServerPlayerSession = null;
            }
            pendingVoluntaryDisconnects.Clear();
            Close();
        }
    }
}
