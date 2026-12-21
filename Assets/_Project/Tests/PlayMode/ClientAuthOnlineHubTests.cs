#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityEngine.TextCore.Text;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class ClientAuthOnlineHubTests : LobbyTestFixture
    {
        [TestCase(1920,1080,1440,810)] [TestCase(2560,1440,1920,1080)]
        [TestCase(1366,768,1280,720)] [TestCase(1280,720,1280,720)]
        [TestCase(1024,600,1024,600)] [TestCase(0,0,1,1)]
        public void WindowedSize_UsesThreeQuarterWorkAreaWithSafeMinimumAndMonitorClamp(int width, int height, int expectedWidth, int expectedHeight)
            => Assert.That(ScreenDisplayController.WindowedResolutionFor(width, height), Is.EqualTo(new Vector2Int(expectedWidth, expectedHeight)));

        [Test]
        public void AuthStartup_InteractiveOnly_PreservesHeadlessAndEveryAutomatedRole()
        {
            Assert.That(AuthMenuController.ShouldRouteToAuth(true, ArenaLaunchOptions.Read(Array.Empty<string>())), Is.True);
            Assert.That(AuthMenuController.ShouldRouteToAuth(false, ArenaLaunchOptions.Read(Array.Empty<string>())), Is.False);
            foreach (var flag in new[] { "--dedicated-server", "--arena-host", "--arena-client", "--arena-server" })
                Assert.That(AuthMenuController.ShouldRouteToAuth(true, ArenaLaunchOptions.Read(new[] { flag })), Is.False, flag);
        }

        [UnityTearDown]
        public IEnumerator ClearAccountFixture()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            yield return null;
        }
        [UnityTest]
        public IEnumerator GuestOnlineGate_MasksPasswordAndNeverAllocates_WhileLanRemainsAvailable()
        {
            var paths = new List<string>();
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, reply) =>
            { paths.Add(path); reply(200, "{\"rooms\":[]}"); return () => { }; });
            yield return null;
            OpenPanel(); var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
            hub.SelectOnline();
            var screen = hub.GetComponent<MultiplayerHubView>();
            Assert.That(screen.SignInButton, Is.Not.Null);
            Assert.That(screen.SignInButton.gameObject.activeInHierarchy, Is.True);
            Assert.That(screen.SwitchToLanButton.gameObject.activeSelf, Is.False);
            Assert.That(screen.HostButton.interactable || screen.JoinCodeButton.interactable, Is.False);
            Assert.That(screen.StatusText, Does.Contain("Sign in"));
            Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Is.EqualTo("MainMenu"));
            screen.HostButton.onClick.Invoke(); screen.JoinCodeButton.onClick.Invoke();
            Assert.That(paths.Contains("/v1/rooms/allocate"), Is.False);
            manager.FixtureAdmission = null;
            hub.SelectLan();
            Assert.That(screen.HostButton.interactable, Is.False);
            Assert.That(screen.DirectConnect.Open.interactable, Is.False);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            if (!ClientAccountRuntime.CanCreateAccountView) { AssertNoAccountVisuals(); yield break; }
            hub.SelectOnline();
            screen.SignInButton.onClick.Invoke();
            yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "AuthMenu"
                && Object.FindAnyObjectByType<ClientAccountView>() != null);
            var document = Object.FindAnyObjectByType<UIDocument>();
            Assert.That(document.panelSettings.themeStyleSheet, Is.Not.Null);
            Assert.That(document.rootVisualElement.Query<TextField>().ToList().Exists(field => field.isPasswordField), Is.True);
            Assert.That(paths.Contains("/v1/rooms/allocate"), Is.False);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
        }
        [UnityTest]
        public IEnumerator GuestCannotBypassHubGateByCallingManagerOnlineCreateDirectly()
        {
            var posts = 0;
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, reply) =>
            { if (method == "POST") posts++; reply(200, "{\"rooms\":[]}"); return () => { }; });
            yield return null;
            Assert.That(manager.SelectDirectoryMode(RoomSessionMode.Online), Is.True);
            manager.StartHostedRoom();
            Assert.That(posts, Is.Zero); Assert.That(manager.DirectoryBusy, Is.False);
            Assert.That(manager.ConnectionStatus, Does.Contain("Sign in"));
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
        }
        [UnityTest]
        public IEnumerator HttpSessionExpiry_DoesNotReopenHiddenHubOverLobbyOrGameplay()
        {
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, reply) =>
            { reply(200, "{\"rooms\":[]}"); return () => { }; });
            yield return null;
            var store = ClientAccountRuntime.Instance.Store; var now = System.DateTimeOffset.UtcNow;
            store.SetAuthenticatedSession(new AuthenticatedUserSession(new string('u', 43), "player", "Player", new string('a', 43),
                new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));
            OpenPanel(); var hub = Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
            hub.Hide(); store.Clear();
            Assert.That(hub.GetComponent<MultiplayerHubView>().Visible, Is.False);
        }
        private void AssertNoAccountVisuals()
        {
            Assert.That(manager.GetComponent<ClientAccountView>(), Is.Null);
            Assert.That(manager.GetComponent<UIDocument>(), Is.Null);
            Assert.That(ClientAccountRuntime.Instance.GateVisible, Is.False);
        }
        [Serializable] private sealed class FontBinding { public FontAsset m_DefaultFontAsset = null; }
        [Test]
        public void TextSettings_BindSerializedDefaultBeforeAnyTextJob_WithoutDocument()
        {
            var font = ScriptableObject.CreateInstance<FontAsset>();
            PanelTextSettings settings = null;
            try
            {
                var resources = typeof(ClientAccountView).Assembly.GetType("SmallArena.Client.UI.AccountPanelResources", true);
                var create = resources.GetMethod("CreateTextSettings", BindingFlags.Static | BindingFlags.NonPublic);
                Assert.That(create, Is.Not.Null);
                settings = (PanelTextSettings)create.Invoke(null, new object[] { font });
                Assert.That(JsonUtility.FromJson<FontBinding>(JsonUtility.ToJson(settings)).m_DefaultFontAsset, Is.SameAs(font));
                Assert.That(manager.GetComponent<UIDocument>() == null || ClientAccountRuntime.CanCreateAccountView, Is.True);
            }
            finally { if (settings != null) Object.DestroyImmediate(settings); Object.DestroyImmediate(font); }
        }
        [UnityTest]
        public IEnumerator AccountViewLifecycle_QueuesBackgroundEvents_AndReleasesOwnedVisuals()
        {
            var runtime = ClientAccountRuntime.Ensure(manager);
            Assert.That(ClientAccountRuntime.Ensure(manager), Is.SameAs(runtime));
            Assert.That(Object.FindObjectsByType<ClientAccountRuntime>().Length, Is.EqualTo(1));
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                AssertNoAccountVisuals();
                var isolated = manager.gameObject.AddComponent<ClientAccountView>(); isolated.Bind(runtime);
                Assert.That(manager.GetComponent<UIDocument>(), Is.Null, "Even explicit Bind must not build visuals without graphics capability.");
                Object.Destroy(isolated); yield return null;
                AssertNoAccountVisuals();
            }
            else
            {
                Assert.That(manager.GetComponent<ClientAccountView>(), Is.Null, "Menu/manager must never auto-attach the full form.");
                var first = manager.gameObject.AddComponent<ClientAccountView>(); first.Bind(runtime);
                var settings = manager.GetComponent<UIDocument>().panelSettings;
                if (runtime.Auth == null)
                {
                    var root = manager.GetComponent<UIDocument>().rootVisualElement;
                    root.Q<TextField>("AuthUsername").value = "player"; var password = root.Q<TextField>("AuthPassword"); password.value = "short";
                    Assert.That(root.Q<UnityEngine.UIElements.Button>("AuthSubmit").enabledSelf, Is.True);
                    yield return Until(() => root.panel != null);
                    // This lifecycle harness has no focused AuthMenu; exercise the action directly.
                    typeof(ClientAccountView).GetMethod("Submit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(first, null);
                    Assert.That(root.Q<Label>("AuthFeedback").text, Does.Contain("not configured"));
                    Assert.That(runtime.Store.IsAuthenticated, Is.False);
                }
                first.enabled = false; yield return null; first.enabled = true; yield return null;
                Assert.That(manager.GetComponent<UIDocument>().rootVisualElement.Query<VisualElement>("AccountCard").ToList().Count, Is.EqualTo(1));
                Object.Destroy(first); yield return Until(() => manager.GetComponent<UIDocument>() == null && settings == null);
                Assert.That(manager.GetComponent<UIDocument>(), Is.Null);
                Assert.That(settings == null, Is.True, "Owned panel assets must be released with the view.");
                var second = manager.gameObject.AddComponent<ClientAccountView>(); second.Bind(runtime);
                Assert.That(manager.GetComponent<UIDocument>().panelSettings, Is.Not.Null);
            }
            var change = Task.Run(() => runtime.Store.Clear());
            yield return Until(() => change.IsCompleted); change.GetAwaiter().GetResult(); yield return null;
            Assert.That(runtime.OnlineAuthorized, Is.False);
            Assert.That(runtime.Store.Current, Is.Null);
            if (!ClientAccountRuntime.CanCreateAccountView) AssertNoAccountVisuals();
        }
        [UnityTest]
        public IEnumerator AuthRuntime_LoginRefreshAllocationAndTicket_WorkWithoutAccountView()
        {
            using (var backend = new LoopbackAuthBackend())
            {
                manager.ConfigureOnlineDirectory(backend.Url);
                var runtime = ClientAccountRuntime.Ensure(manager);
                Assert.That(runtime.Auth, Is.Not.Null);
                if (!ClientAccountRuntime.CanCreateAccountView) AssertNoAccountVisuals();
                var login = runtime.Auth.LoginAsync("player", "a long test passphrase");
                yield return Until(() => login.IsCompleted); login.GetAwaiter().GetResult();
                var refresh = runtime.Auth.RefreshAsync();
                yield return Until(() => refresh.IsCompleted); refresh.GetAwaiter().GetResult();
                Assert.That(runtime.OnlineAuthorized, Is.True);
                var allocated = false;
                manager.ClientAllocateRoom((room, failure) =>
                {
                    Assert.That(failure, Is.EqualTo(RoomJoinFailureReason.None));
                    Assert.That(room.admissionTicket, Has.Length.EqualTo(43));
                    Assert.That(room.allocationGeneration, Is.EqualTo(7)); allocated = true;
                });
                yield return Until(() => allocated);
                var ticketed = false;
                manager.ClientJoinTicket(backend.RoomId, "ABC234", (room, failure) =>
                {
                    Assert.That(failure, Is.EqualTo(RoomJoinFailureReason.None));
                    Assert.That(room.admissionTicket, Has.Length.EqualTo(43)); ticketed = true;
                });
                yield return Until(() => ticketed);
                Assert.That(backend.AuthenticatedActions, Is.EqualTo(2));
                Assert.That(backend.ValidIdempotencyKey, Is.True);
                if (!ClientAccountRuntime.CanCreateAccountView) AssertNoAccountVisuals();
            }
        }
        [UnityTest]
        public IEnumerator RedesignedCreateRoom_RealRaycast_AllocatesAuthenticatedRoomAndShowsLobby()
        {
            using (var backend = new LoopbackAuthBackend())
            {
                manager.ConfigureOnlineDirectory(backend.Url); var account = ClientAccountRuntime.Ensure(manager);
                var login = account.Auth.LoginAsync("player", "a long test passphrase");
                yield return Until(() => login.IsCompleted); login.GetAwaiter().GetResult();
                var refresh = account.Auth.RefreshAsync(); yield return Until(() => refresh.IsCompleted); refresh.GetAwaiter().GetResult();
                var admitted = false;
                transport.OnServerConnectedWithAddress = (id, address) =>
                {
                    transport.OnServerConnectedWithAddress = null;
                    NetworkServer.Listen(4);
                    NetworkServer.OnConnectedEvent = connection => connection.isAuthenticated = true;
                    NetworkServer.RegisterHandler<DedicatedRoomAdmissionRequest>((connection, message) =>
                    {
                        Assert.That(message.ProtocolVersion, Is.EqualTo(SmallArena.Protocol.ReconnectProtocol.Version));
                        Assert.That(message.Claim.RoomInstanceId, Is.EqualTo(backend.RoomId));
                        Assert.That(message.Claim.RoomOwnerKey, Is.EqualTo(new string('o', 43)));
                        Assert.That(message.AdmissionTicket, Is.EqualTo(new string('t', 43))); Assert.That(message.AllocationGeneration, Is.EqualTo(7));
                        admitted = true;
                        connection.Send(new LobbySnapshot { RoomCode = "ABC234", RoomInstanceId = backend.RoomId, LocalConnectionId = connection.connectionId,
                            IsDedicatedServer = true, Phase = LobbyPhase.Waiting, Members = new[] { new LobbyMember { ConnectionId = connection.connectionId, IsHost = true, DisplayName = "Player" } } });
                    });
                    transport.OnServerConnectedWithAddress.Invoke(id, address);
                };
                OpenPanel(); var hub = Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
                var screen = hub.GetComponent<MultiplayerHubView>();
                Assert.That(screen.RefreshButton.colors.normalColor, Is.EqualTo(PartyUiTheme.WarmNeutral));
                yield return new WaitForSecondsRealtime(.3f); Canvas.ForceUpdateCanvases();
                var button = screen.HostButton;
                Assert.That(button.interactable, Is.True);
                var point = RectTransformUtility.WorldToScreenPoint(null, button.GetComponent<RectTransform>().TransformPoint(button.GetComponent<RectTransform>().rect.center));
                var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { position = point };
                var hits = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointer, hits);
                Assert.That(hits.Count, Is.GreaterThan(0));
                var target = UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(hits[0].gameObject);
                Assert.That(target, Is.EqualTo(button.gameObject), "Create Room must not be covered by a decorative raycast target.");
                UnityEngine.EventSystems.ExecuteEvents.Execute(target, pointer, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
                Assert.That(screen.HostRoom.IsOpen, Is.True);
                screen.HostRoom.Create.onClick.Invoke();
                yield return Until(() => NetworkClient.active || account.LastError.Length > 0);
                Assert.That(account.LastError, Is.Empty);
                Assert.That(backend.AuthenticatedActions, Is.EqualTo(1)); Assert.That(backend.ValidIdempotencyKey, Is.True);
                Assert.That(manager.networkAddress, Is.EqualTo("127.0.0.1")); Assert.That(transport.Port, Is.EqualTo(7778));
                yield return Until(() => admitted && view.RoomVisible);
                Assert.That(screen.Visible, Is.False);
            }
        }
        [UnityTest]
        public IEnumerator RedesignedCreateRoom_AllocationFailureIsReadableAndUnlocksWithoutHosting()
        {
            using (var backend = new LoopbackAuthBackend { RejectAllocations = true })
            {
                manager.ConfigureOnlineDirectory(backend.Url); var account = ClientAccountRuntime.Ensure(manager);
                var login = account.Auth.LoginAsync("player", "a long test passphrase");
                yield return Until(() => login.IsCompleted); login.GetAwaiter().GetResult();
                OpenPanel(); var hub = Object.FindAnyObjectByType<MultiplayerHubController>(); hub.SelectOnline();
                var screen = hub.GetComponent<MultiplayerHubView>(); screen.HostButton.onClick.Invoke();
                screen.HostRoom.Create.onClick.Invoke();
                yield return Until(() => account.LastError.Length > 0);
                yield return null;
                Assert.That(screen.HostButton.interactable, Is.True);
                Assert.That(screen.StatusText, Does.Contain("dedicated").IgnoreCase);
                var status = (TMPro.TMP_Text)typeof(MultiplayerHubView).GetField("statusText", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(screen);
                Assert.That(status.gameObject.activeInHierarchy, Is.True); Assert.That(status.color.a, Is.GreaterThan(.9f));
                Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            }
        }
        internal sealed class LoopbackAuthBackend : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource stop = new CancellationTokenSource();
            private readonly Task pump;
            private int authenticatedActions, validIdempotencyKey;
            private int rejectLogin;
            public void RejectLogins(bool reject = true) => Interlocked.Exchange(ref rejectLogin, reject ? 1 : 0);
            public int AuthenticatedActions => Volatile.Read(ref authenticatedActions);
            public bool ValidIdempotencyKey => Volatile.Read(ref validIdempotencyKey) == 1;
            public string Url { get; }
            public string RoomId { get; } = Guid.NewGuid().ToString("N");
            private string displayName = "Player";
            private int profileUpdates;
            private int logoutRequests;
            public bool RejectAllocations;
            public Func<string, string, ClientHttpResponse> SettingsResponse;
            private string tutorialStatus = "legacy";
            private int tutorialCompletionRequests;
            public char PlayerIdCharacter = 'u';
            public Func<long> SettingsRevision;
            public string TutorialStatus
            {
                get => Volatile.Read(ref tutorialStatus);
                set => Volatile.Write(ref tutorialStatus, value);
            }
            public int TutorialCompletionRequests => Volatile.Read(ref tutorialCompletionRequests);
            public string TutorialCompletedUserId { get; private set; }
            public int ProfileUpdates => Volatile.Read(ref profileUpdates);
            public int LogoutRequests => Volatile.Read(ref logoutRequests);
            private string Profile => JsonUtility.ToJson(new AuthProfileDto { id = new string(PlayerIdCharacter, 43), username = "player", displayName = Volatile.Read(ref displayName) });
            public LoopbackAuthBackend()
            {
                listener.Start(); Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                pump = Task.Run(Serve);
            }
            private async Task Serve()
            {
                try
                {
                    while (!stop.IsCancellationRequested)
                    {
                        using (var peer = await listener.AcceptTcpClientAsync())
                        using (var stream = peer.GetStream())
                        using (var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true))
                        {
                            var first = await reader.ReadLineAsync();
                            var path = first.Split(' ')[1]; var length = 0; var bearer = ""; var key = "";
                            for (var line = await reader.ReadLineAsync(); !string.IsNullOrEmpty(line); line = await reader.ReadLineAsync())
                            {
                                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Substring(15).Trim());
                                if (line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase)) bearer = line.Substring(14).Trim();
                                if (line.StartsWith("Idempotency-Key:", StringComparison.OrdinalIgnoreCase)) key = line.Substring(16).Trim();
                            }
                            if (length < 0 || length > 8192) throw new InvalidDataException("Oversized fixture request.");
                            var body = new char[length]; var read = 0;
                            while (read < length) { var count = await reader.ReadAsync(body, read, length - read); if (count == 0) throw new EndOfStreamException(); read += count; }
                            var room = "{\"roomId\":\"" + RoomId + "\",\"roomCode\":\"ABC234\",\"roomName\":\"Test\",\"host\":\"127.0.0.1\",\"port\":7778,\"maxPlayers\":4,\"currentPlayers\":1,\"state\":\"WaitingForPlayers\",\"protocolVersion\":5";
                            var status = 200; string json;
                            if (path == "/v1/auth/login" && Volatile.Read(ref rejectLogin) != 0) { status = 401; json = "{\"error\":\"invalid_credentials\"}"; }
                            else if (path == "/v1/auth/register") { status = 201; json = Profile; }
                            else if (path == "/me/tutorial-completion")
                            {
                                if (first.StartsWith("PUT ", StringComparison.Ordinal) && length == 0 &&
                                    (bearer == "Bearer " + new string('a', 43) || bearer == "Bearer " + new string('b', 43)))
                                {
                                    TutorialCompletedUserId = new string(PlayerIdCharacter, 43);
                                    if (TutorialStatus == "pending") TutorialStatus = "completed";
                                    status = 204; json = "";
                                }
                                else { status = 401; json = "{\"error\":\"invalid_credentials\"}"; }
                                Interlocked.Increment(ref tutorialCompletionRequests);
                            }
                            else if (path == "/v1/auth/login" || path == "/v1/auth/refresh")
                            {
                                var tutorial = TutorialStatus == null ? "" : "\"tutorialStatus\":\"" + TutorialStatus + "\",";
                                json = "{\"accessToken\":\"" + new string(path.EndsWith("login") ? 'a' : 'b', 43) + "\",\"refreshToken\":\"" + new string(path.EndsWith("login") ? 'r' : 's', 43) + "\",\"expiresInSeconds\":900," + tutorial + "\"settingsRevision\":" + (SettingsRevision?.Invoke() ?? 0) + ",\"user\":" + Profile + "}";
                            }
                            else if (path == "/me/settings")
                            {
                                var response = SettingsResponse?.Invoke(first.Split(' ')[0], new string(body))
                                    ?? M6AccountSettingsTests.DirectoryStub.Snapshot(0);
                                status = (int)response.Status; json = response.Body;
                            }
                            else if (path == "/v1/auth/logout")
                            {
                                if (bearer != "Bearer " + new string('a', 43) && bearer != "Bearer " + new string('b', 43)) { status = 401; json = "{\"error\":\"invalid_credentials\"}"; }
                                else { Interlocked.Increment(ref logoutRequests); status = 204; json = ""; }
                            }
                            else if (path == "/v1/auth/display-name")
                            {
                                if (bearer != "Bearer " + new string('a', 43) && bearer != "Bearer " + new string('b', 43)) { status = 401; json = "{\"error\":\"invalid_credentials\"}"; }
                                else
                                {
                                    var update = JsonUtility.FromJson<DisplayNameRequest>(new string(body));
                                    Volatile.Write(ref displayName, update.displayName); Interlocked.Increment(ref profileUpdates);
                                    json = JsonUtility.ToJson(new DisplayNameResponse { userId = new string('u', 43), username = "player", displayName = update.displayName });
                                }
                            }
                            else if (path == "/v1/rooms/allocate" || path.EndsWith("/tickets"))
                            {
                                if (path.EndsWith("allocate") && RejectAllocations) { status = 503; json = "{\"code\":\"no_available_rooms\"}"; }
                                else if (bearer != "Bearer " + new string('b', 43)) { status = 401; json = "{\"code\":\"unauthorized\"}"; }
                                else
                                {
                                    Interlocked.Increment(ref authenticatedActions);
                                    if (path.EndsWith("allocate"))
                                    {
                                        if (Guid.TryParseExact(key, "N", out _)) Interlocked.Exchange(ref validIdempotencyKey, 1);
                                        json = room + ",\"ownerKey\":\"" + new string('o', 43) + "\",\"admissionTicket\":\"" + new string('t', 43) + "\",\"allocationGeneration\":7,\"expiresInSeconds\":30}";
                                    }
                                    else { status = 201; json = "{\"ticket\":\"" + new string('t', 43) + "\",\"allocationGeneration\":7,\"expiresInSeconds\":30,\"room\":" + room + "}}"; }
                                }
                            }
                            else json = "{\"rooms\":[]}";
                            var payload = Encoding.UTF8.GetBytes(json);
                            var header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " OK\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + payload.Length + "\r\n\r\n");
                            await stream.WriteAsync(header, 0, header.Length); await stream.WriteAsync(payload, 0, payload.Length);
                        }
                    }
                }
                catch (Exception error) when (stop.IsCancellationRequested && (error is SocketException || error is ObjectDisposedException || error is IOException || error is InvalidOperationException)) { }
            }
            public void Dispose()
            { stop.Cancel(); listener.Stop(); pump.GetAwaiter().GetResult(); stop.Dispose(); }
        }
    }
    // Cross-scene UI tests use the real Input System, not the network fixture's temporary InputTestRuntime.
    public sealed class ClientAuthOnlineHubTests_SceneFlows
    {
        private ArenaNetworkManager manager;
        [UnitySetUp]
        public IEnumerator LoadMenu()
        {
            yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            manager = (ArenaNetworkManager)NetworkManager.singleton;
            manager.SetRoomDirectoryService(new InMemoryRoomDirectoryService());
        }
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (NetworkManager.singleton != null) Object.Destroy(NetworkManager.singleton.gameObject);
            yield return null;
            NetworkManager.ResetStatics(); Transport.active = null;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(UnityEngine.SceneManagement.SceneManager.CreateScene("Auth scene test cleanup"));
            if (scene.IsValid() && scene.isLoaded) yield return UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
        }
        private static IEnumerator Until(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 15;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, "Timed out waiting for auth/scene transition.");
        }
        [UnityTest]
        public IEnumerator Startup_BootstrapRequiresExplicitSelection_AndUnsignedEditorMenuRedirects()
        {
            var runtime = ClientAccountRuntime.Ensure(manager);
            Assert.That(runtime.Store.IsAuthenticated, Is.False);
            TestAccount.Login(runtime); // Even a stale selection must not skip the interactive startup gate.
            yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("Bootstrap"); yield return null;
            typeof(AuthMenuController).GetMethod("RouteBootstrap", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            var destination = ClientAccountRuntime.CanCreateAccountView ? "AuthMenu" : "MainMenu";
            yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == destination); yield return null;
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(AuthMenuController.RedirectUnsignedMainMenu(false), Is.False);
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                yield break;
            }
            Assert.That(runtime.Store.IsAuthenticated, Is.False);
            Assert.That(Object.FindAnyObjectByType<ClientAccountView>().GetComponent<UIDocument>().rootVisualElement.Q("AuthGuest"), Is.Null);
            TestAccount.Login(runtime); runtime.CompleteAccountSelection(runtime.Store.Generation);
            yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu"); yield return null;
            Assert.That(AuthMenuController.RedirectUnsignedMainMenu(false), Is.False, "Authenticated selection is valid for this session.");
            runtime.Store.Clear();
            Assert.That(AuthMenuController.RedirectUnsignedMainMenu(true), Is.False, "Automated tests retain caller-owned scene routing.");
            Assert.That(AuthMenuController.RedirectUnsignedMainMenu(false), Is.True, "Interactive editor Play from unsigned MainMenu must enter AuthMenu.");
            yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "AuthMenu");
        }

        [UnityTest]
        public IEnumerator FirstRunTutorial_RejectsUnknownStatusThenRoutesOnePendingSelectionDirectly()
        {
            if (!ClientAccountRuntime.CanCreateAccountView) yield break;
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend { TutorialStatus = null })
            {
                var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                var scenes = new System.Collections.Generic.List<string>();
                void OnLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode _) => scenes.Add(scene.name);
                UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnLoaded;
                try
                {
                    manager.ConfigureOnlineDirectory(backend.Url);
                    var runtime = ClientAccountRuntime.Ensure(manager);
                    runtime.ShowLogin();
                    yield return Until(() => Object.FindAnyObjectByType<ClientAccountView>() != null);
                    var accountView = Object.FindAnyObjectByType<ClientAccountView>();
                    var root = accountView.GetComponent<UIDocument>().rootVisualElement;
                    var password = root.Q<TextField>("AuthPassword");
                    root.Q<TextField>("AuthUsername").value = "player";
                    password.value = "a long test passphrase";
                    using (var enter = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None)) password.SendEvent(enter);
                    yield return Until(() => root.Q<Label>("AuthFeedback").text.Contains("Tutorial status"));
                    Assert.That(runtime.Store.Current, Is.Null);
                    Assert.That(scenes, Is.EqualTo(new[] { "AuthMenu" }));

                    backend.TutorialStatus = "pending";
                    var login = runtime.Auth.LoginAsync("player", "a long test passphrase");
                    yield return Until(() => login.IsCompleted);
                    var selected = login.GetAwaiter().GetResult();
                    Assert.That(runtime.CompleteAccountSelection(selected - 1), Is.False);
                    Assert.That(runtime.CompleteAccountSelection(selected), Is.True);
                    Assert.That(runtime.CompleteAccountSelection(selected), Is.True);
                    yield return Until(() => Object.FindAnyObjectByType<TutorialView>() != null);
                    Assert.That(scenes, Is.EqualTo(new[] { "AuthMenu", "Arena_MVP" }));
                    Assert.That(Object.FindObjectsByType<TutorialView>().Length, Is.EqualTo(1));
                    Assert.That(runtime.Store.Current.UserId, Is.EqualTo(new string('u', 43)));
                }
                finally
                {
                    UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnLoaded;
                    Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl);
                }
            }
        }

        [UnityTest]
        public IEnumerator FirstRunTutorial_MainMenuReentrySavesCompletionAndRoutesLaterSignInToMenu()
        {
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend { TutorialStatus = "pending" })
            {
                var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                try
                {
                    manager.ConfigureOnlineDirectory(backend.Url);
                    var runtime = ClientAccountRuntime.Ensure(manager);
                    yield return SignIn(runtime);
                    yield return EnterPendingTutorial(runtime);
                    yield return LeaveTutorial();
                    Assert.That(backend.TutorialCompletionRequests, Is.Zero, "Leaving early must not count.");
                    Assert.That(runtime.Store.Current.TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Pending));

                    yield return SignIn(runtime);
                    yield return EnterPendingTutorial(runtime);
                    yield return LeaveTutorial();
                    var generation = runtime.Store.Generation;
                    var selectedUser = runtime.Store.CurrentAtGeneration(generation).UserId;
                    Object.FindAnyObjectByType<MainMenuController>().OnTutorialClicked();
                    yield return FinishTutorialDrills();
                    var coach = Object.FindAnyObjectByType<TutorialView>();
                    Assert.That(coach.GetComponentInChildren<TMP_Text>().text,
                        Does.Match("Saving progress|Progress saved"), "A pending account reentering from MainMenu must save completion.");
                    yield return Until(() => runtime.Store.CurrentAtGeneration(generation)?.TutorialStatus == FirstRunTutorialStatus.Completed);
                    Assert.That(backend.TutorialCompletionRequests, Is.EqualTo(1));
                    Assert.That(backend.TutorialCompletedUserId, Is.EqualTo(selectedUser));
                    yield return LeaveTutorial();

                    // Replay in the same completed session must not send another write.
                    Object.FindAnyObjectByType<MainMenuController>().OnTutorialClicked();
                    yield return FinishTutorialDrills();
                    yield return LeaveTutorial();
                    Assert.That(backend.TutorialCompletionRequests, Is.EqualTo(1));

                    yield return SignIn(runtime);
                    Assert.That(runtime.Store.Current.TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Completed));
                    if (ClientAccountRuntime.CanCreateAccountView)
                    {
                        Assert.That(runtime.CompleteAccountSelection(runtime.Store.Generation), Is.True);
                        yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu");
                        Assert.That(Object.FindAnyObjectByType<TutorialView>(), Is.Null);
                    }
                }
                finally { Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl); }
            }
        }

        [UnityTest]
        public IEnumerator FirstRunTutorial_LegacyReplayAndReplacedSelectionDoNotWriteCompletion()
        {
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend())
            {
                var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                try
                {
                    manager.ConfigureOnlineDirectory(backend.Url);
                    var runtime = ClientAccountRuntime.Ensure(manager);
                    var login = runtime.Auth.LoginAsync("player", "a long test passphrase");
                    yield return Until(() => login.IsCompleted);
                    login.GetAwaiter().GetResult();
                    Assert.That(runtime.Store.Current.TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Legacy));

                    Object.FindAnyObjectByType<MainMenuController>().OnTutorialClicked();
                    yield return FinishTutorialDrills();
                    yield return LeaveTutorial();
                    Assert.That(backend.TutorialCompletionRequests, Is.Zero);

                    backend.TutorialStatus = "pending";
                    login = runtime.Auth.LoginAsync("player", "a long test passphrase");
                    yield return Until(() => login.IsCompleted);
                    var selected = login.GetAwaiter().GetResult();
                    Assert.That(runtime.Store.CurrentAtGeneration(selected).TutorialStatus, Is.EqualTo(FirstRunTutorialStatus.Pending));
                    Object.FindAnyObjectByType<MainMenuController>().OnTutorialClicked();
                    TestAccount.Login(runtime); // Replaces the generation before the queued scene load completes.
                    yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP");
                    Assert.That(Object.FindAnyObjectByType<TutorialView>(), Is.Null);
                    Assert.That(runtime.Store.CurrentAtGeneration(selected), Is.Null);
                    Assert.That(backend.TutorialCompletionRequests, Is.Zero);
                }
                finally { Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl); }
            }
        }

        private static IEnumerator SignIn(ClientAccountRuntime runtime)
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu");
            var login = runtime.Auth.LoginAsync("player", "a long test passphrase");
            yield return Until(() => login.IsCompleted);
            login.GetAwaiter().GetResult();
        }

        private static IEnumerator EnterPendingTutorial(ClientAccountRuntime runtime)
        {
            var generation = runtime.Store.Generation;
            var started = ClientAccountRuntime.CanCreateAccountView
                ? runtime.CompleteAccountSelection(generation)
                : (bool)typeof(SceneNavigation).GetMethod("TryLoadTutorial", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { generation });
            Assert.That(started, Is.True);
            yield return Until(() => Object.FindAnyObjectByType<TutorialView>() != null);
        }

        private static IEnumerator LeaveTutorial()
        {
            Object.FindAnyObjectByType<InGameMenuController>().LeaveMatch();
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu");
            yield return null;
        }

        private static IEnumerator FinishTutorialDrills()
        {
            yield return Until(() => Object.FindAnyObjectByType<TutorialView>() != null);
            var coach = Object.FindAnyObjectByType<TutorialView>();
            yield return Until(() => coach.GetComponentInChildren<TMP_Text>() != null);
            var prompt = coach.GetComponentInChildren<TMP_Text>();
            var setStep = typeof(TutorialView).GetMethod("SetStep", BindingFlags.Instance | BindingFlags.NonPublic);
            var onHit = typeof(TutorialView).GetMethod("OnHit", BindingFlags.Instance | BindingFlags.NonPublic);
            var weapon = typeof(TutorialView).GetField("weapon", BindingFlags.Instance | BindingFlags.NonPublic);
            var hitStep = Enum.Parse(setStep.GetParameters()[0].ParameterType, "Hit");
            var weapons = new[] { WeaponKind.Unarmed, WeaponKind.Slipper, WeaponKind.Broom, WeaponKind.FishGun, WeaponKind.Broom };
            // Inject the confirmed hit for each drill and let the real Tutorial advance and complete.
            for (var island = 0; island < weapons.Length; island++)
            {
                yield return Until(() => prompt.text.Contains($"Island {island + 1}/5"));
                var kind = weapons[island];
                weapon.SetValue(coach, kind);
                setStep.Invoke(coach, new[] { hitStep });
                onHit.Invoke(coach, new object[] { new AttackExecutedEvent
                {
                    StageIndex = island, Kind = kind, IsThrow = kind == WeaponKind.Slipper, ChargeFraction = 1f
                } });
            }
            yield return Until(() => prompt.text.Contains("Tutorial Complete"));
        }

        [UnityTest]
        public IEnumerator LiveFields_TogglePrimaryColorsAndInlineErrors_WithoutFocusLoss()
        {
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(AuthInputValidator.ValidateLogin("player", "short"), Is.Empty);
                Assert.That(AuthInputValidator.Validate("player", "Player", "short", true), Is.Not.Empty);
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                yield break;
            }
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend())
            {
                var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                try
                {
                    ClientAccountRuntime.Instance.ShowLogin();
                    yield return Until(() => Object.FindAnyObjectByType<ClientAccountView>() != null);
                    var accountView = Object.FindAnyObjectByType<ClientAccountView>();
                    var root = accountView.GetComponent<UIDocument>().rootVisualElement;
                    Assert.That(root.Q<TextField>("AuthDisplayName"), Is.Null);
                    var user = root.Q<TextField>("AuthUsername"); var password = root.Q<TextField>("AuthPassword");
                    var button = root.Q<UnityEngine.UIElements.Button>("AuthSubmit");
                    var userError = root.Q<Label>("AuthUsernameError"); var passwordError = root.Q<Label>("AuthPasswordError");
                    Assert.That(user.parent.ElementAt(user.parent.IndexOf(user) + 1), Is.SameAs(userError));
                    Assert.That(password.parent.ElementAt(password.parent.IndexOf(password) + 1), Is.SameAs(passwordError));
                    Assert.That(button.enabledSelf, Is.False); yield return null;
                    Assert.That(button.resolvedStyle.opacity, Is.EqualTo(.85f).Within(.01f));
                    user.value = "ab"; password.Focus(); password.value = "short";
                    Assert.That(userError.text, Is.Empty, "Login must not show registration syntax errors.");
                    Assert.That(button.enabledSelf, Is.True, "Login readiness is nonempty credentials, not registration's minimum length.");
                    yield return new WaitForSecondsRealtime(.2f);
                    Assert.That(button.resolvedStyle.opacity, Is.EqualTo(1));
                    Assert.That(button.resolvedStyle.backgroundColor, Is.EqualTo((Color)new Color32(246, 196, 83, 255)).Using(UnityEngine.TestTools.Utils.ColorEqualityComparer.Instance));
                    Assert.That(button.resolvedStyle.color.r, Is.LessThan(.2f), "AuthMenu uses Deep Ocean text on its amber primary action.");
                    accountView.SelectMode(true); password.value = "x";
                    Assert.That(button.enabledSelf, Is.False); Assert.That(passwordError.text, Does.Contain("1/15"));
                    user.value = "bad!"; password.value = new string('x', 15);
                    Assert.That(userError.text, Is.Not.Empty); Assert.That(button.enabledSelf, Is.False);
                    yield return null;
                    Assert.That(userError.resolvedStyle.fontSize, Is.EqualTo(14));
                    var border = user.Q<VisualElement>(className: "unity-text-field__input").resolvedStyle.borderTopColor;
                    Assert.That(border, Is.EqualTo((Color)new Color32(223, 112, 97, 255)).Using(UnityEngine.TestTools.Utils.ColorEqualityComparer.Instance));
                    user.Focus(); yield return null;
                    Assert.That(user.Q<VisualElement>(className: "unity-text-field__input").resolvedStyle.borderTopColor,
                        Is.EqualTo((Color)new Color32(223, 112, 97, 255)).Using(UnityEngine.TestTools.Utils.ColorEqualityComparer.Instance));
                    password.Focus(); yield return null;
                    Assert.That(user.Q<VisualElement>(className: "unity-text-field__input").resolvedStyle.borderTopColor,
                        Is.EqualTo((Color)new Color32(223, 112, 97, 255)).Using(UnityEngine.TestTools.Utils.ColorEqualityComparer.Instance));
                    user.value = "player"; Assert.That(userError.text, Is.Empty); Assert.That(button.enabledSelf, Is.True);
                    password.value = new string('x', 129); Assert.That(passwordError.text, Does.Contain("129/128")); Assert.That(button.enabledSelf, Is.False);
                    password.value = new string('x', 15); Assert.That(passwordError.text, Is.Empty); Assert.That(button.enabledSelf, Is.True);
                    accountView.SelectMode(false); password.value = "x"; password.value = "";
                    Assert.That(passwordError.text, Does.Contain("Enter your password")); Assert.That(button.enabledSelf, Is.False);
                    backend.RejectLogins(); password.value = "short";
                    using (var enter = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None)) password.SendEvent(enter);
                    Assert.That(button.enabledSelf, Is.False);
                    yield return Until(() => passwordError.text.Length > 0);
                    Assert.That(root.Q<Label>("AuthFeedback").text, Is.EqualTo(passwordError.text));
                    Assert.That(userError.text, Is.EqualTo(passwordError.text));
                    Assert.That(ClientAccountRuntime.Instance.Store.IsAuthenticated, Is.False);
                }
                finally { Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl); }
            }
        }
        [UnityTest]
        public IEnumerator AuthMenu_GuestAndAccountSwitch_KeepTokensOnlyInRam_WithoutNetworkSingletons()
        {
            var runtime = ClientAccountRuntime.Ensure(manager);
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                runtime.ShowLogin();
                Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Is.EqualTo("MainMenu"));
                yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("AuthMenu"); yield return null;
                Assert.That(Object.FindAnyObjectByType<ClientAccountView>(), Is.Null);
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                Assert.That(runtime.GateVisible, Is.False);
                Assert.That(NetworkManager.singleton == null, Is.True);
                yield break;
            }
            runtime.ShowLogin();
            yield return Until(() => Object.FindAnyObjectByType<ClientAccountView>() != null);
            Assert.That(NetworkManager.singleton == null, Is.True);
            Assert.That(Object.FindAnyObjectByType<ClientAccountView>().GetComponent<UIDocument>().rootVisualElement.Q("AuthGuest"), Is.Null);
            TestAccount.Login(runtime); runtime.CompleteAccountSelection(runtime.Store.Generation);
            yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu"); yield return null;
            Assert.That(runtime.Store.IsAuthenticated, Is.True);
            Assert.That(Object.FindAnyObjectByType<ClientAccountView>(), Is.Null);
            Assert.That(GameObject.Find("AccountStatusBar"), Is.Null);
            AssertNoHubAuthButtons(Object.FindAnyObjectByType<MultiplayerHubView>());
            var now = DateTimeOffset.UtcNow;
            runtime.Store.SetAuthenticatedSession(new AuthenticatedUserSession(new string('u', 43), "player", "Player", new string('a', 43), new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));
            runtime.SignOutToAuth();
            yield return Until(() => runtime.Auth?.IsEndingSession != true);
            Assert.That(runtime.Store.Current, Is.Null);
            yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "AuthMenu");
            Assert.That(runtime.Store.IsAuthenticated, Is.False);
        }

        [UnityTest]
        public IEnumerator HubHasNoAuthButtons_AndMainMenuLogoutClearsGuestAndAuthenticatedSessionsWithoutQuit()
        {
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend())
            {
                var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                try
                {
                    manager.ConfigureOnlineDirectory(backend.Url);
                    manager.SetRoomDirectoryService(new InMemoryRoomDirectoryService());
                    var runtime = ClientAccountRuntime.Ensure(manager); runtime.Store.Clear();
                    var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
                    var hubView = hub.GetComponent<MultiplayerHubView>();
                    Assert.That(GameObject.Find("AccountStatusBar"), Is.Null);
                    AssertNoHubAuthButtons(hubView);
                    foreach (var name in new[] { "SinglePlayerButton", "MultiplayerButton", "SettingsButton", "LogoutButton" })
                        Assert.That(GameObject.Find(name).GetComponent<UnityEngine.UI.Button>().IsInteractable(), Is.True, name);
                    Object.FindAnyObjectByType<MainMenuController>().OnMultiplayerClicked();
                    hub.SelectLan();
                    Assert.That(hubView.LanButton.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo("LAN").IgnoreCase);
                    Assert.That(hubView.OnlineButton.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo("ONLINE").IgnoreCase);
                    var lanColor = hubView.LanButton.colors.normalColor;
                    Assert.That(lanColor, Is.Not.EqualTo(hubView.OnlineButton.colors.normalColor));
                    hub.SelectOnline();
                    Assert.That(hubView.LanButton.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo("LAN").IgnoreCase);
                    Assert.That(hubView.OnlineButton.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo("ONLINE").IgnoreCase);
                    Assert.That(hubView.OnlineButton.colors.normalColor, Is.EqualTo(lanColor));
                    AssertNoHubAuthButtons(hubView);
                    Assert.That(hubView.SignInButton.gameObject.activeInHierarchy, Is.True);
                    Assert.That(hubView.HostButton.interactable, Is.False);
                    Assert.That(hubView.StatusText, Does.Contain("Sign in"));
                    if (!ClientAccountRuntime.CanCreateAccountView)
                    {
                        Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                        Assert.That(runtime.Store.Current, Is.Null);
                        yield break;
                    }
                    Object.FindAnyObjectByType<LobbyRoomView>().BackButton.onClick.Invoke(); yield return null;
                    GameObject.Find("LogoutButton").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
                    ConfirmDialogView.Active.ConfirmButton.onClick.Invoke();
                    Assert.That(runtime.Store.IsAuthenticated, Is.False);
                    yield return Until(() => Object.FindAnyObjectByType<ClientAccountView>() != null);
                    for (var attempt = 0; attempt < 2; attempt++)
                    {
                        Assert.That(Object.FindAnyObjectByType<ClientAccountView>().GetComponent<UIDocument>().rootVisualElement.Q("AuthGuest"), Is.Null);
                        TestAccount.Login(runtime); runtime.CompleteAccountSelection(runtime.Store.Generation);
                        yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu"); yield return null;
                        manager = (ArenaNetworkManager)NetworkManager.singleton;
                        manager.SetRoomDirectoryService(new InMemoryRoomDirectoryService());
                        var now = DateTimeOffset.UtcNow;
                        var session = attempt == 1 ? new AuthenticatedUserSession(new string('u', 43), "player", "Player", new string('a', 43), new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8)) : null;
                        if (session != null) runtime.Store.SetAuthenticatedSession(session);
                        Object.FindAnyObjectByType<MainMenuController>().OnMultiplayerClicked(); yield return null;
                        hubView = Object.FindAnyObjectByType<MultiplayerHubView>();
                        AssertNoHubAuthButtons(hubView);
                        Object.FindAnyObjectByType<LobbyRoomView>().BackButton.onClick.Invoke(); yield return null;
                        var logout = GameObject.Find("LogoutButton").GetComponent<UnityEngine.UI.Button>();
                        var quitRequested = false; Action quitting = () => quitRequested = true;
                        Application.quitting += quitting;
                        try
                        {
                            logout.onClick.Invoke();
                            ConfirmDialogView.Active.ConfirmButton.onClick.Invoke();
                            yield return Until(() => Object.FindAnyObjectByType<ClientAccountView>() != null);
                            Assert.That(runtime.Auth.IsEndingSession, Is.False);
                            Assert.That(runtime.Store.Current, Is.Null); Assert.That(runtime.Store.IsAuthenticated, Is.False);
                            if (attempt == 1) { Assert.That(session.AccessToken, Is.Null); Assert.That(session.RefreshToken, Is.Null); }
                            Assert.That(backend.LogoutRequests, Is.EqualTo(attempt + 1));
                            Assert.That(quitRequested, Is.False); Assert.That(Application.isPlaying, Is.True);
                        }
                        finally { Application.quitting -= quitting; }
                    }
                    Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
                }
                finally { Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl); }
            }
        }

        internal static void AssertNoHubAuthButtons(MultiplayerHubView view)
        {
            var panel = view.HostButton.transform.parent;
            Assert.That(panel.Find("HubAccountActions"), Is.Null);
            foreach (var button in panel.GetComponentsInChildren<UnityEngine.UI.Button>(true))
            {
                var label = button.GetComponentInChildren<TMPro.TMP_Text>(true)?.text;
                Assert.That(label, Is.Not.EqualTo("Logout")); Assert.That(label, Is.Not.EqualTo("Switch Account"));
            }
        }

        [UnityTest]
        public IEnumerator MainMenu_NameplateInitializesValidatesAndSavesVerifiedProfile_WithoutHeadlessVisuals()
        {
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend())
            {
                manager.ConfigureOnlineDirectory(backend.Url);
                var runtime = ClientAccountRuntime.Ensure(manager);
                var login = runtime.Auth.LoginAsync("player", "a long test password");
                yield return Until(() => login.IsCompleted); login.GetAwaiter().GetResult();
                if (!ClientAccountRuntime.CanCreateAccountView)
                {
                    Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                    var update = runtime.Auth.UpdateDisplayNameAsync("New Name");
                    yield return Until(() => update.IsCompleted); update.GetAwaiter().GetResult();
                    Assert.That(runtime.Store.Current.DisplayName, Is.EqualTo("New Name"));
                    Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null); yield break;
                }
                yield return Until(() => Object.FindAnyObjectByType<MainMenuProfileView>()?.GetComponent<UIDocument>() != null);
                var view = Object.FindAnyObjectByType<MainMenuProfileView>(); var root = view.GetComponent<UIDocument>().rootVisualElement;
                var field = root.Q<TextField>("MainMenuDisplayName");
                var label = root.Q<Label>("AccountDisplayName");
                var defaultRow = root.Q("AccountDisplayRow");
                var editRow = root.Q("AccountEditRow");
                var pencil = root.Q<UnityEngine.UIElements.Button>("EditDisplayName");
                var confirm = root.Q<UnityEngine.UIElements.Button>("ConfirmDisplayName");
                var cancel = root.Q<UnityEngine.UIElements.Button>("CancelDisplayName");
                yield return Until(() => label.text == "Player");
                Assert.That(defaultRow.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(pencil.text, Is.Empty); Assert.That(pencil.tooltip, Is.EqualTo("Edit display name"));
                Assert.That(GameObject.Find("AccountStatusBar"), Is.Null);
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = pencil; pencil.SendEvent(submit); }
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(field.isReadOnly, Is.False);
                yield return null;
                var input = field.Q(className: "unity-text-field__input");
                var accountPanel = root.Q("CharacterNameplate");
                var settingsRect = Array.Find(view.GetComponentsInChildren<RectTransform>(true), rect => rect.name == "SettingsButton");
                var settingsPosition = settingsRect.position;
                Debug.Log($"R02 UI root={root.layout} plate={accountPanel.worldBound} row={editRow.worldBound} field={field.worldBound} input={input.worldBound} inputContent={input.contentRect} font={input.resolvedStyle.fontSize} buttons={confirm.worldBound}/{cancel.worldBound}");
                var layoutPixel = Mathf.Max(1f, root.layout.height / Screen.height);
                Assert.That(input.worldBound.yMin, Is.GreaterThanOrEqualTo(field.worldBound.yMin - layoutPixel));
                Assert.That(input.worldBound.yMax, Is.LessThanOrEqualTo(field.worldBound.yMax + layoutPixel), "The input must fit inside its TextField.");
                Assert.That(input.contentRect.height, Is.GreaterThanOrEqualTo(input.resolvedStyle.fontSize + 2f));
                var text = input as UnityEngine.UIElements.TextElement ?? input.Q<UnityEngine.UIElements.TextElement>();
                Assert.That(text, Is.Not.Null, "The editing input must expose its rendered text element.");
                Debug.Log($"R02 text={text.worldBound} content={text.contentRect} font={text.resolvedStyle.fontSize}");
                Assert.That(text.worldBound.height, Is.GreaterThanOrEqualTo(text.resolvedStyle.fontSize));
                Assert.That(text.worldBound.yMin, Is.GreaterThanOrEqualTo(input.worldBound.yMin - layoutPixel));
                Assert.That(text.worldBound.yMax, Is.LessThanOrEqualTo(input.worldBound.yMax + layoutPixel));
                foreach (var control in new VisualElement[] { field, confirm, cancel })
                {
                    Assert.That(control.worldBound.yMin, Is.GreaterThanOrEqualTo(accountPanel.worldBound.yMin));
                    Assert.That(control.worldBound.yMax, Is.LessThanOrEqualTo(accountPanel.worldBound.yMax + layoutPixel));
                    Assert.That(control.worldBound.xMax, Is.LessThanOrEqualTo(accountPanel.worldBound.xMax + layoutPixel));
                }
                Assert.That(field.worldBound.xMax, Is.LessThanOrEqualTo(confirm.worldBound.xMin + layoutPixel));
                Assert.That(confirm.worldBound.xMax, Is.LessThanOrEqualTo(cancel.worldBound.xMin + layoutPixel));
                Assert.That(confirm.worldBound.width, Is.GreaterThanOrEqualTo(30f));
                Assert.That(cancel.worldBound.width, Is.GreaterThanOrEqualTo(30f));
                Assert.That(settingsRect.position, Is.EqualTo(settingsPosition));
                field.value = "Unsaved draft";
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = cancel; cancel.SendEvent(submit); }
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(label.text, Is.EqualTo("Player")); Assert.That(backend.ProfileUpdates, Is.Zero);
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = pencil; pencil.SendEvent(submit); }
                yield return null;
                var focused = root.focusController.focusedElement as VisualElement;
                Assert.That(focused == field || field.Contains(focused), Is.True, "Pencil focuses the editor.");
                field.value = "Unsaved draft";
                using (var escape = KeyDownEvent.GetPooled('\0', KeyCode.Escape, EventModifiers.None))
                { escape.target = focused; focused.SendEvent(escape); }
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.None)); Assert.That(backend.ProfileUpdates, Is.Zero);
                yield return null;
                Assert.That(root.focusController.focusedElement, Is.EqualTo(pencil));
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = pencil; pencil.SendEvent(submit); }
                field.value = "x";
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = confirm; confirm.SendEvent(submit); }
                Assert.That(root.Q<Label>("DisplayNameFeedback").text, Does.Contain("2-24")); Assert.That(backend.ProfileUpdates, Is.Zero);
                field.value = new string('N',24);
                yield return null;
                focused = root.focusController.focusedElement as VisualElement;
                Assert.That(focused == field || field.Contains(focused), Is.True);
                using (var enter = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None))
                { enter.target = focused; focused.SendEvent(enter); }
                var feedback = root.Q<Label>("DisplayNameFeedback");
                Assert.That(feedback.text, Is.EqualTo("Saving...").Or.EqualTo("Saved"), "Enter must initiate the save.");
                view.Save(); // Concurrent confirmation cannot duplicate the write.
                yield return Until(() => runtime.Store.Current.DisplayName == new string('N',24) && feedback.text == "Saved"); yield return null;
                Assert.That(backend.ProfileUpdates, Is.EqualTo(1));
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(label.text, Is.EqualTo(new string('N',24)));
                var anchor = Array.Find(view.GetComponentsInChildren<RectTransform>(true), rect => rect.name == "IdentityPill");
                var settings = Array.Find(view.GetComponentsInChildren<RectTransform>(true), rect => rect.name == "SettingsButton");
                Assert.That(anchor, Is.Not.Null); Assert.That(settings, Is.Not.Null);
                Assert.That(anchor.gameObject.activeInHierarchy, Is.True);
                var plate = root.Q<VisualElement>("CharacterNameplate");
                var expectedTop = (1f - settings.anchorMax.y) * root.layout.height;
                // UI Toolkit snaps layout edges to physical pixels at the panel scale.
                var pixel = Mathf.Max(1f, root.layout.height / Screen.height);
                Assert.That(plate.layout.y, Is.EqualTo(expectedTop).Within(pixel));
                Assert.That(plate.layout.width / ((settings.anchorMax.x - settings.anchorMin.x) * root.layout.width), Is.InRange(1.4f, 1.6f));
                Assert.That(plate.layout.height, Is.EqualTo((settings.anchorMax.y - settings.anchorMin.y) * root.layout.height).Within(pixel));
                Assert.That(plate.layout.xMax, Is.LessThanOrEqualTo(root.layout.width * 0.86f));
                Assert.That(settingsRect.position, Is.EqualTo(settingsPosition));
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = pencil; pencil.SendEvent(submit); }
                field.value = "Unsaved draft";
                Assert.That(feedback.text, Is.Empty);
                // FIX-03 (R01-F02): invalid class must clear on Hub hide, disable/enable, and session-generation change.
                field.value = "x";
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = confirm; confirm.SendEvent(submit); }
                Assert.That(field.ClassListContains("invalid"), Is.True);
                Object.FindAnyObjectByType<MainMenuController>().OnMultiplayerClicked();
                yield return null;
                Assert.That(field.ClassListContains("invalid"), Is.False, "Navigating to Hub must clear invalid USS state.");
                Assert.That(feedback.text, Is.Empty);
                Object.FindAnyObjectByType<LobbyRoomView>().BackButton.onClick.Invoke();
                yield return null;
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = pencil; pencil.SendEvent(submit); }
                Assert.That(field.ClassListContains("invalid"), Is.False, "Reopening editor must start without stale invalid class.");
                field.value = "x";
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = confirm; confirm.SendEvent(submit); }
                Assert.That(field.ClassListContains("invalid"), Is.True);
                view.enabled = false; yield return null;
                view.enabled = true; yield return null;
                Assert.That(field.ClassListContains("invalid"), Is.False, "Disable/enable must clear stale invalid USS state.");
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.None));
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = pencil; pencil.SendEvent(submit); }
                field.value = "x";
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = confirm; confirm.SendEvent(submit); }
                Assert.That(field.ClassListContains("invalid"), Is.True);
                var now = DateTimeOffset.UtcNow;
                runtime.Store.SetAuthenticatedSession(new AuthenticatedUserSession(new string('b', 43), "other", "OtherPlayer",
                    new string('a', 43), new string('r', 43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));
                yield return null;
                Assert.That(field.ClassListContains("invalid"), Is.False, "Session generation change must clear stale invalid state.");
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(label.text, Is.EqualTo("OtherPlayer"));
                runtime.Store.Clear(); yield return null;
                Assert.That(field.value, Is.EqualTo("Player")); Assert.That(field.isReadOnly, Is.True);
                Assert.That(editRow.style.display.value, Is.EqualTo(DisplayStyle.None));
                view.Save(); Assert.That(backend.ProfileUpdates, Is.EqualTo(1));
            }
        }
        [UnityTest]
        public IEnumerator AuthMenu_LoginAndRegister_UseReadableInputs_AndReturnToMainMenu()
        {
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend())
            {
                if (!ClientAccountRuntime.CanCreateAccountView)
                {
                    manager.ConfigureOnlineDirectory(backend.Url); var runtime = ClientAccountRuntime.Ensure(manager);
                    var registration = runtime.Auth.RegisterAsync("player", "a long test passphrase");
                    yield return Until(() => registration.IsCompleted); registration.GetAwaiter().GetResult();
                    var login = runtime.Auth.LoginAsync("player", "a long test passphrase");
                    yield return Until(() => login.IsCompleted); login.GetAwaiter().GetResult();
                    Assert.That(runtime.Store.IsAuthenticated, Is.True); Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                    yield break;
                }
                var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                try
                {
                    foreach (var register in new[] { false, true })
                    {
                        ClientAccountRuntime.Instance.ShowLogin();
                        yield return Until(() => Object.FindAnyObjectByType<ClientAccountView>() != null);
                        var accountView = Object.FindAnyObjectByType<ClientAccountView>(); accountView.SelectMode(register);
                        var root = accountView.GetComponent<UIDocument>().rootVisualElement;
                        root.Q<TextField>("AuthUsername").value = "player";
                        Assert.That(root.Q<TextField>("AuthDisplayName"), Is.Null);
                        Assert.That(root.Q<TextField>("AuthPassword").label, Is.EqualTo("Password"));
                        foreach (var size in new[] { new Vector2(1280,720), new Vector2(1920,1080), new Vector2(1024,576), new Vector2(1280,320) })
                        {
                            var settings = accountView.GetComponent<UIDocument>().panelSettings;
                            var previousTarget = settings.targetTexture;
                            var target = new RenderTexture((int)size.x, (int)size.y, 0);
                            target.Create(); settings.targetTexture = target;
                            try
                            {
                                // Drive actual pixel resolution; overriding virtual root size bypasses ScaleWithScreenSize.
                                root.style.width = StyleKeyword.Auto; root.style.height = StyleKeyword.Auto;
                                yield return null; yield return null; yield return null;
                                var left = root.Q<ScrollView>("AuthPanel"); var stage = root.Q<VisualElement>("AuthShowcase");
                                Assert.That(root.ClassListContains("auth-redesign"), Is.True);
                                Assert.That(left.resolvedStyle.maxWidth.value, Is.EqualTo(610));
                                Assert.That(left.worldBound.width, Is.EqualTo(610).Within(2), "Allow one physical pixel of panel-scale snapping.");
                                Assert.That(left.worldBound.center.x, Is.LessThan(root.worldBound.center.x));
                                Assert.That(stage.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                                Assert.That(root.Q<UnityEngine.UIElements.Button>("AuthSubmit").worldBound.xMax, Is.LessThanOrEqualTo(left.worldBound.xMax));
                                Assert.That(left.worldBound.yMin, Is.GreaterThanOrEqualTo(root.worldBound.yMin));
                                Assert.That(left.worldBound.yMax, Is.LessThanOrEqualTo(root.worldBound.yMax));
                                if (size.y >= 720)
                                {
                                    Assert.That(left.verticalScroller.highValue, Is.LessThanOrEqualTo(1), "All form controls fit at 720p/1080p.");
                                    Assert.That(root.Q<UnityEngine.UIElements.Button>("AuthSubmit").worldBound.yMax, Is.LessThanOrEqualTo(left.contentViewport.worldBound.yMax));
                                }
                                if (size.y == 320)
                                {
                                    var scroller = left.verticalScroller;
                                    Assert.That(scroller.highValue, Is.GreaterThan(0));
                                    var pixelsPerPoint = size.x / root.worldBound.width;
                                    var snappedWidth = Mathf.Round(6 * pixelsPerPoint) / pixelsPerPoint;
                                    Assert.That(scroller.resolvedStyle.width, Is.EqualTo(snappedWidth).Within(.1f), "Six logical units snap to physical pixels under panel scaling.");
                                    Assert.That(scroller.Q<VisualElement>("unity-low-button").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                                    Assert.That(scroller.Q<VisualElement>("unity-high-button").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                                    var dragger = scroller.Q<VisualElement>("unity-dragger");
                                    Assert.That(dragger.resolvedStyle.backgroundColor.a, Is.EqualTo(.35f).Within(.01f));
                                    Assert.That(dragger.resolvedStyle.borderTopLeftRadius, Is.EqualTo(8).Within(.1f));
                                    var primary = root.Q<UnityEngine.UIElements.Button>("AuthSubmit"); left.ScrollTo(primary); yield return null;
                                    Assert.That(primary.worldBound.yMax, Is.LessThanOrEqualTo(left.contentViewport.worldBound.yMax + 1));
                                    left.scrollOffset = Vector2.zero;
                                }
                            }
                            finally
                            {
                                settings.targetTexture = previousTarget;
                                target.Release(); Object.Destroy(target);
                            }
                        }
                        root.style.width = StyleKeyword.Null; root.style.height = StyleKeyword.Null;
                        var passphrase = root.Q<TextField>("AuthPassword"); passphrase.value = "a long test passphrase";
                        yield return null; yield return null;
                        var input = passphrase.Q<VisualElement>(className: "unity-text-field__input");
                        var color = input.resolvedStyle.color; var surface = input.resolvedStyle.backgroundColor;
                        Assert.That(color.r < .2f && color.g < .3f && color.b < .45f, Is.True, "Deep Ocean input text must stay dark.");
                        Assert.That(surface.r > .9f && surface.g > .9f && surface.b > .9f, Is.True, "Input surface must stay light.");
                        Assert.That(passphrase.isPasswordField, Is.True);
                        using (var enter = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None)) passphrase.SendEvent(enter);
                        Assert.That(root.Q<UnityEngine.UIElements.Button>("AuthSubmit").enabledSelf, Is.False);
                        yield return Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu"); yield return null;
                        Assert.That(ClientAccountRuntime.Instance.Store.IsAuthenticated, Is.True);
                        Assert.That(Object.FindAnyObjectByType<ClientAccountView>(), Is.Null);
                        manager = (ArenaNetworkManager)NetworkManager.singleton;
                    }
                }
                finally { Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl); }
            }
        }

    }

}
#endif
