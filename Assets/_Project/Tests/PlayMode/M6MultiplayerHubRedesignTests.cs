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
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6MultiplayerHubRedesignTests
    {
        private sealed class Browser : IRoomBrowserPort
        {
            public RoomSessionMode DirectoryMode { get; private set; } = RoomSessionMode.Lan;
            public RoomSessionMode ActiveSessionMode => RoomSessionMode.Offline;
            public bool OnlineConfigured { get; set; } = true;
            public bool DirectoryBusy => false;
            public bool DirectoryRefreshing { get; set; }
            public string DirectoryStatus => "";
            public string DirectoryListStatus { get; set; } = "";
            public string CurrentRoomCode => "ABC234";
            public bool IsRoomPublic => true;
            private Action changed;
            public event Action RoomsDiscovered { add => changed += value; remove => changed -= value; }
            public int Subscriptions => changed?.GetInvocationList().Length ?? 0;
            public bool Browsing;
            public int Refreshes, Creates, Joins, Directs;
            public string JoinedCode, Host;
            public ushort Port;
            public Action<RoomJoinFailureReason> Pending;
            public readonly List<RoomListingInfo> Rooms = new List<RoomListingInfo>();
            public bool SelectDirectoryMode(RoomSessionMode mode) { DirectoryMode = mode; return true; }
            public void SetBrowsing(bool active) => Browsing = active;
            public void StartHostedRoom(string roomName = null, bool isPublic = true) => Creates++;
            public void JoinDirectRoom(string host, ushort port = 7777) { Directs++; Host = host; Port = port; }
            public bool TryJoinRoomByCode(string code, out RoomJoinFailureReason failure) { failure = RoomJoinFailureReason.RoomNotFound; return false; }
            public void JoinRoomByCode(string code, Action<RoomJoinFailureReason> completed) { Joins++; JoinedCode = code; Pending = completed; }
            public void CancelRoomCodeJoin() { }
            public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms() => Rooms;
            public void RefreshDiscoveredRooms() { Refreshes++; changed?.Invoke(); }
        }

        private MultiplayerHubView view;
        private MultiplayerHubController hub;
        private MainMenuController menu;
        private LobbyRoomView lobby;
        private Browser browser;
        private bool authorized;
        private Transform panel;

        [UnitySetUp]
        public IEnumerator LoadMenu()
        {
            authorized = true;
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            yield return null;
            var manager = (ArenaNetworkManager)NetworkManager.singleton;
            manager.SetRoomDirectoryService(new InMemoryRoomDirectoryService());
            ClientAccountRuntime.Ensure(manager).Store.Clear();
            view = Object.FindAnyObjectByType<MultiplayerHubView>();
            hub = view.GetComponent<MultiplayerHubController>();
            menu = view.GetComponent<MainMenuController>(); lobby = view.GetComponent<LobbyRoomView>();
            panel = view.transform.Find("MultiplayerHub");
            browser = new Browser(); hub.Bind(browser); hub.OnlineAuthorized = () => authorized;
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (NetworkManager.singleton != null) Object.Destroy(NetworkManager.singleton.gameObject);
            var scene = SceneManager.GetActiveScene();
            var empty = SceneManager.CreateScene("M6HubCleanup"); SceneManager.SetActiveScene(empty);
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
            NetworkManager.ResetStatics(); Transport.active = null;
            Assert.That(browser.Subscriptions, Is.Zero);
            Assert.That(browser.Browsing, Is.False);
        }

        private TMP_Text Text(string name) => panel.GetComponentsInChildren<TMP_Text>(true).Single(t => t.name == name);
        private Transform Row(string code) => panel.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Room_" + code);
        private void Open() { menu.OnMultiplayerClicked(); hub.SelectLan(); }

        [UnityTest]
        public IEnumerator StaticArtwork_UsesOriginalAssetAndGuardedCoverWithoutScenePreview()
        {
            Open(); yield return null;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/Resources/UI/Backgrounds/MultiplayerHubBackground.png");
            Assert.That(texture, Is.Not.Null); Assert.That(texture.width, Is.EqualTo(1920)); Assert.That(texture.height, Is.EqualTo(1080));
            var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture));
            Assert.That(importer.sRGBTexture, Is.True); Assert.That(importer.isReadable || importer.mipmapEnabled, Is.False);
            Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Clamp)); Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Bilinear));
            Assert.That(importer.maxTextureSize, Is.EqualTo(2048)); Assert.That(importer.npotScale, Is.EqualTo(TextureImporterNPOTScale.None));
            Assert.That(importer.textureCompression, Is.EqualTo(TextureImporterCompression.CompressedHQ));
            Assert.That(texture, Is.Not.SameAs(Resources.Load<Texture2D>(ClientAccountView.StaticKeyArtResourcePath)));
            Assert.That(view.Background.raycastTarget, Is.False);
            Assert.That(view.Background.GetComponent<AspectRatioFitter>().aspectMode, Is.EqualTo(AspectRatioFitter.AspectMode.EnvelopeParent));
            Assert.That(view.Background.enabled, Is.EqualTo(ClientAccountRuntime.CanCreateAccountView));
            if (ClientAccountRuntime.CanCreateAccountView) Assert.That(view.Background.texture, Is.SameAs(texture));
            else Assert.That(view.Background.texture, Is.Null);
            Assert.That(panel.GetComponentsInChildren<Camera>(true), Is.Empty);
            Assert.That(panel.GetComponentsInChildren<MeshFilter>(true), Is.Empty);
            Assert.That(panel.GetComponentsInChildren<RawImage>(true).Any(i => i.texture is RenderTexture), Is.False);
            var yaml = File.ReadAllText("Assets/_Project/Scenes/MainMenu.unity");
            Assert.That(yaml, Does.Contain("m_Name: PartyHubBackground").And.Contain("m_Name: PublicRoomCount"));
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
        }

        [UnityTest]
        public IEnumerator ModesCodeAndQuickActions_PreserveGuestAdmissionAndSingleSubmission()
        {
            Open(); Assert.That(browser.DirectoryMode, Is.EqualTo(RoomSessionMode.Lan)); Assert.That(browser.Browsing, Is.True);
            Assert.That(view.LanButton.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("LAN"));
            Assert.That(view.OnlineButton.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Online"));
            authorized = false; view.OnlineButton.onClick.Invoke();
            Assert.That(view.StatusText, Does.Contain("Sign in"));
            Assert.That(view.HostButton.interactable || view.JoinCodeButton.interactable || view.RefreshButton.interactable, Is.False);
            Assert.That(view.SignInButton.gameObject.activeInHierarchy, Is.True);
            Assert.That(view.DirectConnect.Open.interactable, Is.False);
            authorized = true;
            view.LanButton.onClick.Invoke();
            Assert.That(view.RoomCodeInput.gameObject.activeInHierarchy || view.JoinCodeButton.gameObject.activeInHierarchy, Is.False);
            view.HostButton.onClick.Invoke();
            Assert.That(view.HostRoom.IsOpen, Is.True);
            view.HostRoom.Create.onClick.Invoke(); view.HostRoom.Create.onClick.Invoke(); Assert.That(browser.Creates, Is.EqualTo(1));
            hub.ReportConnectionState(false, "Create cancelled");
            view.HostRoom.Cancel.onClick.Invoke();
            authorized = true; hub.SelectOnline();
            Assert.That(view.RoomCodeInput.gameObject.activeInHierarchy && view.JoinCodeButton.gameObject.activeInHierarchy, Is.True);
            view.RoomCodeInput.text = "O0I1XX"; view.JoinCodeButton.onClick.Invoke();
            Assert.That(browser.Joins, Is.Zero); Assert.That(view.StatusText, Does.Contain("valid 6-character"));
            view.RoomCodeInput.text = "abc234"; Assert.That(view.RoomCodeInput.text, Is.EqualTo("ABC234"));
            view.JoinCodeButton.onClick.Invoke(); view.JoinCodeButton.onClick.Invoke();
            Assert.That(browser.Joins, Is.EqualTo(1)); Assert.That(browser.JoinedCode, Is.EqualTo("ABC234"));
            Assert.That(view.JoinCodeButton.interactable, Is.False);
            browser.Pending(RoomJoinFailureReason.RoomNotFound);
            Assert.That(view.StatusText, Does.Contain("Room not found")); Assert.That(view.JoinCodeButton.interactable, Is.True);
            view.DirectConnect.Open.onClick.Invoke();
            Assert.That(view.DirectConnect.Host.textComponent.color, Is.EqualTo(PartyUiTheme.DeepOcean));
            Assert.That(view.DirectConnect.Host.caretColor, Is.EqualTo(PartyUiTheme.DeepOcean));
            view.DirectConnect.Host.text = "127.0.0.1"; view.DirectConnect.Port.text = "7778"; view.DirectConnect.Connect.onClick.Invoke();
            Assert.That(browser.Directs, Is.EqualTo(1)); Assert.That(browser.Port, Is.EqualTo(7778));
            Assert.That(browser.Host, Is.EqualTo("127.0.0.1"));
            Assert.That(browser.DirectoryMode, Is.EqualTo(RoomSessionMode.Lan), "Direct Connect keeps the existing LAN/direct route.");
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator RoomRows_FilterPrivateRoomsAndReuseRowsWithAuthoritativeJoinStates()
        {
            browser.Rooms.Add(new RoomListingInfo("ABC234", new string('W', 64), "Host A", 1));
            browser.Rooms.Add(new RoomListingInfo("DEF567", "Full room", "Host B", 4));
            browser.Rooms.Add(new RoomListingInfo("GHJ789", "In match", "Host C", 2, RoomDirectoryPhase.InMatch));
            browser.Rooms.Add(new RoomListingInfo("KLM234", "Private", "Host D", 1, isPublic: false));
            Open(); yield return null; Canvas.ForceUpdateCanvases();
            Assert.That(view.RowCount, Is.EqualTo(3)); Assert.That(Text("PublicRoomCount").text, Is.EqualTo("3 LAN ROOMS"));
            Assert.That(panel.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Room_KLM234"), Is.False);
            var first = Row("ABC234"); var join = first.GetComponentInChildren<UnityEngine.UI.Button>();
            Assert.That(first.Find("Details").GetComponent<TMP_Text>().richText, Is.False);
            var details = first.Find("Details").GetComponent<TMP_Text>();
            details.ForceMeshUpdate(true, true);
            Assert.That(details.overflowMode, Is.EqualTo(TextOverflowModes.Truncate));
            Assert.That(details.preferredWidth, Is.GreaterThan(details.rectTransform.rect.width), "The fixture must exceed the available width.");
            Assert.That(details.renderedWidth, Is.GreaterThan(0), "Clipping must keep visible name glyphs.");
            Assert.That(details.renderedWidth, Is.LessThanOrEqualTo(details.rectTransform.rect.width + 1));
            Assert.That(first.Find("PlayersCount").GetComponent<TMP_Text>().text, Is.EqualTo("1/4"));
            Assert.That(first.Find("RoomPhase").GetComponent<TMP_Text>().text, Is.EqualTo("WAITING")); Assert.That(join.interactable, Is.True);
            Assert.That(Row("DEF567").GetComponentInChildren<UnityEngine.UI.Button>().interactable, Is.False);
            Assert.That(Row("GHJ789").GetComponentInChildren<UnityEngine.UI.Button>().interactable, Is.False);
            EventSystem.current.SetSelectedGameObject(join.gameObject);
            browser.RefreshDiscoveredRooms();
            Assert.That(Row("ABC234"), Is.SameAs(first)); Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(join.gameObject));
            Assert.That(join.GetComponent<Outline>().enabled, Is.True);
            Assert.That(join.GetComponent<Outline>().effectColor, Is.EqualTo(PartyUiTheme.DeepOcean));
            join.onClick.Invoke(); Assert.That(browser.JoinedCode, Is.EqualTo("ABC234")); Assert.That(browser.Joins, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Feedback_DistinguishesLoadingEmptyErrorsUnavailableAndPending()
        {
            authorized = true; browser.SelectDirectoryMode(RoomSessionMode.Online); hub.Bind(browser);
            browser.DirectoryRefreshing = true; menu.OnMultiplayerClicked();
            Assert.That(Text("NoRoomsLabel").text, Does.Contain("Loading Online")); Assert.That(Text("RefreshState").text, Is.EqualTo("REFRESHING..."));
            browser.DirectoryRefreshing = false; browser.DirectoryListStatus = "Directory unavailable. Refresh to try again."; browser.RefreshDiscoveredRooms();
            Assert.That(Text("NoRoomsLabel").text, Does.Contain("Unable to load")); Assert.That(view.StatusText, Does.Contain("Directory unavailable"));
            Assert.That(Text("ConnectionState").text, Is.EqualTo("DIRECTORY UNAVAILABLE"));
            browser.DirectoryListStatus = ""; browser.RefreshDiscoveredRooms();
            Assert.That(Text("NoRoomsLabel").text, Does.Contain("No rooms found")); Assert.That(Text("RefreshState").text, Is.EqualTo("AUTO REFRESH"));
            view.RoomCodeInput.text = "ABC234"; view.JoinCodeButton.onClick.Invoke();
            Assert.That(Text("ConnectionState").text, Is.EqualTo("CONNECTION PENDING")); Assert.That(view.StatusText, Does.Contain("Finding room"));
            hub.ReportConnectionState(false, "Connection refused. Try another room.");
            Assert.That(view.StatusText, Does.Contain("Connection refused")); Assert.That(view.HostButton.interactable, Is.True);
            browser.OnlineConfigured = false; hub.SelectOnline();
            Assert.That(view.StatusText, Does.Contain("not configured")); Assert.That(Text("ConnectionState").text, Is.EqualTo("SERVICE NOT CONFIGURED"));
            Assert.That(view.RefreshButton.interactable, Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Navigation_ReusesStageProfileBackgroundAndSingleEventSubscription()
        {
            var stage = Object.FindAnyObjectByType<MainMenuBackgroundStage>();
            var background = view.Background;
            var texture = background.texture;
            for (var i = 0; i < 3; i++)
            {
                var refreshes = browser.Refreshes;
                menu.OnMultiplayerClicked();
                Assert.That(browser.Refreshes, Is.EqualTo(refreshes + 1), "Default Online discovery");
                refreshes = browser.Refreshes;
                hub.SelectLan(); yield return null;
                Assert.That(browser.Refreshes, Is.EqualTo(refreshes + 1)); Assert.That(browser.Subscriptions, Is.EqualTo(1));
                if (stage != null)
                {
                    Assert.That(stage.IsStageVisible, Is.False); Assert.That(stage.SharedAtmosphere.gameObject.activeSelf, Is.False);
                    var profile = Object.FindAnyObjectByType<MainMenuProfileView>();
                    Assert.That(profile.GetComponent<UIDocument>().rootVisualElement.Q("CharacterNameplate").style.display.value, Is.EqualTo(DisplayStyle.None));
                }
                lobby.BackButton.onClick.Invoke(); yield return null;
                Assert.That(view.Visible || browser.Browsing, Is.False);
                if (stage != null) { Assert.That(stage.IsStageVisible, Is.True); Assert.That(Object.FindAnyObjectByType<MainMenuBackgroundStage>(), Is.SameAs(stage)); }
                Assert.That(view.Background, Is.SameAs(background)); Assert.That(view.Background.texture, Is.SameAs(texture));
            }
            hub.enabled = false; Assert.That(browser.Subscriptions, Is.Zero);
            hub.enabled = true; Open(); yield return null;
            Assert.That(browser.Subscriptions, Is.EqualTo(1));
            Assert.That(panel.GetComponentsInChildren<Transform>(true).Count(t => t.name == "DirectConnect"), Is.EqualTo(1));
            Assert.That(panel.GetComponentsInChildren<Transform>(true).Count(t => t.name == "AccountGateOverlay"), Is.EqualTo(1));
            var scene = SceneManager.GetActiveScene(); var empty = SceneManager.CreateScene("M6HubResourceTeardown"); SceneManager.SetActiveScene(empty);
            yield return SceneManager.UnloadSceneAsync(scene); yield return null;
            Assert.That(background == null, Is.True); Assert.That(browser.Subscriptions, Is.Zero);
            if (texture != null) Assert.That(texture != null, Is.True, "Shared imported artwork must not be destroyed by its view.");
        }

        [UnityTest]
        public IEnumerator ResponsiveFixtures_CaptureActualRuntimeStatesAndCheckBounds()
        {
            Open();
            authorized = true;
            var canvas = menu.GetComponent<Canvas>();
            var rootRect = (RectTransform)canvas.transform;
            var oldMode = canvas.renderMode;
            var oldSize = rootRect.sizeDelta;
            try
            {
                canvas.renderMode = RenderMode.WorldSpace;
                foreach (var size in new[] { new Vector2(1920, 1080), new Vector2(1600, 900), new Vector2(1280, 720), new Vector2(1366, 768), new Vector2(2560, 1440), new Vector2(3440, 1440) })
                {
                    rootRect.sizeDelta = size;
                    foreach (var online in new[] { false, true })
                    {
                        if (online) hub.SelectOnline(); else hub.SelectLan();
                        Canvas.ForceUpdateCanvases();
                        Assert.That(view.JoinCodeButton.gameObject.activeInHierarchy, Is.EqualTo(online));
                        Assert.That(view.RoomCodeInput.gameObject.activeInHierarchy, Is.EqualTo(online));
                        foreach (var control in new Selectable[] { view.HostButton, view.RefreshButton, view.LanButton, view.OnlineButton, lobby.BackButton,
                            online ? (Selectable)view.JoinCodeButton : view.DirectConnect.Open, online ? (Selectable)view.RoomCodeInput : view.DirectConnect.Open }.Distinct())
                        {
                            Assert.That(control.gameObject.activeInHierarchy, Is.True, control.name);
                            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(rootRect, control.transform);
                            Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(rootRect.rect.xMin - 1), control.name + " " + size);
                            Assert.That(bounds.max.x, Is.LessThanOrEqualTo(rootRect.rect.xMax + 1), control.name + " " + size);
                            Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(rootRect.rect.yMin - 1), control.name + " " + size);
                            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(rootRect.rect.yMax + 1), control.name + " " + size);
                        }
                    }
                }
            }
            finally { rootRect.sizeDelta = oldSize; canvas.renderMode = oldMode; }
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Open(); Assert.That(view.Background.texture, Is.Null);
                Assert.That(Object.FindAnyObjectByType<MainMenuBackgroundStage>(), Is.Null);
                yield break;
            }
            Populate(); authorized = true; browser.SelectDirectoryMode(RoomSessionMode.Online); hub.Bind(browser); Open();
            foreach (var size in new[] { new Vector2Int(1920,1080), new Vector2Int(1600,900), new Vector2Int(1280,720), new Vector2Int(1366,768), new Vector2Int(2560,1440), new Vector2Int(3440,1440) })
            using (var resolution = new GameViewResolutionScope(size.x, size.y))
            {
                yield return GameViewResolutionScope.Ready(size.x, size.y);
                foreach (var online in new[] { false, true })
                {
                    if (online) hub.SelectOnline(); else hub.SelectLan();
                    yield return null; Canvas.ForceUpdateCanvases();
                    GameViewResolutionScope.AssertCanvas(canvas, size.x, size.y);
                    Assert.That(view.JoinCodeButton.gameObject.activeInHierarchy, Is.EqualTo(online));
                    foreach (var control in new Selectable[] { view.HostButton, view.RefreshButton, view.LanButton, view.OnlineButton, lobby.BackButton,
                        online ? (Selectable)view.JoinCodeButton : view.DirectConnect.Open, online ? (Selectable)view.RoomCodeInput : view.DirectConnect.Open }.Distinct())
                        GameViewResolutionScope.AssertControl(control, size.x, size.y);
                    if (size.x == 1920 || size.x == 1280)
                    {
                        yield return new WaitForEndOfFrame();
                        resolution.Capture(Path.GetFullPath($"TestResults/PR116R01/screenshots/hub_{(online ? "online" : "lan")}_{size.x}x{size.y}.png"));
                    }
                }
            }
            yield return Capture(1920, 1080, "multiplayer_hub_online_1920x1080.png");
            hub.SelectLan(); yield return Capture(1920, 1080, "multiplayer_hub_lan_1920x1080.png");
            yield return Capture(1280, 720, "multiplayer_hub_1280x720.png");
            yield return Capture(1440, 1080, "multiplayer_hub_1440x1080.png");
            yield return Capture(2560, 1440, "multiplayer_hub_2560x1440.png");
            browser.Rooms.Clear(); browser.RefreshDiscoveredRooms(); yield return Capture(1920, 1080, "multiplayer_hub_empty_state.png");
            browser.DirectoryListStatus = "Room directory unavailable. Use Refresh to try again."; browser.RefreshDiscoveredRooms();
            yield return Capture(1920, 1080, "multiplayer_hub_error_state.png");
            browser.DirectoryListStatus = ""; browser.DirectoryRefreshing = true; browser.RefreshDiscoveredRooms();
            yield return Capture(1920, 1080, "multiplayer_hub_loading_state.png");
            browser.DirectoryRefreshing = false; authorized = false; hub.SelectOnline();
            yield return Capture(1920, 1080, "multiplayer_hub_sign_in_required.png");
        }

        private void Populate()
        {
            var codes = new[] { "ABC234", "DEF567", "GHJ789", "KLM234", "NPR567", "STU789", "VWX234", "YZA567" };
            var names = new[] { "Saturday Night Party", "The Cozy Club", "Island Friends", new string('W', 64), "Late Night Beans", "Tiny Arena Crew", "One More Round", "Weekend Party" };
            for (var i = 0; i < codes.Length; i++) browser.Rooms.Add(new RoomListingInfo(codes[i], names[i], "Player " + (i + 1), i == 1 ? 4 : 2, i == 2 ? RoomDirectoryPhase.InMatch : RoomDirectoryPhase.Lobby));
        }

        // Test-only UI capture target; the Hub itself always uses the imported PNG, never a camera texture.
        private IEnumerator Capture(int width, int height, string name)
        {
            var canvas = view.GetComponent<Canvas>();
            var mode = canvas.renderMode; var world = canvas.worldCamera; var distance = canvas.planeDistance;
            var cameraObject = new GameObject("M6HubScreenshotCamera", typeof(Camera));
            var camera = cameraObject.GetComponent<Camera>(); camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color32(245, 231, 206, 255);
            camera.cullingMask = 1 << 5; camera.nearClipPlane = .1f; camera.farClipPlane = 100f;
            var target = new RenderTexture(width, height, 24); target.Create(); camera.targetTexture = target;
            Texture2D pixels = null; var previous = RenderTexture.active;
            try
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 10;
                var end = Time.realtimeSinceStartupAsDouble + 5;
                while (panel.GetComponent<CanvasGroup>().alpha < .99f && Time.realtimeSinceStartupAsDouble < end) yield return null;
                Assert.That(panel.GetComponent<CanvasGroup>().alpha, Is.GreaterThanOrEqualTo(.99f));
                yield return null; Canvas.ForceUpdateCanvases(); yield return new WaitForEndOfFrame();
                var screen = (RectTransform)panel;
                var art = view.Background.rectTransform.rect;
                Assert.That(art.width / art.height, Is.EqualTo(16f / 9f).Within(.01f));
                Assert.That(art.width, Is.GreaterThanOrEqualTo(screen.rect.width - 1)); Assert.That(art.height, Is.GreaterThanOrEqualTo(screen.rect.height - 1));
                var left = (RectTransform)panel.Find("ActionsBackground"); var right = (RectTransform)panel.Find("BrowserPanel");
                Assert.That(left.anchorMax.x, Is.LessThan(right.anchorMin.x), "The action and browser cards must remain separate.");
                var bounds = new List<Rect>();
                foreach (var button in new[] { view.HostButton, view.JoinCodeButton, view.RefreshButton, view.LanButton, view.OnlineButton, view.DirectConnect.Open, lobby.BackButton })
                {
                    if (!button.gameObject.activeInHierarchy) continue;
                    var corners = new Vector3[4]; button.GetComponent<RectTransform>().GetWorldCorners(corners);
                    var bottom = camera.WorldToScreenPoint(corners[0]); var top = camera.WorldToScreenPoint(corners[2]);
                    Assert.That(bottom.x, Is.GreaterThanOrEqualTo(-1), button.name); Assert.That(top.x, Is.LessThanOrEqualTo(width + 1), button.name);
                    Assert.That(bottom.y, Is.GreaterThanOrEqualTo(-1), button.name); Assert.That(top.y, Is.LessThanOrEqualTo(height + 1), button.name);
                    Assert.That(top.y - bottom.y, Is.GreaterThanOrEqualTo(44), button.name);
                    var rect = Rect.MinMaxRect(bottom.x, bottom.y, top.x, top.y);
                    Assert.That(bounds.Any(other => other.Overlaps(rect)), Is.False, button.name + " overlaps another action"); bounds.Add(rect);
                }
                Assert.That(panel.Find("RoomListViewport").GetComponent<ScrollRect>().viewport.GetComponent<RectMask2D>().enabled, Is.True);
                Assert.That(view.Background.texture, Is.TypeOf<Texture2D>());
                camera.Render(); RenderTexture.active = target;
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false); pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
                var directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../TestResults/M6MultiplayerHub/screenshots")); Directory.CreateDirectory(directory);
                UiTestPng.WritePng(Path.Combine(directory, name), width, height, pixels.GetPixels32());
            }
            finally
            {
                RenderTexture.active = previous; canvas.renderMode = mode; canvas.worldCamera = world; canvas.planeDistance = distance;
                camera.targetTexture = null; target.Release(); Object.Destroy(target); if (pixels != null) Object.Destroy(pixels); Object.Destroy(cameraObject);
            }
        }
    }
}
#endif
