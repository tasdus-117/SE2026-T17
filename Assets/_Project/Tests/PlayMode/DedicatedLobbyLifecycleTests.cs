#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    public sealed class DedicatedLobbyLifecycleTests : LobbyTestFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private ServerReconnectController reconnect;
        private readonly Dictionary<int, SessionCredentialAssignedMessage> credentials = new Dictionary<int, SessionCredentialAssignedMessage>();
        private readonly HashSet<int> closed = new HashSet<int>();
        private readonly Dictionary<int, MatchBaselineSnapshot> baselines = new Dictionary<int, MatchBaselineSnapshot>();
        private void Observe(int id, ushort kind, NetworkReader reader)
        {
            if (kind == NetworkMessages.GetId<SessionCredentialMessage>()) credentials[id] = reader.Read<SessionCredentialMessage>().Value;
            if (kind == NetworkMessages.GetId<HostedRoomClosedMessage>()) closed.Add(id);
            if (kind == NetworkMessages.GetId<ReconnectBaselineMessage>()) baselines[id] = reader.Read<ReconnectBaselineMessage>().Value;
        }
        [UnityTearDown]
        public IEnumerator Detach()
        {
            if (transport != null) transport.MessageToVirtual -= Observe;
            credentials.Clear(); baselines.Clear(); closed.Clear(); yield break;
        }
        private IEnumerator Boot(double grace = 15)
        {
            transport.MessageToVirtual += Observe;
            manager.StartDedicatedServer(DedicatedServerOptions.Read(new[] { "--dedicated-server" }));
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && !NetworkServer.isLoadingScene);
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>(); reconnect = manager.GetComponent<ServerReconnectController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: .1, matchDurationSeconds: 60, spawnProtectionSeconds: .01, reconnectGraceSeconds: grace,
                postMatchDurationSeconds: 60, enableRangedWeapons: true),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Assert.That(NetworkClient.active, Is.False);
        }
        private IEnumerator Claim(int id, string key)
        {
            transport.ConnectResumeVirtual(id);
            yield return Until(() => NetworkServer.connections.ContainsKey(id));
            transport.SendFromVirtual(id, new DedicatedRoomAdmissionRequest { ProtocolVersion = LobbyAdmissionRequest.CurrentVersion,
                Claim = new RoomOwnerClaim {
                Version = RoomOwnerClaim.ContractVersion, RoomInstanceId = manager.RoomInstanceId,
                RequestId = Guid.NewGuid().ToString("N"), RoomOwnerKey = key } });
            yield return Until(() => credentials.ContainsKey(id) || transport.RejectionTo(id) != null);
        }
        private IEnumerator Play(params int[] ids)
        {
            foreach (var id in ids) ReadyRemote(id, true);
            yield return Until(() => server.Room.CanStart);
            transport.SendFromVirtual(server.Room.LeaderConnectionId.Value, new LobbyStartRequest());
            yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && !NetworkServer.isLoadingScene);
            foreach (var id in ids) { transport.SendFromVirtual(id, new ReadyMessage()); transport.SendFromVirtual(id, new AddPlayerMessage()); }
            yield return Until(() => lifecycle.Session?.Phase == MatchLifecyclePhase.InProgress);
            Assert.That(lifecycle.Session.Participants.Count(p => p.IsSpawned), Is.EqualTo(ids.Length));
        }
        private IEnumerator Leave(int id)
        {
            transport.SendFromVirtual(id, new VoluntaryLeaveMessage());
            yield return Until(() => reconnect.Tracker.Find(credentials[id].PlayerSessionId)?.State == SessionConnectionState.Expired);
            transport.DisconnectVirtual(id);
            yield return Until(() => !server.Room.Members.Any(m => m.ConnectionId == id));
        }
        private IEnumerator VoluntaryLeaveWithoutDisconnect(int id)
        {
            transport.SendFromVirtual(id, new VoluntaryLeaveMessage());
            yield return Until(() => reconnect.Tracker.Find(credentials[id].PlayerSessionId)?.State == SessionConnectionState.Expired);
            yield return Until(() => !server.Room.Members.Any(m => m.ConnectionId == id));
        }

        [UnityTest]
        public IEnumerator DedicatedLastPlayerVictory_FourPlayersContinueUntilOneRemains()
        {
            yield return Boot(); Connect(20); Connect(10); Connect(30); Connect(40);
            yield return Until(() => server.Room.Count == 4 && credentials.ContainsKey(40));
            yield return Play(20, 10, 30, 40);
            var session = lifecycle.Session;
            yield return VoluntaryLeaveWithoutDisconnect(20);
            Assert.That(session.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            yield return VoluntaryLeaveWithoutDisconnect(30);
            Assert.That(session.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            var survivor = NetworkServer.connections[10].identity.GetComponent<NetworkHealth>();
            yield return VoluntaryLeaveWithoutDisconnect(40);
            yield return Until(() => session.Phase == MatchLifecyclePhase.Ended);
            Assert.That(session.WinnerParticipantId, Is.EqualTo(survivor.ParticipantId));
            Assert.That(survivor.Result, Is.EqualTo(PlayerMatchResult.Victory));
            Assert.That(reconnect.Tracker.ReservedCount, Is.EqualTo(1));
            transport.SendFromVirtual(10, new LobbyReturnRequest());
            yield return Until(() => lifecycle.Session == null && server.Room.Phase == LobbyPhase.Waiting && !NetworkServer.isLoadingScene);
            yield return Leave(10);
            yield return Until(() => server.Room.Count == 0 && server.CanResetDedicatedRoom);
            Assert.That(NetworkServer.active, Is.True);
        }

        [UnityTest]
        public IEnumerator DedicatedLastPlayerVictory_SameTickDualDepartureAbortsWithoutWinner()
        {
            yield return Boot(); Connect(20); Connect(10);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(10));
            yield return Play(20, 10);
            var session = lifecycle.Session;
            transport.SendFromVirtual(20, new VoluntaryLeaveMessage());
            transport.SendFromVirtual(10, new VoluntaryLeaveMessage());
            yield return Until(() => session.Phase == MatchLifecyclePhase.Ended);
            Assert.That(session.Match.State, Is.EqualTo(OnlineMatchState.Aborted));
            Assert.That(session.WinnerParticipantId, Is.Empty);
        }

        [UnityTest]
        public IEnumerator DedicatedLastPlayerVictory_GraceExpiryPublishesRemainingWinner()
        {
            yield return Boot(grace: 2); Connect(20); Connect(10);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(20));
            yield return Play(20, 10);
            var session = lifecycle.Session;
            var survivor = NetworkServer.connections[10].identity.GetComponent<NetworkHealth>();
            transport.DisconnectVirtual(20);
            yield return Until(() => server.Room.Members.Any(m => m.IsDisconnectedGrace));
            Assert.That(session.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            yield return Until(() => session.Phase == MatchLifecyclePhase.Ended);
            Assert.That(session.WinnerParticipantId, Is.EqualTo(survivor.ParticipantId));
            Assert.That(survivor.Result, Is.EqualTo(PlayerMatchResult.Victory));
            Assert.That(NetworkServer.active, Is.True);
            Assert.That(lifecycle.ReplicatedState.WinnerParticipantId, Is.EqualTo(survivor.ParticipantId));
        }

        [UnityTest]
        public IEnumerator OwnerClaim_IsPrivateSingleUse_AndWrongProofCannotTakeSlot()
        {
            yield return Boot();
            var key = RoomOwnerKeyValidator.Generate(); server.ConfigureOwnerKey(RoomOwnerKeyValidator.ComputeVerifier(key));
            Assert.That(manager.GetDiscoveredPublicRooms().Any(r => r.RoomCode == manager.CurrentRoomCode), Is.False);
            yield return Claim(30, RoomOwnerKeyValidator.Generate());
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(NetworkServer.active, Is.True);
            yield return Claim(20, key);
            Assert.That(server.Room.LeaderConnectionId, Is.EqualTo(20));
            Assert.That(server.OwnerClaimPending, Is.False);
            yield return Until(() => manager.GetDiscoveredPublicRooms().Any(r => r.RoomCode == manager.CurrentRoomCode));
            yield return Claim(40, key);
            Assert.That(server.Room.Count, Is.EqualTo(1));
            Assert.That(server.Room.LeaderConnectionId, Is.EqualTo(20));
        }

        [UnityTest]
        public IEnumerator CreatorLeavesMidMatch_LeaderContinuesReturnsAndLastLeaveResetsRoom()
        {
            yield return Boot();
            var key = RoomOwnerKeyValidator.Generate(); server.ConfigureOwnerKey(RoomOwnerKeyValidator.ComputeVerifier(key));
            yield return Claim(20, key); Connect(10); Connect(30);
            yield return Until(() => server.Room.Count == 3 && credentials.ContainsKey(30));
            // Non-leaders cannot start, even when every slot is ready.
            foreach (var id in new[] { 20, 10, 30 }) ReadyRemote(id, true);
            yield return Until(() => server.Room.CanStart);
            transport.SendFromVirtual(30, new LobbyStartRequest()); transport.Pump();
            Assert.That(server.Room.Phase, Is.EqualTo(LobbyPhase.Waiting));
            yield return Play(20, 10, 30);
            var session = lifecycle.Session; var clock = session.ClockRemaining(NetworkTime.localTime);
            Assert.That(NetworkServer.connections[20].identity.GetComponent<NetworkHealth>().CurrentHealth, Is.EqualTo(10));
            yield return Leave(20);
            yield return Until(() => transport.SnapshotTo(10).Members.Any(m => m.ConnectionId == 10 && m.IsLeader));
            Assert.That(lifecycle.Session, Is.SameAs(session));
            Assert.That(session.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            Assert.That(server.Room.LeaderConnectionId, Is.EqualTo(10));
            Assert.That(closed.Contains(10) || closed.Contains(30), Is.False);
            yield return Until(() => session.ClockRemaining(NetworkTime.localTime) < clock);
            Assert.That(session.Match.TryFinishEarly(NetworkTime.localTime), Is.True);
            yield return Until(() => session.Phase == MatchLifecyclePhase.Ended);
            transport.SendFromVirtual(30, new LobbyReturnRequest()); transport.Pump();
            Assert.That(lifecycle.Session, Is.SameAs(session));
            transport.SendFromVirtual(10, new LobbyReturnRequest());
            yield return Until(() => lifecycle.Session == null && !NetworkServer.isLoadingScene && server.Room.Phase == LobbyPhase.Waiting);
            Assert.That(server.Room.Members.All(m => !m.IsReady), Is.True);
            var epoch = manager.RoomInstanceId;
            yield return Leave(10); yield return Leave(30);
            yield return Until(() => manager.RoomInstanceId != epoch && !NetworkServer.isLoadingScene);
            Assert.That(NetworkServer.active, Is.True);
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(reconnect.Tracker.ReservedCount, Is.Zero);
            Assert.That(lifecycle.ReplicatedState, Is.Null);
            Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkHealth>() != null || i.GetComponent<NetworkLootItem>() != null), Is.False);
            Connect(50); yield return Until(() => server.Room.LeaderConnectionId == 50);
        }

        [UnityTest]
        public IEnumerator GraceTransfersLeader_AndReconnectAckDoesNotReclaimIt()
        {
            yield return Boot(); Connect(20); Connect(10);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(20));
            yield return Play(20, 10);
            var epoch = manager.RoomInstanceId; var proof = credentials[20];
            transport.DisconnectVirtual(20);
            yield return Until(() => server.Room.LeaderConnectionId == 10 && reconnect.Tracker.Find(proof.PlayerSessionId).State == SessionConnectionState.DisconnectedGrace);
            Assert.That(manager.RoomInstanceId, Is.EqualTo(epoch));
            Assert.That(server.CanResetDedicatedRoom, Is.False);
            transport.ConnectResumeVirtual(40); yield return Until(() => NetworkServer.connections.ContainsKey(40));
            transport.SendFromVirtual(40, new ReconnectAttemptMessage { Value = new ReconnectAttemptRequest { Version = ReconnectProtocol.Version,
                RoomCode = proof.RoomCode, RoomInstanceId = proof.RoomInstanceId, PlayerSessionId = proof.PlayerSessionId, UserId = proof.UserId,
                ReconnectToken = proof.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") } });
            transport.SendFromVirtual(40, new ReadyMessage());
            yield return Until(() => baselines.ContainsKey(40));
            var baseline = baselines[40];
            Assert.That(baseline.Room.Any(m => m.IsHost), Is.False, "v5 IsHost must retain physical host semantics.");
            transport.SendFromVirtual(40, new ReconnectAckMessage { Value = new MatchBaselineAckMessage { PlayerSessionId = baseline.PlayerSessionId,
                BindingGeneration = baseline.BindingGeneration, SnapshotId = baseline.SnapshotId, MatchSessionId = baseline.MatchSessionId, StateRevision = baseline.StateRevision } });
            yield return Until(() => reconnect.Tracker.Find(proof.PlayerSessionId).State == SessionConnectionState.Connected);
            Assert.That(server.Room.LeaderConnectionId, Is.EqualTo(10));
            Assert.That(server.Room.Members.Single(m => m.ConnectionId == 40).IsLeader, Is.False);
        }

        [UnityTest]
        public IEnumerator OnlyGracePeers_PreventIdleUntilExpiry_ThenRoomBecomesReusable()
        {
            yield return Boot(grace: 2); Connect(20); Connect(10);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(20));
            yield return Play(20, 10);
            var epoch = manager.RoomInstanceId;
            transport.DisconnectVirtual(20); transport.DisconnectVirtual(10);
            yield return Until(() => server.Room.Members.All(m => m.IsDisconnectedGrace));
            Assert.That(server.Room.LeaderConnectionId, Is.Null);
            Assert.That(manager.RoomInstanceId, Is.EqualTo(epoch));
            Assert.That(server.CanResetDedicatedRoom, Is.False);
            yield return Until(() => manager.RoomInstanceId != epoch && !NetworkServer.isLoadingScene);
            Assert.That(reconnect.Tracker.ReservedCount, Is.Zero);
            Assert.That(lifecycle.Session, Is.Null);
            Assert.That(server.Room.Phase, Is.EqualTo(LobbyPhase.Waiting));
            Assert.That(NetworkServer.active, Is.True);
        }

        [UnityTest]
        public IEnumerator QueuedShutdown_NotifiesPeersAndDrainsWithoutRotatingRoom()
        {
            yield return Boot(); Connect(20); Connect(10);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(20));
            var epoch = manager.RoomInstanceId;
            manager.RequestDedicatedShutdown(); manager.RequestDedicatedShutdown();
            yield return Until(() => closed.Contains(20) && closed.Contains(10));
            Assert.That(manager.IsDedicatedDraining, Is.True);
            Assert.That(manager.RoomInstanceId, Is.EqualTo(epoch));
            Assert.That(NetworkServer.active, Is.True, "Virtual peers have not acknowledged/left yet.");
            yield return Leave(20); yield return Leave(10);
            yield return Until(() => !NetworkServer.active);
            Assert.That(manager.CurrentRoomCode, Is.Empty);
        }

        [UnityTest]
        public IEnumerator FailedStart_RecoversReadinessAndLobbyWithoutStoppingDedicatedServer()
        {
            yield return Boot(); Connect(20); Connect(10);
            yield return Until(() => server.Room.Count == 2);
            ReadyRemote(20, true); ReadyRemote(10, true);
            yield return Until(() => server.Room.CanStart);
            typeof(ArenaNetworkManager).GetField("arenaScenePath", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(manager, "Missing arena");
            transport.SendFromVirtual(20, new LobbyStartRequest());
            yield return Until(() => !NetworkServer.isLoadingScene && server.Room.Phase == LobbyPhase.Waiting
                && server.Room.Members.All(m => !m.IsReady) && lifecycle.Session == null);
            Assert.That(NetworkServer.active, Is.True);
            Assert.That(server.Room.Count, Is.EqualTo(2));
            Assert.That(server.Room.LeaderConnectionId, Is.EqualTo(20));
        }

        [UnityTest]
        public IEnumerator PendingOwnerLease_BlocksIdleReset_UntilExpiry()
        {
            yield return Boot(); var epoch = manager.RoomInstanceId;
            server.ConfigureOwnerKey(RoomOwnerKeyValidator.ComputeVerifier(RoomOwnerKeyValidator.Generate()), 1);
            Assert.That(server.CanResetDedicatedRoom, Is.False);
            yield return Until(() => manager.RoomInstanceId != epoch);
            Assert.That(server.OwnerClaimPending, Is.False);
            Assert.That(NetworkServer.active, Is.True);
        }
    }
}
#endif
