using Mirror;

namespace SmallArena.Networking
{
    public enum LobbyPhase : byte { Offline, Waiting, Loading, Playing, Failed }

    public struct LobbyMember
    {
        public int ConnectionId;
        public int SlotIndex;
        public bool IsReady;
        public bool IsHost;
        public bool IsLeader => IsHost; // Lobby permission alias; reconnect baseline IsHost retains server-host semantics.
        public string PlayerSessionId;
        public string UserId, Username, DisplayName;
        public bool IsDisconnectedGrace;
    }

    public struct LobbySnapshot : NetworkMessage
    {
        public string RoomCode;
        public string RoomInstanceId;
        public string LobbySessionId;
        public bool IsPublic;
        public bool IsDedicatedServer;
        public LobbyPhase Phase;
        public int LocalConnectionId;
        public bool CanStart;
        public LobbyMember[] Members;
    }

    public struct LobbyReadyRequest : NetworkMessage { public bool IsReady; }
    public struct LobbyAdmissionRequest : NetworkMessage
    {
        public const int CurrentVersion = SmallArena.Protocol.ReconnectProtocol.Version;
        public int Version;
        public string RoomCode;
        public string RoomInstanceId;
        public string AdmissionTicket;
        public ulong AllocationGeneration;
    }
    public struct LobbyStartRequest : NetworkMessage { }
    public struct DedicatedRoomAdmissionRequest : NetworkMessage
    {
        // ProtocolVersion is intentionally first so legacy v7/v6 servers read 8 into Claim.Version (!= 2) and reject before ticket consumption.
        public int ProtocolVersion;
        public SmallArena.Protocol.RoomOwnerClaim Claim;
        public string AdmissionTicket;
        public ulong AllocationGeneration;
    }
    public struct LobbyReturnRequest : NetworkMessage { }
    public static class LobbyLimits
    {
        public const int Capacity = 4;
        public const string FullReason = "Room is full (4/4)";
    }
    public struct LobbyRejectionAcknowledged : NetworkMessage { }
    public struct LobbyRejection : NetworkMessage { public string Reason; }
}
