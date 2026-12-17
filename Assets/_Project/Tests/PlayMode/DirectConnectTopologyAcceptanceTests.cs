#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class DirectConnectTopologyAcceptanceTests
    {
        private ArenaNetworkManager manager;
        private M1LoopbackTransport transport;
        private Socket occupiedDiscovery;
        private ServerLobbyController lobby;
        private static ushort FreePort()
        { using (var udp = new UdpClient(0)) return (ushort)((IPEndPoint)udp.Client.LocalEndPoint).Port; }
        private static IEnumerator Until(Func<bool> ready)
        {
            var deadline = Time.realtimeSinceStartup + 15;
            while (!ready() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(ready(), Is.True, "Topology acceptance timed out.");
        }
        [UnitySetUp] public IEnumerator Setup()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            manager = (ArenaNetworkManager)NetworkManager.singleton;
            manager.FixtureAdmission = TestAccount.Identity;
            manager.DiscoveryPort = FreePort();
            manager.transport.enabled = false; transport = manager.gameObject.AddComponent<M1LoopbackTransport>();
            manager.transport = transport;
            manager.FixtureAdmission = TestAccount.Identity; Transport.active = transport;
            lobby = manager.GetComponent<ServerLobbyController>();
        }
        [UnityTearDown] public IEnumerator Cleanup()
        {
            if (manager != null)
            {
                manager.PrepareVoluntaryExit(); manager.offlineScene = manager.onlineScene = "";
                if (NetworkClient.activeHost) manager.StopHost();
                else { if (NetworkClient.active) manager.StopClient(); transport.Pump(); if (NetworkServer.active) manager.StopServer(); }
                Object.Destroy(manager.gameObject);
            }
            occupiedDiscovery?.Dispose(); occupiedDiscovery = null;
            yield return null;
            NetworkServer.Shutdown(); NetworkClient.Shutdown(); NetworkManager.ResetStatics(); Transport.active = null;
            var scene = SceneManager.GetActiveScene(); SceneManager.SetActiveScene(SceneManager.CreateScene("Topology cleanup"));
            if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
        }
        [UnityTest] public IEnumerator LanHost_RoundLifecycleParity() => Round(0);
        [UnityTest] public IEnumerator DirectDedicated_NoDiscovery_RoundLifecycleParity() => Round(1);
        [UnityTest] public IEnumerator OnlineAllocatedDedicated_RoundLifecycleParity() => Round(2);

        private IEnumerator Round(int topology)
        {
            if (topology == 1)
            {
                occupiedDiscovery = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ExclusiveAddressUse = true };
                occupiedDiscovery.Bind(new IPEndPoint(IPAddress.Any, manager.DiscoveryPort));
            }
            if (topology == 0) manager.StartHostedRoom();
            else manager.StartDedicatedServer(DedicatedServerOptions.Read(new[] { "--dedicated-server", "--port", "7778" }));
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && !NetworkServer.isLoadingScene);
            Assert.That(manager.RoomEnabled && RoomCodeGenerator.IsValid(manager.CurrentRoomCode), Is.True);
            Assert.That(Guid.TryParseExact(manager.RoomInstanceId, "N", out _), Is.True);
            if (topology == 1) Assert.That(manager.GetDiscoveredPublicRooms(), Is.Empty);
            var leader = topology == 0 ? 0 : 2;
            if (topology == 2)
            {
                var secret = RoomOwnerKeyValidator.Generate();
                lobby.ConfigureOwnerKey(RoomOwnerKeyValidator.ComputeVerifier(secret));
                // The HTTP adapter is real; the external registry response is controlled in this fixture.
                DirectoryRoomDto allocation = null;
                using (var http = new HttpRoomDirectoryService("http://127.0.0.1:8080", exchange: (method, path, body, reply) =>
                {
                    Assert.That(method + " " + path, Is.EqualTo("POST /v1/rooms/allocate"));
                    reply(200, JsonUtility.ToJson(new DirectoryRoomDto { roomId = manager.RoomInstanceId, roomCode = manager.CurrentRoomCode,
                        roomName = "Allocated", host = "127.0.0.1", port = 7778, maxPlayers = 4, currentPlayers = 0,
                        state = "WaitingForPlayers", protocolVersion = 5, ownerKey = secret, expiresInSeconds = 50 }));
                    return () => { };
                })) http.AllocateOnlineRoom((room, failure) => { Assert.That(failure, Is.EqualTo(RoomJoinFailureReason.None)); allocation = room; });
                Assert.That(allocation.Endpoint().Port, Is.EqualTo(7778));
                transport.ConnectResumeVirtual(leader);
                yield return Until(() => NetworkServer.connections.ContainsKey(leader));
                transport.SendFromVirtual(leader, new DedicatedRoomAdmissionRequest { ProtocolVersion = LobbyAdmissionRequest.CurrentVersion, Claim = new RoomOwnerClaim {
                    Version = RoomOwnerClaim.ContractVersion, RoomInstanceId = allocation.roomId,
                    RequestId = Guid.NewGuid().ToString("N"), RoomOwnerKey = allocation.ownerKey } });
                allocation.ownerKey = null;
            }
            else if (topology != 0) transport.ConnectVirtual(leader);
            transport.ConnectVirtual(3);
            yield return Until(() => lobby.Room.Count == 2 && transport.SnapshotTo(3).Members?.Length == 2);
            Assert.That(lobby.Room.LeaderConnectionId, Is.EqualTo(leader));
            Assert.That(transport.SnapshotTo(3).IsDedicatedServer, Is.EqualTo(topology != 0));
            var lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1,
                shotRangeMetres: 1.8, countdownDurationSeconds: .05, matchDurationSeconds: 30, respawnDelaySeconds: .1,
                spawnProtectionSeconds: .01, postMatchDurationSeconds: 30, targetKills: 2),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            if (topology == 0) manager.RequestReady(true); else transport.SendFromVirtual(leader, new LobbyReadyRequest { IsReady = true });
            transport.SendFromVirtual(3, new LobbyReadyRequest { IsReady = true });
            yield return Until(() => lobby.Room.CanStart);
            if (topology == 0) manager.RequestRoomStart(); else transport.SendFromVirtual(leader, new LobbyStartRequest());
            yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && !NetworkServer.isLoadingScene);
            foreach (var id in new[] { leader, 3 })
                if (id != 0) { transport.SendFromVirtual(id, new ReadyMessage()); transport.SendFromVirtual(id, new AddPlayerMessage()); }
            yield return Until(() => lifecycle.Session?.Phase == MatchLifecyclePhase.InProgress);
            var attacker = NetworkServer.connections[leader].identity.GetComponent<NetworkHealth>();
            var target = NetworkServer.connections[3].identity.GetComponent<NetworkHealth>();
            var session = lifecycle.Session;
            for (var death = 1; death <= 2; death++)
            {
                yield return Until(() => attacker.CanAct && target.CanBeDamaged);
                Assert.That(target.TakeDamageFrom(attacker, 10), Is.True);
                Assert.That(session.ByConnection(leader).Kills, Is.EqualTo(death));
                Assert.That(session.ByConnection(leader).DamageDealt, Is.EqualTo(10 * death));
                Assert.That(session.ByConnection(3).Deaths, Is.EqualTo(death));
                if (death == 1) { yield return Until(() => target.LifeId == 2 && target.CurrentHealth == 10); }
            }
            yield return Until(() => session.Phase == MatchLifecyclePhase.Ended);
            Assert.That(attacker.Result, Is.EqualTo(PlayerMatchResult.Victory));
            Assert.That(target.Result, Is.EqualTo(PlayerMatchResult.Defeat));
            if (topology == 0) manager.RequestReturnToLobby(); else transport.SendFromVirtual(leader, new LobbyReturnRequest());
            yield return Until(() => lifecycle.Session == null && !NetworkServer.isLoadingScene && SceneManager.GetActiveScene().name == "MainMenu");
            Assert.That(lobby.Room.Count, Is.EqualTo(2)); Assert.That(lobby.Room.Members.All(m => !m.IsReady), Is.True);
            Assert.That(NetworkServer.spawned.Values.Any(i => i.GetComponent<NetworkHealth>() != null || i.GetComponent<NetworkLootItem>() != null), Is.False);
            foreach (var id in topology == 0 ? new[] { 3 } : new[] { 3, leader })
            { transport.SendFromVirtual(id, new VoluntaryLeaveMessage()); transport.Pump(); transport.DisconnectVirtual(id); yield return null; }
            yield return Until(() => lobby.Room.Count == (topology == 0 ? 1 : 0));
            Assert.That(manager.GetComponent<ServerReconnectController>().Tracker.ReservedCount, Is.EqualTo(topology == 0 ? 1 : 0));
            if (topology == 0) { manager.LeaveRoom(); yield return Until(() => !NetworkServer.active); }
            else Assert.That(NetworkServer.active, Is.True, "Dedicated room remains reusable after the creator leaves.");
        }
    }
}
#endif
