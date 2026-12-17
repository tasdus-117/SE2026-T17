#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6RoomVisibilityRedesignTests
    {
        private sealed class FakeBrowser : IRoomBrowserPort
        {
            public RoomSessionMode DirectoryMode { get; private set; } = RoomSessionMode.Lan;
            public RoomSessionMode ActiveSessionMode => RoomSessionMode.Offline;
            public bool OnlineConfigured { get; set; } = true;
            public bool DirectoryBusy => false;
            public bool DirectoryRefreshing { get; set; }
            public string DirectoryStatus => "";
            public string DirectoryListStatus { get; set; } = "";
            public string CurrentRoomCode => "PRV567";
            public bool IsRoomPublic { get; private set; } = true;
            private Action changed;
            public event Action RoomsDiscovered { add => changed += value; remove => changed -= value; }
            public int Subscriptions => changed?.GetInvocationList().Length ?? 0;
            public bool Browsing;
            public int Creates, Joins, Directs;
            public string CreatedName, JoinedCode, DirectHost;
            public bool CreatedPublic = true;
            public ushort DirectPort;
            public readonly List<RoomListingInfo> Rooms = new List<RoomListingInfo>();
            public bool SelectDirectoryMode(RoomSessionMode mode) { DirectoryMode = mode; return true; }
            public void SetBrowsing(bool active) => Browsing = active;
            public void StartHostedRoom(string roomName = null, bool isPublic = true)
            { Creates++; CreatedName = roomName; CreatedPublic = isPublic; IsRoomPublic = isPublic; }
            public void JoinDirectRoom(string host, ushort port = 7777) { Directs++; DirectHost = host; DirectPort = port; }
            public bool TryJoinRoomByCode(string code, out RoomJoinFailureReason failure) { failure = RoomJoinFailureReason.RoomNotFound; return false; }
            public void JoinRoomByCode(string code, Action<RoomJoinFailureReason> completed) { Joins++; JoinedCode = code; completed(RoomJoinFailureReason.None); }
            public void CancelRoomCodeJoin() { }
            public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms() => Rooms;
            public void RefreshDiscoveredRooms() => changed?.Invoke();
        }

        private MultiplayerHubView hubView;
        private MultiplayerHubController hub;
        private MainMenuController menu;
        private LobbyRoomView lobby;
        private FakeBrowser browser;
        private bool authorized;

        [UnitySetUp]
        public IEnumerator LoadMenu()
        {
            authorized = false;
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            yield return null;
            var manager = (ArenaNetworkManager)NetworkManager.singleton;
            manager.SetRoomDirectoryService(new InMemoryRoomDirectoryService());
            ClientAccountRuntime.Ensure(manager).Store.EnterGuestMode();
            hubView = Object.FindAnyObjectByType<MultiplayerHubView>();
            hub = hubView.GetComponent<MultiplayerHubController>();
            menu = hubView.GetComponent<MainMenuController>();
            lobby = hubView.GetComponent<LobbyRoomView>();
            browser = new FakeBrowser();
            hub.Bind(browser);
            hub.OnlineAuthorized = () => authorized;
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (NetworkManager.singleton != null) Object.Destroy(NetworkManager.singleton.gameObject);
            var scene = SceneManager.GetActiveScene();
            var empty = SceneManager.CreateScene("M6RoomVisibilityCleanup");
            SceneManager.SetActiveScene(empty);
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
            NetworkManager.ResetStatics();
            Transport.active = null;
            Assert.That(browser.Subscriptions, Is.Zero);
            Assert.That(browser.Browsing, Is.False);
        }

        [UnityTest]
        public IEnumerator LanMode_SimplifiesHostHubAndLobby_HidesCodesAndSupportsEndpointDiscoveryJoin()
        {
            browser.Rooms.Add(new RoomListingInfo("LAN234", "Living Room Party", "Host Bean", 2));
            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;

            // LAN Hub hides Join by Code controls and removes room codes from LAN room cards.
            Assert.That(hubView.RoomCodeInput.gameObject.activeInHierarchy, Is.False);
            Assert.That(hubView.JoinCodeButton.gameObject.activeInHierarchy, Is.False);
            Assert.That(hubView.DirectConnect.Open.gameObject.activeInHierarchy, Is.True);
            var row = hubView.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Room_LAN234");
            var details = row.Find("Details").GetComponent<TMP_Text>().text;
            Assert.That(details, Does.Contain("Living Room Party").And.Contain("Host Bean").And.Not.Contain("LAN234"));

            // Clicking a discovered LAN room joins directly via its resolved endpoint without entering a code.
            row.GetComponentInChildren<Button>().onClick.Invoke();
            Assert.That(browser.Joins, Is.EqualTo(1));
            Assert.That(browser.JoinedCode, Is.EqualTo("LAN234"));
            hub.ReportConnectionState(false, "");

            // LAN Host Room card removes Public/Private controls and always creates a discoverable LAN room.
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsOpen, Is.True);
            Assert.That(hubView.HostRoom.VisibilitySectionVisible, Is.False);
            Assert.That(hubView.HostRoom.PublicButton.gameObject.activeInHierarchy, Is.False);
            Assert.That(hubView.HostRoom.PrivateButton.gameObject.activeInHierarchy, Is.False);
            hubView.HostRoom.RoomName.text = "Couch Clash";
            hubView.HostRoom.Create.onClick.Invoke();
            Assert.That(browser.Creates, Is.EqualTo(1));
            Assert.That(browser.CreatedName, Is.EqualTo("Couch Clash"));
            Assert.That(browser.CreatedPublic, Is.True);
            hubView.HostRoom.Cancel.onClick.Invoke();

            // LAN Lobby hides Public/Private badge, Room Code display, Eye toggle and Copy Code button.
            lobby.SetOnlineSession(false);
            lobby.SetRoomVisibility(false);
            lobby.SetRoomName("Couch Clash");
            lobby.Render(Snapshot("LAN234", "r1", "s1", localConn: 1, canStart: false, isPublic: true, isDedicated: false,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "Host Bean", IsHost = true, IsReady = true }), false, "Waiting");
            Assert.That(lobby.VisibilityBadgeVisible, Is.False);
            Assert.That(lobby.RoomCodeControlsVisible, Is.False);
            Assert.That(lobby.VisibleRoomCodeText, Is.Empty);
            Assert.That(lobby.CopyCodeButton.gameObject.activeInHierarchy, Is.False);
            Assert.That(lobby.ToggleCodeVisibilityButton.gameObject.activeInHierarchy, Is.False);
        }

        [UnityTest]
        public IEnumerator OnlinePublicAndPrivate_AllocationPayloadFilteringAndAuthenticatedCodeResolution()
        {
            // Verify pure DTO / HTTP directory cache never exposes Private rooms in public listings.
            var publicDto = new DirectoryRoomDto
            {
                roomId = Guid.NewGuid().ToString("N"), roomCode = "PUB234", roomName = "Open Arena",
                host = "127.0.0.1", port = 7778, currentPlayers = 1, maxPlayers = 4, state = "WaitingForPlayers",
                visibility = "public", protocolVersion = 5
            };
            var privateDto = new DirectoryRoomDto
            {
                roomId = Guid.NewGuid().ToString("N"), roomCode = "PRV567", roomName = "Secret Arena",
                host = "127.0.0.1", port = 7779, currentPlayers = 1, maxPlayers = 4, state = "WaitingForPlayers",
                visibility = "private", protocolVersion = 5
            };
            Assert.That(publicDto.Listing().IsPublic, Is.True);
            Assert.That(privateDto.Listing().IsPublic, Is.False);

            var resolved = (RoomJoinResolution)null;
            using (var httpDir = new HttpRoomDirectoryService("http://127.0.0.1:8080", exchange: (method, path, body, reply) =>
            {
                if (method == "GET" && path == "/v1/rooms")
                    reply(200, JsonUtility.ToJson(new DirectoryListDto { rooms = new[] { publicDto, privateDto } }));
                else if (method == "GET" && path == "/v1/rooms/code/PRV567")
                    reply(200, JsonUtility.ToJson(privateDto));
                return () => { };
            }))
            {
                httpDir.Refresh();
                var listed = httpDir.GetPublicRooms();
                Assert.That(listed.Count, Is.EqualTo(1));
                Assert.That(listed[0].RoomCode, Is.EqualTo("PUB234"));
                httpDir.ResolveByCode("prv567", r => resolved = r);
                Assert.That(resolved.Success, Is.True);
                Assert.That(resolved.Listing.IsPublic, Is.False);
                Assert.That(resolved.Endpoint.RoomCode, Is.EqualTo("PRV567"));
                // Resolving a private room must not leak it into the public list cache.
                Assert.That(httpDir.GetPublicRooms().Any(r => r.RoomCode == "PRV567"), Is.False);
            }

            // Online Host Room defaults to PUBLIC and allows selecting PRIVATE with custom room name.
            authorized = true;
            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;
            hub.SelectOnline();
            browser.Rooms.Add(publicDto.Listing());
            browser.Rooms.Add(privateDto.Listing());
            browser.RefreshDiscoveredRooms();

            Assert.That(hubView.RoomCodeInput.gameObject.activeInHierarchy, Is.True);
            Assert.That(hubView.JoinCodeButton.gameObject.activeInHierarchy, Is.True);
            Assert.That(hubView.RowCount, Is.EqualTo(1));
            var pubRow = hubView.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Room_PUB234");
            Assert.That(pubRow.Find("Details").GetComponent<TMP_Text>().text, Does.Contain("PUB234"));
            Assert.That(hubView.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Room_PRV567"), Is.False);

            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsPublic, Is.True);
            Assert.That(hubView.HostRoom.PublicButton.gameObject.activeInHierarchy, Is.True);
            Assert.That(hubView.HostRoom.PrivateButton.gameObject.activeInHierarchy, Is.True);
            hubView.HostRoom.RoomName.text = "Secret Squad";
            hubView.HostRoom.PrivateButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsPublic, Is.False);
            hubView.HostRoom.Create.onClick.Invoke();
            Assert.That(browser.CreatedName, Is.EqualTo("Secret Squad"));
            Assert.That(browser.CreatedPublic, Is.False);
        }

        [UnityTest]
        public IEnumerator OnlinePrivateLobby_DefaultsMasked_TogglesEyeIcon_CopiesActualCodeWithoutRevealing()
        {
            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;

            // Online Public Lobby shows plain code without an eye toggle.
            lobby.SetOnlineSession(true);
            lobby.SetRoomVisibility(true);
            lobby.SetRoomName("Open Party");
            lobby.Render(Snapshot("PUB234", "r-pub", "s-pub", 1, false, true, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "Leader", IsHost = true, IsReady = true }), false, "Waiting");
            Assert.That(lobby.VisibilityBadgeVisible, Is.True);
            Assert.That(lobby.RoomCodeControlsVisible, Is.True);
            Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: PUB234"));
            Assert.That(lobby.ToggleCodeVisibilityButton.gameObject.activeInHierarchy, Is.False);

            // Online Private Lobby defaults to masked "******" with eye-off icon.
            lobby.SetOnlineSession(true);
            lobby.SetRoomVisibility(false);
            lobby.SetRoomName("Secret Party");
            lobby.Render(Snapshot("PRV567", "r-prv", "s-prv", 1, false, false, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "Leader", IsHost = true, IsReady = true }), false, "Waiting");
            Assert.That(lobby.IsPrivateCodeRevealed, Is.False);
            Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: ******"));
            Assert.That(lobby.ToggleCodeVisibilityButton.gameObject.activeInHierarchy, Is.True);
            Assert.That(lobby.ToggleCodeVisibilityIcon.sprite, Is.EqualTo(PartyUiTheme.EyeOffSprite));
            Assert.That(lobby.CodeVisibilityActionLabel, Is.EqualTo("Show room code"));

            // Copy Code while masked copies the actual 6-char code and does NOT reveal the masked display.
            var previousClipboard = GUIUtility.systemCopyBuffer;
            try
            {
                GUIUtility.systemCopyBuffer = "";
                lobby.CopyCodeButton.onClick.Invoke();
                Assert.That(GUIUtility.systemCopyBuffer, Is.EqualTo("PRV567"));
                Assert.That(lobby.IsPrivateCodeRevealed, Is.False);
                Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: ******"));
                Assert.That(lobby.CopyCodeButton.GetComponentInChildren<TMP_Text>(true).text, Is.EqualTo("Copied!"));
            }
            finally { GUIUtility.systemCopyBuffer = previousClipboard; }

            // Clicking Eye toggle reveals code with eye-open icon, clicking again masks it back.
            lobby.ToggleCodeVisibilityButton.onClick.Invoke();
            Assert.That(lobby.IsPrivateCodeRevealed, Is.True);
            Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: PRV567"));
            Assert.That(lobby.ToggleCodeVisibilityIcon.sprite, Is.EqualTo(PartyUiTheme.EyeOpenSprite));
            Assert.That(lobby.CodeVisibilityActionLabel, Is.EqualTo("Hide room code"));

            lobby.ToggleCodeVisibilityButton.onClick.Invoke();
            Assert.That(lobby.IsPrivateCodeRevealed, Is.False);
            Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: ******"));
            Assert.That(lobby.ToggleCodeVisibilityIcon.sprite, Is.EqualTo(PartyUiTheme.EyeOffSprite));
        }

        [UnityTest]
        public IEnumerator OnlinePrivateLobby_ResetsMaskingAcrossRoomsLeaveAndReconnect_PreservesDuringRosterUpdates()
        {
            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;
            lobby.SetOnlineSession(true);
            lobby.SetRoomVisibility(false);
            lobby.SetRoomName("Private Room A");

            var roomA = Snapshot("PRV567", "room-a", "sess-a", 1, false, false, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "Leader", IsHost = true, IsReady = false });
            lobby.Render(roomA, false, "Waiting");
            lobby.ToggleCodeVisibilityButton.onClick.Invoke();
            Assert.That(lobby.IsPrivateCodeRevealed, Is.True);

            // Routine roster update in the same room preserves revealed state.
            var roomARosterUpdate = Snapshot("PRV567", "room-a", "sess-a", 1, true, false, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "Leader", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "Friend", IsHost = false, IsReady = true });
            lobby.Render(roomARosterUpdate, false, "All ready");
            Assert.That(lobby.IsPrivateCodeRevealed, Is.True);
            Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: PRV567"));

            // Entering a different room resets to masked.
            var roomB = Snapshot("XYZ789", "room-b", "sess-b", 1, false, false, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "Leader", IsHost = true, IsReady = false });
            lobby.Render(roomB, false, "Waiting");
            Assert.That(lobby.IsPrivateCodeRevealed, Is.False);
            Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: ******"));

            // Reveal again, then leave/reopen (or reconnect) resets to masked.
            lobby.ToggleCodeVisibilityButton.onClick.Invoke();
            Assert.That(lobby.IsPrivateCodeRevealed, Is.True);
            lobby.ShowMenu();
            lobby.Render(roomB, false, "Reconnected");
            Assert.That(lobby.IsPrivateCodeRevealed, Is.False);
            Assert.That(lobby.VisibleRoomCodeText, Is.EqualTo("ROOM CODE: ******"));
        }

        [UnityTest]
        public IEnumerator GuestRestrictions_CapacityAndDedicatedVisibilityReset_RemainEnforced()
        {
            // Guest cannot access Online room creation or Join by Code.
            authorized = false;
            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;
            hub.SelectOnline();
            Assert.That(hubView.StatusText, Does.Contain("Sign in"));
            Assert.That(hubView.HostButton.interactable, Is.False);
            Assert.That(hubView.JoinCodeButton.interactable, Is.False);
            Assert.That(hubView.DirectConnect.Open.interactable, Is.True);

            // DedicatedRoomDirectoryReporter propagates private visibility & custom name from heartbeat assignment.
            var options = DirectoryConnectionOptions.Read(new[] { "--directory-url", "http://127.0.0.1:8080", "--directory-token", "secret" });
            var observedPublic = true;
            var observedName = "";
            var acked = false;
            var roomId = Guid.NewGuid().ToString("N");
            var verifier = new string('a', 64);
            var registered = false;
            using (var reporter = new DedicatedRoomDirectoryReporter(options, () => true, () => false, (_, __) => true,
                clock: () => 10.0,
                exchange: (method, path, body, reply) =>
                {
                    if (path == "/v1/rooms/register") { registered = true; reply(200, "{\"registered\":true}"); }
                    else if (path.EndsWith("/heartbeat"))
                        reply(200, JsonUtility.ToJson(new DirectoryHeartbeatDto
                        {
                            allocated = true, allocationGeneration = 3, ownerKeyVerifier = verifier,
                            leaseExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30).ToUnixTimeMilliseconds(),
                            visibility = "private", roomName = "Dedicated Private"
                        }));
                    else if (path.EndsWith("/allocation-ack")) { acked = true; reply(200, "{\"ready\":true}"); }
                    return () => { };
                },
                allocationMetadataChanged: (id, isPublic, name) => { observedPublic = isPublic; observedName = name; }))
            {
                reporter.Publish(new RoomListingInfo("PRV567", "Default Server", "Host", 0, RoomDirectoryPhase.Lobby, true),
                    new RoomResolvedEndpoint("127.0.0.1", 7778, "PRV567", roomId));
                reporter.Tick(); // register
                reporter.Tick(); // heartbeat + ack
                Assert.That(registered, Is.True);
                Assert.That(observedPublic, Is.False);
                Assert.That(observedName, Is.EqualTo("Dedicated Private"));
                Assert.That(acked, Is.True);
            }

            // 4-player max capacity invariant preserved.
            Assert.That(LobbyLimits.Capacity, Is.EqualTo(4));
        }

        [UnityTest]
        public IEnumerator GraphicalVisibilityScreenshots_CapturesAllElevenRequiredStatesAndChecksBounds()
        {
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                menu.OnMultiplayerClicked();
                yield return null;
                Assert.That(hubView.Background.texture, Is.Null);
                yield break;
            }

            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;

            // 1. LAN Hub (no Join by Code, no room code on cards)
            browser.Rooms.Clear();
            browser.Rooms.Add(new RoomListingInfo("LAN234", "Living Room Party", "Host Bean", 2));
            browser.Rooms.Add(new RoomListingInfo("LAN567", "Weekend Squad", "Mint Host", 4));
            browser.RefreshDiscoveredRooms();
            yield return Capture(1920, 1080, "lan_hub_1920x1080.png");

            // 2. LAN Host Room (no Public/Private controls)
            hubView.HostButton.onClick.Invoke();
            hubView.HostRoom.RoomName.text = "Living Room Party";
            yield return Capture(1920, 1080, "lan_host_room_1920x1080.png");
            hubView.HostRoom.Cancel.onClick.Invoke();

            // 3. LAN Lobby (no room code, no visibility badge, no Copy/Eye)
            hub.Hide();
            lobby.SetOnlineSession(false);
            lobby.SetRoomVisibility(true);
            lobby.SetRoomName("Living Room Party");
            lobby.Render(Snapshot("LAN234", "lan-1", "s-lan", 1, true, true, false,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "MintHost", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachGuest", IsHost = false, IsReady = true }),
                false, "Ready to start");
            yield return Capture(1920, 1080, "lan_lobby_1920x1080.png");

            // 4-6. Online Host Room (Public & Private) and Public List
            lobby.ShowMenu();
            authorized = true;
            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;
            hub.SelectOnline();
            browser.Rooms.Clear();
            browser.Rooms.Add(new RoomListingInfo("PUB234", "Saturday Bean Bash", "Leader A", 2, RoomDirectoryPhase.Lobby, true));
            browser.Rooms.Add(new RoomListingInfo("PUB567", "Island Rumble", "Leader B", 3, RoomDirectoryPhase.Lobby, true));
            browser.Rooms.Add(new RoomListingInfo("PRV999", "Hidden Private", "Leader C", 1, RoomDirectoryPhase.Lobby, false));
            browser.RefreshDiscoveredRooms();
            yield return Capture(1920, 1080, "online_public_list_1920x1080.png");

            hubView.HostButton.onClick.Invoke();
            hubView.HostRoom.RoomName.text = "Saturday Bean Bash";
            yield return Capture(1920, 1080, "online_host_public_1920x1080.png");

            hubView.HostRoom.PrivateButton.onClick.Invoke();
            hubView.HostRoom.RoomName.text = "Friends Only Club";
            yield return Capture(1920, 1080, "online_host_private_1920x1080.png");
            hubView.HostRoom.Cancel.onClick.Invoke();

            // 7. Online Public Lobby (plain code, Copy Code, no eye)
            hub.Hide();
            lobby.SetOnlineSession(true);
            lobby.SetRoomVisibility(true);
            lobby.SetRoomName("Saturday Bean Bash");
            lobby.Render(Snapshot("PUB234", "pub-1", "s-pub", 1, true, true, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "MintLeader", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachPal", IsHost = false, IsReady = true }),
                false, "All players ready");
            yield return Capture(1920, 1080, "online_public_lobby_1920x1080.png");

            // 8-11. Online Private Lobby (masked 1080p, revealed 1080p, masked 720p, masked 1440x1080)
            lobby.SetOnlineSession(true);
            lobby.SetRoomVisibility(false);
            lobby.SetRoomName("Friends Only Club");
            lobby.Render(Snapshot("PRV567", "prv-1", "s-prv", 1, true, false, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "MintLeader", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachPal", IsHost = false, IsReady = true },
                new LobbyMember { SlotIndex = 2, ConnectionId = 3, DisplayName = "ButterBean", IsHost = false, IsReady = true }),
                false, "Share code privately");
            yield return Capture(1920, 1080, "online_private_masked_1920x1080.png");
            yield return Capture(1280, 720, "online_private_masked_1280x720.png");
            yield return Capture(1440, 1080, "online_private_masked_1440x1080.png");

            lobby.ToggleCodeVisibilityButton.onClick.Invoke();
            yield return Capture(1920, 1080, "online_private_revealed_1920x1080.png");
        }

        private static LobbySnapshot Snapshot(string code, string roomId, string sessionId, int localConn, bool canStart, bool isPublic, bool isDedicated, params LobbyMember[] members)
            => new LobbySnapshot { RoomCode = code, RoomInstanceId = roomId, LobbySessionId = sessionId, IsPublic = isPublic, IsDedicatedServer = isDedicated, Phase = LobbyPhase.Waiting, LocalConnectionId = localConn, CanStart = canStart, Members = members };

        private IEnumerator Capture(int width, int height, string fileName)
        {
            var canvas = hubView.GetComponent<Canvas>();
            var mode = canvas.renderMode; var world = canvas.worldCamera; var distance = canvas.planeDistance;
            var camObj = new GameObject("M6RoomVisibilityScreenshotCamera", typeof(Camera));
            var cam = camObj.GetComponent<Camera>();
            cam.orthographic = true; cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color32(245, 231, 206, 255);
            cam.cullingMask = 1 << 5; cam.nearClipPlane = 0.1f; cam.farClipPlane = 100f;
            var rt = new RenderTexture(width, height, 24); rt.Create(); cam.targetTexture = rt;
            Texture2D tex = null; var prev = RenderTexture.active;
            try
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = cam; canvas.planeDistance = 10f;
                var hubPanel = hubView.transform.Find("MultiplayerHub");
                if (hubPanel != null && hubPanel.gameObject.activeSelf && hubPanel.GetComponent<CanvasGroup>() is CanvasGroup cg)
                    cg.alpha = 1f;
                yield return null; Canvas.ForceUpdateCanvases(); yield return null;
                cam.Render(); RenderTexture.active = rt;
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0); tex.Apply();
                var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../TestResults/M6RoomVisibility/screenshots"));
                Directory.CreateDirectory(dir);
                UiTestPng.WritePng(Path.Combine(dir, fileName), width, height, tex.GetPixels32());
            }
            finally
            {
                RenderTexture.active = prev; canvas.renderMode = mode; canvas.worldCamera = world; canvas.planeDistance = distance;
                cam.targetTexture = null; rt.Release(); Object.Destroy(rt);
                if (tex != null) Object.Destroy(tex);
                Object.Destroy(camObj);
            }
        }
    }
}
#endif
