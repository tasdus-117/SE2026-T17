using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SmallArena.Domain
{
    /// <summary>Isolated directory for loopback fixtures; no sockets or shared process-global cache.</summary>
    public sealed class InMemoryRoomDirectoryService : IRoomDirectoryService
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly RoomDirectory cache;
        private RoomListingInfo hosted;
        private RoomResolvedEndpoint endpoint;
        private long revision;
        public bool IsAvailable { get; private set; } = true;
        public InMemoryRoomDirectoryService() { cache = new RoomDirectory(() => clock.Elapsed.TotalSeconds); }
        public void PublishRoom(RoomListingInfo listing, RoomResolvedEndpoint location)
        { hosted = listing; endpoint = location; cache.PublishRoom(listing, location, ++revision); }
        public void RemoveRoom(string id) { if (endpoint?.RoomInstanceId == id) { cache.RemoveRoom(id, ++revision); hosted = null; endpoint = null; } }
        public void Tick() { if (IsAvailable && hosted != null) cache.PublishRoom(hosted, endpoint, ++revision); }
        public void Refresh() => Tick();
        public IReadOnlyList<RoomListingInfo> GetPublicRooms() { Tick(); return cache.GetPublicRooms(); }
        public RoomJoinResolution ResolveRoomCode(string rawCode) { Tick(); return cache.ResolveRoomCode(rawCode); }
        public void Invalidate(RoomResolvedEndpoint location) => cache.Invalidate(location);
        public void Dispose() { IsAvailable = false; hosted = null; endpoint = null; }
    }
}
