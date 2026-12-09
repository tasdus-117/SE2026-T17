using System;
using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    public sealed class HttpRoomDirectoryService : IRoomDirectoryService
    {
        private readonly DirectoryHttpClient http;
        private readonly RoomDirectory cache;
        private readonly Func<double> now;
        private readonly Dictionary<string, RoomResolvedEndpoint> known = new Dictionary<string, RoomResolvedEndpoint>();
        private readonly DedicatedRoomDirectoryReporter reporter;
        private long revision;
        private int generation;
        private bool disposed, listPending, actionPending;
        public event Action Changed;
        public bool IsAvailable => !disposed && LastFailure == RoomJoinFailureReason.None;
        public bool Busy => actionPending;
        public bool IsRefreshing => listPending;
        public int PendingReleaseCount => reporter?.PendingReleaseCount ?? 0;
        public bool ShutdownPending => reporter?.ShutdownPending == true;
        public RoomJoinFailureReason LastFailure { get; private set; }
        public string Status => RoomBrowserState.FailureText(LastFailure);
        public string ListStatus { get; private set; } = "";
        public HttpRoomDirectoryService(string url, Func<double> clock = null, DirectoryExchange exchange = null, DedicatedRoomDirectoryReporter reporter = null)
        {
            now = clock ?? (() => Time.realtimeSinceStartupAsDouble); cache = new RoomDirectory(now, 15);
            http = new DirectoryHttpClient(url, exchange: exchange); this.reporter = reporter;
        }
        public void PublishRoom(RoomListingInfo listing, RoomResolvedEndpoint endpoint) => reporter?.Publish(listing, endpoint);
        public void ReleaseAdmission(DirectoryAdmissionReleaseDto receipt) => reporter?.ReleaseAdmission(receipt);
        public void RemoveRoom(string roomInstanceId) => reporter?.Remove(roomInstanceId);
        public void Tick() { if (!disposed) { http.Tick(); reporter?.Tick(); } }
        public IReadOnlyList<RoomListingInfo> GetPublicRooms() => cache.GetPublicRooms();
        public RoomJoinResolution ResolveRoomCode(string rawCode) => cache.ResolveRoomCode(rawCode);
        public void Invalidate(RoomResolvedEndpoint endpoint) { cache.Invalidate(endpoint); Changed?.Invoke(); }
        private RoomJoinFailureReason Failure(long status, string text)
        {
            string code = null;
            try { code = JsonUtility.FromJson<DirectoryErrorDto>(text)?.code; } catch (ArgumentException) { }
            return DirectoryFailure.Map(status, code);
        }
        public void Refresh()
        {
            if (disposed || reporter != null || listPending) return;
            listPending = true; var epoch = generation; Changed?.Invoke();
            http.Send("GET", "/v1/rooms", null, (status, text) =>
            {
                if (disposed || epoch != generation) return;
                listPending = false;
                if (status != 200) LastFailure = Failure(status, text);
                else
                {
                    try
                    {
                        var list = JsonUtility.FromJson<DirectoryListDto>(text)?.rooms;
                        if (list == null || list.Length > 64) throw new ArgumentException();
                        var accepted = new Dictionary<string, RoomResolvedEndpoint>();
                        foreach (var room in list) { if (room == null) throw new ArgumentException(); var endpoint = room.Endpoint(); _ = room.Listing(); accepted.Add(endpoint.RoomInstanceId, endpoint); }
                        foreach (var entry in known) if (!accepted.ContainsKey(entry.Key)) cache.Invalidate(entry.Value);
                        known.Clear();
                        foreach (var room in list) { var endpoint = room.Endpoint(); known.Add(endpoint.RoomInstanceId, endpoint); cache.PublishRoom(room.Listing(), endpoint, ++revision); }
                        LastFailure = RoomJoinFailureReason.None;
                    }
                    catch (ArgumentException) { LastFailure = RoomJoinFailureReason.ProtocolMismatch; }
                }
                ListStatus = RoomBrowserState.FailureText(LastFailure);
                Changed?.Invoke();
            });
        }
        public void ResolveByCode(string rawCode, Action<RoomJoinResolution> completed)
        {
            var code = RoomCodeGenerator.Normalize(rawCode);
            if (!RoomCodeGenerator.IsValid(code)) { completed(new RoomJoinResolution(RoomJoinFailureReason.InvalidCodeFormat)); return; }
            RequestRoom("GET", "/v1/rooms/code/" + code, null, (room, failure) =>
            {
                if (failure != RoomJoinFailureReason.None) completed(new RoomJoinResolution(failure));
                else completed(new RoomJoinResolution(RoomJoinFailureReason.None, room.Listing(), room.Endpoint()));
            });
        }
        public void AllocateOnlineRoom(Action<DirectoryRoomDto, RoomJoinFailureReason> completed)
            => RequestRoom("POST", "/v1/rooms/allocate", "{\"protocolVersion\":5}", completed);
        private void RequestRoom(string method, string path, string body, Action<DirectoryRoomDto, RoomJoinFailureReason> completed)
        {
            if (disposed || actionPending) { completed(null, RoomJoinFailureReason.ServiceUnavailable); return; }
            actionPending = true; var epoch = generation; Changed?.Invoke();
            http.Send(method, path, body, (status, text) =>
            {
                if (disposed || generation != epoch) return;
                actionPending = false; DirectoryRoomDto room = null;
                LastFailure = status == 200 ? RoomJoinFailureReason.None : Failure(status, text);
                if (LastFailure == RoomJoinFailureReason.None)
                {
                    try
                    {
                        room = JsonUtility.FromJson<DirectoryRoomDto>(text); _ = room.Listing();
                        if (method == "POST" && (room.ownerKey == null || room.ownerKey.Length != 43 || room.expiresInSeconds <= 0)) throw new ArgumentException();
                        cache.PublishRoom(room.Listing(), room.Endpoint(), ++revision);
                    }
                    catch (Exception error) when (error is ArgumentException || error is NullReferenceException) { LastFailure = RoomJoinFailureReason.ProtocolMismatch; }
                }
                completed(room, LastFailure); Changed?.Invoke();
            }, method == "POST" ? 12 : 5);
        }
        public void CancelPending()
        {
            generation++; http.Dispose(); listPending = actionPending = false;
        }
        public void Dispose() { if (disposed) return; disposed = true; generation++; http.Dispose(); reporter?.Dispose(); }
    }
}
