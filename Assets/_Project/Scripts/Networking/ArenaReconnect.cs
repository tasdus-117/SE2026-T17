using System;
using System.Collections;
using System.Linq;
using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmallArena.Networking
{
    public sealed partial class ArenaNetworkManager
    {
        public Func<NetworkConnectionToClient, bool> ServerTryRetainConnection;
        public Func<bool> ServerHasRetainedSlots;
        public Action<NetworkConnectionToClient, ReconnectAttemptRequest> ServerResumeRequested;
        public Action<NetworkConnectionToClient, MatchBaselineAckMessage> ServerBaselineAcknowledged;
        public Func<NetworkConnectionToClient, bool> ServerVoluntaryLeave;
        public Action<NetworkConnectionToClient> ServerVoluntaryLeaveConfirmed;
        public event Action<NetworkConnectionToClient> ServerConnectionRetained;
        public event Action ClientReconnectChanged;
        public bool IsReconnecting { get; private set; }
        public bool ReconnectFailed { get; private set; }
        public string ReconnectStatus { get; private set; } = "";
        public int ReconnectAttempts { get; private set; }
        public double ReconnectRemaining => Math.Max(0, clientReconnectDeadline - Time.realtimeSinceStartupAsDouble);
        public bool HasReconnectCredentials => !string.IsNullOrEmpty(clientCredential.ReconnectToken);
        public bool ClientBaselineReady => !IsReconnecting && !ReconnectFailed;
        private SessionCredentialAssignedMessage clientCredential;
        private bool clientWasBound, voluntaryExit, leavingAcknowledged, commitReceived;
        private double clientReconnectDeadline, nextReconnectAttempt, attemptDeadline;
        private string reconnectRequestId;
        private MatchBaselineSnapshot clientBaseline;
        private string reconnectOfflineScene;
        private Coroutine baselineRoutine;
        private readonly System.Collections.Generic.HashSet<NetworkConnectionToClient> closingPeers = new System.Collections.Generic.HashSet<NetworkConnectionToClient>();

        private void RegisterReconnectServerMessages()
        {
            NetworkServer.RegisterHandler<ReconnectAttemptMessage>((conn, message) =>
            {
                if (IsDedicatedDraining)
                { conn.Send(new ReconnectRejectedMessage { Reason = ReconnectRejectedReason.MatchEnded }); conn.Disconnect(); return; }
                ServerResumeRequested?.Invoke(conn, message.Value);
            });
            NetworkServer.RegisterHandler<ReconnectAckMessage>((conn, message) => ServerBaselineAcknowledged?.Invoke(conn, message.Value));
            NetworkServer.RegisterHandler<VoluntaryLeaveMessage>((conn, _) =>
            {
                closingPeers.Remove(conn);
                if (ServerVoluntaryLeave != null && ServerVoluntaryLeave(conn))
                    conn.Send(new VoluntaryLeaveAck());
            }, false);
            NetworkServer.RegisterHandler<VoluntaryLeaveConfirm>((conn, _) => ServerVoluntaryLeaveConfirmed?.Invoke(conn), false);
        }
        private void RegisterReconnectClientMessages()
        {
            NetworkClient.RegisterHandler<SessionCredentialMessage>(message =>
            {
                var value = message.Value;
                if (value.ReconnectToken == null || value.ReconnectToken.Length != 43 || !Guid.TryParseExact(value.PlayerSessionId, "N", out _)) return;
                value.Host = networkAddress; clientCredential = value;
            });
            NetworkClient.RegisterHandler<ReconnectBaselineMessage>(message => ReceiveBaseline(message.Value));
            NetworkClient.RegisterHandler<ReconnectCommitMessage>(message =>
            {
                var ack = message.Value;
                if (clientBaseline == null || ack.PlayerSessionId != clientCredential.PlayerSessionId || ack.SnapshotId != clientBaseline.SnapshotId
                    || ack.BindingGeneration != clientBaseline.BindingGeneration || ack.MatchSessionId != clientBaseline.MatchSessionId || ack.StateRevision != clientBaseline.StateRevision) return;
                commitReceived = true;
            });
            NetworkClient.RegisterHandler<ReconnectRejectedMessage>(message => FailReconnect(message.Reason switch
            {
                ReconnectRejectedReason.GraceExpired => "Reconnect window expired.",
                ReconnectRejectedReason.Busy => "Another connection is restoring this session.",
                ReconnectRejectedReason.ProtocolMismatch => "Player versions are incompatible.",
                ReconnectRejectedReason.BaselineTimeout => "Session synchronization timed out.",
                _ => "Unable to resume this session."
            }), false);
            NetworkClient.RegisterHandler<VoluntaryLeaveAck>(_ =>
            {
                leavingAcknowledged = true;
                if (NetworkClient.isConnected && !NetworkClient.activeHost)
                    NetworkClient.Send(new VoluntaryLeaveConfirm());
            });
            NetworkClient.RegisterHandler<HostedRoomClosedMessage>(message =>
            {
                var showNotice = RoomDisconnectPolicy.ShowConnectionLost(lobbyAdmitted, clientMatchPhase,
                    postMatchClosure: message.MatchEnded);
                PrepareVoluntaryExit();
                if (showNotice) MatchSessionNavigation.RecordNotice("Host closed the room.");
                else MatchSessionNavigation.ClearNotice();
                MatchSessionNavigation.ReturnToRoomBrowser();
            });
        }
        public bool BeginResumeAdmission(NetworkConnectionToClient connection)
            => connection != null && connection.isAuthenticated && !rejectedConnections.Contains(connection) && pendingRoomAdmissions.Remove(connection);
        public void TransferSpawnReservation(NetworkConnectionToClient oldConnection, NetworkConnectionToClient newConnection)
        {
            if (reservedSpawns.TryGetValue(oldConnection, out var spawn))
            { reservedSpawns.Remove(oldConnection); reservedSpawns[newConnection] = spawn; }
        }
        public void ReleaseRetainedSpawn(NetworkConnectionToClient connection)
        {
            if (connection != null && reservedSpawns.TryGetValue(connection, out var spawn))
            { reservedSpawns.Remove(connection); if (spawn != null) releasedSpawns.Enqueue(spawn); }
        }
        public void PrepareVoluntaryExit()
        {
            RestoreOfflineScene();
            if (voluntaryExit) return;
            var notifyServer = roomEnabled && HasReconnectCredentials;
            leavingAcknowledged = !notifyServer;
            voluntaryExit = true; IsReconnecting = ReconnectFailed = false; clientCredential = default;
            if (roomEnabled && NetworkServer.active && mode == NetworkManagerMode.Host)
                foreach (var peer in NetworkServer.connections.Values)
                    if (peer != NetworkServer.localConnection && peer.isAuthenticated)
                    { closingPeers.Add(peer); peer.Send(new HostedRoomClosedMessage { MatchEnded = clientMatchPhase == MatchLifecyclePhase.Ended }); }
            if (notifyServer && NetworkClient.isConnected && !NetworkClient.activeHost) NetworkClient.Send(new VoluntaryLeaveMessage());
            ClientReconnectChanged?.Invoke();
        }
        public IEnumerator WaitForVoluntaryLeave()
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 2.0;
            while (Time.realtimeSinceStartupAsDouble < deadline
                && (closingPeers.Count > 0 && NetworkServer.active || !leavingAcknowledged && NetworkClient.isConnected && !NetworkClient.activeHost)) yield return null;
            closingPeers.Clear();
        }
        public void CancelReconnect()
        { PrepareVoluntaryExit(); MatchSessionNavigation.ReturnToMainMenu(); }
        public void RetryReconnectNow()
        { if (IsReconnecting && !NetworkClient.active) nextReconnectAttempt = 0; }
        private void SuppressOfflineScene()
        { if (reconnectOfflineScene == null) reconnectOfflineScene = offlineScene; offlineScene = ""; }
        private void RestoreOfflineScene()
        { if (reconnectOfflineScene != null) { offlineScene = reconnectOfflineScene; reconnectOfflineScene = null; } }
        private bool HandleUnexpectedClientDisconnect()
        {
            if (voluntaryExit || !string.IsNullOrEmpty(rejectionReason) || NetworkClient.activeHost || !HasReconnectCredentials || !clientWasBound) return false;
            if (!IsReconnecting)
            {
                IsReconnecting = true; ReconnectFailed = false; ReconnectAttempts = 0;
                clientReconnectDeadline = Time.realtimeSinceStartupAsDouble + clientCredential.GraceSeconds;
            }
            commitReceived = false; clientBaseline = null;
            if (baselineRoutine != null) { StopCoroutine(baselineRoutine); baselineRoutine = null; }
            ReconnectStatus = "Connection lost. Reconnecting...";
            nextReconnectAttempt = Time.realtimeSinceStartupAsDouble + Math.Min(4, Math.Pow(2, Math.Min(2, ReconnectAttempts)));
            ClientReconnectChanged?.Invoke(); return true;
        }
        private void UpdateReconnectClient()
        {
            if (!IsReconnecting)
            {
                if (NetworkClient.localPlayer != null)
                {
                    var health = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
                    if (health != null && health.IsLifecycleBound && health.LifeId > 0 && health.MatchPhase != MatchLifecyclePhase.WaitingForPlayers)
                    { clientWasBound = true; clientCredential.GraceSeconds = health.ReconnectGraceSeconds; }
                }
                return;
            }
            var now = Time.realtimeSinceStartupAsDouble;
            if (now >= clientReconnectDeadline) { FailReconnect("Reconnect window expired."); return; }
            if (commitReceived && clientBaseline != null && BaselineWorldReady(clientBaseline, true))
            {
                IsReconnecting = false; ReconnectFailed = false; clientWasBound = !clientBaseline.IsLobby; RestoreOfflineScene();
                ReconnectStatus = "Session restored."; clientBaseline = null;
                ClientReconnectChanged?.Invoke(); return;
            }
            if (NetworkClient.active)
            {
                if (now >= attemptDeadline)
                {
                    SuppressOfflineScene(); base.StopClient();
                    nextReconnectAttempt = now + Math.Min(4, Math.Pow(2, Math.Min(2, ReconnectAttempts)));
                }
                return;
            }
            if (now < nextReconnectAttempt) return;
            ReconnectAttempts++; attemptDeadline = Math.Min(clientReconnectDeadline, now + 5);
            reconnectRequestId = Guid.NewGuid().ToString("N");
            networkAddress = clientCredential.Host;
            if (transport is PortTransport port) port.Port = clientCredential.Port;
            autoCreatePlayer = false; ReconnectStatus = $"Reconnecting... Attempt #{ReconnectAttempts}";
            ClientReconnectChanged?.Invoke(); StartClient();
        }
        private void FailReconnect(string status)
        {
            var stage = ReconnectStatus;
            IsReconnecting = false; ReconnectFailed = true; clientCredential = default; clientBaseline = null;
            if (baselineRoutine != null) { StopCoroutine(baselineRoutine); baselineRoutine = null; }
            ReconnectStatus = status + (string.IsNullOrEmpty(stage) ? "" : " Last step: " + stage);
            SuppressOfflineScene();
            if (NetworkClient.active) base.StopClient();
            ClientReconnectChanged?.Invoke();
        }
        private void ReceiveBaseline(MatchBaselineSnapshot snapshot)
        {
            if (!IsReconnecting || snapshot == null || snapshot.Version != ReconnectProtocol.Version
                || snapshot.PlayerSessionId != clientCredential.PlayerSessionId || snapshot.RoomInstanceId != clientCredential.RoomInstanceId
                || snapshot.Participants == null || snapshot.Participants.Length > 4 || snapshot.Obstacles == null || snapshot.Obstacles.Length > 128
                || snapshot.Loot == null || snapshot.Loot.Length > Ballistics.MaximumRoundObjects + 8 || snapshot.Room == null || snapshot.Room.Length > 4) return;
            clientBaseline = snapshot; commitReceived = false; ReconnectStatus = "Synchronizing world state...";
            if (baselineRoutine != null) StopCoroutine(baselineRoutine);
            baselineRoutine = StartCoroutine(ApplyBaseline(snapshot));
        }
        private IEnumerator ApplyBaseline(MatchBaselineSnapshot snapshot)
        {
            while (IsReconnecting && clientBaseline == snapshot && Time.realtimeSinceStartupAsDouble < clientReconnectDeadline)
            {
                if (BaselineWorldReady(snapshot, false))
                {
                    NetworkClient.Send(new ReconnectAckMessage { Value = new MatchBaselineAckMessage { PlayerSessionId = snapshot.PlayerSessionId,
                        BindingGeneration = snapshot.BindingGeneration, SnapshotId = snapshot.SnapshotId, StateRevision = snapshot.StateRevision, MatchSessionId = snapshot.MatchSessionId } });
                    baselineRoutine = null; yield break;
                }
                yield return null;
            }
            baselineRoutine = null;
        }
        private bool BaselineWaiting(string part) { ReconnectStatus = "Synchronizing " + part + "..."; return false; }
        private bool BaselineWorldReady(MatchBaselineSnapshot snapshot, bool committed)
        {
            if (!NetworkClient.isConnected || !NetworkClient.ready || NetworkClient.isLoadingScene || loadingSceneAsync != null && !loadingSceneAsync.isDone) return BaselineWaiting("connection");
            if (snapshot.IsLobby) return SceneManager.GetActiveScene().name == "MainMenu"
                && CurrentRoom.RoomInstanceId == snapshot.RoomInstanceId && CurrentRoom.LobbySessionId == snapshot.MatchSessionId;
            if (SceneManager.GetActiveScene().name != "Arena_MVP" || NetworkClient.localPlayer == null || NetworkClient.localPlayer.netId != snapshot.LocalNetId) return BaselineWaiting("local player");
            var health = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            if (health == null || health.BindingGeneration != snapshot.BindingGeneration || health.SessionId != snapshot.MatchSessionId
                || committed && !health.IsBindingReady) return BaselineWaiting("player state");
            if (!NetworkClient.spawned.TryGetValue(snapshot.MatchNetId, out var matchIdentity)
                || matchIdentity.GetComponent<NetworkMatchController>() == null
                || matchIdentity.GetComponent<NetworkMatchController>().StateRevision < snapshot.StateRevision) return BaselineWaiting("match state");
            if (snapshot.ObstaclesNetId != 0)
            {
                if (!NetworkClient.spawned.TryGetValue(snapshot.ObstaclesNetId, out var arenaIdentity)) return BaselineWaiting("arena objects");
                var arena = arenaIdentity.GetComponent<ArenaObstacles>();
                if (arena == null || ReconnectSnapshotWorld.Hash(arena.Layout) != snapshot.ObstacleHash) return BaselineWaiting("arena layout");
            }
            var match = matchIdentity.GetComponent<NetworkMatchController>();
            if (match == null || match.SessionId != snapshot.MatchSessionId || match.Scores.Count < snapshot.Participants.Length) return BaselineWaiting("scoreboard");
            if (match.StateRevision == snapshot.StateRevision && (match.StageIndex != snapshot.StageIndex
                || match.PrepDurationSeconds != snapshot.PrepDurationSeconds)) return BaselineWaiting("stage state");
            foreach (var participant in snapshot.Participants)
            {
                var rowFound = false;
                foreach (var row in match.Scores)
                    if (row.ParticipantId == participant.ParticipantId && row.LifeId >= participant.LifeId) { rowFound = true; break; }
                if (!rowFound) return BaselineWaiting("participant state");
                if (participant.NetId != 0 && NetworkClient.spawned.TryGetValue(participant.NetId, out var actor))
                {
                    var replica = actor.GetComponent<NetworkHealth>();
                    if (replica == null || replica.LifeId < participant.LifeId) return BaselineWaiting("life state");
                    if (replica.LifeId == participant.LifeId && replica.ProtectionUntil < participant.ProtectionUntil)
                        return BaselineWaiting("spawn protection");
                    if (match.StateRevision == snapshot.StateRevision && replica.LifeId == participant.LifeId
                        && replica.WeaponKind != participant.WeaponKind) return BaselineWaiting("weapon identity");
                }
            }
            // A newer authoritative revision may already include a pickup/death. Never roll it back to this snapshot.
            if (match.StateRevision == snapshot.StateRevision)
                foreach (var loot in snapshot.Loot) if (!loot.IsCollected && !loot.IsFlying && !NetworkClient.spawned.ContainsKey(loot.NetId)) return BaselineWaiting("loot");
            var source = NetworkClient.localPlayer.GetComponent<NetworkPlayerPresentationAdapter>();
            return source != null && source.Current != null && source.SessionId == snapshot.MatchSessionId || BaselineWaiting("health HUD");
        }
    }
}
