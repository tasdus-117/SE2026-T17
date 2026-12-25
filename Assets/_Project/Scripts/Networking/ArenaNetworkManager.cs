using System;
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmallArena.Networking
{
    /// <summary>Server-owned connection, spawn reservation and teardown lifecycle.</summary>
    public sealed partial class ArenaNetworkManager : NetworkManager
    {
        private readonly Dictionary<NetworkConnectionToClient, Transform> reservedSpawns = new Dictionary<NetworkConnectionToClient, Transform>();
        private readonly Queue<Transform> releasedSpawns = new Queue<Transform>();
        [SerializeField] private bool roomEnabled = false;
        [SerializeField] private string arenaScenePath = "Assets/_Project/Scenes/Arena_MVP.unity";
        private bool clientArenaLoading;
        private SmallArena.Domain.MatchLifecyclePhase clientMatchPhase;
        internal void ObserveClientMatchPhase(SmallArena.Domain.MatchLifecyclePhase phase) => clientMatchPhase = phase;
        private bool interactiveLanHosting = true, explicitLanPort;
        private NetworkImpairmentTransport networkImpairment;
        public SmallArena.Domain.NetworkImpairmentOptions ActiveNetworkImpairment => networkImpairment?.Options ?? SmallArena.Domain.NetworkImpairmentOptions.Disabled;
        public Transport UnderlyingTransport => networkImpairment != null ? networkImpairment.UnderlyingTransport : transport;
        private System.Runtime.CompilerServices.ConditionalWeakTable<NetworkConnectionToClient, object> processedDisconnects = new System.Runtime.CompilerServices.ConditionalWeakTable<NetworkConnectionToClient, object>();
        public event Action ClientArenaLoadStarted;
        public event Action ClientArenaLoadFinished;
        public event Action ClientArenaLoadAborted;
        public bool RoomEnabled => roomEnabled;
        public bool EnableRangedCombat { get; private set; }
        public LobbySnapshot CurrentRoom { get; private set; }
        private readonly HashSet<NetworkConnectionToClient> rejectedConnections = new HashSet<NetworkConnectionToClient>();
        private string rejectionReason;
        public string RejectionReason => rejectionReason;
        public event Action<string> RoomRejected;
        public string ConnectionStatus { get; private set; } = "";
        public event Action RoomChanged;
        public event Action ServerStarted;
        public event Action ServerStopped;
        public event Action DedicatedRoomStartFailed;
        public event Action<NetworkConnectionToClient> ServerConnected;
        public event Action<NetworkConnectionToClient> ServerDisconnected;
        public event Action<string> ServerSceneLoaded;
        public event Action<NetworkConnectionToClient, GameObject> ServerPlayerSpawned;
        public Func<NetworkConnectionToClient, bool> ServerCanBindParticipant;
        public Func<bool> ServerCanSpawnPlayer { get; set; }
        public Func<NetworkConnectionToClient, SmallArena.Domain.RetainedPlayerSession> ServerPlayerSession;

        public override void Awake()
        {
            // A returning menu must adopt the session root instead of replacing its singleton.
            if (roomEnabled && singleton is ArenaNetworkManager existing && existing != null && existing != this
                && (existing.gameObject.scene.name == "DontDestroyOnLoad" || existing.gameObject.scene == gameObject.scene))
            {
                Destroy(gameObject);
                return;
            }
            base.Awake();
        }

        public void HostRoom()
        {
            StartHostedRoom();
        }
        public void JoinRoom(string address)
        {
            if (!roomEnabled || NetworkServer.active || NetworkClient.active) return;
            ConnectRoomClient(string.IsNullOrWhiteSpace(address) ? "localhost" : address.Trim());
        }

        public void JoinDirectRoom(string host, ushort port = 7777)
        {
            if (!roomEnabled || NetworkClient.active) return;
            if (string.IsNullOrWhiteSpace(host) || Uri.CheckHostName(host.Trim()) == UriHostNameType.Unknown || port == 0)
                throw new ArgumentException("Enter a host/IP and a port between 1 and 65535.");
            if (!(transport is PortTransport portTransport)) throw new InvalidOperationException("Port-based transport required.");
            portTransport.Port = port;
            ConnectRoomClient(host.Trim());
        }
        private void ConnectRoomClient(string host)
        {
            if (!CanEnterRoom()) return;
            CancelRoomCodeJoin();
            ConfigureRoom();
            ActiveSessionMode = SmallArena.Domain.RoomSessionMode.Lan;
            expectedJoinEndpoint = null; lobbyAdmitted = false;
            expectedDirectoryRoom = expectedDirectoryCode = null;
            networkAddress = host;
            ConnectionStatus = "Connecting...";
            StartClient();
            RoomChanged?.Invoke();
        }
        private void ConfigureRoom()
        {
            clientOwnerClaim = null; clientAdmissionTicket = null; clientAllocationGeneration = 0;
            lobbyAdmitted = false;
            clientMatchPhase = SmallArena.Domain.MatchLifecyclePhase.WaitingForPlayers;
            voluntaryExit = leavingAcknowledged = clientWasBound = ReconnectFailed = false;
            clientCredential = default;
            dontDestroyOnLoad = true;
            DontDestroyOnLoad(gameObject);
            maxConnections = 4;
            autoCreatePlayer = false;
            onlineScene = "";
            offlineScene = "Assets/_Project/Scenes/MainMenu.unity";
            CurrentRoom = default;
            rejectionReason = null;
            MatchSessionNavigation.ClearNotice();
        }
        public void LeaveRoom()
        {
            PrepareVoluntaryExit();
            ConnectionStatus = "";
            rejectionReason = null;
            var returnScene = offlineScene;
            if (SceneManager.GetActiveScene().name == "MainMenu") offlineScene = "";
            if (NetworkServer.active && NetworkClient.activeHost) StopHost();
            else if (NetworkClient.active) StopClient();
            else if (NetworkServer.active) StopServer();
            offlineScene = returnScene;
        }
        public void LeaveMatch() => MatchSessionNavigation.ReturnToMainMenu();
        internal void ClearRoomClientState()
        {
            CurrentRoom = default;
            ConnectionStatus = "";
            RoomChanged?.Invoke();
        }
        public void RequestReady(bool ready)
        {
            if (roomEnabled && NetworkClient.isConnected) NetworkClient.Send(new LobbyReadyRequest { IsReady = ready });
        }
        public void RequestRoomStart()
        {
            if (roomEnabled && NetworkClient.isConnected) NetworkClient.Send(new LobbyStartRequest());
        }
        public void RequestReturnToLobby()
        { if (roomEnabled && NetworkClient.isConnected) NetworkClient.Send(new LobbyReturnRequest()); }
        public void LoadRoomMenu()
        {
            if (!NetworkServer.active || !roomEnabled || NetworkServer.isLoadingScene) throw new InvalidOperationException("Active room required.");
            autoCreatePlayer = false; onlineScene = "";
            foreach (var connection in NetworkServer.connections.Values.ToArray()) NetworkServer.DestroyPlayerForConnection(connection);
            reservedSpawns.Clear(); releasedSpawns.Clear();
            ServerChangeScene("Assets/_Project/Scenes/MainMenu.unity");
        }
        // Called only by the server session coordinator after its host/readiness checks.
        public void LoadRoomArena()
        {
            if (!NetworkServer.active || !roomEnabled)
                throw new InvalidOperationException("An active lobby server is required.");
            if (NetworkServer.isLoadingScene || loadingSceneAsync != null && !loadingSceneAsync.isDone)
                throw new InvalidOperationException("Another scene transition is still in progress.");
            if (!IsArena(arenaScenePath))
                throw new InvalidOperationException("Arena scene must target Arena_MVP.");
            // Mirror has void/log-and-return failure paths. Preflight before it pauses handlers.
            if (!Application.CanStreamedLevelBeLoaded(arenaScenePath))
                throw new InvalidOperationException("Arena scene is unavailable in build settings.");
            onlineScene = arenaScenePath;
            autoCreatePlayer = true;
            ServerChangeScene(onlineScene);
        }
        public void AbortRoomStart(string reason)
        {
            if (IsDedicatedServer) { DedicatedRoomStartFailed?.Invoke(); return; }
            MatchSessionNavigation.RecordNotice("Unable to start match: " + reason);
            EndClientArenaLoad(false);
            MatchSessionNavigation.ReturnToMainMenu();
        }
        private static bool IsArena(string scene) => scene == "Arena_MVP" || scene != null && scene.EndsWith("/Arena_MVP.unity", StringComparison.Ordinal);
        private void BeginClientArenaLoad(string scene)
        {
            if (!roomEnabled || !IsArena(scene) || clientArenaLoading) return;
            clientArenaLoading = true;
            ClientArenaLoadStarted?.Invoke();
        }
        private void EndClientArenaLoad(bool ready)
        {
            if (!clientArenaLoading) return;
            clientArenaLoading = false;
            if (ready) ClientArenaLoadFinished?.Invoke();
            else ClientArenaLoadAborted?.Invoke();
        }
        public override void OnServerChangeScene(string scene)
        {
            // Host shares the server load. Show before the old scene can be destroyed.
            if (NetworkClient.activeHost) BeginClientArenaLoad(scene);
            base.OnServerChangeScene(scene);
        }
        public override void OnClientChangeScene(string scene, SceneOperation operation, bool customHandling)
        {
            BeginClientArenaLoad(scene);
            base.OnClientChangeScene(scene, operation, customHandling);
        }
        public override void OnStartServer()
        {
            // One transient denial connection allows a full-room reason through Mirror
            // before disconnect. It never joins the roster or becomes authenticated.
            if (roomEnabled)
            {
                // A full-room peer is already unauthenticated; ignore its in-flight admission
                // without preempting the separate rejection/ACK exchange.
                NetworkServer.RegisterHandler<LobbyAdmissionRequest>(ReceiveRoomAdmission, false);
                NetworkServer.RegisterHandler<DedicatedRoomAdmissionRequest>(ReceiveDedicatedAdmission, false);
                NetworkServer.maxConnections = LobbyLimits.Capacity + 1;
                NetworkServer.RegisterHandler<LobbyRejectionAcknowledged>((connection, _) =>
                {
                    if (rejectedConnections.Contains(connection)) connection.Disconnect();
                }, false);
            }
            base.OnStartServer();
            RegisterReconnectServerMessages();
            if (roomEnabled) BeginDirectoryHosting();
            ServerStarted?.Invoke();
        }
        public override void OnStartClient()
        {
            if (ActiveSessionMode == SmallArena.Domain.RoomSessionMode.Offline) ActiveSessionMode = SmallArena.Domain.RoomSessionMode.Lan;
            RegisterReconnectClientMessages();
            rejectionReason = null;
            rejectionReason = null;
            rejectionReason = null;
            rejectionReason = null;
            if (roomEnabled)
            {
                proofRequested = false;
                NetworkClient.RegisterHandler<LanChallenge>(AnswerChallenge);
                NetworkClient.RegisterHandler<LobbySnapshot>(snapshot =>
                {
                    if (!AcceptDirectorySnapshot(snapshot)) return;
                    CurrentRoom = snapshot;
                    if (snapshot.Phase == LobbyPhase.Waiting) clientMatchPhase = SmallArena.Domain.MatchLifecyclePhase.WaitingForPlayers;
                    ConnectionStatus = "";
                    RoomChanged?.Invoke();
                });
                NetworkClient.RegisterHandler<LobbyRejection>(message =>
                {
                    NetworkClient.Send(new LobbyRejectionAcknowledged());
                    rejectionReason = message.Reason;
                    ConnectionStatus = "Cannot join: " + message.Reason;
                    RoomRejected?.Invoke(message.Reason);
                    RoomChanged?.Invoke();
                }, false);
            }
            base.OnStartClient();
        }
        public override void OnClientConnect()
        {
            if (IsReconnecting)
            {
                ReconnectStatus = "Connected. Restoring session...";
                NetworkClient.Send(new ReconnectAttemptMessage { Value = new SmallArena.Protocol.ReconnectAttemptRequest {
                    Version = SmallArena.Protocol.ReconnectProtocol.Version, RoomCode = clientCredential.RoomCode,
                    RoomInstanceId = clientCredential.RoomInstanceId, PlayerSessionId = clientCredential.PlayerSessionId,
                    ReconnectToken = clientCredential.ReconnectToken, UserId = clientCredential.UserId, RequestId = reconnectRequestId } });
                if (!NetworkClient.ready) NetworkClient.Ready();
                return;
            }
            if (roomEnabled)
            {
                if (ActiveSessionMode == SmallArena.Domain.RoomSessionMode.Lan && !UsesFixture) return;
                if (clientOwnerClaim.HasValue)
                {
                    NetworkClient.Send(new DedicatedRoomAdmissionRequest { ProtocolVersion = LobbyAdmissionRequest.CurrentVersion,
                        Claim = clientOwnerClaim.Value, AdmissionTicket = clientAdmissionTicket, AllocationGeneration = clientAllocationGeneration });
                    clientOwnerClaim = null; clientAdmissionTicket = null; clientAllocationGeneration = 0;
                }
                else NetworkClient.Send(new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion,
                    RoomCode = expectedDirectoryCode, RoomInstanceId = expectedDirectoryRoom, AdmissionTicket = clientAdmissionTicket, AllocationGeneration = clientAllocationGeneration });
                clientAdmissionTicket = null; clientAllocationGeneration = 0;
            }
            // Lobby messages do not need scene readiness. Wait until admission and the arena load
            // before Ready/AddPlayer; a rejected client must not send gameplay messages.
            if (roomEnabled && string.IsNullOrEmpty(onlineScene)) return;
            base.OnClientConnect();
        }
        public override void OnClientDisconnect()
        {
            var allowSceneNavigation = !string.IsNullOrEmpty(offlineScene);
            var admitted = lobbyAdmitted;
            var normalPostMatchClose = !voluntaryExit && admitted
                && !SmallArena.Domain.RoomDisconnectPolicy.ShowConnectionLost(true, clientMatchPhase);
            InvalidateFailedAdmission();
            // Caller-owned teardown must not start reconnect; existing retries/failures keep their state.
            if (!allowSceneNavigation && !IsReconnecting && !ReconnectFailed)
            { clientCredential = default; clientWasBound = false; }
            if (normalPostMatchClose)
            {
                PrepareVoluntaryExit();
                if (allowSceneNavigation)
                {
                    MatchSessionNavigation.ClearNotice();
                    MatchSessionNavigation.ReturnToRoomBrowser();
                }
            }
            if (HandleUnexpectedClientDisconnect() || ReconnectFailed)
            {
                SuppressOfflineScene();
                base.OnClientDisconnect(); return;
            }
            var wasLoading = clientArenaLoading;
            if (allowSceneNavigation && !MatchSessionNavigation.IsReturning && !voluntaryExit
                && (admitted || wasLoading || IsArena(networkSceneName)))
            {
                MatchSessionNavigation.RecordNotice(wasLoading ? "Disconnected while entering the arena." : "Connection lost. Disconnected from room or match.");
                if (admitted) MatchSessionNavigation.ReturnToRoomBrowser();
            }
            EndClientArenaLoad(false);
            if (allowSceneNavigation && (wasLoading || SceneManager.GetActiveScene().name == "Arena_MVP" || IsArena(networkSceneName)))
                MatchSessionNavigation.ReturnToMainMenu();
            if (roomEnabled && !string.IsNullOrEmpty(rejectionReason))
                ConnectionStatus = "Cannot join: " + rejectionReason;
            else if (roomEnabled && ConnectionStatus != "")
                ConnectionStatus = "Unable to join. The room may be full, closed, or unavailable.";
            else if (roomEnabled) ConnectionStatus = "Disconnected from room.";
            base.OnClientDisconnect();
        }
        public override void OnStopClient()
        {
            InvalidateFailedAdmission();
            if (!IsReconnecting) ActiveSessionMode = SmallArena.Domain.RoomSessionMode.Offline;
            clientOwnerClaim = null; clientAdmissionTicket = null; clientAllocationGeneration = 0;
            CancelRoomCodeJoin();
            expectedDirectoryRoom = expectedDirectoryCode = null;
            if (!IsReconnecting && !NetworkServer.active) { CurrentRoomCode = ""; clientCredential = default; clientWasBound = false; }
            EndClientArenaLoad(false);
            CurrentRoom = default;
            RoomChanged?.Invoke();
            networkImpairment?.ClearClientPendingQueue();
            base.OnStopClient();
        }
        public override void OnServerSceneChanged(string sceneName)
        {
            base.OnServerSceneChanged(sceneName);
            ServerSceneLoaded?.Invoke(sceneName);
        }
        public override void OnClientSceneChanged()
        {
            if (roomEnabled) autoCreatePlayer = !IsReconnecting && IsArena(networkSceneName);
            base.OnClientSceneChanged();
            EndClientArenaLoad(true);
        }

        public void ConfigureNetworkImpairment(SmallArena.Domain.NetworkImpairmentOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (NetworkServer.active || NetworkClient.active)
                throw new InvalidOperationException("Stop active network sessions before changing latency simulation.");
            ClearNetworkImpairment();
            if (!options.IsEnabled) return;
            networkImpairment = NetworkImpairmentTransport.Attach(this, options);
        }

        public void ClearNetworkImpairment()
        {
            if (networkImpairment == null) return;
            networkImpairment.Detach();
            networkImpairment = null;
        }

        public override void Start()
        {
            var launch = ArenaLaunchOptions.ReadProcessOptions();
            if (!EditorFixture && !launch.DedicatedServer.Enabled && !roomEnabled) return;
            // Bootstrap retains its legacy debug root; dedicated rooms require the production controllers.
            if (launch.DedicatedServer.Enabled && !roomEnabled)
            { Destroy(gameObject); SceneManager.LoadSceneAsync("MainMenu"); return; }
            if (launch.NetworkImpairment != null && launch.NetworkImpairment.IsEnabled)
                ConfigureNetworkImpairment(launch.NetworkImpairment);
            if (directoryOptions == null) directoryOptions = launch.Directory;
            EnableRangedCombat = launch.RangedCombat;
            DiscoveryPort = launch.DiscoveryPort;
            assignedRoomCode = launch.RoomCode;
            interactiveLanHosting = launch.Role == ArenaNetworkRole.None;
            explicitLanPort = launch.HasExplicitPort;
            if (launch.DedicatedServer.Enabled) { StartDedicatedServer(launch.DedicatedServer); return; }
            if (launch.Port != 0 && transport is PortTransport configuredPort) configuredPort.Port = launch.Port;
            if (launch.Role == ArenaNetworkRole.None) { base.Start(); return; }
            // Explicit client/host roles take precedence over the headless server default.
            networkAddress = launch.Address;
            if (launch.Role == ArenaNetworkRole.Server) StartServer();
            else if (launch.Role == ArenaNetworkRole.Client) StartClient();
            else StartHost();
        }

        [ContextMenu("TV1/Start Host (Play Mode)")]
        private void StartInspectorHost() { if (Application.isPlaying && mode == NetworkManagerMode.Offline) StartHost(); }

        [ContextMenu("TV1/Start Client (Play Mode)")]
        private void StartInspectorClient() { if (Application.isPlaying && mode == NetworkManagerMode.Offline) StartClient(); }

        [ContextMenu("TV1/Start Server (Play Mode)")]
        private void StartInspectorServer() { if (Application.isPlaying && mode == NetworkManagerMode.Offline) StartServer(); }

        private void RollbackLanHostStartup()
        {
            var previousOfflineScene = offlineScene;
            offlineScene = ""; // Failed startup must not schedule a menu scene load between attempts.
            try
            {
                StopHost();
                NetworkClient.Shutdown();
                NetworkServer.Shutdown();
                transport.ServerStop();
                // shortcut: Mirror 96 skips StopServer when bind fails before active=true; replace when it exposes a startup-abort API.
                typeof(NetworkManager).GetProperty(nameof(mode)).SetValue(this, NetworkManagerMode.Offline);
                ActiveSessionMode = SmallArena.Domain.RoomSessionMode.Offline;
            }
            finally { offlineScene = previousOfflineScene; }
        }

        public override void OnServerConnect(NetworkConnectionToClient conn)
        {
            if (IsDedicatedDraining) { conn.Disconnect(); return; }
            if (roomEnabled && ServerHasRetainedSlots?.Invoke() != true && NetworkServer.connections.Values.Count(connection => connection.isAuthenticated) > LobbyLimits.Capacity)
            {
                RejectRoomConnection(conn, LobbyLimits.FullReason);
                return;
            }
            if (roomEnabled)
            {
                if (pendingRoomAdmissions.Add(conn))
                {
                    StartCoroutine(ExpireRoomAdmission(conn));
                    if (!IsDedicatedServer && !UsesFixture)
                    {
                        var nonce = Guid.NewGuid().ToString("N");
                        challenges.Add(conn, nonce);
                        conn.Send(new LanChallenge { Nonce = nonce, HostUserId = ClientUserId?.Invoke() ?? "" });
                    }
                }
                return;
            }
            if (!EditorFixture) { conn.Disconnect(); return; }
            base.OnServerConnect(conn);
            ServerConnected?.Invoke(conn);
            Debug.Log($"[TV1] Client connected: {conn.connectionId}");
        }

        public void RejectRoomConnection(NetworkConnectionToClient connection, string reason)
        {
            if (!NetworkServer.active || connection == null || !rejectedConnections.Add(connection)) return;
            connection.isAuthenticated = false;
            connection.Send(new LobbyRejection { Reason = reason });
            StartCoroutine(DisconnectRejected(connection));
        }
        private IEnumerator DisconnectRejected(NetworkConnectionToClient connection)
        {
            // Normal clients acknowledge receipt before disconnect. Bound non-responsive peers.
            yield return new WaitForSecondsRealtime(5f);
            if (NetworkServer.active && NetworkServer.connections.TryGetValue(connection.connectionId, out var current)
                && ReferenceEquals(current, connection)) connection.Disconnect();
        }

        public override void OnServerAddPlayer(NetworkConnectionToClient conn)
        {
            // Mirror normally enforces this before dispatching the callback; keep direct calls safe too.
            if (!NetworkServer.active || conn == null || conn.identity != null || reservedSpawns.ContainsKey(conn)) return;
            if (ServerCanSpawnPlayer != null && !ServerCanSpawnPlayer()) return;
            if (ServerCanBindParticipant != null && !ServerCanBindParticipant(conn)) return;
            if (playerPrefab == null || playerPrefab.GetComponent<NetworkPlayer>() == null
                || playerPrefab.GetComponent<NetworkIdentity>() == null)
            {
                Debug.LogError("[TV1] Player prefab requires NetworkIdentity and NetworkPlayer.");
                return;
            }

            Transform start = null;
            while (releasedSpawns.Count > 0 && start == null)
            {
                var released = releasedSpawns.Dequeue();
                if (released != null && startPositions.Contains(released) && !reservedSpawns.ContainsValue(released)) start = released;
            }
            // GetStartPosition advances Mirror's round-robin cursor. Skip slots still in use after a reconnect.
            for (var attempt = 0; start == null && attempt < startPositions.Count; attempt++)
            {
                var candidate = GetStartPosition();
                if (candidate != null && !reservedSpawns.ContainsValue(candidate)) { start = candidate; break; }
            }
            if (start == null)
            {
                Debug.LogWarning($"[TV1] No free server spawn for connection {conn.connectionId}.");
                return;
            }

            // Reserve before callbacks can run. Key by connection instance so a delayed old disconnect
            // cannot free the slot of a new connection that happens to reuse its numeric ID.
            reservedSpawns.Add(conn, start);
            GameObject player = null;
            try
            {
                player = Instantiate(playerPrefab, start.position, start.rotation);
                player.name = $"{playerPrefab.name} [connId={conn.connectionId}]";
                player.GetComponent<NetworkPlayer>().SetConnectionId(conn.connectionId);
                if (!NetworkServer.AddPlayerForConnection(conn, player))
                {
                    reservedSpawns.Remove(conn);
                    Destroy(player);
                }
                else ServerPlayerSpawned?.Invoke(conn, player);
            }
            catch
            {
                reservedSpawns.Remove(conn);
                if (player != null)
                {
                    if (player.GetComponent<NetworkIdentity>().netId != 0) NetworkServer.Destroy(player);
                    else Destroy(player);
                }
                throw;
            }
        }

        public override void OnServerDisconnect(NetworkConnectionToClient conn)
        {
            if (conn == null) return;
            if (processedDisconnects.TryGetValue(conn, out _)) return;
            processedDisconnects.Add(conn, new object());
            if (NetworkServer.connections.TryGetValue(conn.connectionId, out var current) && !ReferenceEquals(current, conn)) return;
            pendingRoomAdmissions.Remove(conn);
            challenges.Remove(conn);
            CancelTicketAdmission(conn);
            rejectedConnections.Remove(conn);
            if (ServerTryRetainConnection?.Invoke(conn) == true)
            { ServerConnectionRetained?.Invoke(conn); return; }
            reservedSpawns.TryGetValue(conn, out var released);
            try
            {
                NetworkServer.DestroyPlayerForConnection(conn);
                // Mirror's base cleanup is idempotent and clears owned/observer references.
                base.OnServerDisconnect(conn);
            }
            finally
            {
                if (reservedSpawns.Remove(conn) && released != null) releasedSpawns.Enqueue(released);
            }
            Debug.Log($"[TV1] Client disconnected: {conn.connectionId}");
            ServerDisconnected?.Invoke(conn);
        }

        public override void OnStopServer()
        {
            NotifyDedicatedServerClosing();
            ownerClaims.Clear();
            UnregisterDedicatedShutdown();
            processedDisconnects = new System.Runtime.CompilerServices.ConditionalWeakTable<NetworkConnectionToClient, object>();
            pendingRoomAdmissions.Clear();
            challenges.Clear();
            ResetTicketAdmissions();
            StopDirectoryHosting();
            rejectedConnections.Clear();
            reservedSpawns.Clear();
            releasedSpawns.Clear();
            ServerStopped?.Invoke();
            networkImpairment?.ClearServerPendingQueue();
            base.OnStopServer();
            IsDedicatedServer = false;
            ActiveSessionMode = SmallArena.Domain.RoomSessionMode.Offline;
        }
    }
}
