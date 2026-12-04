#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Mirror;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Server.Sessions;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    public sealed class DedicatedServerBootTests : LobbyTestFixture
    {
        private static DedicatedServerOptions Options()
        {
            using (var socket = new UdpClient(0))
                return DedicatedServerOptions.Read(new[] { "--dedicated-server", "--port", ((IPEndPoint)socket.Client.LocalEndPoint).Port.ToString() });
        }

        [Test]
        public void DedicatedRole_PreservesLegacyRoles_AndRejectsConflicts()
        {
            Assert.That(ArenaLaunchOptions.Read(new[] { "--arena-server" }).DedicatedServer.Enabled, Is.False);
            Assert.That(ArenaLaunchOptions.Read(new[] { "--dedicated-server" }).Role, Is.EqualTo(ArenaNetworkRole.Server));
            Assert.Throws<System.ArgumentException>(() => ArenaLaunchOptions.Read(new[] { "--dedicated-server", "--arena-host" }));
        }

        [UnityTest]
        public IEnumerator ProductionBoot_HasNoLocalClient_AndLeaveStopsServerAndDirectory()
        {
            // Loopback is deliberately replaced: dedicated startup requires a port-based transport.
            manager.transport = manager.GetComponents<Transport>().Single(item => item != transport);
            manager.transport.enabled = true;
            Transport.active = manager.transport;
            var options = Options();
            manager.StartDedicatedServer(options);
            yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && !NetworkServer.isLoadingScene);
            Assert.That(manager.RoomEnabled, Is.True);
            Assert.That(manager.autoCreatePlayer, Is.False);
            Assert.That(manager.mode, Is.EqualTo(NetworkManagerMode.ServerOnly));
            Assert.That(NetworkServer.active, Is.True);
            Assert.That(NetworkClient.active, Is.False);
            Assert.That(NetworkServer.localConnection, Is.Null);
            Assert.That(manager.GetComponent<ServerMatchLifecycleController>(), Is.Not.Null);
            Assert.That(server.Room.Count, Is.Zero);
            Assert.That(RoomCodeGenerator.IsValid(manager.CurrentRoomCode), Is.True);
            manager.LeaveRoom();
            Assert.That(NetworkServer.active, Is.False);
            Assert.That(manager.CurrentRoomCode, Is.Empty);
            using (var socket = new UdpClient(options.Port)) Assert.That(socket.Client.IsBound, Is.True, "KCP must release its UDP port.");
            manager.LeaveRoom(); // Repeated cleanup is safe.
        }

        [UnityTest]
        public IEnumerator QueuedShutdown_StopsTransportOnMainThread()
        {
            manager.transport = manager.GetComponents<Transport>().Single(item => item != transport);
            manager.transport.enabled = true;
            Transport.active = manager.transport;
            manager.StartDedicatedServer(Options());
            yield return Until(() => !NetworkServer.isLoadingScene);
            manager.RequestDedicatedShutdown();
            manager.RequestDedicatedShutdown();
            yield return Until(() => !NetworkServer.active);
            Assert.That(NetworkServer.active, Is.False);
            Assert.That(manager.CurrentRoomCode, Is.Empty);
        }
    }
}
#endif
