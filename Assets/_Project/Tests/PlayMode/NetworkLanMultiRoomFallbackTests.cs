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
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkLanMultiRoomFallbackTests
    {
        private ArenaNetworkManager manager;
        private readonly List<Socket> blockers = new List<Socket>();
        private static ushort FreePort()
        {
            using (var socket = new UdpClient(0)) return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
        }
        private static Socket Bind(int port)
        {
            var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp) { DualMode = true };
            try { socket.Bind(new IPEndPoint(IPAddress.IPv6Any, port)); return socket; }
            catch { socket.Dispose(); throw; }
        }
        private static IEnumerator Until(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (!condition() && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(condition(), Is.True, "Timed out waiting for isolated LAN discovery/admission.");
        }
        [UnitySetUp] public IEnumerator SetUp()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            manager = (ArenaNetworkManager)NetworkManager.singleton;
            manager.FixtureAdmission = TestAccount.Identity;
            Assert.That(manager.transport.GetType().FullName, Is.EqualTo("kcp2k.KcpTransport"));
            manager.DiscoveryPort = FreePort();
            ((PortTransport)manager.transport).Port = 7777;
        }
        [UnityTearDown] public IEnumerator TearDown()
        {
            if (manager != null)
            {
                manager.offlineScene = manager.onlineScene = "";
                if (NetworkServer.active || NetworkClient.active) manager.StopHost();
                Object.Destroy(manager.gameObject);
            }
            foreach (var socket in blockers) socket.Dispose(); blockers.Clear();
            yield return null;
            NetworkServer.Shutdown(); NetworkClient.Shutdown(); NetworkManager.ResetStatics(); Transport.active = null;
            var scene = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("LAN fallback cleanup"));
            if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
        }
        [UnityTest] public IEnumerator OccupiedPreferredPort_BindsAndAdvertises7778_ThenReleasesIt()
        {
            blockers.Add(Bind(7777));
            using (var browser = new LanRoomDirectoryService(manager.DiscoveryPort))
            {
                manager.StartHostedRoom("Fallback");
                yield return Until(() => manager.CurrentRoom.Members?.Length == 1);
                var code = manager.CurrentRoomCode;
                yield return Until(() => browser.ResolveRoomCode(code).Success);
                Assert.That(((PortTransport)manager.transport).Port, Is.EqualTo(7778));
                Assert.That(browser.ResolveRoomCode(code).Endpoint.Port, Is.EqualTo(7778));
                Assert.That(browser.ResolveRoomCode(code).Endpoint.RoomInstanceId, Is.EqualTo(manager.RoomInstanceId));
                Assert.That(manager.transport.ServerActive(), Is.True);
                manager.offlineScene = ""; manager.StopHost();
                yield return Until(() => browser.GetPublicRooms().Count == 0);
                using (Bind(7778)) { }
                Assert.That(manager.mode, Is.EqualTo(NetworkManagerMode.Offline));
            }
        }
        [UnityTest] public IEnumerator ExhaustedRange_UnlocksHubWithoutAdvertising_AndCanHostAfterRelease()
        {
            for (var port = 7777; port <= 7784; port++) blockers.Add(Bind(port));
            using (var browser = new LanRoomDirectoryService(manager.DiscoveryPort))
            {
                Object.FindAnyObjectByType<MainMenuController>().OnMultiplayerClicked();
                Object.FindAnyObjectByType<MultiplayerHubController>()?.SelectLan();
                var hub = Object.FindAnyObjectByType<MultiplayerHubView>(); hub.HostButton.onClick.Invoke();
                hub.HostRoom.Create.onClick.Invoke();
                Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
                Assert.That(manager.transport.ServerActive(), Is.False);
                Assert.That(manager.mode, Is.EqualTo(NetworkManagerMode.Offline));
                Assert.That(manager.CurrentRoomCode, Is.Empty);
                Assert.That(manager.ConnectionStatus, Is.EqualTo(LanHostPortFallback.ExhaustedError));
                Assert.That(hub.HostButton.interactable, Is.True); Assert.That(hub.StatusText, Does.Contain("7777-7784"));
                Assert.That(browser.GetPublicRooms(), Is.Empty);
                blockers[3].Dispose();
                hub.HostButton.onClick.Invoke();
                hub.HostRoom.Create.onClick.Invoke();
                yield return Until(() => manager.CurrentRoom.Members?.Length == 1);
                yield return Until(() => browser.ResolveRoomCode(manager.CurrentRoomCode).Success);
                Assert.That(browser.ResolveRoomCode(manager.CurrentRoomCode).Endpoint.Port, Is.EqualTo(7780));
                manager.offlineScene = ""; manager.StopHost();
                using (Bind(7780)) { }
            }
        }
        [UnityTest] public IEnumerator FourAndEightPublishersOnOneIpKeepDistinctRoomsAndPorts()
        {
            foreach (var count in new[] { 4, 8 })
            {
                var port = FreePort(); var publishers = new List<LanRoomDirectoryService>();
                using (var browser = new LanRoomDirectoryService(port))
                try
                {
                    for (var i = 0; i < count; i++)
                    {
                        var publisher = new LanRoomDirectoryService(port); publishers.Add(publisher);
                        var code = "AAA23" + (char)('2' + i);
                        publisher.PublishRoom(new RoomListingInfo(code, "LAN", "Host", 1), new RoomResolvedEndpoint("127.0.0.1", (ushort)(7777 + i), code, Guid.NewGuid().ToString("N")));
                    }
                    yield return Until(() => { foreach (var publisher in publishers) publisher.Tick(); return browser.GetPublicRooms().Count == count; });
                    for (var i = 0; i < count; i++) Assert.That(browser.ResolveRoomCode("AAA23" + (char)('2' + i)).Endpoint.Port, Is.EqualTo(7777 + i));
                    publishers[0].Dispose();
                    yield return Until(() => { foreach (var publisher in publishers) publisher.Tick(); return browser.GetPublicRooms().Count == count - 1; });
                    Assert.That(browser.ResolveRoomCode("AAA232").Success, Is.False);
                }
                finally { foreach (var publisher in publishers) publisher.Dispose(); }
            }
        }
        [UnityTest] public IEnumerator ExplicitPortCannotSilentlyFallBackWhenOccupied()
        {
            blockers.Add(Bind(7777));
            typeof(ArenaNetworkManager).GetField("explicitLanPort", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(manager, true);
            manager.StartHostedRoom("Explicit");
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            Assert.That(manager.mode, Is.EqualTo(NetworkManagerMode.Offline));
            Assert.That(((PortTransport)manager.transport).Port, Is.EqualTo(7777));
            Assert.That(manager.ConnectionStatus, Does.Contain("7777").And.Not.Contain("7777-7784"));
            Assert.That(manager.CurrentRoomCode, Is.Empty);
            yield return null;
        }
        [TestCase("--arena-port")] [TestCase("--port")]
        public void ExplicitGuiPortOptionsArePreserved(string flag)
        {
            var options = ArenaLaunchOptions.Read(new[] { flag, "7777" });
            Assert.That(options.HasExplicitPort, Is.True); Assert.That(options.Port, Is.EqualTo(7777));
            Assert.That(options.Role, Is.EqualTo(ArenaNetworkRole.None));
        }
    }
}
#endif
