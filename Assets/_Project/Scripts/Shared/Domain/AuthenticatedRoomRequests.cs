using System;
using System.Threading;
using System.Threading.Tasks;

namespace SmallArena.Domain
{
    public class AuthenticatedRoomRequests
    {
        private readonly AuthSessionCoordinator auth;
        private readonly IClientAuthHttp http;
        public AuthenticatedRoomRequests(AuthSessionCoordinator auth, IClientAuthHttp http) { this.auth = auth; this.http = http; }
        public Task<DirectoryRoomDto> AllocateRoomAsync(CancellationToken cancellation = default)
            => AllocateRoomAsync(null, true, cancellation);
        public async Task<DirectoryRoomDto> AllocateRoomAsync(string roomName, bool isPublic, CancellationToken cancellation = default)
        {
            // One key per user action, preserved by the coordinator's single 401 retry.
            var trimmed = string.IsNullOrWhiteSpace(roomName) ? "" : roomName.Trim();
            if (trimmed.Length > 0 && AuthInputValidator.ValidateRoomName(trimmed).Length > 0) throw new ArgumentException("Room name must be 1-32 characters.");
            var payload = new DirectoryAllocateRequest { visibility = isPublic ? "public" : "private", roomName = trimmed };
            var response = await auth.SendAuthenticatedAsync("POST", "/v1/rooms/allocate", payload, Guid.NewGuid().ToString("N"), cancellation);
            var room = http.Read<DirectoryRoomDto>(response.Body);
            try
            {
                if (room == null || room.ownerKey?.Length != 43 || room.admissionTicket?.Length != 43 || room.allocationGeneration == 0
                    || room.expiresInSeconds <= 0 || !isPublic && room.visibility != "private") throw new ArgumentException();
                _ = room.Endpoint(); return room;
            }
            catch (ArgumentException)
            { if (room != null) room.ownerKey = room.admissionTicket = null; throw new ClientServiceException(503, "invalid_room_response"); }
        }
        public Task<DirectoryRoomDto> RequestJoinTicketAsync(string roomId, CancellationToken cancellation = default)
            => RequestJoinTicketAsync(roomId, null, cancellation);
        public async Task<DirectoryRoomDto> RequestJoinTicketAsync(string roomId, string roomCode, CancellationToken cancellation = default)
        {
            if (!Guid.TryParseExact(roomId, "N", out _)) throw new ArgumentException("Invalid room identity.");
            var code = roomCode == null ? null : RoomCodeGenerator.Normalize(roomCode);
            if (code != null && !RoomCodeGenerator.IsValid(code)) throw new ArgumentException("Invalid room code.");
            var response = await auth.SendAuthenticatedAsync("POST", "/v1/rooms/" + roomId + "/tickets",
                code == null ? new DirectoryProtocolRequest() : new DirectoryTicketRequest { roomCode = code }, cancellation: cancellation);
            var ticket = http.Read<DirectoryTicketDto>(response.Body);
            try
            {
                if (ticket?.room == null || ticket.room.roomId != roomId || ticket.ticket?.Length != 43 || ticket.allocationGeneration == 0
                    || ticket.expiresInSeconds <= 0 || ticket.expiresInSeconds > 30) throw new ArgumentException();
                _ = ticket.room.Endpoint();
                ticket.room.admissionTicket = ticket.ticket; ticket.room.allocationGeneration = ticket.allocationGeneration;
                return ticket.room;
            }
            catch (ArgumentException) { throw new ClientServiceException(503, "invalid_ticket_response"); }
            finally { if (ticket != null) ticket.ticket = null; }
        }
    }
}
