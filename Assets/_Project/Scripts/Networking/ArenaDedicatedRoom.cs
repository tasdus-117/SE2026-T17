using System;
using System.Collections.Generic;
using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;

namespace SmallArena.Networking
{
    public sealed partial class ArenaNetworkManager
    {
        private readonly Dictionary<NetworkConnectionToClient, RoomOwnerClaim> ownerClaims = new Dictionary<NetworkConnectionToClient, RoomOwnerClaim>();
        private RoomOwnerClaim? clientOwnerClaim;
        public Func<bool> ServerOwnerClaimPending;
        public Func<bool> ServerCanResetDedicatedRoom;
        public bool HasPendingRoomAdmissions => pendingRoomAdmissions.Count > 0;
        public RoomOwnerClaim? GetRoomOwnerClaim(NetworkConnectionToClient connection)
            => ownerClaims.TryGetValue(connection, out var claim) ? claim : (RoomOwnerClaim?)null;

        /// <summary>Trusted allocation response only; credentials are RAM-only and never part of a room listing.</summary>
        public void JoinDedicatedRoom(RoomResolvedEndpoint endpoint, string roomOwnerKey, string admissionTicket = null, ulong allocationGeneration = 0)
        {
            if (endpoint == null || NetworkServer.active || NetworkClient.active || roomOwnerKey == null || roomOwnerKey.Length != 43)
                throw new InvalidOperationException("An idle client, resolved endpoint and owner proof are required.");
            if (!(transport is PortTransport port)) throw new InvalidOperationException("Port-based transport required.");
            ConfigureRoom();
            clientAdmissionTicket = admissionTicket; clientAllocationGeneration = allocationGeneration;
            expectedJoinEndpoint = endpoint; lobbyAdmitted = false; ActiveSessionMode = RoomSessionMode.Online;
            expectedDirectoryCode = endpoint.RoomCode; expectedDirectoryRoom = endpoint.RoomInstanceId;
            clientOwnerClaim = new RoomOwnerClaim { Version = RoomOwnerClaim.ContractVersion, RoomInstanceId = endpoint.RoomInstanceId,
                RequestId = Guid.NewGuid().ToString("N"), RoomOwnerKey = roomOwnerKey };
            networkAddress = endpoint.Host; port.Port = endpoint.Port;
            ConnectionStatus = "Connecting..."; StartClient(); RoomChanged?.Invoke();
        }
        private void ReceiveDedicatedAdmission(NetworkConnectionToClient connection, DedicatedRoomAdmissionRequest request)
        {
            if (!IsDedicatedServer || !connection.isAuthenticated || rejectedConnections.Contains(connection) || !pendingRoomAdmissions.Contains(connection)) return;
            if (request.ProtocolVersion != LobbyAdmissionRequest.CurrentVersion
                || RequiresTicket && (string.IsNullOrEmpty(request.AdmissionTicket) || request.AllocationGeneration == 0))
            { RejectRoomConnection(connection, "Room no longer available or incompatible client."); return; }
            var claim = request.Claim;
            if (claim.Version != RoomOwnerClaim.ContractVersion || claim.RoomInstanceId != RoomInstanceId
                || !Guid.TryParseExact(claim.RequestId, "N", out _) || claim.RoomOwnerKey == null || claim.RoomOwnerKey.Length != 43)
            { RejectRoomConnection(connection, "Room no longer available or incompatible client."); return; }
            VerifyAdmission(connection, request.AdmissionTicket, request.AllocationGeneration, claim);
        }
        public void RefreshDedicatedRoomVisibility() => PublishDirectoryRoom();
        public void ResetDedicatedRoomIdentity()
        {
            if (!IsDedicatedServer || !NetworkServer.active || ServerCanResetDedicatedRoom?.Invoke() != true)
                throw new InvalidOperationException("Only an empty, unreserved dedicated room can reset.");
            roomDirectory?.RemoveRoom(RoomInstanceId);
            reservedSpawns.Clear(); releasedSpawns.Clear(); ownerClaims.Clear();
            assignedRoomCode = null; IsRoomPublic = true;
            hostedRoomName = CurrentRoomName = string.IsNullOrWhiteSpace(defaultDedicatedRoomName) ? "Small Arena" : defaultDedicatedRoomName;
            BeginDirectoryHosting();
        }
    }
}
