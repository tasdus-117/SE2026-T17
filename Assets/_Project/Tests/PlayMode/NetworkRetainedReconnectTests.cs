#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using Mirror.RemoteCalls;
using SmallArena.Server.Combat;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using SmallArena.Server.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using SmallArena.Input;
using SmallArena.Client.UI;

namespace SmallArena.Tests.PlayMode
{
    public struct ReconnectFixtureFence : NetworkMessage { public int Value; }
    public sealed class NetworkRetainedReconnectTests : LobbyTestFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private ServerReconnectController reconnect;
        private readonly Dictionary<int, SessionCredentialAssignedMessage> credentials = new Dictionary<int, SessionCredentialAssignedMessage>();
        private readonly Dictionary<int, MatchBaselineSnapshot> baselines = new Dictionary<int, MatchBaselineSnapshot>();
        private readonly Dictionary<int, ReconnectRejectedReason> rejected = new Dictionary<int, ReconnectRejectedReason>();
        private void Observe(int connection, ushort type, NetworkReader reader)
        {
            if (type == NetworkMessages.GetId<SessionCredentialMessage>()) credentials[connection] = reader.Read<SessionCredentialMessage>().Value;
            if (type == NetworkMessages.GetId<ReconnectBaselineMessage>()) baselines[connection] = reader.Read<ReconnectBaselineMessage>().Value;
            if (type == NetworkMessages.GetId<ReconnectRejectedMessage>()) rejected[connection] = reader.Read<ReconnectRejectedMessage>().Reason;
        }
        [UnityTearDown] public IEnumerator DetachObserver()
        { if (transport != null) transport.MessageToVirtual -= Observe; yield break; }
        private IEnumerator Live(double grace = 15, double duration = 60, int members = 2, int stages = 1, double postMatch = .2)
        {
            credentials.Clear(); baselines.Clear(); rejected.Clear();
            transport.MessageToVirtual += Observe;
            yield return Host(); lifecycle = manager.GetComponent<ServerMatchLifecycleController>(); reconnect = manager.GetComponent<ServerReconnectController>();
            Assert.That(reconnect, Is.Not.Null);
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: .1, matchDurationSeconds: duration, respawnDelaySeconds: .2, spawnProtectionSeconds: .01,
                reconnectGraceSeconds: grace, postMatchDurationSeconds: postMatch, enableRangedWeapons: false, stageCount: stages),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            for (var id = 2; id <= members; id++) Connect(id);
            yield return Until(() => server.Room.Count == members && credentials.ContainsKey(members));
            for (var id = 2; id <= members; id++) ReadyRemote(id, true);
            view.ReadyButton.onClick.Invoke(); yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart(); yield return Until(() => NetworkClient.localPlayer != null);
            for (var id = 2; id <= members; id++) { transport.SendFromVirtual(id, new ReadyMessage()); transport.SendFromVirtual(id, new AddPlayerMessage()); }
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            yield return Until(() => NetworkServer.spawned.Values.Where(i => i.GetComponent<NetworkHealth>() != null).All(i => i.GetComponent<NetworkHealth>().CanBeDamaged));
        }
        private IEnumerator Resume(int oldId = 2, int newId = 5, bool wrongToken = false, bool deny = false, int protocolVersion = ReconnectProtocol.Version)
        {
            var proof = credentials[oldId]; transport.ConnectResumeVirtual(newId);
            yield return Until(() => NetworkServer.connections.ContainsKey(newId));
            transport.SendFromVirtual(newId, new ReconnectAttemptMessage { Value = new ReconnectAttemptRequest {
                Version = protocolVersion, RoomCode = proof.RoomCode, RoomInstanceId = proof.RoomInstanceId,
                PlayerSessionId = proof.PlayerSessionId, UserId = proof.UserId, ReconnectToken = wrongToken ? ReconnectTokenGenerator.Generate() : proof.ReconnectToken,
                RequestId = Guid.NewGuid().ToString("N") } });
            transport.SendFromVirtual(newId, new ReadyMessage());
            yield return Until(() => wrongToken || deny || protocolVersion != ReconnectProtocol.Version ? rejected.ContainsKey(newId) : baselines.ContainsKey(newId));
        }
        private string State(NetworkHealth health) => $"pose={health.transform.position} life={health.LifeId} hp={health.CurrentHealth} state={health.LifeState}/{health.ConnectionState} phase={health.MatchPhase} bound={health.IsBindingReady} floor={lifecycle.ArenaFloor} CC={health.GetComponent<CharacterController>().enabled} runtime={lifecycle.Session?.ByParticipant(health.ParticipantId)?.ConnectionState}";
        private void Ack(int connection, MatchBaselineSnapshot snapshot)
            => transport.SendFromVirtual(connection, new ReconnectAckMessage { Value = new MatchBaselineAckMessage {
                PlayerSessionId = snapshot.PlayerSessionId, BindingGeneration = snapshot.BindingGeneration, SnapshotId = snapshot.SnapshotId,
                StateRevision = snapshot.StateRevision, MatchSessionId = snapshot.MatchSessionId } });

        [UnityTest] public IEnumerator NativeClientAutomaticallyRebindsAppliesBaselineAndRequiresInputRelease() => NativeClientFlow(false);
        [UnityTest] public IEnumerator NativeClientResumesIntoNewLobbyEpochAfterRoundReturn() => NativeClientFlow(true);
        private IEnumerator NativeClientFlow(bool returnToLobby)
        {
            credentials.Clear(); baselines.Clear(); rejected.Clear(); transport.MessageToVirtual += Observe;
            manager.onlineScene = ""; manager.autoCreatePlayer = false;
            UnityEngine.Object.DontDestroyOnLoad(manager.gameObject);
            manager.StartServer(); Connect(2);
            yield return Until(() => credentials.ContainsKey(2));
            // Mirror supports only one native client per process. The virtual peer is the dedicated-room host.
            // Assign its role in the fixture; all admission, resume, ACK and gameplay messages use real serializers.
            server.Room.Remove(2); Assert.That(server.Room.TryJoin(2, true), Is.True);
            server.Room.AssignSession(2, credentials[2].PlayerSessionId);
            manager.StartClient(); yield return Until(() => manager.CurrentRoom.Members?.Length == 2);
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>(); reconnect = manager.GetComponent<ServerReconnectController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: .1, matchDurationSeconds: 60, respawnDelaySeconds: .2, spawnProtectionSeconds: .01, postMatchDurationSeconds: .1, targetKills: returnToLobby ? 1 : 5, enableRangedWeapons: false, stageCount: 1),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            NetworkClient.Send(new LobbyReadyRequest { IsReady = true }); ReadyRemote(2, true); yield return Until(() => server.Room.CanStart);
            transport.SendFromVirtual(2, new LobbyStartRequest());
            yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && !NetworkServer.isLoadingScene);
            // A shared-scene server + native client has ClientOnly manager mode. Complete the independent
            // server scene callback explicitly; two standalone processes receive it from their own scene loop.
            NetworkServer.SpawnObjects();
            foreach (var sceneIdentity in NetworkServer.spawned.Values.Where(i => i.sceneId != 0).ToArray())
            {
                var proxy = new GameObject("Native scene replica"); proxy.SetActive(false);
                proxy.transform.SetPositionAndRotation(sceneIdentity.transform.position, sceneIdentity.transform.rotation);
                proxy.AddComponent<NetworkIdentity>().sceneId = sceneIdentity.sceneId;
                foreach (var behaviour in sceneIdentity.NetworkBehaviours)
                    EditorUtility.CopySerialized(behaviour, proxy.AddComponent(behaviour.GetType()));
                proxy.SetActive(true);
            }
            NetworkClient.PrepareToSpawnSceneObjects();
            manager.OnServerSceneChanged("Arena_MVP");
            if (!NetworkClient.ready) NetworkClient.Ready();
            if (NetworkClient.localPlayer == null) NetworkClient.AddPlayer();
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => NetworkClient.localPlayer != null && NetworkClient.localPlayer.GetComponent<NetworkHealth>().CanAct);
            Assert.That(NetworkClient.activeHost, Is.False);
            var credentialRecord = manager.ServerPlayerSession(NetworkServer.connections[1]);
            var original = NetworkServer.connections[1].identity; var health = original.GetComponent<NetworkHealth>();
            Assert.That(NetworkClient.localPlayer, Is.Not.SameAs(original));
            yield return Until(() => manager.HasReconnectCredentials);
            yield return null; yield return null; // Observe the active lifecycle on the session root.
            var keyboard = InputSystem.AddDevice<Keyboard>(); Press(keyboard.wKey);
            var input = NetworkClient.localPlayer.GetComponent<PlayerInputHandler>();
            yield return Until(() => input.MoveInput != Vector2.zero);
            NetworkClient.Disconnect();
            yield return Until(() => manager.IsReconnecting);
            Assert.That(manager.GetComponent<ReconnectOverlay>().IsVisible, Is.True);
            Assert.That(health.CanAct, Is.False);
            var life = health.LifeId;
            if (returnToLobby)
            {
                // End through authoritative scoring, without a sub-second match-duration race.
                Assert.That(health.TakeDamageFrom(NetworkServer.connections[2].identity.GetComponent<NetworkHealth>(), 10), Is.True);
                yield return Until(() => lifecycle.Session == null && SceneManager.GetActiveScene().name == "MainMenu" && !NetworkServer.isLoadingScene);
                manager.OnServerSceneChanged("MainMenu");
            }
            yield return Until(() => !manager.IsReconnecting || manager.ReconnectFailed);
            Assert.That(manager.ReconnectFailed, Is.False, manager.ReconnectStatus + $" attempts={manager.ReconnectAttempts} serverState={credentialRecord.State} generation={credentialRecord.BindingGeneration} local={NetworkClient.localPlayer} server={NetworkServer.active}");
            if (returnToLobby)
            {
                Assert.That(NetworkServer.connections[1].identity, Is.Null); Assert.That(NetworkClient.localPlayer, Is.Null);
                Assert.That(credentialRecord.State, Is.EqualTo(SessionConnectionState.Connected));
                Assert.That(manager.CurrentRoom.LobbySessionId, Is.EqualTo(server.SessionId));
                Assert.That(server.Room.Count, Is.EqualTo(2)); Assert.That(server.Room.Members.All(m => !m.IsReady), Is.True);
                Assert.That(UnityEngine.Object.FindAnyObjectByType<LobbyRoomView>().RoomVisible, Is.True);
                Release(keyboard.wKey); yield break;
            }
            Assert.That(NetworkServer.connections[1].identity, Is.SameAs(original));
            Assert.That(health.LifeId, Is.EqualTo(life)); Assert.That(health.BindingGeneration, Is.EqualTo(2));
            Assert.That(NetworkClient.localPlayer.GetComponent<NetworkHealth>().BindingGeneration, Is.EqualTo(2));
            Assert.That(manager.GetComponent<ReconnectOverlay>().IsVisible, Is.False);
            input = NetworkClient.localPlayer.GetComponent<PlayerInputHandler>();
            Assert.That(input.MoveInput, Is.EqualTo(Vector2.zero), "A held pre-disconnect key must not restart movement.");
            Assert.That(input.ConsumeJumpPressed() || input.ConsumePunchPressed() || input.ConsumeInteractPressed(), Is.False);
            Release(keyboard.wKey); yield return null; yield return null; Press(keyboard.wKey);
            yield return Until(() => input.MoveInput == Vector2.up);
            Release(keyboard.wKey);
            Assert.That(health.TakeDamage(1), Is.True);
            yield return Until(() => NetworkClient.localPlayer.GetComponent<NetworkHealth>().CurrentHealth == 9);
            yield return Until(() => UnityEngine.Object.FindAnyObjectByType<NetworkHealthHUD>().HealthView.HealthText == "HP: 9/10");
        }
        [UnityTest] public IEnumerator RetainsSameBodyLifeScoreAndCapacityUntilMatchingBaselineAck()
        {
            yield return Live(members: 4);
            var actor = NetworkServer.connections[2].identity; var health = actor.GetComponent<NetworkHealth>();
            Assert.That(health.TakeDamage(1), Is.True); var life = health.LifeId; var participant = lifecycle.Session.ByConnection(2);
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            Assert.That(actor != null && NetworkServer.spawned.ContainsKey(actor.netId), Is.True);
            Assert.That(NetworkServer.spawned.Values.Any(i => i.observers.ContainsKey(2)), Is.False, "Retained bodies must not retain the dead connection in observer tables.");
            Assert.That(server.Room.Count, Is.EqualTo(4)); Assert.That(health.CurrentHealth, Is.EqualTo(9));
            Assert.That(health.CanAct, Is.False); Assert.That(health.CanBeDamaged, Is.True);
            Connect(9); yield return Until(() => transport.RejectionTo(9) != null);
            Assert.That(transport.RejectionTo(9), Does.Contain("full")); Assert.That(server.Room.Count, Is.EqualTo(4));
            yield return Resume(); var snapshot = baselines[5];
            yield return Resume(newId: 6, deny: true);
            Assert.That(rejected[6], Is.EqualTo(ReconnectRejectedReason.Busy));
            Assert.That(NetworkServer.connections[5].identity, Is.SameAs(actor));
            Assert.That(lifecycle.Session.ByConnection(5), Is.SameAs(participant));
            Assert.That(health.LifeId, Is.EqualTo(life)); Assert.That(health.CurrentHealth, Is.EqualTo(9), State(health));
            Assert.That(snapshot.Participants.Single(p => p.PlayerSessionId == snapshot.PlayerSessionId).CurrentHp, Is.EqualTo(9));
            Assert.That(snapshot.Obstacles.Length, Is.GreaterThan(0)); Assert.That(snapshot.ObstacleHash, Is.Not.Empty);
            Assert.That(health.CanAct, Is.False); Assert.That(health.AcceptsBinding(snapshot.BindingGeneration), Is.False);
            var invalid = snapshot.SnapshotId; snapshot.SnapshotId = Guid.NewGuid().ToString("N"); Ack(5, snapshot); snapshot.SnapshotId = invalid;
            yield return null; yield return null; Assert.That(health.CanAct, Is.False);
            Ack(5, snapshot); yield return Until(() => health.CanAct);
            Assert.That(health.BindingGeneration, Is.EqualTo(2)); Assert.That(health.AcceptsBinding(1), Is.False);
            var motor = actor.GetComponent<ServerPlayerMovement>(); Assert.That(motor.AcceptedMove, Is.EqualTo(Vector2.zero));
            Assert.That(lifecycle.Session.ByConnection(2), Is.Null); Assert.That(server.Room.Members.Single(m => m.PlayerSessionId == snapshot.PlayerSessionId).IsDisconnectedGrace, Is.False);
        }
        private void SendMove(int connection, NetworkIdentity actor, uint generation, uint sequence, Vector2 direction)
        {
            ushort hash = 0; var found = false;
            for (var n = 0; n <= ushort.MaxValue; n++)
                if (RemoteProcedureCalls.GetDelegate((ushort)n)?.Method.Name.Contains("CmdSubmitMovement") == true)
                { hash = (ushort)n; found = true; break; }
            Assert.That(found, Is.True);
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(new MovementInput { Sequence = sequence, LifeId = actor.GetComponent<NetworkHealth>().LifeId,
                    MoveX = direction.x, MoveZ = direction.y, BindingGeneration = generation });
                transport.SendFromVirtual(connection, new CommandMessage { netId = actor.netId,
                    componentIndex = actor.GetComponent<NetworkMovement>().ComponentIndex, functionHash = hash, payload = writer.ToArraySegment() });
            }
        }
        [UnityTest] public IEnumerator RealCommandIngressRejectsUnackedAndOldEpochWithoutPoisoningMovement()
        {
            yield return Live(); var oldConnection = NetworkServer.connections[2]; var actor = oldConnection.identity;
            var motor = actor.GetComponent<ServerPlayerMovement>();
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            yield return Resume(); var snapshot = baselines[5]; var observed = 0;
            NetworkServer.RegisterHandler<ReconnectFixtureFence>((_, message) => observed = message.Value);
            SendMove(5, actor, snapshot.BindingGeneration, uint.MaxValue, Vector2.up);
            transport.SendFromVirtual(5, new ReconnectFixtureFence { Value = 1 }); yield return Until(() => observed == 1);
            Assert.That(motor.AcceptedMove, Is.EqualTo(Vector2.zero));
            Ack(5, snapshot); yield return Until(() => actor.GetComponent<NetworkHealth>().CanAct);
            SendMove(5, actor, snapshot.BindingGeneration - 1, 100000, Vector2.up);
            SendMove(5, actor, snapshot.BindingGeneration, 1, Vector2.right);
            transport.SendFromVirtual(5, new ReconnectFixtureFence { Value = 2 }); yield return Until(() => observed == 2);
            Assert.That(motor.AcceptedMove, Is.EqualTo(Vector2.right));
            manager.OnServerDisconnect(oldConnection);
            Assert.That(NetworkServer.connections[5].identity, Is.SameAs(actor)); Assert.That(actor.GetComponent<NetworkHealth>().CanAct, Is.True);
        }
        [UnityTest] public IEnumerator CarrierDisconnectRetainsStageWeaponAndKeepsScheduleAcrossRebind()
        {
            yield return Live(stages: 5);
            typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            NetworkLootItem item = null;
            yield return Until(() => (item = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>())
                .FirstOrDefault(i => i != null && !i.IsCollected && !i.IsFlying && i.Kind == CombatPickupKind.DamageBuff)) != null);
            var actor = NetworkServer.connections[2].identity; var combat = actor.GetComponent<NetworkCombat>();
            actor.GetComponent<NetworkTransformReliable>().ServerTeleport(item.transform.position + Vector3.up * .74f, Quaternion.identity);
            Physics.SyncTransforms(); Assert.That(item.TryCollectServer(actor.GetComponent<NetworkPlayer>()), Is.True);
            Assert.That(combat.CurrentDamage, Is.EqualTo(2));
            var started = lifecycle.Session.Match.StartedAtSeconds;
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            Assert.That(combat.CurrentDamage, Is.EqualTo(2));
            yield return Resume();
            Assert.That(baselines[5].StageIndex, Is.EqualTo(1));
            Assert.That(actor.GetComponent<NetworkHealth>().CanAct, Is.False, "Baseline ACK must fence the rebound body.");
            Ack(5, baselines[5]); yield return Until(() => actor.GetComponent<NetworkHealth>().CanAct);
            Assert.That(lifecycle.Session.Match.StartedAtSeconds, Is.EqualTo(started));
            Assert.That(combat.CurrentDamage, Is.EqualTo(2));
            yield return Until(() => NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkLootItem>()?.Kind == CombatPickupKind.DamageBuff));
        }
        [UnityTest] public IEnumerator RejectedConnectionReusingOldNumericIdCannotFreeRetainedSlot()
        {
            yield return Live(members: 4); var actor = NetworkServer.connections[2].identity;
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            Connect(2); yield return Until(() => transport.RejectionTo(2) != null && !NetworkServer.connections.ContainsKey(2));
            Assert.That(server.Room.Count, Is.EqualTo(4)); Assert.That(reconnect.Tracker.ReservedCount, Is.EqualTo(4));
            yield return Resume(); Ack(5, baselines[5]); yield return Until(() => actor.GetComponent<NetworkHealth>().CanAct);
            Assert.That(server.Room.Count, Is.EqualTo(4));
        }
        [UnityTest] public IEnumerator WrongProofCannotHijackAndGraceExpiryDestroysBodyAndReleasesSlot()
        {
            yield return Live(grace: 1.5);
            var actor = NetworkServer.connections[2].identity; var netId = actor.netId; var participant = lifecycle.Session.ByConnection(2);
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            yield return Resume(newId: 7, protocolVersion: ReconnectProtocol.Version - 1);
            Assert.That(rejected[7], Is.EqualTo(ReconnectRejectedReason.ProtocolMismatch));
            yield return Resume(wrongToken: true);
            Assert.That(rejected[5], Is.EqualTo(ReconnectRejectedReason.InvalidToken)); Assert.That(server.Room.Count, Is.EqualTo(2));
            Assert.That(participant.ConnectionState, Is.EqualTo(SessionConnectionState.DisconnectedGrace));
            yield return Until(() => !NetworkServer.spawned.ContainsKey(netId));
            Assert.That(server.Room.Count, Is.EqualTo(1)); Assert.That(participant.ConnectionState, Is.EqualTo(SessionConnectionState.Expired));
            Assert.That(reconnect.Tracker.ReservedCount, Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator RetainedAvatarCanDieAndRespawnOnlyAfterBaselineCommit()
        {
            yield return Live(); var actor = NetworkServer.connections[2].identity; var health = actor.GetComponent<NetworkHealth>(); var life = health.LifeId;
            var attacker = NetworkServer.localConnection.identity.GetComponent<NetworkHealth>();
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            Assert.That(health.TakeDamageFrom(attacker, 10), Is.True);
            yield return new WaitForSeconds(.3f);
            Assert.That(health.CurrentHealth, Is.Zero); Assert.That(health.LifeId, Is.EqualTo(life));
            Assert.That(lifecycle.Session.ByParticipant(attacker.ParticipantId).Kills, Is.EqualTo(1));
            yield return Resume(); Ack(5, baselines[5]);
            var deadline = Time.realtimeSinceStartupAsDouble + 5;
            while (health.LifeId != life + 1 && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(health.LifeId, Is.EqualTo(life + 1), State(health));
            Assert.That(health.CurrentHealth, Is.EqualTo(10)); Assert.That(actor.GetComponent<NetworkCombat>().CurrentDamage, Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator ServerKickRevokesCredentialWithoutCreatingGraceReservation()
        {
            yield return Live(); var actor = NetworkServer.connections[2].identity; var netId = actor.netId;
            var record = manager.ServerPlayerSession(NetworkServer.connections[2]);
            manager.RejectRoomConnection(NetworkServer.connections[2], "Removed by host.");
            yield return Until(() => !NetworkServer.spawned.ContainsKey(netId));
            Assert.That(record.State, Is.EqualTo(SessionConnectionState.Expired));
            Assert.That(server.Room.Count, Is.EqualTo(1)); Assert.That(reconnect.Tracker.ReservedCount, Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator VoluntaryLeaveBypassesRetention()
        {
            yield return Live(postMatch: 30); var actor = NetworkServer.connections[2].identity; var netId = actor.netId;
            var local = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            var ackCount = 0;
            transport.MessageToVirtual += (connection, id, _) =>
            {
                if (connection == 2 && id == NetworkMessages.GetId<VoluntaryLeaveAck>())
                {
                    ackCount++;
                    if (ackCount == 1) transport.SendFromVirtual(2, new VoluntaryLeaveConfirm());
                }
            };
            transport.SendFromVirtual(2, new VoluntaryLeaveMessage());
            transport.SendFromVirtual(2, new VoluntaryLeaveMessage());
            yield return Until(() => ackCount >= 1 && !NetworkServer.connections.ContainsKey(2)
                && !NetworkServer.spawned.ContainsKey(netId) && local.Result == PlayerMatchResult.Victory);
            Assert.That(reconnect.Tracker.Find(credentials[2].PlayerSessionId).State, Is.EqualTo(SessionConnectionState.Expired));
            Assert.That(server.Room.Count, Is.EqualTo(1)); Assert.That(reconnect.Tracker.ReservedCount, Is.EqualTo(1));
            Assert.That(lifecycle.Session.WinnerParticipantId, Is.EqualTo(local.ParticipantId));
            var result = UnityEngine.Object.FindAnyObjectByType<MatchResultHudView>();
            yield return Until(() => result != null && result.IsVisible);
            Assert.That(result.HeaderText, Is.EqualTo("VICTORY"));
        }
        [UnityTest] public IEnumerator GraceSpansNormalRoundEndAndReconnectReceivesCurrentLobbyEpoch()
        {
            yield return Live(duration: 1);
            transport.DisconnectVirtual(2); yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            yield return Until(() => lifecycle.Session == null && server.Room.Phase == LobbyPhase.Waiting && !NetworkServer.isLoadingScene);
            Assert.That(server.Room.Count, Is.EqualTo(2)); Assert.That(server.Room.Members.All(m => !m.IsReady), Is.True);
            yield return Resume(); var snapshot = baselines[5]; Assert.That(snapshot.IsLobby, Is.True);
            Assert.That(snapshot.MatchSessionId, Is.EqualTo(server.SessionId)); Assert.That(snapshot.Participants, Is.Empty);
            Ack(5, snapshot); yield return Until(() => reconnect.Tracker.Find(snapshot.PlayerSessionId).State == SessionConnectionState.Connected);
            Assert.That(server.Room.Count, Is.EqualTo(2)); Assert.That(server.Room.Members.All(m => !m.IsReady), Is.True);
        }
    }
}
#endif
