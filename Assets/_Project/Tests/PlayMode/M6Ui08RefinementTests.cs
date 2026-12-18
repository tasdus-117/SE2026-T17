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
using SmallArena.Protocol;
using SmallArena.Server.Combat;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.UIElements;
using Button = UnityEngine.UI.Button;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6Ui08RefinementTests : UiInputTestFixture
    {
        private sealed class FakeHubPort : IRoomBrowserPort
        {
            public RoomSessionMode DirectoryMode { get; private set; } = RoomSessionMode.Lan;
            public RoomSessionMode ActiveSessionMode => DirectoryMode;
            public string CurrentRoomCode => "";
            public bool IsRoomPublic => true;
            public bool OnlineConfigured { get; set; } = true;
            public bool DirectoryBusy { get; set; }
            public bool DirectoryRefreshing { get; set; }
            public string DirectoryStatus { get; set; } = "";
            public string DirectoryListStatus { get; set; } = "";
            public int Refreshes { get; private set; }
            public int Creates { get; private set; }
            public string CreatedName { get; private set; }
            public bool CreatedPublic { get; private set; }
            public readonly List<RoomListingInfo> OnlineRooms = new List<RoomListingInfo>();
            public readonly List<RoomListingInfo> LanRooms = new List<RoomListingInfo>();
            public event Action RoomsDiscovered;

            public bool SelectDirectoryMode(RoomSessionMode mode)
            {
                if (mode == RoomSessionMode.Offline) return false;
                DirectoryMode = mode;
                return true;
            }
            public void SetBrowsing(bool active) { }
            public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms()
                => DirectoryMode == RoomSessionMode.Online ? OnlineRooms : LanRooms;
            public void RefreshDiscoveredRooms() { Refreshes++; RoomsDiscovered?.Invoke(); }
            public void StartHostedRoom(string roomName = null, bool isPublic = true)
            { Creates++; CreatedName = roomName; CreatedPublic = isPublic; }
            public bool TryJoinRoomByCode(string roomCode, out RoomJoinFailureReason failureReason)
            { failureReason = RoomJoinFailureReason.None; return true; }
            public void JoinRoomByCode(string roomCode, Action<RoomJoinFailureReason> completed)
                => completed?.Invoke(RoomJoinFailureReason.None);
            public void JoinDirectRoom(string host, ushort port) { }
            public void CancelRoomCodeJoin() { }
        }

        private bool savedShowFps, savedShowPing;

        public override void Setup()
        {
            base.Setup();
            savedShowFps = ClientSettingsService.Shared.ShowFps;
            savedShowPing = ClientSettingsService.Shared.ShowPing;
        }

        [UnityTearDown]
        public IEnumerator CleanupScene()
        {
            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowFps, savedShowFps);
            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowPing, savedShowPing);
            ClientSettingsService.Shared.Flush();
            ConfirmDialogView.DismissActive();
            NotificationBannerView.ClearAll();
            MatchSessionNavigation.ClearNotice();
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (NetworkManager.singleton != null) Object.Destroy(NetworkManager.singleton.gameObject);
            yield return null;
            NetworkManager.ResetStatics();
            Transport.active = null;
            var active = SceneManager.GetActiveScene();
            if (active.name == "MainMenu" || active.name == "Arena_MVP")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("M6Ui08Cleanup"));
                yield return SceneManager.UnloadSceneAsync(active);
            }
        }

        [UnityTest]
        public IEnumerator Fix01_MultiplayerHubDefaultsToOnline_PreservesGuestAndManualLanSwitch()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;

            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
            var hubView = Object.FindAnyObjectByType<MultiplayerHubView>();
            var lobby = Object.FindAnyObjectByType<LobbyRoomView>();
            var port = new FakeHubPort();
            port.OnlineRooms.Add(new RoomListingInfo("PUB234", "xuanviet's room", "xuanviet", 1));
            port.LanRooms.Add(new RoomListingInfo("LAN234", "Local Party", "Guest", 1));
            hub.Bind(port);

            // 1. Authenticated user entering Hub from Main Menu defaults to ONLINE and auto-loads Online rooms once.
            var authorized = true;
            hub.OnlineAuthorized = () => authorized;
            menu.OnMultiplayerClicked();
            yield return null;
            Assert.That(port.DirectoryMode, Is.EqualTo(RoomSessionMode.Online));
            Assert.That(hub.OnlineSelected, Is.True);
            Assert.That(port.Refreshes, Is.EqualTo(1), "Entering Hub must auto-refresh Online rooms exactly once.");
            Assert.That(hubView.RowCount, Is.EqualTo(1));

            // 2. Idempotent SelectOnline() never triggers duplicate refresh; manual LAN <-> ONLINE switch works cleanly.
            hub.SelectOnline();
            hubView.OnlineButton.onClick.Invoke();
            Assert.That(port.Refreshes, Is.EqualTo(1), "Repeated SelectOnline while already Online must not duplicate refreshes.");
            hubView.LanButton.onClick.Invoke();
            yield return null;
            Assert.That(port.DirectoryMode, Is.EqualTo(RoomSessionMode.Lan));
            Assert.That(hub.OnlineSelected, Is.False);
            hubView.OnlineButton.onClick.Invoke();
            yield return null;
            Assert.That(port.DirectoryMode, Is.EqualTo(RoomSessionMode.Online));
            Assert.That(hub.OnlineSelected, Is.True);

            // 3. Guest entering Hub still defaults to ONLINE (never silently falls back to LAN) and enforces Guest restriction.
            lobby.BackButton.onClick.Invoke();
            yield return null;
            authorized = false;
            menu.OnMultiplayerClicked();
            yield return null;
            Assert.That(port.DirectoryMode, Is.EqualTo(RoomSessionMode.Online));
            Assert.That(hub.OnlineSelected, Is.True);
            Assert.That(hubView.HostButton.interactable, Is.False, "Guest must not be allowed to create Online rooms.");
            hubView.LanButton.onClick.Invoke();
            yield return null;
            Assert.That(port.DirectoryMode, Is.EqualTo(RoomSessionMode.Lan), "Changing modes must not grant admission.");
            Assert.That(hubView.HostButton.interactable || hubView.DirectConnect.Open.interactable, Is.False);
        }

        [UnityTest]
        public IEnumerator Fix02_CreateRoomDefaultsToPlayerDisplayName_PreservesCustomEditsAcrossModes()
        {
            var runtime = ClientAccountRuntime.EnsureForMenu();
            var now = DateTimeOffset.UtcNow;
            runtime.Store.SetAuthenticatedSession(new AuthenticatedUserSession(
                new string('u', 43), "xuanviet", "xuanviet", new string('a', 43), new string('r', 43),
                now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));

            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;

            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
            var hubView = Object.FindAnyObjectByType<MultiplayerHubView>();
            var port = new FakeHubPort();
            hub.Bind(port);
            hub.BindAccount(runtime);
            menu.OnMultiplayerClicked();
            yield return null;

            // Online mode default room name uses authenticated display name.
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.IsOpen, Is.True);
            Assert.That(hubView.HostRoom.RoomName.text, Is.EqualTo("xuanviet's room"));

            // Online Private keeps same default name.
            hubView.HostRoom.PrivateButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.RoomName.text, Is.EqualTo("xuanviet's room"));

            // Custom user edit is never overwritten when reopening for the same identity.
            hubView.HostRoom.RoomName.text = "Friday Night Beans";
            hubView.HostRoom.Cancel.onClick.Invoke();
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.RoomName.text, Is.EqualTo("Friday Night Beans"));

            // Identity change resets custom edit to the new player's default room name (R01-04).
            hubView.HostRoom.Cancel.onClick.Invoke();
            runtime.Store.SetAuthenticatedSession(new AuthenticatedUserSession(
                new string('v', 43), "alice", "alice", new string('b', 43), new string('s', 43),
                now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));
            yield return null;
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.RoomName.text, Is.EqualTo("alice's room"));

            // Submitting a creation resets custom edit for the next fresh creation flow.
            hubView.HostRoom.RoomName.text = "One-Off Party";
            hubView.HostRoom.Create.onClick.Invoke();
            Assert.That(port.CreatedName, Is.EqualTo("One-Off Party"));
            hubView.HostRoom.Cancel.onClick.Invoke();
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.RoomName.text, Is.EqualTo("alice's room"));

            // Switching accounts must discard the previous name.
            hubView.HostRoom.Cancel.onClick.Invoke();
            TestAccount.Login(runtime);
            hub.SelectLan();
            yield return null;
            hubView.HostButton.onClick.Invoke();
            Assert.That(hubView.HostRoom.RoomName.text, Is.EqualTo("Player's room"));
        }

        [UnityTest]
        public IEnumerator Fix03_PerformanceHudTogglesPersistAndLayoutAcrossAllFourCombosAndSixResolutions()
        {
            var prefix = "M6Ui08.Perf." + Guid.NewGuid().ToString("N") + ".";
            try
            {
                using (var svc = new ClientSettingsService(prefix))
                {
                    Assert.That(svc.ShowFps, Is.False);
                    Assert.That(svc.ShowPing, Is.False);
                    svc.SetToggle(ClientToggle.ShowFps, true);
                    svc.SetToggle(ClientToggle.ShowPing, true);
                    svc.Flush();
                }
                using (var reloaded = new ClientSettingsService(prefix))
                {
                    Assert.That(reloaded.ShowFps, Is.True);
                    Assert.That(reloaded.ShowPing, Is.True);
                    reloaded.ResetDefaults();
                    Assert.That(reloaded.ShowFps, Is.False);
                    Assert.That(reloaded.ShowPing, Is.False);
                }
            }
            finally
            {
                foreach (var k in new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "SprintFx", "Nameplates", "InvertY", "VSync", "ShowFps", "ShowPing", "Fullscreen", "Width" })
                    PlayerPrefs.DeleteKey(prefix + k);
                PlayerPrefs.Save();
            }

            // Semantic ping colors
            Assert.That(PerformanceHudView.PingAccentFor(32, true), Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(PerformanceHudView.PingAccentFor(95, true), Is.EqualTo(PartyUiTheme.GoldenAmber));
            Assert.That(PerformanceHudView.PingAccentFor(180, true), Is.EqualTo(PartyUiTheme.SoftCoral));
            Assert.That(PerformanceHudView.PingAccentFor(-1, false), Is.EqualTo(PartyUiTheme.OceanMuted));

            yield return SceneManager.LoadSceneAsync("Arena_MVP");
            yield return null;
            var menuView = Object.FindAnyObjectByType<InGameMenuView>();
            menuView.EnsureDesignSystem();
            var perf = menuView.GetComponent<PerformanceHudView>();
            Assert.That(perf, Is.Not.Null);

            // In Singleplayer (NetworkClient.active == false), Ping stays hidden even when ShowPing == true.
            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowFps, false);
            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowPing, false);
            yield return null;
            Assert.That(perf.FpsVisible, Is.False);
            Assert.That(perf.PingVisible, Is.False);

            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowFps, true);
            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowPing, true);
            yield return null;
            Assert.That(perf.FpsVisible, Is.True);
            Assert.That(perf.PingVisible, Is.False, "Ping must stay hidden in Singleplayer.");
            Assert.That(perf.FpsText, Does.EndWith("FPS"));

            // Re-enable resets cached FPS/Ping cleanly (R01-03).
            perf.enabled = false;
            yield return null;
            perf.enabled = true;
            yield return null;
            Assert.That(perf.FpsVisible, Is.True);
            Assert.That(perf.FpsText, Does.EndWith("FPS"));

            // Start an actual Mirror multiplayer host session to verify all 4 visibility combos & 6 resolutions (R01-01).
            var netObj = new GameObject("M6Ui08NetHost");
            var loopback = netObj.AddComponent<M1LoopbackTransport>();
            var netMgr = netObj.AddComponent<NetworkManager>();
            netMgr.transport = Transport.active = loopback;
            netMgr.autoCreatePlayer = false;
            netMgr.StartHost();
            yield return null;
            try
            {
                Assert.That(NetworkClient.active && NetworkClient.isConnected, Is.True);
                var combos = new[] { (false, false), (true, false), (false, true), (true, true) };
                foreach (var (fpsOn, pingOn) in combos)
                {
                    ClientSettingsService.Shared.SetToggle(ClientToggle.ShowFps, fpsOn);
                    ClientSettingsService.Shared.SetToggle(ClientToggle.ShowPing, pingOn);
                    yield return null;
                    Assert.That(perf.FpsVisible, Is.EqualTo(fpsOn), $"FPS combo ({fpsOn},{pingOn})");
                    Assert.That(perf.PingVisible, Is.EqualTo(pingOn), $"Ping combo ({fpsOn},{pingOn})");
                    if (pingOn) Assert.That(perf.PingText, Does.EndWith("ms"));
                }

                // Verify real Game View layout across all 6 target resolutions with BOTH FPS & Ping active on graphical runs.
                if (ClientAccountRuntime.CanCreateAccountView)
                {
                    var canvas = menuView.GetComponentInParent<Canvas>().rootCanvas;
                    var resolutions = new[]
                    {
                        new Vector2Int(1920, 1080),
                        new Vector2Int(1600, 900),
                        new Vector2Int(1280, 720),
                        new Vector2Int(1366, 768),
                        new Vector2Int(2560, 1440),
                        new Vector2Int(3440, 1440),
                    };
                    foreach (var res in resolutions)
                    {
                        using (new GameViewResolutionScope(res.x, res.y))
                        {
                            yield return GameViewResolutionScope.Ready(res.x, res.y);
                            GameViewResolutionScope.AssertCanvas(canvas, res.x, res.y);
                            var menuCorners = new Vector3[4];
                            ((RectTransform)menuView.OpenButton.transform).GetWorldCorners(menuCorners);
                            var pingCorners = new Vector3[4];
                            perf.PingPillRect.GetWorldCorners(pingCorners);
                            var fpsCorners = new Vector3[4];
                            perf.FpsPillRect.GetWorldCorners(fpsCorners);
                            Assert.That(pingCorners[2].x, Is.LessThanOrEqualTo(menuCorners[0].x + 1f), $"Ping pill must stay left of MATCH MENU at {res.x}x{res.y}");
                            Assert.That(fpsCorners[2].x, Is.LessThanOrEqualTo(pingCorners[0].x + 1f), $"FPS pill must stay left of Ping pill at {res.x}x{res.y}");
                            Assert.That(fpsCorners[0].x, Is.GreaterThanOrEqualTo(0f), $"FPS pill must stay on-screen at {res.x}x{res.y}");
                        }
                    }
                }
            }
            finally
            {
                if (netMgr != null) netMgr.StopHost();
                if (netObj != null) Object.Destroy(netObj);
            }
        }

        [UnityTest]
        public IEnumerator Fix04_CameraCenterAimIgnoresBehindPlayerCoverAndSolvesAccurateThrowArc()
        {
            var camObj = new GameObject("AimTestCamera", typeof(Camera));
            var cam = camObj.GetComponent<Camera>();
            cam.fieldOfView = 60f;
            var orbit = camObj.AddComponent<SmallArena.Client.Presentation.ThirdPersonCameraController>();
            cam.transform.position = new Vector3(0.9f, 2.35f, -4f);
            cam.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            Assert.That(orbit, Is.Not.Null);

            var ownerObj = new GameObject("AimOwner");
            ownerObj.transform.position = new Vector3(0f, 1f, 0f);
            var origin = ownerObj.transform.position + NetworkCombat.ShotMuzzleOffset;

            // Place foreground cover BETWEEN camera and player (behind player's throw plane) on Layer 6.
            var behindCover = GameObject.CreatePrimitive(PrimitiveType.Cube);
            behindCover.layer = 6;
            behindCover.transform.position = cam.transform.position + cam.transform.forward * 2.0f;
            behindCover.transform.localScale = new Vector3(2f, 2f, 0.3f);

            // Place actual target downrange along camera center ray (0.5, 0.5) on Layer 8.
            var centerRay = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            var targetPos = centerRay.GetPoint(12f);
            var targetObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            targetObj.layer = 8;
            targetObj.transform.position = targetPos;
            targetObj.transform.localScale = Vector3.one * 0.8f;
            Physics.SyncTransforms();

            try
            {
                Assert.That(CameraAim.TryTarget(cam, origin, ownerObj.transform, out var resolved), Is.True);
                // Must hit the downrange target (~12m), NOT the behind-player cover (~2m).
                var errToTarget = Vector3.Distance(resolved, targetPos);
                Assert.That(errToTarget, Is.LessThan(0.55f), $"Aim must resolve to downrange target, not behind-player cover. Error={errToTarget:F3}m");

                // Solve ballistic throw from actual right-hand throw origin to resolved aim point.
                var muzzle = origin + Vector3.Cross(Vector3.up, Vector3.forward) * -0.42f + Vector3.forward * 0.65f;
                var throwSpeed = SlipperChargeRules.ThrowSpeed(0.5, false);
                Assert.That(Ballistics.SolveThrowVelocity(
                    new BallisticPoint(muzzle.x, muzzle.y, muzzle.z),
                    new BallisticPoint(resolved.x, resolved.y, resolved.z),
                    throwSpeed,
                    Ballistics.ThrowGravity,
                    0, 1,
                    SlipperChargeRules.UpwardSpeed(0.5),
                    out var solved), Is.True);
                var velocity = new Vector3((float)solved.X, (float)solved.Y, (float)solved.Z);
                var horizDist = new Vector2(resolved.x - muzzle.x, resolved.z - muzzle.z).magnitude;
                var speed = new Vector2(velocity.x, velocity.z).magnitude;
                var flightTime = horizDist / speed;
                var predicted = muzzle + velocity * flightTime + 0.5f * Vector3.down * 18f * flightTime * flightTime;
                var ballisticError = Vector3.Distance(predicted, resolved);
                TestContext.WriteLine($"Aim distance={Vector3.Distance(origin, targetPos):F2}m resolved={resolved} impact={predicted} error={ballisticError:F4}m");
                Assert.That(ballisticError, Is.LessThan(0.02f), "Solved ballistic arc must intersect the resolved aim point.");
            }
            finally
            {
                Object.DestroyImmediate(camObj);
                Object.DestroyImmediate(ownerObj);
                Object.DestroyImmediate(behindCover);
                Object.DestroyImmediate(targetObj);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator Fix01To04_CaptureRealGameViewScreenshots()
        {
            if (!ClientAccountRuntime.CanCreateAccountView) yield break;

            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../TestResults/M6Ui08/screenshots"));
            Directory.CreateDirectory(dir);

            var runtime = ClientAccountRuntime.EnsureForMenu();
            var now = DateTimeOffset.UtcNow;
            runtime.Store.SetAuthenticatedSession(new AuthenticatedUserSession(
                new string('u', 43), "xuanviet", "xuanviet", new string('a', 43), new string('r', 43),
                now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));

            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;

            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
            var hubView = Object.FindAnyObjectByType<MultiplayerHubView>();
            var port = new FakeHubPort();
            port.OnlineRooms.Add(new RoomListingInfo("PUB234", "xuanviet's room", "xuanviet", 2));
            port.OnlineRooms.Add(new RoomListingInfo("PRT567", "Bean Squad's room", "Bean Squad", 1));
            hub.Bind(port);
            hub.BindAccount(runtime);

            using (var scope = new GameViewResolutionScope(1920, 1080))
            {
                yield return GameViewResolutionScope.Ready(1920, 1080);

                // 1. Default ONLINE Hub
                menu.OnMultiplayerClicked();
                yield return new WaitForSecondsRealtime(0.3f);
                scope.Capture(Path.Combine(dir, "online_hub_1920x1080.png"));

                // 2. Create Room with player-based default name
                hubView.HostButton.onClick.Invoke();
                yield return null;
                yield return null;
                scope.Capture(Path.Combine(dir, "create_room_default_name_1920x1080.png"));
                hubView.HostRoom.Cancel.onClick.Invoke();
                Object.FindAnyObjectByType<LobbyRoomView>().BackButton.onClick.Invoke();
                yield return null;

                // 3. Video Settings with Display FPS / Display Ping toggles
                menu.OnSettingsClicked();
                yield return null;
                var settingsOverlay = menu.GetComponent<SettingsOverlayView>();
                settingsOverlay.SelectTab("Video");
                ClientSettingsService.Shared.SetToggle(ClientToggle.ShowFps, true);
                ClientSettingsService.Shared.SetToggle(ClientToggle.ShowPing, true);
                yield return null;
                yield return null;
                scope.Capture(Path.Combine(dir, "video_settings_toggles_1920x1080.png"));
                settingsOverlay.Close();
            }

            // 4 & 5. Arena HUD with FPS pill + crosshair at 1920x1080 and 1280x720
            yield return SceneManager.LoadSceneAsync("Arena_MVP");
            yield return null;
            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowFps, true);
            ClientSettingsService.Shared.SetToggle(ClientToggle.ShowPing, false);

            using (var scope1080 = new GameViewResolutionScope(1920, 1080))
            {
                yield return GameViewResolutionScope.Ready(1920, 1080);
                yield return new WaitForSecondsRealtime(0.55f);
                scope1080.Capture(Path.Combine(dir, "hud_fps_crosshair_1920x1080.png"));
            }

            using (var scope720 = new GameViewResolutionScope(1280, 720))
            {
                yield return GameViewResolutionScope.Ready(1280, 720);
                yield return new WaitForSecondsRealtime(0.55f);
                scope720.Capture(Path.Combine(dir, "hud_fps_only_1280x720.png"));
            }
        }
    }
}
#endif
