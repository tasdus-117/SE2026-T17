using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Mirror;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Networking
{
    public sealed partial class ArenaNetworkManager
    {
        private sealed class PendingTicket
        {
            public Action Abort;
            public double Deadline;
            public DirectoryAdmissionReleaseDto Receipt;
        }
        private readonly Dictionary<NetworkConnectionToClient, PendingTicket> ticketAdmissions = new Dictionary<NetworkConnectionToClient, PendingTicket>();
        private readonly Dictionary<NetworkConnectionToClient, VerifiedPlayerIdentity> verifiedAdmissions = new Dictionary<NetworkConnectionToClient, VerifiedPlayerIdentity>();
        private readonly Dictionary<NetworkConnectionToClient, DirectoryAdmissionReleaseDto> committingReceipts = new Dictionary<NetworkConnectionToClient, DirectoryAdmissionReleaseDto>();
        private readonly Dictionary<string, DirectoryAdmissionReleaseDto> userReceipts = new Dictionary<string, DirectoryAdmissionReleaseDto>();
        private ITicketConsumptionClient ticketClient;
        private string clientAdmissionTicket;
        private ulong clientAllocationGeneration;
        public Func<string> ClientDisplayName;
        public Func<string> ClientUserId;
        public Func<bool> ClientSignedIn;
        public Func<bool> ClientCanUseLan;
        public Func<GuestSession> ClientGuestSession;
        public Func<VerifiedPlayerIdentity?> ClientLocalAccountIdentity;
        public Func<IEnumerable<string>> ServerExistingDisplayNames;
        public Func<IEnumerable<string>> ServerExistingUserIds;
        public Func<string, string, System.Threading.Tasks.Task<string>> IssueLanProof;
        public Func<string,string,System.Threading.Tasks.Task<VerifiedPlayerIdentity?>> ConsumeLanProof;
        private readonly Dictionary<NetworkConnectionToClient,string> challenges = new Dictionary<NetworkConnectionToClient,string>();
        private bool proofRequested;
        public static bool EditorFixture
        {
            get
            {
#if UNITY_EDITOR
                return Array.IndexOf(Environment.GetCommandLineArgs(), "-runTests") >= 0;
#else
                return false;
#endif
            }
        }
#if UNITY_EDITOR
        public Func<int, VerifiedPlayerIdentity> FixtureAdmission;
#endif
        private bool RequiresTicket => IsDedicatedServer && !UsesFixture;
        private bool UsesFixture
        {
            get
            {
#if UNITY_EDITOR
                return EditorFixture && FixtureAdmission != null;
#else
                return false;
#endif
            }
        }
        private bool CanEnterRoom(bool online = false)
        {
            if (EditorFixture || ClientSignedIn?.Invoke() == true) return true;
            if (!online && ClientCanUseLan?.Invoke() == true) return true;
            ConnectionStatus = online ? "Sign in to create or join Online rooms." : "Sign in again to enter a room.";
            RoomChanged?.Invoke();
            return false;
        }
        private async void AnswerChallenge(LanChallenge challenge)
        {
            if (proofRequested || IsReconnecting || ActiveSessionMode != RoomSessionMode.Lan ||
                !Guid.TryParseExact(challenge.Nonce, "N", out _) ||
                (challenge.HostUserId != null && challenge.HostUserId.Length > 64)) return;
            proofRequested = true;
            var connection = NetworkClient.connection;
            var proof = "";
            if (!string.IsNullOrEmpty(challenge.HostUserId) && IssueLanProof != null)
            {
                var issued = await IssueLanProof(challenge.Nonce, challenge.HostUserId);
                if (this == null || !NetworkClient.isConnected || NetworkClient.connection != connection || IsReconnecting) return;
                if (!string.IsNullOrEmpty(issued)) proof = issued;
            }
            if (this == null || !NetworkClient.isConnected || NetworkClient.connection != connection || IsReconnecting) return;
            NetworkClient.Send(new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, RoomCode = expectedDirectoryCode,
                RoomInstanceId = expectedDirectoryRoom, AdmissionTicket = proof });
        }
        private async void VerifyLan(NetworkConnectionToClient connection, string ticket)
        {
            if (!challenges.TryGetValue(connection, out var nonce))
            { RejectRoomConnection(connection, "Account proof required."); return; }
            challenges.Remove(connection);
            if (!string.IsNullOrEmpty(ticket))
            {
                if (ticket.Length != 43 || ConsumeLanProof == null)
                { RejectRoomConnection(connection, "Account proof required."); return; }
                var verified = await ConsumeLanProof(nonce, ticket);
                if (this == null || !CanCommitAdmission(connection)) return;
                if (!verified.HasValue) { RejectRoomConnection(connection, "Account verification failed. Sign in and retry."); return; }
                CommitTicketAdmission(connection, verified.Value, null);
                return;
            }
            CommitTicketAdmission(connection, CreateOfflineLanIdentity(connection), null);
        }
        private VerifiedPlayerIdentity CreateOfflineLanIdentity(NetworkConnectionToClient connection)
        {
            var existingNames = ServerExistingDisplayNames?.Invoke();
            var existingIds = ServerExistingUserIds?.Invoke();
            if (connection == NetworkServer.localConnection)
            {
                var localAccount = ClientLocalAccountIdentity?.Invoke();
                if (localAccount.HasValue) return localAccount.Value;
                return GuestSession.CreateEphemeralLanIdentity(existingNames, existingIds, ClientGuestSession?.Invoke());
            }
            return GuestSession.CreateEphemeralLanIdentity(existingNames, existingIds);
        }
        public ulong ServerAllocationGeneration { get; private set; }
        public VerifiedPlayerIdentity? GetVerifiedAdmission(NetworkConnectionToClient connection)
            => verifiedAdmissions.TryGetValue(connection, out var identity) ? identity : (VerifiedPlayerIdentity?)null;

        /// <summary>RAM-only backend ticket supplied by the authenticated client flow; never an HTTP user token.</summary>
        public void JoinAuthenticatedRoom(RoomResolvedEndpoint endpoint, string admissionTicket, ulong allocationGeneration)
        {
            if (endpoint == null || NetworkClient.active || NetworkServer.active || string.IsNullOrEmpty(admissionTicket) || allocationGeneration == 0)
                throw new InvalidOperationException("An idle client and backend-issued room ticket are required.");
            if (!(transport is PortTransport port)) throw new InvalidOperationException("Port-based transport required.");
            ConfigureRoom();
            clientAdmissionTicket = admissionTicket; clientAllocationGeneration = allocationGeneration;
            expectedJoinEndpoint = endpoint; expectedDirectoryRoom = endpoint.RoomInstanceId; expectedDirectoryCode = endpoint.RoomCode;
            lobbyAdmitted = false; ActiveSessionMode = RoomSessionMode.Online;
            networkAddress = endpoint.Host; port.Port = endpoint.Port;
            ConnectionStatus = "Connecting..."; StartClient(); RoomChanged?.Invoke();
        }
        private void ConfigureTicketAdmission(DirectoryConnectionOptions options)
        {
            ResetTicketAdmissions(); ServerAllocationGeneration = 0;
            if (RequiresTicket && !string.IsNullOrEmpty(options?.Url) && !string.IsNullOrEmpty(options.Token))
                ticketClient = new HttpTicketConsumptionClient(options, directoryExchange);
        }
        private void VerifyAdmission(NetworkConnectionToClient connection, string ticket, ulong generation, RoomOwnerClaim? claim)
        {
            if (ticketAdmissions.ContainsKey(connection)) return;
#if UNITY_EDITOR
            if (UsesFixture) { CommitTicketAdmission(connection, FixtureAdmission(connection.connectionId), claim); return; }
#endif
            if (!IsDedicatedServer) { VerifyLan(connection, ticket); return; }
            if (ticket == null || ticket.Length != 43 || generation == 0 || generation != ServerAllocationGeneration || ticketClient == null || IsDedicatedDraining
                || roomDirectory is HttpRoomDirectoryService directory && directory.PendingReleaseCount + ticketAdmissions.Count >= 256)
            { RejectRoomConnection(connection, "Authenticated admission required or ticket unavailable."); return; }
            var id = RoomInstanceId;
            string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(ticket))).Replace("-", "").ToLowerInvariant();
            var pending = new PendingTicket { Deadline = Time.realtimeSinceStartupAsDouble + 5,
                Receipt = new DirectoryAdmissionReleaseDto { ticketHash = hash, allocationGeneration = generation, admissionAttemptId = Guid.NewGuid().ToString("N") } };
            ticketAdmissions.Add(connection, pending);
            pending.Abort = ticketClient.Consume(ticket, id, generation, pending.Receipt.admissionAttemptId, identity =>
            {
                if (!ticketAdmissions.TryGetValue(connection, out var current) || !ReferenceEquals(current, pending)) return;
                ticketAdmissions.Remove(connection);
                if (!CanCommitAdmission(connection) || RoomInstanceId != id || generation != ServerAllocationGeneration
                    || Time.realtimeSinceStartupAsDouble >= pending.Deadline || IsDedicatedDraining)
                { ReleaseReceipt(pending.Receipt); return; }
                if (!identity.HasValue) { ReleaseReceipt(pending.Receipt); RejectRoomConnection(connection, "Admission ticket rejected."); return; }
                CommitTicketAdmission(connection, identity, claim, pending.Receipt);
            });
        }
        private bool CanCommitAdmission(NetworkConnectionToClient connection) => NetworkServer.active
            && pendingRoomAdmissions.Contains(connection) && !rejectedConnections.Contains(connection)
            && NetworkServer.connections.TryGetValue(connection.connectionId, out var current) && ReferenceEquals(current, connection);
        private void CommitTicketAdmission(NetworkConnectionToClient connection, VerifiedPlayerIdentity? identity, RoomOwnerClaim? claim, DirectoryAdmissionReleaseDto receipt = null)
        {
            if (!CanCommitAdmission(connection)) return;
            pendingRoomAdmissions.Remove(connection);
            if (identity.HasValue) verifiedAdmissions.Add(connection, identity.Value);
            if (receipt != null) committingReceipts.Add(connection, receipt);
            if (claim.HasValue) ownerClaims.Add(connection, claim.Value);
            try { ServerConnected?.Invoke(connection); }
            finally
            {
                if (committingReceipts.TryGetValue(connection, out var uncommitted)) ReleaseReceipt(uncommitted);
                committingReceipts.Remove(connection); verifiedAdmissions.Remove(connection); ownerClaims.Remove(connection); challenges.Remove(connection);
            }
        }
        public void AcceptVerifiedAdmission(NetworkConnectionToClient connection)
        {
            if (!verifiedAdmissions.TryGetValue(connection, out var identity) || !committingReceipts.TryGetValue(connection, out var receipt)) return;
            userReceipts.Add(identity.UserId, receipt); committingReceipts.Remove(connection);
        }
        public void ReleaseVerifiedUser(string userId)
        {
            if (userId == null || !userReceipts.TryGetValue(userId, out var receipt)) return;
            userReceipts.Remove(userId); ReleaseReceipt(receipt);
        }
        private void ReleaseReceipt(DirectoryAdmissionReleaseDto receipt)
        { if (roomDirectory is HttpRoomDirectoryService http) http.ReleaseAdmission(receipt); }
        private void CancelTicketAdmission(NetworkConnectionToClient connection)
        {
            if (!ticketAdmissions.TryGetValue(connection, out var pending)) return;
            ticketAdmissions.Remove(connection); pending.Abort?.Invoke(); ReleaseReceipt(pending.Receipt);
        }
        private void TickTicketAdmissions()
        {
            ticketClient?.Tick();
            if (ticketAdmissions.Count == 0) return;
            foreach (var pair in new List<KeyValuePair<NetworkConnectionToClient, PendingTicket>>(ticketAdmissions))
                if (!CanCommitAdmission(pair.Key) || Time.realtimeSinceStartupAsDouble >= pair.Value.Deadline)
                { CancelTicketAdmission(pair.Key); if (CanCommitAdmission(pair.Key)) RejectRoomConnection(pair.Key, "Admission verification timed out."); }
        }
        private void ResetTicketAdmissions()
        {
            ticketAdmissions.Clear(); verifiedAdmissions.Clear(); committingReceipts.Clear(); userReceipts.Clear(); ticketClient?.Dispose(); ticketClient = null;
        }
    }
}
