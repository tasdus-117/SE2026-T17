using Mirror;
using System;
using System.IO;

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

    // One challenge per pending LAN connection, binding both nonce and host UserId. Only the one-use proof returns through lobby admission.
    public struct LanChallenge : NetworkMessage { public string Nonce; public string HostUserId; }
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
        // The explicit reader validates this prefix before parsing any credential fields.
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

    public static class LobbyAdmissionSerialization
    {
        public static void WriteLanChallenge(this NetworkWriter writer, LanChallenge value)
        { writer.WriteString(value.Nonce); writer.WriteString(value.HostUserId); }
        public static LanChallenge ReadLanChallenge(this NetworkReader reader)
        {
            try
            {
                if (TryReadBoundedString(reader, 97, out var nonce) && TryReadBoundedString(reader, 97, out var hostUserId))
                    return new LanChallenge { Nonce = nonce, HostUserId = hostUserId };
            }
            catch (ArgumentException) { }
            // Never let malformed presentation bytes trigger Mirror's raw-buffer exception logger.
            reader.Position = reader.Capacity;
            return default;
        }
        private static bool TryReadBoundedString(NetworkReader reader, int maxSize, out string value)
        {
            value = null;
            if (reader.Remaining < sizeof(ushort)) return false;
            var position = reader.Position;
            var size = reader.ReadUShort();
            if (size > maxSize || (size > 0 && reader.Remaining < size - 1)) return false;
            reader.Position = position;
            value = reader.ReadString();
            return true;
        }
        public static void WriteLobbyAdmission(this NetworkWriter writer, LobbyAdmissionRequest value)
        {
            writer.Write(value.Version); writer.WriteString(value.RoomCode); writer.WriteString(value.RoomInstanceId);
            writer.WriteString(value.AdmissionTicket); writer.Write(value.AllocationGeneration);
        }
        public static LobbyAdmissionRequest ReadLobbyAdmission(this NetworkReader reader)
        {
            var version = 0;
            try
            {
                if (reader.Remaining < sizeof(int)) return InvalidLobby(reader, version);
                version = reader.Read<int>();
                if (version != LobbyAdmissionRequest.CurrentVersion) return InvalidLobby(reader, version);
                return new LobbyAdmissionRequest { Version = version, RoomCode = reader.ReadString(), RoomInstanceId = reader.ReadString(),
                    AdmissionTicket = reader.ReadString(), AllocationGeneration = reader.Read<ulong>() };
            }
            catch (Exception error) when (error is EndOfStreamException || error is OverflowException || error is ArgumentException)
            { return InvalidLobby(reader, 0); }
        }
        public static void WriteDedicatedAdmission(this NetworkWriter writer, DedicatedRoomAdmissionRequest value)
        {
            writer.Write(value.ProtocolVersion); writer.Write(value.Claim.Version);
            writer.WriteString(value.Claim.RoomInstanceId); writer.WriteString(value.Claim.RequestId); writer.WriteString(value.Claim.RoomOwnerKey);
            writer.WriteString(value.AdmissionTicket); writer.Write(value.AllocationGeneration);
        }
        public static DedicatedRoomAdmissionRequest ReadDedicatedAdmission(this NetworkReader reader)
        {
            var version = 0;
            try
            {
                if (reader.Remaining < sizeof(int)) return InvalidDedicated(reader, version);
                version = reader.Read<int>();
                if (version != LobbyAdmissionRequest.CurrentVersion) return InvalidDedicated(reader, version);
                var claim = new SmallArena.Protocol.RoomOwnerClaim { Version = reader.Read<int>(), RoomInstanceId = reader.ReadString(),
                    RequestId = reader.ReadString(), RoomOwnerKey = reader.ReadString() };
                return new DedicatedRoomAdmissionRequest { ProtocolVersion = version, Claim = claim,
                    AdmissionTicket = reader.ReadString(), AllocationGeneration = reader.Read<ulong>() };
            }
            catch (Exception error) when (error is EndOfStreamException || error is OverflowException || error is ArgumentException)
            { return InvalidDedicated(reader, 0); }
        }
        private static LobbyAdmissionRequest InvalidLobby(NetworkReader reader, int version)
        {
            // Mirror's generic exception logger includes the raw packet: never propagate credential parse failures.
            reader.Position = reader.Capacity;
            return new LobbyAdmissionRequest { Version = version };
        }
        private static DedicatedRoomAdmissionRequest InvalidDedicated(NetworkReader reader, int version)
        {
            reader.Position = reader.Capacity;
            return new DedicatedRoomAdmissionRequest { ProtocolVersion = version };
        }
    }
}
