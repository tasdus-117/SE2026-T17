using System;

namespace SmallArena.Domain
{
    public sealed class DirectoryConnectionOptions
    {
        public string Url { get; private set; }
        public string Token { get; private set; }
        public string PublicHost { get; private set; }
        public static DirectoryConnectionOptions Read(string[] arguments, Func<string, string> environment = null, string defaultUrl = "")
        {
            string Value(string flag, string variable, string fallback = "")
            {
                var value = environment?.Invoke(variable) ?? fallback;
                for (var i = 0; i < arguments.Length; i++) if (arguments[i] == flag)
                {
                    if (++i >= arguments.Length || string.IsNullOrWhiteSpace(arguments[i]) || arguments[i].StartsWith("--", StringComparison.Ordinal))
                        throw new ArgumentException(flag + " requires a value.");
                    value = arguments[i];
                }
                return value;
            }
            var result = new DirectoryConnectionOptions { Url = Value("--directory-url", "SMALLARENA_DIRECTORY_URL", defaultUrl),
                Token = Value("--directory-token", "SMALLARENA_DIRECTORY_TOKEN"), PublicHost = Value("--public-host", "SMALLARENA_PUBLIC_HOST", "127.0.0.1") };
            if (result.Url != "" && (!Uri.TryCreate(result.Url, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/"
                || uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
                throw new ArgumentException("Directory URL must use HTTPS (HTTP is allowed only on loopback).");
            result.Url = result.Url.TrimEnd('/');
            if (result.Token.Length > 512 || result.Token.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) throw new ArgumentException("Invalid directory credential.");
            if (Uri.CheckHostName(result.PublicHost) == UriHostNameType.Unknown) throw new ArgumentException("Invalid public host.");
            return result;
        }
    }

    [Serializable] public sealed class DirectoryRoomDto
    {
        public string roomId, roomCode, roomName, host, state, ownerKey, admissionTicket;
        public ulong allocationGeneration;
        public int port, currentPlayers, maxPlayers, protocolVersion, expiresInSeconds;
        public RoomResolvedEndpoint Endpoint()
        {
            if (protocolVersion != 5 || maxPlayers != 4 || port <= 0 || port > ushort.MaxValue) throw new ArgumentException("Invalid directory protocol/endpoint.");
            return new RoomResolvedEndpoint(host, (ushort)port, roomCode, roomId);
        }
        public RoomListingInfo Listing()
        {
            _ = Endpoint();
            if (state != "WaitingForPlayers" && state != "Countdown" && state != "InProgress" && state != "Ended") throw new ArgumentException("Invalid room state.");
            return new RoomListingInfo(roomCode, roomName, "Leader", currentPlayers, state == "WaitingForPlayers" ? RoomDirectoryPhase.Lobby : RoomDirectoryPhase.InMatch);
        }
    }
    [Serializable] public sealed class DirectoryListDto { public DirectoryRoomDto[] rooms; }
    [Serializable] public sealed class DirectoryErrorDto { public string code; }
    [Serializable] public sealed class DirectoryHeartbeatDto { public bool allocated; public string ownerKeyVerifier; public long leaseExpiresAtUtc; public ulong allocationGeneration; }
    [Serializable] public sealed class DirectoryRegistrationDto
    {
        public string roomId, roomCode, roomName, host, state;
        public int port, currentPlayers, maxPlayers = 4, protocolVersion = 5;
        public bool ownerPending;
    }
    [Serializable] public sealed class DirectoryAdmissionReleaseDto { public string ticketHash, admissionAttemptId; public ulong allocationGeneration; }
    [Serializable] public sealed class DirectoryAckDto { public string ownerKeyVerifier; }

    public static class DirectoryFailure
    {
        public static RoomJoinFailureReason Map(long status, string code)
        {
            if (code == "no_available_rooms") return RoomJoinFailureReason.NoCapacity;
            if (status == 401 || status == 403) return RoomJoinFailureReason.Unauthorized;
            if (code == "protocol_mismatch") return RoomJoinFailureReason.ProtocolMismatch;
            if (code == "room_full") return RoomJoinFailureReason.RoomFull;
            if (code == "match_already_in_progress") return RoomJoinFailureReason.MatchAlreadyInProgress;
            if (code == "invalid_code_format") return RoomJoinFailureReason.InvalidCodeFormat;
            if (status == 404) return RoomJoinFailureReason.RoomNotFound;
            return RoomJoinFailureReason.ServiceUnavailable;
        }
    }
}
