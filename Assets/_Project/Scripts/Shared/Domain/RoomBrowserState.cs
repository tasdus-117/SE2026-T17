using System;
using System.Collections.Generic;
using System.Linq;

namespace SmallArena.Domain
{
    /// <summary>Engine-free presentation state; directory/admission decisions remain authoritative.</summary>
    public sealed class RoomBrowserState : IDisposable
    {
        private readonly IRoomBrowserPort port;
        private int generation;
        private double nextRefresh;
        public bool Visible { get; private set; }
        private bool actionBusy;
        private string reportedStatus = "";
        public bool Busy => actionBusy || port.DirectoryBusy;
        public bool IsRefreshing => port.DirectoryRefreshing;
        public string ListStatus => port.DirectoryListStatus;
        public string Status { get; private set; } = "";
        public IReadOnlyList<RoomListingInfo> Rooms { get; private set; } = Array.Empty<RoomListingInfo>();
        public event Action Changed;
        public RoomBrowserState(IRoomBrowserPort port)
        {
            this.port = port ?? throw new ArgumentNullException(nameof(port));
            port.RoomsDiscovered += ReadRooms;
        }
        public void Show(double now)
        {
            if (Visible) return;
            Visible = true; actionBusy = false; Status = ""; nextRefresh = now + 2;
            port.SetBrowsing(true); Refresh();
        }
        public void Hide()
        {
            if (!Visible) return;
            Visible = false; actionBusy = false; generation++;
            port.CancelRoomCodeJoin(); port.SetBrowsing(false);
        }
        public void Tick(double now)
        {
            if (Visible && now >= nextRefresh) { nextRefresh = now + 2; Refresh(); }
        }
        public void Refresh()
        {
            if (!Visible) return;
            port.RefreshDiscoveredRooms(); ReadRooms();
        }
        private void ReadRooms()
        {
            if (!Visible) return;
            Rooms = port.GetDiscoveredPublicRooms().Where(r => r.IsPublic).OrderBy(r => r.RoomCode, StringComparer.Ordinal).Take(64).ToArray();
            Changed?.Invoke();
        }
        public static bool CanJoin(RoomListingInfo room) => room != null && room.Phase == RoomDirectoryPhase.Lobby && room.CurrentPlayers < room.MaxPlayers;
        public static string FailureText(RoomJoinFailureReason reason)
        {
            switch (reason)
            {
                case RoomJoinFailureReason.InvalidCodeFormat: return "Enter a valid 6-character room code (no 0, O, 1, I).";
                case RoomJoinFailureReason.RoomNotFound: return "Room not found. Refresh the list or check the code.";
                case RoomJoinFailureReason.RoomFull: return "Cannot join: Room is full (4/4). Refresh to find another room.";
                case RoomJoinFailureReason.MatchAlreadyInProgress: return "The match is already in progress. Choose another room or wait for the lobby.";
                case RoomJoinFailureReason.DirectoryUnavailable: return "Room directory unavailable. Check your connection and try again.";
                case RoomJoinFailureReason.NoCapacity: return "No dedicated rooms available. Try Create Room again later or join an existing room.";
                case RoomJoinFailureReason.ServiceUnavailable: return "Online room service unavailable or timed out. Check your connection and try again.";
                case RoomJoinFailureReason.Unauthorized: return "Sign in to create or join Online rooms. Offline, LAN and Direct Connect remain available.";
                case RoomJoinFailureReason.ProtocolMismatch: return "Room service and game versions are incompatible. Update the game or choose LAN.";
                default: return "";
            }
        }
        public void Join(string rawCode)
        {
            if (!Visible || Busy) return;
            var code = RoomCodeGenerator.Normalize(rawCode);
            if (!RoomCodeGenerator.IsValid(code))
            { Status = FailureText(RoomJoinFailureReason.InvalidCodeFormat); Changed?.Invoke(); return; }
            reportedStatus = ""; actionBusy = true; Status = "Finding room..."; var attempt = ++generation; Changed?.Invoke();
            port.JoinRoomByCode(code, result =>
            {
                if (!Visible || attempt != generation) return;
                actionBusy = result == RoomJoinFailureReason.None;
                Status = Busy ? "Connecting..." : !string.IsNullOrEmpty(port.DirectoryStatus) ? port.DirectoryStatus : FailureText(result); Changed?.Invoke();
            });
        }
        public void Host() => Host(null, true);
        public void Host(string roomName, bool isPublic = true)
        {
            if (!Visible || Busy) return;
            var name = string.IsNullOrWhiteSpace(roomName) ? null : roomName.Trim();
            if (name != null && AuthInputValidator.ValidateRoomName(name).Length > 0)
            { Status = AuthInputValidator.ValidateRoomName(name); Changed?.Invoke(); return; }
            reportedStatus = ""; actionBusy = true; Status = "Creating room..."; Changed?.Invoke();
            port.StartHostedRoom(name, isPublic);
        }
        public void JoinDirect(string host, string portText)
        {
            if (!Visible || Busy) return;
            var number = (ushort)7777;
            if (string.IsNullOrWhiteSpace(host) || Uri.CheckHostName(host.Trim()) == UriHostNameType.Unknown
                || !string.IsNullOrWhiteSpace(portText) && (!ushort.TryParse(portText.Trim(), out number) || number == 0))
            { Status = "Enter a valid Host/IP and Port (1-65535; default 7777)."; Changed?.Invoke(); return; }
            reportedStatus = ""; actionBusy = true; Status = "Connecting..."; generation++; Changed?.Invoke();
            port.JoinDirectRoom(host.Trim(), number);
        }
        public void ReportConnectionState(bool connecting, string status)
        {
            if (!Visible) return;
            actionBusy = connecting || port.DirectoryBusy;
            // Directory events also report an unchanged connection status. Do not replay it over a newer field error.
            if (!string.IsNullOrEmpty(status) && status != reportedStatus) Status = status;
            reportedStatus = status ?? "";
            Changed?.Invoke();
        }
        public void Dispose() { Hide(); port.RoomsDiscovered -= ReadRooms; }
    }
}
