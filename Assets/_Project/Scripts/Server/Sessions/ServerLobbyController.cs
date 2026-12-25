using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace SmallArena.Server.Sessions
{
    /// <summary>Server session coordinator. UI and network bridges cannot mutate room rules.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ArenaNetworkManager))]
    public sealed class ServerLobbyController : MonoBehaviour
    {
        private ArenaNetworkManager manager;
        private readonly LobbyRoom room = new LobbyRoom();
        private LobbyStartOperation startOperation;
        private readonly System.Collections.Generic.Dictionary<int, NetworkConnectionToClient> admitted = new System.Collections.Generic.Dictionary<int, NetworkConnectionToClient>();
        public LobbyRoom Room => room;
        public string SessionId { get; private set; } = "";
        private RoomOwnerKeyValidator ownerKey;
        private bool usedDedicatedRoom;
        private ServerReconnectController reconnect;
        private double OwnerNow => Time.realtimeSinceStartupAsDouble;
        public bool OwnerClaimPending => ownerKey != null && !ownerKey.IsClaimed;
        public bool CanResetDedicatedRoom => room.Count == 0 && RoomLeadershipState.CanReset(0,
            reconnect?.Tracker?.ReservedCount ?? 0, ownerKey?.HasPendingLease(OwnerNow) == true)
            && !manager.HasPendingRoomAdmissions;

        // Trusted allocator seam: install only the verifier, never receive an owner secret through CLI or public listing.
        public void ConfigureOwnerKey(byte[] verifier, double lifetimeSeconds = 60)
        {
            if (!NetworkServer.active || !manager.IsDedicatedServer || manager.IsDedicatedDraining || !CanResetDedicatedRoom
                || usedDedicatedRoom || ownerKey != null || room.Phase != LobbyPhase.Waiting || NetworkServer.isLoadingScene
                || SceneManager.GetActiveScene().name != "MainMenu" || GetComponent<ServerMatchLifecycleController>()?.Session != null)
                throw new System.InvalidOperationException("Allocate only an idle dedicated room.");
            ownerKey = new RoomOwnerKeyValidator(manager.RoomInstanceId, verifier, OwnerNow, lifetimeSeconds);
            manager.RefreshDedicatedRoomVisibility();
        }

        private void OnEnable()
        {
            manager = GetComponent<ArenaNetworkManager>();
            room.VerifiedUserRemoved += manager.ReleaseVerifiedUser;
            manager.ServerStarted += Open;
            manager.ServerStopped += Close;
            manager.ServerConnected += Join;
            manager.ServerDisconnected += Leave;
            manager.ServerSceneLoaded += SceneLoaded;
            manager.DedicatedRoomStartFailed += RecoverDedicatedStart;
            manager.ServerDedicatedDraining += ResetRound;
            manager.RoomDirectoryIdentityChanged += Publish;
            manager.ServerCanSpawnPlayer = CanSpawn;
            manager.ServerOwnerClaimPending = () => OwnerClaimPending;
            manager.ServerDirectoryIdle = () => CanResetDedicatedRoom && !usedDedicatedRoom && ownerKey == null
                && room.Phase == LobbyPhase.Waiting && !NetworkServer.isLoadingScene && SceneManager.GetActiveScene().name == "MainMenu";
            manager.ServerArmOwnerLease = (verifier, seconds) =>
            {
                try { ConfigureOwnerKey(verifier, seconds); return true; }
                catch (System.InvalidOperationException) { return false; }
            };
            manager.ServerCanResetDedicatedRoom = () => CanResetDedicatedRoom && GetComponent<ServerMatchLifecycleController>()?.Session == null;
            manager.ServerExistingDisplayNames = () => System.Array.ConvertAll(room.Members, m => m.DisplayName);
            manager.ServerExistingUserIds = () => System.Array.ConvertAll(room.Members, m => m.UserId);
            if (manager.RoomEnabled && GetComponent<ServerReconnectController>() == null) gameObject.AddComponent<ServerReconnectController>();
            reconnect = GetComponent<ServerReconnectController>();
        }
        private void OnDisable()
        {
            if (manager == null) return;
            room.VerifiedUserRemoved -= manager.ReleaseVerifiedUser;
            manager.ServerStarted -= Open;
            manager.ServerStopped -= Close;
            manager.ServerConnected -= Join;
            manager.ServerDisconnected -= Leave;
            manager.ServerSceneLoaded -= SceneLoaded;
            manager.DedicatedRoomStartFailed -= RecoverDedicatedStart;
            manager.ServerDedicatedDraining -= ResetRound;
            manager.RoomDirectoryIdentityChanged -= Publish;
            manager.ServerCanSpawnPlayer = null;
            manager.ServerOwnerClaimPending = null; manager.ServerCanResetDedicatedRoom = null;
            manager.ServerDirectoryIdle = null; manager.ServerArmOwnerLease = null;
            manager.ServerExistingDisplayNames = null; manager.ServerExistingUserIds = null;
            Close();
        }
        private bool CanSpawn() => !manager.RoomEnabled || room.Phase == LobbyPhase.Playing;
        private void Open()
        {
            if (!manager.RoomEnabled) return;
            room.Open(manager.IsDedicatedServer); admitted.Clear(); ownerKey = null; usedDedicatedRoom = false;
            SessionId = System.Guid.NewGuid().ToString("N");
            startOperation = new LobbyStartOperation(room, () =>
            {
                var lifecycle = GetComponent<ServerMatchLifecycleController>();
                if (lifecycle != null) lifecycle.BeginSession(SessionId, room.Members);
                manager.LoadRoomArena();
            }, Publish, error => manager.AbortRoomStart(error.Message));
            NetworkServer.RegisterHandler<LobbyReadyRequest>(Ready);
            NetworkServer.RegisterHandler<LobbyStartRequest>(StartMatch);
            NetworkServer.RegisterHandler<LobbyReturnRequest>((connection, _) =>
            {
                if (!IsAdmitted(connection) || manager.IsDedicatedDraining) return;
                foreach (var member in room.Members)
                    if (member.ConnectionId == connection.connectionId && member.IsLeader && !member.IsDisconnectedGrace) { ReturnToLobby(); break; }
            });
        }
        private void Close() { startOperation = null; room.Close(); admitted.Clear(); ownerKey = null; usedDedicatedRoom = false; SessionId = ""; }
        private void Join(NetworkConnectionToClient connection)
        {
            if (!manager.RoomEnabled) return;
            if (manager.IsDedicatedDraining) { manager.RejectRoomConnection(connection, "Server is shutting down."); return; }
            var identity = manager.GetVerifiedAdmission(connection);
            if (!identity.HasValue)
            { manager.RejectRoomConnection(connection, "Authenticated admission required."); return; }
            if (room.HasUser(identity?.UserId))
            { manager.RejectRoomConnection(connection, "DuplicateUser"); return; }
            var claim = manager.GetRoomOwnerClaim(connection);
            var now = OwnerNow;
            if (manager.IsDedicatedServer && (OwnerClaimPending && (!claim.HasValue || !ownerKey.Verify(claim.Value.RoomInstanceId, claim.Value.RoomOwnerKey, now))
                || claim.HasValue && (ownerKey == null || ownerKey.IsClaimed)))
            { manager.RejectRoomConnection(connection, "Room owner claim rejected."); return; }
            if (!room.TryJoin(connection.connectionId, connection == NetworkServer.localConnection, identity))
            {
                manager.RejectRoomConnection(connection, room.Count >= LobbyRoom.Capacity
                    ? LobbyLimits.FullReason : "The match has already started.");
                return;
            }
            manager.AcceptVerifiedAdmission(connection);
            admitted[connection.connectionId] = connection;
            reconnect?.Register(connection);
            if (manager.IsDedicatedServer)
            {
                if (claim.HasValue)
                {
                    var member = System.Array.Find(room.Members, m => m.ConnectionId == connection.connectionId);
                    if (!ownerKey.TryClaim(claim.Value.RoomInstanceId, claim.Value.RoomOwnerKey, member.PlayerSessionId, now))
                        throw new System.InvalidOperationException("Owner claim must commit with its admitted player session.");
                }
                usedDedicatedRoom = true;
            }
            Publish();
        }
        private void Leave(NetworkConnectionToClient connection)
        {
            if (!ForgetConnection(connection)) return;
            if (room.Remove(connection.connectionId)) Publish();
        }
        public bool ForgetConnection(NetworkConnectionToClient connection)
        {
            if (connection == null || !admitted.TryGetValue(connection.connectionId, out var expected) || !ReferenceEquals(expected, connection)) return false;
            return admitted.Remove(connection.connectionId);
        }
        public void BindResumedConnection(NetworkConnectionToClient previous, NetworkConnectionToClient current)
        { ForgetConnection(previous); admitted[current.connectionId] = current; }
        private void Ready(NetworkConnectionToClient connection, LobbyReadyRequest request)
        {
            if (!IsAdmitted(connection) || manager.IsDedicatedDraining) return;
            if (room.SetReady(connection.connectionId, request.IsReady)) Publish();
        }
        private void StartMatch(NetworkConnectionToClient connection, LobbyStartRequest request)
        {
            if (!IsAdmitted(connection) || manager.IsDedicatedDraining) return;
            startOperation?.TryStart(connection.connectionId);
        }
        private bool IsAdmitted(NetworkConnectionToClient connection) => connection != null
            && admitted.TryGetValue(connection.connectionId, out var expected) && ReferenceEquals(expected, connection);
        private void RecoverDedicatedStart()
        {
            if (!room.RecoverDedicatedStart()) return;
            ResetRound();
            SessionId = System.Guid.NewGuid().ToString("N");
            Publish();
            if (!NetworkServer.isLoadingScene) manager.LoadRoomMenu();
        }
        private void ResetRound()
        {
            GetComponent<SmallArena.Server.Combat.ServerLootRespawnController>()?.ResetForLobby();
            GetComponent<ServerMatchLifecycleController>()?.ResetForLobby();
            GetComponent<ArenaLootSpawner>()?.ResetRound();
        }
        private void Update()
        {
            if (!NetworkServer.active || !manager.IsDedicatedServer || manager.IsDedicatedDraining || NetworkServer.isLoadingScene) return;
            if ((usedDedicatedRoom || ownerKey != null) && CanResetDedicatedRoom)
            {
                ResetRound();
                reconnect?.ResetForIdle();
                room.Open(true); admitted.Clear(); ownerKey = null; usedDedicatedRoom = false;
                SessionId = System.Guid.NewGuid().ToString("N");
                manager.ResetDedicatedRoomIdentity();
                if (SceneManager.GetActiveScene().name != "MainMenu") manager.LoadRoomMenu();
                Publish(); return;
            }
            // The production boot validates Arena first; waiting clients need the actual menu/lobby scene.
            if (room.Phase == LobbyPhase.Waiting && SceneManager.GetActiveScene().name == "Arena_MVP"
                && GetComponent<ServerMatchLifecycleController>()?.Session == null)
            {
                ResetRound();
                manager.LoadRoomMenu();
            }
        }
        private void SceneLoaded(string scene)
        {
            if (manager.RoomEnabled && (scene == "MainMenu" || scene.EndsWith("/MainMenu.unity"))) { Publish(); return; }
            if (!manager.RoomEnabled || !scene.EndsWith("Arena_MVP.unity") && scene != "Arena_MVP") return;
            startOperation?.Complete();
        }
        public bool ReturnToLobby()
        {
            var lifecycle = GetComponent<ServerMatchLifecycleController>();
            if (!NetworkServer.active || !manager.RoomEnabled || NetworkServer.isLoadingScene
                || lifecycle == null || lifecycle.Session == null || lifecycle.Session.Phase != SmallArena.Domain.MatchLifecyclePhase.Ended
                || !room.ReturnToWaiting()) return false;
            ResetRound();
            SessionId = System.Guid.NewGuid().ToString("N");
            Publish(); manager.LoadRoomMenu(); return true;
        }
        public void PublishRoomState() => Publish();
        private void Publish()
        {
            if (!NetworkServer.active) return;
            var members = room.Members;
            manager.UpdateRoomDirectory(room.Phase, members.Length);
            foreach (var connection in NetworkServer.connections.Values)
                if (connection.isAuthenticated && System.Array.Exists(members, member => member.ConnectionId == connection.connectionId))
                    connection.Send(new LobbySnapshot { Phase = room.Phase, LocalConnectionId = connection.connectionId, CanStart = room.CanStart, Members = members,
                        IsDedicatedServer = manager.IsDedicatedServer,
                        RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId, IsPublic = manager.IsRoomPublic, LobbySessionId = SessionId });
        }
    }
}
