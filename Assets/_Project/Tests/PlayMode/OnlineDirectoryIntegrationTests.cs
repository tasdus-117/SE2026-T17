#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    public sealed class OnlineDirectoryIntegrationTests : LobbyTestFixture
    {
        private sealed class Exchange
        {
            public readonly List<Action<long, string>> Replies = new List<Action<long, string>>();
            public readonly List<string> Paths = new List<string>();
            public int Aborts;
            public Action Send(string method, string path, string body, Action<long, string> reply)
            { Paths.Add(method + " " + path); Replies.Add(reply); return () => Aborts++; }
        }
        private static string Room(string id, int port = 7777, string key = null) => JsonUtility.ToJson(new DirectoryRoomDto {
            roomId = id, roomCode = "ABC234", roomName = "Online", host = "127.0.0.1", port = port, currentPlayers = 1,
            maxPlayers = 4, state = "WaitingForPlayers", protocolVersion = 5, ownerKey = key, expiresInSeconds = 50 });

        [Test]
        public void Reporter_ArmsBeforeAck_ReregistersAfterEviction_AndDrainsDelete()
        {
            var exchange = new Exchange(); var time = 0.0; var armed = false;
            var options = DirectoryConnectionOptions.Read(new[] { "--directory-url", "http://127.0.0.1:8080", "--public-host", "game.example.com" });
            using (var reporter = new DedicatedRoomDirectoryReporter(options, () => true, () => armed,
                (proof, seconds) => { Assert.That(proof.Length, Is.EqualTo(32)); Assert.That(seconds, Is.InRange(50.0, 60.0)); armed = true; return true; }, () => time, exchange.Send))
            {
                var endpoint = new RoomResolvedEndpoint("127.0.0.1", 7777, "ABC234", Guid.NewGuid().ToString("N"));
                reporter.Publish(new RoomListingInfo("ABC234", "Idle", "Server", 0), endpoint);
                reporter.Tick(); Assert.That(exchange.Paths.Last(), Is.EqualTo("POST /v1/rooms/register"));
                exchange.Replies.Last()(200, "{}"); reporter.Tick();
                Assert.That(exchange.Paths.Last(), Does.EndWith("/heartbeat"));
                exchange.Replies.Last()(200, JsonUtility.ToJson(new DirectoryHeartbeatDto { allocated = true,
                    ownerKeyVerifier = new string('a', 64), leaseExpiresAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000 }));
                Assert.That(armed, Is.True);
                Assert.That(exchange.Paths.Last(), Does.EndWith("/allocation-ack"));
                exchange.Replies.Last()(200, "{}"); time = 5; reporter.Tick();
                exchange.Replies.Last()(404, "{}"); reporter.Tick();
                Assert.That(exchange.Paths.Last(), Is.EqualTo("POST /v1/rooms/register"));
                exchange.Replies.Last()(200, "{}"); reporter.Remove(endpoint.RoomInstanceId);
                Assert.That(exchange.Paths.Last(), Is.EqualTo("DELETE /v1/rooms/" + endpoint.RoomInstanceId));
                Assert.That(reporter.ShutdownPending, Is.True);
                exchange.Replies.Last()(204, ""); Assert.That(reporter.ShutdownPending, Is.False);
            }
        }

        [UnityTest]
        public IEnumerator ConfiguredOnline_ListsRoomsAndBusySurvivesNativeDisconnectedStatus()
        {
            var exchange = new Exchange(); manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", exchange.Send);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>();
            hub.SelectOnline(); var screen = hub.GetComponent<MultiplayerHubView>();
            Assert.That(manager.DirectoryBusy, Is.True);
            hub.ReportConnectionState(false, "");
            Assert.That(screen.HostButton.interactable, Is.False);
            exchange.Replies.Last()(200, "{\"rooms\":[" + Room(Guid.NewGuid().ToString("N")) + "]}");
            Assert.That(screen.RowCount, Is.EqualTo(1));
            Assert.That(screen.HostButton.interactable, Is.True);
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            yield return null;
        }
        [UnityTest]
        public IEnumerator CancelledAllocate_IgnoresLateOwnerCredential_AndNeverStartsHostOrClient()
        {
            var exchange = new Exchange(); manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", exchange.Send);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            exchange.Replies.Last()(200, "{\"rooms\":[]}");
            hub.GetComponent<MultiplayerHubView>().HostButton.onClick.Invoke();
            Assert.That(exchange.Paths.Last(), Is.EqualTo("POST /v1/rooms/allocate"));
            var reply = exchange.Replies.Last();
            hub.SelectLan();
            reply(200, Room(Guid.NewGuid().ToString("N"), key: RoomOwnerKeyValidator.Generate()));
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            Assert.That(exchange.Aborts, Is.GreaterThan(0));
            Assert.That(manager.DirectoryMode, Is.EqualTo(RoomSessionMode.Lan));
            yield return null;
        }
        [UnityTest]
        public IEnumerator HttpCodeResolve_MapsFailureWithoutConnecting()
        {
            var exchange = new Exchange(); manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", exchange.Send);
            Assert.That(manager.SelectDirectoryMode(RoomSessionMode.Online), Is.True);
            var result = RoomJoinFailureReason.None;
            manager.JoinRoomByCode("abc234", failure => result = failure);
            Assert.That(exchange.Paths.Last(), Is.EqualTo("GET /v1/rooms/code/ABC234"));
            exchange.Replies.Last()(401, "{\"code\":\"unauthorized\"}");
            Assert.That(result, Is.EqualTo(RoomJoinFailureReason.Unauthorized));
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            yield return null;
        }
        [UnityTest]
        public IEnumerator PreAdmissionFailure_InvalidatesExactEpoch_AndPreservesNewerRoom()
        {
            var directory = new InMemoryRoomDirectoryService(); manager.SetRoomDirectoryService(directory);
            ushort port; using (var socket = new UdpClient(0)) port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
            var old = new RoomResolvedEndpoint("127.0.0.1", port, "ABC234", Guid.NewGuid().ToString("N"));
            directory.PublishRoom(new RoomListingInfo("ABC234", "Old", "Host", 1), old);
            manager.transport = manager.GetComponents<Transport>().Single(t => t != transport); manager.transport.enabled = true; Transport.active = manager.transport;
            Assert.That(manager.TryJoinRoomByCode("ABC234", out _), Is.True);
            var fresh = new RoomResolvedEndpoint(old.Host, old.Port, old.RoomCode, Guid.NewGuid().ToString("N"));
            directory.PublishRoom(new RoomListingInfo("ABC234", "New", "Host", 1), fresh);
            manager.StopClient();
            Assert.That(directory.ResolveRoomCode("ABC234").Endpoint.RoomInstanceId, Is.EqualTo(fresh.RoomInstanceId));
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            yield return null;
        }
        [UnityTest]
        public IEnumerator LoopbackFixture_UsesOnlyAnInMemoryDirectory()
        {
            Assert.That(manager.DiscoveryPort, Is.Not.EqualTo(LanRoomDirectoryService.DefaultDiscoveryPort));
            Assert.That(typeof(ArenaNetworkManager).GetField("roomDirectory", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(manager),
                Is.InstanceOf<InMemoryRoomDirectoryService>());
            yield return Host();
            Assert.That(manager.GetDiscoveredPublicRooms().Single().CurrentPlayers, Is.EqualTo(1));
        }
        [UnityTest]
        public IEnumerator OnlineOwnerAdmission_PreservesSessionOriginAcrossMenuReload()
        {
            // The production M5-02 authority path has its own fixture. Here a wire peer exercises client HTTP/admission/UI binding.
            var exchange = new Exchange(); var epoch = Guid.NewGuid().ToString("N"); var key = RoomOwnerKeyValidator.Generate();
            var owner = new RoomOwnerKeyValidator(epoch, RoomOwnerKeyValidator.ComputeVerifier(key), 0);
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", exchange.Send);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            exchange.Replies.Last()(200, "{\"rooms\":[]}");
            hub.GetComponent<MultiplayerHubView>().HostButton.onClick.Invoke();
            exchange.Replies.Last()(200, Room(epoch, key: key));
            Assert.That(NetworkClient.active, Is.True);
            Assert.That(NetworkServer.active, Is.False, "Allocate must call StartClient, never StartHost.");
            NetworkServer.OnConnectedEvent += connection => connection.isAuthenticated = true;
            NetworkServer.Listen(4);
            NetworkServer.RegisterHandler<DedicatedRoomAdmissionRequest>((connection, request) =>
            {
                Assert.That(owner.TryClaim(request.Claim.RoomInstanceId, request.Claim.RoomOwnerKey, Guid.NewGuid().ToString("N"), 1), Is.True);
                connection.Send(new LobbySnapshot { RoomCode = "ABC234", RoomInstanceId = epoch, Phase = LobbyPhase.Waiting,
                    LocalConnectionId = connection.connectionId, Members = new[] { new LobbyMember { ConnectionId = connection.connectionId, SlotIndex = 0, IsHost = true } } });
            });
            yield return Until(() => manager.CurrentRoom.Members?.Length == 1);
            Assert.That(manager.CurrentRoom.Members.Single().IsLeader, Is.True);
            Assert.That(manager.ActiveSessionMode, Is.EqualTo(RoomSessionMode.Online));
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            Assert.That(manager.ActiveSessionMode, Is.EqualTo(RoomSessionMode.Online));
            Assert.That(UnityEngine.Object.FindAnyObjectByType<LobbyRoomView>().SlotName(0), Does.Contain("Leader"));
        }
    }
}
#endif
