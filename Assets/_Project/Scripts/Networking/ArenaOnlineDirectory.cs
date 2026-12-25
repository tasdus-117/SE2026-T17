using System;
using Mirror;
using SmallArena.Domain;

namespace SmallArena.Networking
{
    public sealed partial class ArenaNetworkManager
    {
        private DirectoryConnectionOptions directoryOptions;
        private DirectoryExchange directoryExchange;
        private bool pendingDirectoryAction, lobbyAdmitted;
        private RoomResolvedEndpoint expectedJoinEndpoint;
        public Func<bool> ServerDirectoryIdle;
        public Func<byte[], double, bool> ServerArmOwnerLease;
        public RoomSessionMode DirectoryMode { get; private set; } = RoomSessionMode.Lan;
        public RoomSessionMode ActiveSessionMode { get; private set; } = RoomSessionMode.Offline;
        public string ClientDirectoryUrl => directoryOptions?.Url ?? ArenaLaunchOptions.ReadProcessOptions().Directory.Url;
        public Func<Action<DirectoryRoomDto, RoomJoinFailureReason>, Action> ClientAllocateRoom;
        public Func<string, bool, Action<DirectoryRoomDto, RoomJoinFailureReason>, Action> ClientAllocateRoomWithOptions;
        public Func<string, string, Action<DirectoryRoomDto, RoomJoinFailureReason>, Action> ClientJoinTicket;
        public Func<string> ClientOnlineError;
        private Action cancelAuthenticatedRoomRequest;
        public bool OnlineConfigured => !string.IsNullOrEmpty(directoryOptions?.Url);
        public bool DirectoryBusy => pendingDirectoryAction || NetworkClient.active && !lobbyAdmitted
            || roomDirectory is HttpRoomDirectoryService http && http.Busy;
        public bool DirectoryRefreshing => roomDirectory is HttpRoomDirectoryService http && http.IsRefreshing;
        public string DirectoryStatus => ConnectionStatus;
        public string DirectoryListStatus => (roomDirectory as HttpRoomDirectoryService)?.ListStatus ?? "";
        private bool DirectoryShutdownPending => (roomDirectory as HttpRoomDirectoryService)?.ShutdownPending == true;

        public void ConfigureOnlineDirectory(string url, DirectoryExchange exchange = null)
        {
            if (NetworkServer.active || NetworkClient.active) throw new InvalidOperationException("Configure before joining a session.");
            directoryOptions = DirectoryConnectionOptions.Read(new[] { "--directory-url", url }); directoryExchange = exchange;
        }
        public bool SelectDirectoryMode(RoomSessionMode mode)
        {
            if (mode == RoomSessionMode.Offline || NetworkServer.active || NetworkClient.active) return false;
            if (DirectoryMode == mode) return true;
            CancelRoomCodeJoin();
            if (roomDirectory is HttpRoomDirectoryService old) old.Changed -= DirectoryChanged;
            roomDirectory?.Dispose(); roomDirectory = null;
            DirectoryMode = mode; browserFingerprint = ""; ConnectionStatus = "";
            if (mode == RoomSessionMode.Online && OnlineConfigured)
            {
                var http = new HttpRoomDirectoryService(directoryOptions.Url, exchange: directoryExchange);
                http.Changed += DirectoryChanged; roomDirectory = http;
            }
            return true;
        }
        private void DirectoryChanged() { RoomChanged?.Invoke(); RoomsDiscovered?.Invoke(); }
        private void DirectoryFailed(RoomJoinFailureReason failure, bool authenticatedAction = false)
        { pendingDirectoryAction = false; ConnectionStatus = authenticatedAction ? ClientOnlineError?.Invoke() : null;
            if (string.IsNullOrEmpty(ConnectionStatus)) ConnectionStatus = RoomBrowserState.FailureText(failure); DirectoryChanged(); }
        private void AllocateOnlineRoom(string roomName = null, bool isPublic = true)
        {
            if (NetworkServer.active || NetworkClient.active || DirectoryBusy) return;
            if (!(Directory() is HttpRoomDirectoryService http)) { DirectoryFailed(RoomJoinFailureReason.ServiceUnavailable); return; }
            if (ClientAllocateRoomWithOptions == null && ClientAllocateRoom == null) { DirectoryFailed(RoomJoinFailureReason.Unauthorized); return; }
            var attempt = ++joinAttempt; pendingDirectoryAction = true; ConnectionStatus = "Creating Online room...";
            Action<DirectoryRoomDto, RoomJoinFailureReason> onAllocated = (room, failure) =>
            {
                if (attempt != joinAttempt || DirectoryMode != RoomSessionMode.Online || NetworkClient.active || NetworkServer.active)
                { if (room != null) room.admissionTicket = room.ownerKey = null; return; }
                cancelAuthenticatedRoomRequest = null;
                if (failure != RoomJoinFailureReason.None) { DirectoryFailed(failure, true); return; }
                try
                {
                    if (room == null || !isPublic && room.visibility != "private") throw new ArgumentException("Unsupported room visibility.");
                    IsRoomPublic = room.IsPublicRoom;
                    CurrentRoomName = string.IsNullOrWhiteSpace(room.roomName) ? "Small Arena" : room.roomName;
                    JoinDedicatedRoom(room.Endpoint(), room.ownerKey, room.admissionTicket, room.allocationGeneration);
                }
                catch (Exception error) when (error is InvalidOperationException || error is ArgumentException || error is System.Net.Sockets.SocketException)
                {
                    if (NetworkClient.active) StopClient();
                    DirectoryFailed(RoomJoinFailureReason.ServiceUnavailable);
                }
                finally { if (room != null) room.ownerKey = room.admissionTicket = null; }
            };
            var cancel = ClientAllocateRoomWithOptions != null
                ? ClientAllocateRoomWithOptions(roomName, isPublic, onAllocated)
                : ClientAllocateRoom(onAllocated);
            if (pendingDirectoryAction && !NetworkClient.active) cancelAuthenticatedRoomRequest = cancel;
        }
        private void ResolveOnlineRoom(string code, Action<RoomJoinFailureReason> completed)
        {
            if (NetworkClient.active || NetworkServer.active || DirectoryBusy) { completed(RoomJoinFailureReason.ServiceUnavailable); return; }
            if (!(Directory() is HttpRoomDirectoryService http)) { completed(RoomJoinFailureReason.ServiceUnavailable); return; }
            var attempt = ++joinAttempt; pendingDirectoryAction = true; ConnectionStatus = "Finding Online room...";
            http.ResolveByCode(code, result =>
            {
                if (attempt != joinAttempt || DirectoryMode != RoomSessionMode.Online || NetworkClient.active || NetworkServer.active) return;
                if (!result.Success) { DirectoryFailed(result.FailureReason); completed(result.FailureReason); return; }
                if (ClientJoinTicket == null) { DirectoryFailed(RoomJoinFailureReason.Unauthorized); completed(RoomJoinFailureReason.Unauthorized); return; }
                var cancel = ClientJoinTicket(result.Endpoint.RoomInstanceId, code, (room, failure) =>
                {
                    if (attempt != joinAttempt || DirectoryMode != RoomSessionMode.Online || NetworkClient.active || NetworkServer.active)
                    { if (room != null) room.admissionTicket = room.ownerKey = null; return; }
                    cancelAuthenticatedRoomRequest = null;
                    if (failure != RoomJoinFailureReason.None) { DirectoryFailed(failure, true); completed(failure); return; }
                    try
                    {
                        if (room.roomId != result.Endpoint.RoomInstanceId) { DirectoryFailed(RoomJoinFailureReason.ProtocolMismatch); completed(RoomJoinFailureReason.ProtocolMismatch); return; }
                        IsRoomPublic = room.IsPublicRoom;
                        CurrentRoomName = string.IsNullOrWhiteSpace(room.roomName) ? "Small Arena" : room.roomName;
                        JoinAuthenticatedRoom(room.Endpoint(), room.admissionTicket, room.allocationGeneration); completed(RoomJoinFailureReason.None);
                    }
                    finally { room.admissionTicket = room.ownerKey = null; }
                });
                if (pendingDirectoryAction && !NetworkClient.active) cancelAuthenticatedRoomRequest = cancel;
            });
        }
        private void JoinResolvedRoom(RoomResolvedEndpoint endpoint)
        {
            if (!CanEnterRoom(DirectoryMode == RoomSessionMode.Online)) return;
            if (!(transport is PortTransport port)) throw new InvalidOperationException("Port-based transport required.");
            ConfigureRoom(); expectedDirectoryRoom = endpoint.RoomInstanceId; expectedDirectoryCode = endpoint.RoomCode;
            expectedJoinEndpoint = endpoint; lobbyAdmitted = false; ActiveSessionMode = DirectoryMode;
            networkAddress = endpoint.Host; port.Port = endpoint.Port;
            ConnectionStatus = "Connecting..."; StartClient(); RoomChanged?.Invoke();
        }
        private void InvalidateFailedAdmission()
        {
            if (!lobbyAdmitted && expectedJoinEndpoint != null && !IsReconnecting)
            {
                roomDirectory?.Invalidate(expectedJoinEndpoint); expectedJoinEndpoint = null;
                RoomsDiscovered?.Invoke();
            }
        }
        private void ConfigureDedicatedDirectory(DirectoryConnectionOptions options)
        {
            directoryOptions = options;
            if (string.IsNullOrEmpty(options?.Url)) return;
            DirectoryMode = RoomSessionMode.Online;
            var reporter = new DedicatedRoomDirectoryReporter(options, () => ServerDirectoryIdle?.Invoke() == true,
                () => ServerOwnerClaimPending?.Invoke() == true, (verifier, seconds) => ServerArmOwnerLease?.Invoke(verifier, seconds) == true,
                exchange: directoryExchange, allocationChanged: (id, generation) =>
                { if (id == RoomInstanceId) ServerAllocationGeneration = generation; },
                allocationMetadataChanged: (id, isPublic, roomName) =>
                {
                    if (id != RoomInstanceId) return;
                    IsRoomPublic = isPublic;
                    if (!string.IsNullOrWhiteSpace(roomName)) hostedRoomName = CurrentRoomName = roomName;
                });
            SetRoomDirectoryService(new HttpRoomDirectoryService(options.Url, reporter: reporter));
        }
    }
}
