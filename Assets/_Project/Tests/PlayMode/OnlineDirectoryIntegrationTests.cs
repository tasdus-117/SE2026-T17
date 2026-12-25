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
        // These fixtures isolate browser/poll/cancellation policy. Auth HTTP behavior is covered by ClientAuthSessionTests.
        private void ConfigureOnlineTestDirectory(Exchange exchange)
        {
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", exchange.Send);
            SmallArena.Client.ClientAccountRuntime.Ensure(manager);
            UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>().OnlineAuthorized = () => true;
            manager.ClientOnlineError = () => "";
            manager.ClientAllocateRoomWithOptions = (name, isPublic, done) => exchange.Send("POST", "/v1/rooms/allocate", "{\"protocolVersion\":5}", (status, text) =>
            {
                if (status == 200) done(JsonUtility.FromJson<DirectoryRoomDto>(text), RoomJoinFailureReason.None);
                else done(null, DirectoryFailure.Map(status, JsonUtility.FromJson<DirectoryErrorDto>(text)?.code));
            });
            manager.ClientJoinTicket = (id, code, done) => { done(JsonUtility.FromJson<DirectoryRoomDto>(Room(id)), RoomJoinFailureReason.None); return () => { }; };
        }
        private static string Room(string id, int port = 7777, string key = null) => JsonUtility.ToJson(new DirectoryRoomDto {
            roomId = id, roomCode = "ABC234", roomName = "Online", host = "127.0.0.1", port = port, currentPlayers = 1,
            maxPlayers = 4, state = "WaitingForPlayers", protocolVersion = 5, ownerKey = key, admissionTicket = new string('t', 43), allocationGeneration = 7, expiresInSeconds = 50 });

        [UnityTest]
        public IEnumerator PollFailure_CannotReplaceInvalidCode_AndRetryCanReachAdmission()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            screen.RoomCodeInput.text = "OBC234"; screen.JoinCodeButton.onClick.Invoke();
            exchange.Replies[0](503, "{\"code\":\"service_unavailable\"}");
            Assert.That(screen.StatusText, Does.Contain("valid 6-character"), "Background failure must preserve field validation.");
            screen.RoomCodeInput.text = "ABC234"; screen.JoinCodeButton.onClick.Invoke();
            var resolve = exchange.Replies.Last();
            screen.RefreshButton.onClick.Invoke();
            Assert.That(screen.StatusText, Does.Contain("Finding"));
            resolve(404, "{\"code\":\"room_not_found\"}");
            Assert.That(screen.JoinCodeButton.interactable, Is.True);
            screen.JoinCodeButton.onClick.Invoke();
            NetworkServer.OnConnectedEvent += connection => connection.isAuthenticated = true;
            var epoch = Guid.NewGuid().ToString("N");
            NetworkServer.RegisterHandler<LobbyAdmissionRequest>((connection, request) => connection.Send(new LobbySnapshot {
                RoomCode = "ABC234", RoomInstanceId = epoch, Phase = LobbyPhase.Waiting,
                LocalConnectionId = connection.connectionId, Members = new[] { new LobbyMember { ConnectionId = connection.connectionId, SlotIndex = 0 } } }));
            exchange.Replies.Last()(200, Room(epoch));
            NetworkServer.Listen(4);
            yield return Until(() => view.RoomVisible);
            Assert.That(hub.GetComponent<MultiplayerHubView>().Visible, Is.False);
            NetworkServer.DisconnectAll();
            yield return Until(() => !NetworkClient.active && screen.Visible);
            Assert.That(screen.StatusText, Does.Contain("Disconnected"), "A disconnect while the Hub is hidden must be reported on return.");
            NetworkServer.Shutdown();
            yield return Until(() => !MatchSessionNavigation.IsReturning && SceneManager.GetActiveScene().name == "MainMenu"
                && UnityEngine.Object.FindAnyObjectByType<LobbyRoomView>() != null);
            yield return null;
            var returned = UnityEngine.Object.FindAnyObjectByType<LobbyRoomView>();
            Assert.That(returned.GetComponent<MultiplayerHubView>().Visible, Is.True);
            Assert.That(returned.ErrorVisible && returned.ErrorMessage.Contains("Connection lost"), Is.True);
            manager = (ArenaNetworkManager)NetworkManager.singleton;
        }

        [UnityTest]
        public IEnumerator PendingResolve_PollFailureCannotReplaceProgress_BackFencesLateResponse()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            screen.RoomCodeInput.text = "ABC234"; screen.JoinCodeButton.onClick.Invoke();
            var late = exchange.Replies.Last();
            exchange.Replies[0](503, "{\"code\":\"service_unavailable\"}");
            Assert.That(screen.StatusText, Does.Contain("Finding").And.Not.Contain("unavailable"));
            view.BackButton.onClick.Invoke();
            late(200, Room(Guid.NewGuid().ToString("N")));
            Assert.That(NetworkClient.active || screen.Visible, Is.False);
            OpenPanel(); hub.SelectLan();
            Assert.That(screen.HostButton.interactable, Is.True);
            Assert.That(screen.StatusText, Does.Not.Contain("Finding"));
            yield return null;
        }
        [UnityTest]
        public IEnumerator AllocationWithInvalidEndpoint_UnlocksCreateAndSurfacesErrorWithoutStartingTransport()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>(); screen.HostButton.onClick.Invoke();
            screen.HostRoom.Create.onClick.Invoke();
            exchange.Replies.Last()(200, Room(Guid.NewGuid().ToString("N"), 0));
            Assert.That(screen.HostButton.interactable, Is.True);
            Assert.That(screen.StatusText, Does.Contain("unavailable").IgnoreCase);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator HubLoadingEmptyAndUnavailable_HaveDistinctGuidanceAndUsableFocus()
        {
            var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>();
            OpenPanel(); hub.SelectOnline();
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject,
                Is.EqualTo(hub.GetComponent<MultiplayerHubView>().LanButton.gameObject));
            hub.SelectLan();
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            var empty = (TMPro.TMP_Text)typeof(MultiplayerHubView).GetField("emptyText", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(screen);
            Assert.That(empty.text, Does.Contain("Loading"));
            exchange.Replies.Last()(200, "{\"rooms\":[]}");
            Assert.That(empty.text, Does.Contain("Create Room").And.Not.Contain("Host"));
            screen.HostButton.onClick.Invoke();
            screen.HostRoom.Create.onClick.Invoke();
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.EqualTo(screen.HostRoom.Cancel.gameObject));
            exchange.Replies.Last()(503, "{\"code\":\"no_available_rooms\"}");
            Assert.That(screen.StatusText, Does.Contain("Create Room").And.Contain("later"));
            yield return null;
        }

        [TestCase("{\"directoryUrl\":\"https://release.example.com/\"}", "https://release.example.com")]
        [TestCase("{\"directoryUrl\":\"https://smallarena17.eastasia.cloudapp.azure.com\"}", "https://smallarena17.eastasia.cloudapp.azure.com")]
        [TestCase("{\"directoryUrl\":\"https://smallarena17.eastasia.cloudapp.azure.com:8443\"}", "https://smallarena17.eastasia.cloudapp.azure.com:8443")]
        [TestCase("{\"directoryUrl\":\"https://[2001:db8::1]\"}", "https://[2001:db8::1]")]
        [TestCase("{\"directoryUrl\":\"https://[2001:db8::1]:8443\"}", "https://[2001:db8::1]:8443")]
        [TestCase("{}", "")]
        [TestCase("broken json", "")]
        [TestCase("{\"directoryUrl\":\"http://remote.example.com\"}", "")]
        [TestCase("{\"directoryUrl\":\"https://smallarena17.eastasia.cloudapp.azure.com:99999\"}", "")]
        [TestCase("{\"directoryUrl\":\"https://smallarena17.eastasia.cloudapp.azure.com:abc\"}", "")]
        [TestCase("{\"directoryUrl\":\"https://user:password@release.example.com\"}", "")]
        [TestCase("{\"directoryUrl\":\"https://release.example.com/?key=value\"}", "")]
        [TestCase("{\"directoryUrl\":\"http://127.0.0.1:8080\"}", "http://127.0.0.1:8080")]
        public void PackagedJson_UsesPublicUrlValidation_AndMalformedConfigDisablesOnline(string json, string expected)
            => Assert.That(ArenaLaunchOptions.ReadClientDirectoryUrl(json), Is.EqualTo(expected));

        [Test]
        public void ReadProcessOptions_ResolvesPackagedProductionUrl_RespectsPrecedence_AndFailsClosedOnInvalidOverrides()
        {
            const string prodUrl = "https://smallarena17.eastasia.cloudapp.azure.com";
            var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sa-hf04-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tempDir);
            try
            {
                // 1) Missing ClientDirectory.json preserves local unconfigured default.
                Assert.That(ArenaLaunchOptions.ReadProcessOptions(Array.Empty<string>(), _ => null, tempDir).Directory.Url, Is.Empty);

                var cfgPath = System.IO.Path.Combine(tempDir, "ClientDirectory.json");
                System.IO.File.WriteAllText(cfgPath, "{\"directoryUrl\":\"" + prodUrl + "\"}");

                // 2) No CLI args and no env resolves packaged production HTTPS endpoint automatically.
                Assert.That(ArenaLaunchOptions.ReadProcessOptions(Array.Empty<string>(), _ => null, tempDir).Directory.Url, Is.EqualTo(prodUrl));

                // 3) CLI --directory-url overrides both SMALLARENA_DIRECTORY_URL and ClientDirectory.json.
                Assert.That(ArenaLaunchOptions.ReadProcessOptions(
                    new[] { "--directory-url", "http://127.0.0.1:18080" },
                    key => key == "SMALLARENA_DIRECTORY_URL" ? "https://env.example.com" : null,
                    tempDir).Directory.Url, Is.EqualTo("http://127.0.0.1:18080"));

                // 4) SMALLARENA_DIRECTORY_URL overrides ClientDirectory.json; explicit empty disables fallback.
                Assert.That(ArenaLaunchOptions.ReadProcessOptions(
                    Array.Empty<string>(),
                    key => key == "SMALLARENA_DIRECTORY_URL" ? "https://env.example.com" : null,
                    tempDir).Directory.Url, Is.EqualTo("https://env.example.com"));
                Assert.That(ArenaLaunchOptions.ReadProcessOptions(
                    Array.Empty<string>(),
                    key => key == "SMALLARENA_DIRECTORY_URL" ? "" : null,
                    tempDir).Directory.Url, Is.Empty);

                // 5) Invalid explicit overrides throw and never silently fall back to ClientDirectory.json.
                Assert.Throws<ArgumentException>(() => ArenaLaunchOptions.ReadProcessOptions(
                    new[] { "--directory-url", "http://smallarena17.eastasia.cloudapp.azure.com" }, _ => null, tempDir));
                Assert.Throws<ArgumentException>(() => ArenaLaunchOptions.ReadProcessOptions(
                    Array.Empty<string>(), key => key == "SMALLARENA_DIRECTORY_URL" ? "not-a-url" : null, tempDir));

                // 6) Dedicated server ignores client packaged config.
                Assert.That(ArenaLaunchOptions.ReadProcessOptions(
                    new[] { "--dedicated-server" }, _ => null, tempDir).Directory.Url, Is.Empty);

                // 7) Invalid packaged config fails closed instead of using non-HTTPS remote URL.
                System.IO.File.WriteAllText(cfgPath, "{\"directoryUrl\":\"http://smallarena17.eastasia.cloudapp.azure.com\"}");
                Assert.That(ArenaLaunchOptions.ReadProcessOptions(Array.Empty<string>(), _ => null, tempDir).Directory.Url, Is.Empty);
            }
            finally
            {
                if (System.IO.Directory.Exists(tempDir)) System.IO.Directory.Delete(tempDir, true);
            }
        }

        [UnityTest]
        public IEnumerator DisabledHub_AbortsResolve_ReenabledHubCanBrowseAgain()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            screen.RoomCodeInput.text = "ABC234"; screen.JoinCodeButton.onClick.Invoke();
            var late = exchange.Replies.Last(); var requests = exchange.Paths.Count;
            hub.enabled = false;
            late(200, Room(Guid.NewGuid().ToString("N")));
            Assert.That(NetworkClient.active, Is.False);
            Assert.That(exchange.Aborts, Is.GreaterThan(0));
            hub.enabled = true; hub.Show();
            Assert.That(exchange.Paths.Count, Is.EqualTo(requests + 1));
            exchange.Replies.Last()(200, "{\"rooms\":[]}");
            Assert.That(screen.JoinCodeButton.interactable, Is.True);
            screen.JoinCodeButton.onClick.Invoke();
            Assert.That(exchange.Paths.Count(path => path == "GET /v1/rooms/code/ABC234"), Is.EqualTo(2), "Re-enable must not duplicate subscriptions.");
            yield return null;
        }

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
        public IEnumerator ConfiguredOnline_ListsRoomsWithoutLockingActionsDuringRefresh()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>();
            hub.SelectOnline(); var screen = hub.GetComponent<MultiplayerHubView>();
            Assert.That(manager.DirectoryRefreshing, Is.True);
            Assert.That(manager.DirectoryBusy, Is.False);
            hub.ReportConnectionState(false, "");
            Assert.That(screen.HostButton.interactable && screen.JoinCodeButton.interactable, Is.True);
            Assert.That(screen.StatusText, Does.Contain("Refreshing rooms"));
            exchange.Replies.Last()(200, "{\"rooms\":[" + Room(Guid.NewGuid().ToString("N")) + "]}");
            Assert.That(screen.RowCount, Is.EqualTo(1));
            Assert.That(screen.HostButton.interactable, Is.True);
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            yield return null;
        }
        [UnityTest]
        public IEnumerator SlowFailingPolls_NeverLockOrRelabelCreate_AllocationLocksUntilTerminalError()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            var label = screen.HostButton.GetComponentInChildren<TMPro.TMP_Text>();
            var originalLabel = label.text; var originalColor = label.color;
            var slowUntil = Time.realtimeSinceStartupAsDouble + 2.2;
            while (Time.realtimeSinceStartupAsDouble < slowUntil)
            {
                hub.ReportConnectionState(false, "");
                Assert.That(screen.HostButton.interactable && screen.JoinCodeButton.interactable, Is.True);
                Assert.That(label.text, Is.EqualTo(originalLabel)); Assert.That(label.color, Is.EqualTo(originalColor));
                yield return null;
            }
            Assert.That(exchange.Paths.Count(path => path == "GET /v1/rooms"), Is.EqualTo(1), "Never overlap list requests.");
            exchange.Replies[0](503, "{\"code\":\"service_unavailable\"}");
            for (var poll = 2; poll <= 3; poll++)
            {
                yield return Until(() => exchange.Paths.Count(path => path == "GET /v1/rooms") == poll);
                Assert.That(screen.StatusText, Does.Contain("unavailable").And.Contain("Refreshing rooms"));
                for (var frame = 0; frame < 3; frame++)
                {
                    Assert.That(screen.HostButton.interactable && screen.JoinCodeButton.interactable, Is.True);
                    Assert.That(label.text, Is.EqualTo(originalLabel)); Assert.That(label.color, Is.EqualTo(originalColor));
                    yield return null;
                }
                if (poll == 2) exchange.Replies.Last()(503, "{\"code\":\"service_unavailable\"}");
            }
            var backgroundReply = exchange.Replies.Last();
            screen.HostButton.onClick.Invoke();
            screen.HostRoom.Create.onClick.Invoke(); screen.HostRoom.Create.onClick.Invoke();
            Assert.That(exchange.Paths.Count(path => path == "POST /v1/rooms/allocate"), Is.EqualTo(1));
            var allocationReply = exchange.Replies.Last();
            for (var frame = 0; frame < 3; frame++)
            {
                hub.ReportConnectionState(false, "");
                Assert.That(screen.HostButton.interactable || screen.JoinCodeButton.interactable, Is.False);
                yield return null;
            }
            allocationReply(503, "{\"code\":\"no_available_rooms\"}");
            Assert.That(screen.HostButton.interactable && screen.JoinCodeButton.interactable, Is.True);
            Assert.That(manager.DirectoryRefreshing, Is.True);
            Assert.That(screen.StatusText, Does.Contain("No dedicated rooms available"));
            backgroundReply(503, "{\"code\":\"service_unavailable\"}");
            Assert.That(screen.StatusText, Does.Contain("No dedicated rooms available"));
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False, "No fallback host/client on allocation failure.");
        }
        [UnityTest]
        public IEnumerator CancelledAllocate_IgnoresLateOwnerCredential_AndNeverStartsHostOrClient()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            exchange.Replies.Last()(200, "{\"rooms\":[]}");
            var screen = hub.GetComponent<MultiplayerHubView>();
            screen.HostButton.onClick.Invoke();
            screen.HostRoom.Create.onClick.Invoke();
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
        public IEnumerator HostDialogCancel_FencesLateAllocation_AndReopenSubmitsOnlyOnce()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            screen.HostButton.onClick.Invoke(); screen.HostRoom.Create.onClick.Invoke();
            var late = exchange.Replies.Last();
            Assert.That(screen.HostRoom.Cancel.interactable, Is.True);
            screen.HostRoom.Cancel.onClick.Invoke();
            Assert.That(screen.HostRoom.IsOpen, Is.False);
            var credential = Room(Guid.NewGuid().ToString("N"), key: RoomOwnerKeyValidator.Generate());
            late(200, credential);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            Assert.That(exchange.Aborts, Is.GreaterThan(0));
            Assert.That(screen.HostButton.interactable, Is.True);
            hub.enabled = false; hub.enabled = true; hub.Show();
            screen.HostButton.onClick.Invoke(); screen.HostRoom.Create.onClick.Invoke(); screen.HostRoom.Create.onClick.Invoke();
            Assert.That(exchange.Paths.Count(path => path == "POST /v1/rooms/allocate"), Is.EqualTo(2));
            var escapeLate = exchange.Replies.Last();
            var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            Press(keyboard.escapeKey); UnityEngine.InputSystem.InputSystem.Update();
            hub.GetComponent<LobbyRoomController>().SendMessage("HandleMenuKeys");
            Release(keyboard.escapeKey); UnityEngine.InputSystem.InputSystem.Update();
            Assert.That(screen.HostRoom.IsOpen, Is.False, "Escape must cancel the allocation, not merely hide its modal.");
            escapeLate(200, credential);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            screen.HostButton.onClick.Invoke(); screen.HostRoom.Create.onClick.Invoke();
            Assert.That(exchange.Paths.Count(path => path == "POST /v1/rooms/allocate"), Is.EqualTo(3));
            exchange.Replies.Last()(503, "{\"code\":\"no_available_rooms\"}");
            Assert.That(screen.HostButton.interactable && screen.HostRoom.Create.interactable, Is.True);
            Assert.That(screen.HostRoom.Status.text, Does.Contain("No dedicated rooms available"));
            yield return null;
        }
        [UnityTest]
        public IEnumerator HttpCodeResolve_MapsFailureWithoutConnecting()
        {
            var exchange = new Exchange(); ConfigureOnlineTestDirectory(exchange);
            Assert.That(manager.SelectDirectoryMode(RoomSessionMode.Online), Is.True);
            var result = RoomJoinFailureReason.None;
            manager.JoinRoomByCode("abc234", failure => result = failure);
            Assert.That(exchange.Paths.Last(), Is.EqualTo("GET /v1/rooms/code/ABC234"));
            Assert.That(manager.DirectoryBusy, Is.True);
            exchange.Replies.Last()(401, "{\"code\":\"unauthorized\"}");
            Assert.That(result, Is.EqualTo(RoomJoinFailureReason.Unauthorized));
            Assert.That(manager.DirectoryBusy, Is.False);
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
            ConfigureOnlineTestDirectory(exchange);
            OpenPanel(); var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            exchange.Replies.Last()(200, "{\"rooms\":[]}");
            var screen = hub.GetComponent<MultiplayerHubView>();
            screen.HostButton.onClick.Invoke();
            screen.HostRoom.Create.onClick.Invoke();
            exchange.Replies.Last()(200, Room(epoch, key: key));
            Assert.That(NetworkClient.active, Is.True);
            Assert.That(NetworkServer.active, Is.False, "Allocate must call StartClient, never StartHost.");
            hub.ReportConnectionState(false, "");
            Assert.That(manager.DirectoryBusy, Is.True, "Keep the action locked through Mirror connection/admission.");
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
