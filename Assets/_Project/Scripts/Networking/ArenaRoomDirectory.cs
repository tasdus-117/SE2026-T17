using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using Mirror;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    public sealed partial class ArenaNetworkManager : IRoomBrowserPort
    {
        public string CurrentRoomCode { get; private set; } = "";
        public string CurrentRoomName { get; private set; } = "Small Arena";
        public string RoomInstanceId { get; private set; } = "";
        public bool IsRoomPublic { get; private set; } = true;
        public ushort DiscoveryPort { get; set; } = LanRoomDirectoryService.DefaultDiscoveryPort;
        public event Action RoomsDiscovered;
        public event Action RoomDirectoryIdentityChanged;
        private IRoomDirectoryService roomDirectory;
        private string assignedRoomCode, hostedRoomName = "Small Arena", defaultDedicatedRoomName = "Small Arena", expectedDirectoryRoom, expectedDirectoryCode;
        private readonly HashSet<NetworkConnectionToClient> pendingRoomAdmissions = new HashSet<NetworkConnectionToClient>();
        private RoomDirectoryPhase directoryPhase;
        private int directoryPlayers;
        private string browserFingerprint = "";
        private int joinAttempt;

        public void SetBrowsing(bool active)
        {
            if (!active) CancelRoomCodeJoin();
        }

        // The manager owns/disposes an injected adapter just as it owns the default LAN adapter.
        public void SetRoomDirectoryService(IRoomDirectoryService service)
        {
            if (NetworkServer.active || NetworkClient.active) throw new InvalidOperationException("Configure directory before starting a session.");
            roomDirectory?.Dispose(); roomDirectory = service ?? throw new ArgumentNullException(nameof(service));
        }
        private IRoomDirectoryService Directory()
        {
            if (DirectoryMode == RoomSessionMode.Online) return roomDirectory;
            if (roomDirectory == null)
            {
                try { roomDirectory = new LanRoomDirectoryService(DiscoveryPort); }
                catch (System.Net.Sockets.SocketException) { ConnectionStatus = "Room directory unavailable."; }
            }
            return roomDirectory;
        }
        public void StartHostedRoom(string roomName = null, bool isPublic = true)
        {
            if (!CanEnterRoom(DirectoryMode == RoomSessionMode.Online)) return;
            if (DirectoryMode == RoomSessionMode.Online) { AllocateOnlineRoom(roomName, isPublic); return; }
            if (!roomEnabled || NetworkServer.active || NetworkClient.active) return;
            var name = string.IsNullOrWhiteSpace(roomName)
                ? AuthInputValidator.FormatDefaultRoomName(ClientDisplayName?.Invoke())
                : roomName.Trim();
            _ = new RoomListingInfo("AAAAAA", name, "Host", 0);
            Directory(); // Discovery is optional; direct admission only needs a valid room identity.
            CancelRoomCodeJoin();
            // LAN rooms are always discoverable locally; visibility selection applies only to Online rooms.
            hostedRoomName = CurrentRoomName = name; IsRoomPublic = true;
            if (!(transport is PortTransport portTransport))
            { ConnectionStatus = "Cannot host LAN room: a port-based transport is required."; RoomChanged?.Invoke(); return; }
            var fallback = LanHostPortFallback.IsEnabled(portTransport.Port, interactiveLanHosting, explicitLanPort);
            var attempt = 0;
            foreach (var port in LanHostPortFallback.Candidates(portTransport.Port, fallback))
            {
                ConfigureRoom(); ConnectionStatus = "Creating room...";
                ActiveSessionMode = RoomSessionMode.Lan; portTransport.Port = port;
                try
                {
                    StartHost();
                    break;
                }
                catch (SocketException error)
                {
                    RollbackLanHostStartup();
                    if (LanHostPortFallback.ShouldRetry(error.SocketErrorCode, fallback, attempt++)) continue;
                    ConnectionStatus = fallback && error.SocketErrorCode == SocketError.AddressAlreadyInUse
                        ? LanHostPortFallback.ExhaustedError : $"Cannot host LAN room on UDP {port}: {error.SocketErrorCode}.";
                    break;
                }
                catch (InvalidOperationException)
                {
                    RollbackLanHostStartup(); ConnectionStatus = "Unable to register room."; break;
                }
            }
            RoomChanged?.Invoke();
        }
        public bool TryJoinRoomByCode(string roomCode, out RoomJoinFailureReason failureReason)
        {
            failureReason = RoomJoinFailureReason.DirectoryUnavailable;
            if (DirectoryMode == RoomSessionMode.Online) { failureReason = RoomJoinFailureReason.Unauthorized; return false; }
            if (!roomEnabled || NetworkClient.active) return false;
            if (!RoomCodeGenerator.IsValid(RoomCodeGenerator.Normalize(roomCode)))
            { failureReason = RoomJoinFailureReason.InvalidCodeFormat; return false; }
            var result = Directory()?.ResolveRoomCode(roomCode);
            failureReason = result?.FailureReason ?? RoomJoinFailureReason.DirectoryUnavailable;
            if (result?.Success != true) return false;
            if (!(transport is PortTransport port)) { failureReason = RoomJoinFailureReason.DirectoryUnavailable; return false; }
            CurrentRoomName = string.IsNullOrWhiteSpace(result.Listing?.RoomName) ? "Small Arena" : result.Listing.RoomName;
            JoinResolvedRoom(result.Endpoint);
            return true;
        }
        public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms()
            => Directory()?.GetPublicRooms() ?? Array.Empty<RoomListingInfo>();
        public void JoinRoomByCode(string roomCode, Action<RoomJoinFailureReason> completed)
        {
            if (completed == null) throw new ArgumentNullException(nameof(completed));
            if (DirectoryMode == RoomSessionMode.Online) { ResolveOnlineRoom(roomCode, completed); return; }
            var attempt = ++joinAttempt;
            pendingDirectoryAction = true;
            StartCoroutine(ResolveAndJoin(roomCode, completed, attempt));
        }
        public void CancelRoomCodeJoin()
        {
            joinAttempt++; pendingDirectoryAction = false;
            var cancel = cancelAuthenticatedRoomRequest; cancelAuthenticatedRoomRequest = null; cancel?.Invoke();
            if (roomDirectory is HttpRoomDirectoryService http) http.CancelPending();
        }
        private System.Collections.IEnumerator ResolveAndJoin(string code, Action<RoomJoinFailureReason> completed, int attempt)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 2;
            while (attempt == joinAttempt)
            {
                if (TryJoinRoomByCode(code, out var failure)) { pendingDirectoryAction = false; completed(RoomJoinFailureReason.None); yield break; }
                if (failure != RoomJoinFailureReason.RoomNotFound || Time.realtimeSinceStartupAsDouble >= deadline)
                { pendingDirectoryAction = false; completed(failure); yield break; }
                Directory()?.Refresh(); yield return null;
            }
        }
        public void RefreshDiscoveredRooms() { Directory()?.Refresh(); RoomsDiscovered?.Invoke(); }
        private void BeginDirectoryHosting()
        {
            var directory = Directory();
            RoomInstanceId = Guid.NewGuid().ToString("N");
            ServerAllocationGeneration = 0;
            Func<string, bool> inUse = code => directory?.IsAvailable == true
                && directory.ResolveRoomCode(code).FailureReason != RoomJoinFailureReason.RoomNotFound;
            CurrentRoomCode = assignedRoomCode ?? RoomCodeGenerator.Generate(inUse);
            if (assignedRoomCode != null && inUse(assignedRoomCode))
                CurrentRoomCode = RoomCodeGenerator.Generate(inUse);
            directoryPhase = RoomDirectoryPhase.Lobby; directoryPlayers = 0;
            PublishDirectoryRoom();
        }
        public void UpdateRoomDirectory(LobbyPhase phase, int admittedPlayers)
        {
            if (!NetworkServer.active || !roomEnabled) return;
            directoryPlayers = admittedPlayers;
            directoryPhase = phase == LobbyPhase.Waiting ? RoomDirectoryPhase.Lobby : RoomDirectoryPhase.InMatch;
            PublishDirectoryRoom();
        }
        private void PublishDirectoryRoom()
        {
            if (string.IsNullOrEmpty(CurrentRoomCode) || roomDirectory?.IsAvailable != true) return;
            if (IsDedicatedDraining || IsDedicatedServer && ServerOwnerClaimPending?.Invoke() == true && !(roomDirectory is HttpRoomDirectoryService))
            { roomDirectory.RemoveRoom(RoomInstanceId); return; }
            var port = transport is PortTransport configured ? configured.Port : (ushort)7777;
            roomDirectory.PublishRoom(new RoomListingInfo(CurrentRoomCode, hostedRoomName, "Host", directoryPlayers,
                directoryPhase, IsRoomPublic, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                new RoomResolvedEndpoint("127.0.0.1", port, CurrentRoomCode, RoomInstanceId));
        }
        private bool AcceptDirectorySnapshot(LobbySnapshot snapshot)
        {
            if (expectedDirectoryRoom != null && expectedDirectoryRoom != snapshot.RoomInstanceId)
            {
                rejectionReason = "Room no longer available.";
                ConnectionStatus = rejectionReason;
                RoomRejected?.Invoke(rejectionReason);
                StopClient(); return false;
            }
            CurrentRoomCode = snapshot.RoomCode ?? ""; IsRoomPublic = snapshot.IsPublic;
            lobbyAdmitted = true; pendingDirectoryAction = false;
            return true;
        }
        private void StopDirectoryHosting()
        {
            if (RoomInstanceId != "") roomDirectory?.RemoveRoom(RoomInstanceId);
            CurrentRoomCode = RoomInstanceId = ""; IsRoomPublic = true; CurrentRoomName = "Small Arena";
            roomDirectory?.Dispose(); roomDirectory = null;
        }
        private void ReceiveRoomAdmission(NetworkConnectionToClient connection, LobbyAdmissionRequest request)
        {
            if (!connection.isAuthenticated || rejectedConnections.Contains(connection) || !pendingRoomAdmissions.Contains(connection)) return;
            if (request.Version != LobbyAdmissionRequest.CurrentVersion
                || RequiresTicket && (string.IsNullOrEmpty(request.RoomCode) || string.IsNullOrEmpty(request.RoomInstanceId)
                    || string.IsNullOrEmpty(request.AdmissionTicket) || request.AllocationGeneration == 0)
                || ((!string.IsNullOrEmpty(request.RoomCode) || !string.IsNullOrEmpty(request.RoomInstanceId))
                    && (request.RoomCode != CurrentRoomCode || request.RoomInstanceId != RoomInstanceId)))
            { RejectRoomConnection(connection, "Room no longer available or incompatible client."); return; }
            VerifyAdmission(connection, request.AdmissionTicket, request.AllocationGeneration, null);
            Debug.Log($"[TV1] Room admission: {connection.connectionId}");
        }
        private System.Collections.IEnumerator ExpireRoomAdmission(NetworkConnectionToClient connection)
        {
            yield return new WaitForSecondsRealtime(5);
            if (pendingRoomAdmissions.Remove(connection) && NetworkServer.active
                && NetworkServer.connections.TryGetValue(connection.connectionId, out var current) && ReferenceEquals(current, connection)) connection.Disconnect();
        }
        public override void Update()
        {
            base.Update();
            roomDirectory?.Tick();
            TickTicketAdmissions();
            if (ProcessDedicatedShutdown()) return;
            UpdateReconnectClient();
            if (roomDirectory == null) return;
            if (NetworkServer.active && roomDirectory is LanRoomDirectoryService lan && lan.HostedClaimLost)
            {
                roomDirectory.RemoveRoom(RoomInstanceId);
                CurrentRoomCode = RoomCodeGenerator.Generate(code => roomDirectory.ResolveRoomCode(code).FailureReason != RoomJoinFailureReason.RoomNotFound);
                PublishDirectoryRoom();
                // Lobby snapshots must carry the new code even if roster/readiness did not change.
                RoomDirectoryIdentityChanged?.Invoke();
            }
            var rooms = roomDirectory.GetPublicRooms();
            var fingerprint = string.Join("|", rooms.Select(r => r.RoomCode + ":" + r.CurrentPlayers + ":" + r.Phase + ":" + r.RoomName + ":" + r.HostDisplayName));
            if (fingerprint != browserFingerprint)
            { browserFingerprint = fingerprint; RoomsDiscovered?.Invoke(); }
        }
        public override void OnDestroy()
        {
            ShutdownDedicatedServer();
            ResetTicketAdmissions();
            UnregisterDedicatedShutdown();
            CancelRoomCodeJoin();
            roomDirectory?.Dispose(); roomDirectory = null;
            ClearNetworkImpairment();
            base.OnDestroy();
        }
    }
}
