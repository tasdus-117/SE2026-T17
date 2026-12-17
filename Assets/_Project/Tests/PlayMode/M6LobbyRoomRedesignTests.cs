#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6LobbyRoomRedesignTests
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
            public string CurrentRoomCode => "ABC234";
            public bool IsRoomPublic { get; private set; } = true;
            private Action changed;
            public event Action RoomsDiscovered { add => changed += value; remove => changed -= value; }
            public int Subscriptions => changed?.GetInvocationList().Length ?? 0;
            public bool Browsing;
            public int Creates, Directs;
            public string CreatedName, DirectHost;
            public bool CreatedPublic = true;
            public ushort DirectPort;
            public readonly List<RoomListingInfo> Rooms = new List<RoomListingInfo>();
            public bool SelectDirectoryMode(RoomSessionMode mode) { DirectoryMode = mode; return true; }
            public void SetBrowsing(bool active) => Browsing = active;
            public void StartHostedRoom(string roomName = null, bool isPublic = true)
            { Creates++; CreatedName = roomName; CreatedPublic = isPublic; IsRoomPublic = isPublic; }
            public void JoinDirectRoom(string host, ushort port = 7777) { Directs++; DirectHost = host; DirectPort = port; }
            public bool TryJoinRoomByCode(string code, out RoomJoinFailureReason failure) { failure = RoomJoinFailureReason.RoomNotFound; return false; }
            public void JoinRoomByCode(string code, Action<RoomJoinFailureReason> completed) { }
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
            var empty = SceneManager.CreateScene("M6LobbyRoomCleanup");
            SceneManager.SetActiveScene(empty);
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
            NetworkManager.ResetStatics();
            Transport.active = null;
            Assert.That(browser.Subscriptions, Is.Zero);
            Assert.That(browser.Browsing, Is.False);
        }

        [UnityTest]
        public IEnumerator HostRoomCard_ValidatesConfig_ReflectsMode_AndEnforcesSingleSubmission()
        {
            menu.OnMultiplayerClicked();
            hub.SelectLan();
            yield return null;
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsOpen, Is.True);
            Assert.That(hubView.HostRoom.ModeBadge.text, Does.Contain("LAN"));
            Assert.That(hubView.HostRoom.CapacityBadge.text, Does.Contain("4"));

            // Reject blank LAN room name inline without calling port.
            hubView.HostRoom.RoomName.text = "   ";
            hubView.HostRoom.Create.onClick.Invoke();
            Assert.That(browser.Creates, Is.Zero);
            Assert.That(hubView.HostRoom.Status.text, Does.Contain("1-32"));

            // LAN mode hides Public/Private controls and always creates a discoverable local room.
            Assert.That(hubView.HostRoom.VisibilitySectionVisible, Is.False);
            hubView.HostRoom.RoomName.text = "  Cozy Beans  ";
            hubView.HostRoom.Create.onClick.Invoke();
            hubView.HostRoom.Create.onClick.Invoke();
            Assert.That(browser.Creates, Is.EqualTo(1));
            Assert.That(browser.CreatedName, Is.EqualTo("Cozy Beans"));
            Assert.That(browser.CreatedPublic, Is.True);
            Assert.That(hubView.HostRoom.Create.interactable, Is.False);

            // Reset busy state, cancel, then verify Online mode supports both Public (default) and Private rooms.
            hub.ReportConnectionState(false, "");
            hubView.HostRoom.Cancel.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsOpen, Is.False);
            authorized = true;
            hub.SelectOnline();
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsOpen, Is.True);
            Assert.That(hubView.HostRoom.ModeBadge.text, Does.Contain("ONLINE"));
            Assert.That(hubView.HostRoom.VisibilitySectionVisible, Is.True);
            Assert.That(hubView.HostRoom.IsPublic, Is.True);
            Assert.That(hubView.HostRoom.PrivateButton.interactable, Is.True);
            hubView.HostRoom.RoomName.text = "Secret Beans";
            hubView.HostRoom.PrivateButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsPublic, Is.False);
            hubView.HostRoom.Create.onClick.Invoke();
            Assert.That(browser.Creates, Is.EqualTo(2));
            Assert.That(browser.CreatedName, Is.EqualTo("Secret Beans"));
            Assert.That(browser.CreatedPublic, Is.False);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
        }

        [UnityTest]
        public IEnumerator DirectConnectCard_ValidatesAddressAndPort_StacksResponsively_AndCancelsCleanly()
        {
            menu.OnMultiplayerClicked();
            yield return null;
            hubView.DirectConnect.Open.onClick.Invoke();
            Assert.That(hubView.DirectConnect.IsOpen, Is.True);
            Assert.That(hubView.DirectConnect.Host.text, Is.EqualTo("127.0.0.1"));
            Assert.That(hubView.DirectConnect.Port.text, Is.EqualTo("7777"));
            Assert.That(hubView.DirectConnect.Host.textComponent.color, Is.EqualTo(PartyUiTheme.DeepOcean));
            Assert.That(hubView.DirectConnect.Host.caretColor, Is.EqualTo(PartyUiTheme.DeepOcean));

            // Invalid port rejected inline.
            hubView.DirectConnect.Port.text = "0";
            hubView.DirectConnect.Connect.onClick.Invoke();
            Assert.That(browser.Directs, Is.Zero);
            Assert.That(hubView.DirectConnect.Status.text, Does.Contain("valid Host/IP"));

            // Valid address & port submits once and keeps LAN direct route.
            hubView.DirectConnect.Host.text = " 127.0.0.1 ";
            hubView.DirectConnect.Port.text = "7778";
            hubView.DirectConnect.Connect.onClick.Invoke();
            hubView.DirectConnect.Connect.onClick.Invoke();
            Assert.That(browser.Directs, Is.EqualTo(1));
            Assert.That(browser.DirectHost, Is.EqualTo("127.0.0.1"));
            Assert.That(browser.DirectPort, Is.EqualTo(7778));
            Assert.That(browser.DirectoryMode, Is.EqualTo(RoomSessionMode.Lan));
            Assert.That(hubView.DirectConnect.Connect.interactable, Is.False);

            hub.ReportConnectionState(false, "");
            hubView.DirectConnect.Cancel.onClick.Invoke();
            Assert.That(hubView.DirectConnect.IsOpen, Is.False);
        }

        [UnityTest]
        public IEnumerator RoomLobby_RendersFourSlots_AuthoritativeBadges_Portraits_AndStartLeavePermissions()
        {
            menu.OnMultiplayerClicked();
            yield return null;
            lobby.SetOnlineSession(false);
            lobby.SetRoomVisibility(true);

            // 1. Host alone (1/4): HOST + YOU coexist on slot 0, Start visible but disabled (<2 players).
            var hostOnly = Snapshot("ABC234", localConn: 1, canStart: false,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "BeanHost", IsHost = true, IsReady = true });
            lobby.Render(hostOnly, connecting: false, status: "Waiting for players");
            Assert.That(lobby.RoomVisible, Is.True);
            Assert.That(lobby.IsHostBadgeVisible(0), Is.True);
            Assert.That(lobby.IsYouBadgeVisible(0), Is.True);
            Assert.That(lobby.IsHostBadgeVisible(1), Is.False);
            Assert.That(lobby.SlotName(0), Does.Contain("BeanHost").And.Contain("(Host)").And.Contain("(You)"));
            Assert.That(lobby.SlotName(1), Does.Contain("Empty slot"));
            Assert.That(lobby.SlotStatus(1), Is.EqualTo("Waiting..."));
            Assert.That(lobby.StartButton.gameObject.activeSelf, Is.True);
            Assert.That(lobby.StartButton.interactable, Is.False);
            Assert.That(lobby.LeaveButton.interactable, Is.True);

            // 2. Partial room as Host (2/4, all ready, CanStart=true): Start enabled.
            var twoReady = Snapshot("ABC234", localConn: 1, canStart: true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "BeanHost", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachPal", IsHost = false, IsReady = true });
            lobby.Render(twoReady, connecting: false, status: "Ready to start");
            Assert.That(lobby.StartButton.interactable, Is.True);
            Assert.That(lobby.IsHostBadgeVisible(1), Is.False);
            Assert.That(lobby.IsYouBadgeVisible(1), Is.False);

            // 3. Non-host member view (localConn=2): Start hidden, HOST on slot 0, YOU on slot 1.
            var asMember = Snapshot("ABC234", localConn: 2, canStart: true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "BeanHost", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachPal", IsHost = false, IsReady = false });
            lobby.Render(asMember, connecting: false, status: "Waiting for Host");
            Assert.That(lobby.StartButton.gameObject.activeSelf, Is.False);
            Assert.That(lobby.IsHostBadgeVisible(0), Is.True);
            Assert.That(lobby.IsYouBadgeVisible(0), Is.False);
            Assert.That(lobby.IsHostBadgeVisible(1), Is.False);
            Assert.That(lobby.IsYouBadgeVisible(1), Is.True);

            // 4. Portrait assets exist and are guarded properly for headless vs graphical mode.
            for (var i = 0; i < 4; i++)
            {
                Assert.That(AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/_Project/Resources/UI/Portraits/BeanPortrait_Slot{i}.png"), Is.Not.Null);
                var portrait = lobby.SlotPortrait(i);
                Assert.That(portrait, Is.Not.Null);
                Assert.That(portrait.enabled, Is.EqualTo(ClientAccountRuntime.CanCreateAccountView));
            }
            Assert.That(AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/Resources/UI/Portraits/BeanPortrait_Empty.png"), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator RoomLobby_RoomCodeClipboard_AndConnectionErrorFeedback()
        {
            menu.OnMultiplayerClicked();
            yield return null;
            lobby.SetOnlineSession(true);
            lobby.SetRoomVisibility(true);
            var snap = Snapshot("GHJ789", localConn: 1, canStart: false,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "BeanHost", IsHost = true, IsReady = false });
            lobby.Render(snap, connecting: false, status: "In lobby");
            Assert.That(lobby.DisplayedRoomCode, Is.EqualTo("GHJ789"));
            Assert.That(lobby.CopyCodeButton.interactable, Is.True);

            GUIUtility.systemCopyBuffer = "";
            lobby.CopyCodeButton.onClick.Invoke();
            Assert.That(GUIUtility.systemCopyBuffer, Is.EqualTo("GHJ789"));
            Assert.That(lobby.CopyCodeButton.GetComponentInChildren<TMP_Text>(true).text, Is.EqualTo("Copied!"));

            // Error modal blocks background and dismisses cleanly.
            lobby.ShowError("Room full (4/4).");
            yield return null;
            Assert.That(lobby.ErrorVisible, Is.True);
            Assert.That(lobby.ErrorMessage, Does.Contain("Room full"));
            lobby.DismissError();
            yield return null;
            Assert.That(lobby.ErrorVisible, Is.False);
        }

        [UnityTest]
        public IEnumerator SharedBackground_AndMainMenuStageLifecycle_SurviveRepeatedNavigationWithoutDuplicates()
        {
            for (var cycle = 0; cycle < 3; cycle++)
            {
                menu.OnMultiplayerClicked();
                yield return null;
                hubView.HostButton.onClick.Invoke();
                hubView.HostRoom.Cancel.onClick.Invoke();
                hubView.DirectConnect.Open.onClick.Invoke();
                hubView.DirectConnect.Cancel.onClick.Invoke();
                lobby.Render(Snapshot("ABC234", 1, false,
                    new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "BeanHost", IsHost = true }), false, "");
                yield return null;
                var stage = Object.FindAnyObjectByType<MainMenuBackgroundStage>(FindObjectsInactive.Include);
                if (stage != null) Assert.That(stage.IsStageVisible, Is.False);
                lobby.ShowMenu();
                yield return null;
                if (stage != null) Assert.That(stage.IsStageVisible, Is.True);
            }

            Assert.That(Object.FindObjectsByType<HostRoomPanel>(FindObjectsInactive.Include).Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsByType<DirectConnectPanel>(FindObjectsInactive.Include).Length, Is.EqualTo(1));
            var roomBgCount = lobby.GetComponentsInChildren<RawImage>(true).Count(r => r.name == "PartyRoomBackground");
            Assert.That(roomBgCount, Is.EqualTo(1));
            Assert.That(lobby.RoomBackground.raycastTarget, Is.False);
            if (ClientAccountRuntime.CanCreateAccountView)
                Assert.That(lobby.RoomBackground.texture, Is.SameAs(hubView.Background.texture));
            else
                Assert.That(lobby.RoomBackground.texture, Is.Null);
        }

        [UnityTest]
        public IEnumerator GraphicalResponsiveAndScreenshots_CapturesAllRequiredLobbyHostAndDirectConnectStates()
        {
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                menu.OnMultiplayerClicked();
                yield return null;
                Assert.That(hubView.Background.texture, Is.Null);
                yield break;
            }

            authorized = true;
            menu.OnMultiplayerClicked();
            yield return null;

            // 1. Host Room Online & LAN (1920x1080)
            hub.SelectOnline();
            hubView.HostButton.onClick.Invoke();
            yield return Capture(1920, 1080, "host_room_online_1920x1080.png");
            hubView.HostRoom.Cancel.onClick.Invoke();

            hub.SelectLan();
            hubView.HostButton.onClick.Invoke();
            yield return Capture(1920, 1080, "host_room_lan_1920x1080.png");
            hubView.HostRoom.Cancel.onClick.Invoke();

            // 2. Direct Connect (1920x1080 & 1280x720)
            hubView.DirectConnect.Open.onClick.Invoke();
            yield return Capture(1920, 1080, "direct_connect_1920x1080.png");
            yield return Capture(1280, 720, "direct_connect_1280x720.png");
            hubView.DirectConnect.Cancel.onClick.Invoke();

            // 3. Connection Pending & Connection Error (1920x1080)
            hubView.HostButton.onClick.Invoke();
            hubView.HostRoom.Render(online: true, busy: true, status: "Creating room... Waiting for dedicated server allocation.");
            yield return Capture(1920, 1080, "room_connection_pending.png");
            hubView.HostRoom.Cancel.onClick.Invoke();

            lobby.ShowError("Room full (4/4). Try another room or create a new party.");
            yield return Capture(1920, 1080, "room_connection_error.png");
            lobby.DismissError();

            // 4. Room Lobby states (Host, Member, Partial, Full, 1280x720, 1440x1080 2x2, 2560x1440)
            hub.Hide();
            lobby.SetOnlineSession(false);
            lobby.SetRoomVisibility(true);

            lobby.Render(Snapshot("ABC234", 1, false,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "MintLeader", IsHost = true, IsReady = true }),
                false, "Waiting for players");
            yield return Capture(1920, 1080, "room_lobby_host_1920x1080.png");

            var partial = Snapshot("ABC234", 2, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "MintLeader", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachGuest", IsHost = false, IsReady = true });
            lobby.Render(partial, false, "All players ready");
            yield return Capture(1920, 1080, "room_lobby_member_1920x1080.png");

            var partialHost = Snapshot("ABC234", 1, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "MintLeader", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachGuest", IsHost = false, IsReady = true });
            lobby.Render(partialHost, false, "Ready to start");
            yield return Capture(1920, 1080, "room_lobby_partial_1920x1080.png");

            var full = Snapshot("KLM234", 1, true,
                new LobbyMember { SlotIndex = 0, ConnectionId = 1, DisplayName = "MintLeader", IsHost = true, IsReady = true },
                new LobbyMember { SlotIndex = 1, ConnectionId = 2, DisplayName = "PeachBuddy", IsHost = false, IsReady = true },
                new LobbyMember { SlotIndex = 2, ConnectionId = 3, DisplayName = "ButterBeanLongDisplayName", IsHost = false, IsReady = true },
                new LobbyMember { SlotIndex = 3, ConnectionId = 4, DisplayName = "LavenderAce", IsHost = false, IsReady = true });
            lobby.Render(full, false, "Party full — ready to start!");
            yield return Capture(1920, 1080, "room_lobby_full_1920x1080.png");
            yield return Capture(1280, 720, "room_lobby_1280x720.png");
            yield return Capture(1440, 1080, "room_lobby_1440x1080.png");
            yield return Capture(2560, 1440, "room_lobby_2560x1440.png");
            foreach (var size in new[] { new Vector2Int(1920, 1080), new Vector2Int(1600, 900), new Vector2Int(1280, 720),
                new Vector2Int(1366, 768), new Vector2Int(2560, 1440), new Vector2Int(3440, 1440) })
            using (var resolution = new GameViewResolutionScope(size.x, size.y))
            {
                yield return GameViewResolutionScope.Ready(size.x, size.y);
                foreach (var state in new[] { "LAN", "Public", "Private" })
                {
                    var online = state != "LAN";
                    lobby.SetOnlineSession(online); lobby.SetRoomVisibility(state != "Private");
                    lobby.Render(full, false, "Ready to start");
                    yield return null; Canvas.ForceUpdateCanvases();
                    Assert.That(lobby.RoomVisible, Is.True);
                    Assert.That(lobby.RoomCodeControlsVisible, Is.EqualTo(online));
                    var canvas = hubView.GetComponent<Canvas>();
                    GameViewResolutionScope.AssertCanvas(canvas, size.x, size.y);
                    foreach (var control in new Selectable[] { lobby.ReadyButton, lobby.StartButton, lobby.LeaveButton })
                        GameViewResolutionScope.AssertControl(control, size.x, size.y);
                    if (online) GameViewResolutionScope.AssertControl(lobby.CopyCodeButton, size.x, size.y);
                    if (state == "Private") GameViewResolutionScope.AssertControl(lobby.ToggleCodeVisibilityButton, size.x, size.y);
                    if (size.x == 1920 || size.x == 1280)
                    {
                        yield return new WaitForEndOfFrame();
                        resolution.Capture(Path.GetFullPath($"TestResults/PR116R01/screenshots/lobby_{state}_{size.x}x{size.y}.png"));
                    }
                }
            }
        }

        private static LobbySnapshot Snapshot(string code, int localConn, bool canStart, params LobbyMember[] members)
            => new LobbySnapshot { RoomCode = code, Phase = LobbyPhase.Waiting, LocalConnectionId = localConn, CanStart = canStart, Members = members };

        private IEnumerator Capture(int width, int height, string fileName)
        {
            var canvas = hubView.GetComponent<Canvas>();
            var mode = canvas.renderMode; var world = canvas.worldCamera; var distance = canvas.planeDistance;
            var camObj = new GameObject("M6LobbyScreenshotCamera", typeof(Camera));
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
                var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../TestResults/M6LobbyRoom/screenshots"));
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
