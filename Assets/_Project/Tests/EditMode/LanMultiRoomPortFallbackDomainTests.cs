using System;
using System.Linq;
using System.Net.Sockets;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class LanMultiRoomPortFallbackDomainTests
    {
        [Test]
        public void GuiCandidatesAreBounded_ExplicitAndFixturePortsRemainDeterministic()
        {
            Assert.That(LanHostPortFallback.Candidates(7777, true), Is.EqualTo(Enumerable.Range(7777, 8).Select(p => (ushort)p)));
            Assert.That(LanHostPortFallback.IsEnabled(7777, true, false), Is.True);
            Assert.That(LanHostPortFallback.IsEnabled(7777, true, true), Is.False);
            Assert.That(LanHostPortFallback.IsEnabled(7777, false, false), Is.False);
            Assert.That(LanHostPortFallback.IsEnabled(50000, true, false), Is.False);
            Assert.That(LanHostPortFallback.Candidates(7777, false), Is.EqualTo(new ushort[] { 7777 }));
            Assert.That(LanHostPortFallback.Candidates(50000, false), Is.EqualTo(new ushort[] { 50000 }));
            Assert.That(LanHostPortFallback.ExhaustedError, Does.Contain("7777-7784"));
        }
        [TestCase(SocketError.AddressAlreadyInUse, true)]
        [TestCase(SocketError.AccessDenied, false)]
        [TestCase(SocketError.AddressNotAvailable, false)]
        [TestCase(SocketError.NetworkDown, false)]
        public void RetryOnlyForAddressAlreadyInUse(SocketError error, bool retry)
        {
            Assert.That(LanHostPortFallback.ShouldRetry(error, true, 0), Is.EqualTo(retry));
            Assert.That(LanHostPortFallback.ShouldRetry(error, false, 0), Is.False);
            Assert.That(LanHostPortFallback.ShouldRetry(error, true, 7), Is.False);
        }
        [TestCase(4)] [TestCase(8)]
        public void SameIpRoomsKeepIndependentEndpointsRevisionsAndExpiry(int count)
        {
            var time = 0.0; var directory = new RoomDirectory(() => time);
            var rooms = Enumerable.Range(0, count).Select(i => new RoomResolvedEndpoint("127.0.0.1", (ushort)(7777 + i), "AAA23" + (char)('2' + i), (i + 1).ToString("x32"))).ToArray();
            foreach (var room in rooms) directory.PublishRoom(new RoomListingInfo(room.RoomCode, "LAN", "Host", 1), room, 1);
            Assert.That(directory.GetPublicRooms().Count, Is.EqualTo(count));
            foreach (var room in rooms) Assert.That(directory.ResolveRoomCode(room.RoomCode).Endpoint.Port, Is.EqualTo(room.Port));
            time = 3;
            foreach (var room in rooms.Skip(1)) directory.PublishRoom(new RoomListingInfo(room.RoomCode, "LAN", "Host", 2), room, 2);
            directory.RemoveRoom(rooms[1].RoomInstanceId, 3);
            time = 6;
            Assert.That(directory.ResolveRoomCode(rooms[0].RoomCode).Success, Is.False);
            Assert.That(directory.ResolveRoomCode(rooms[1].RoomCode).Success, Is.False);
            Assert.That(directory.GetPublicRooms().Count, Is.EqualTo(count - 2));
            foreach (var room in rooms.Skip(2)) Assert.That(directory.ResolveRoomCode(room.RoomCode).Endpoint.RoomInstanceId, Is.EqualTo(room.RoomInstanceId));
            time = 9; Assert.That(directory.GetPublicRooms(), Is.Empty);
        }
    }
}
