#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class PocketArenaUiTests : LobbyTestFixture
    {
        [TestCase(150, "02:30", false)]
        [TestCase(5.01, "00:06", true)]
        [TestCase(5, "00:05", true)]
        [TestCase(.1, "00:01", true)]
        [TestCase(0, "00:00", false)]
        public void RoomTimer_IsTextOnlyWithFinalTenSecondWarning(double seconds, string expected, bool danger)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/UI/NetworkHUD.prefab");
            var hud = Object.Instantiate(prefab);
            try
            {
                var timer = hud.GetComponent<MatchLifecycleHudView>();
                timer.RenderClock(seconds);
                Assert.That(timer.ClockText, Is.EqualTo(expected));
                var clock = hud.GetComponentsInChildren<TMPro.TMP_Text>(true).Single(t => t.name == "MatchClock");
                Assert.That(clock.color, Is.EqualTo(danger ? PartyUiTheme.SoftCoral : PartyUiTheme.SurfaceHighlight));
                Assert.That(clock.GetComponent<UnityEngine.UI.Shadow>(), Is.Not.Null);
                var plate = clock.transform.parent;
                Assert.That(plate.GetComponents<UnityEngine.UI.Image>().Any(i => i.enabled), Is.False);
                Assert.That(plate.GetComponents<UnityEngine.UI.Outline>().Any(i => i.enabled), Is.False);
            }
            finally { Object.DestroyImmediate(hud); }
        }
        private sealed class HealthSample : IHealthSource
        {
            public int CurrentHealth { get; private set; } = 20;
            public int MaxHealth => 20;
            public event Action<int, int> OnHealthChanged;
            public void Change(int hp) { CurrentHealth = hp; OnHealthChanged?.Invoke(hp, MaxHealth); }
        }
        [TestCase("NetworkHUD")]
        [TestCase("OpponentHealthBar")]
        public void RoomHealth_UsesSyncedRatioAndGeometricFrame(string asset)
        {
            var root = Object.Instantiate(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/UI/" + asset + ".prefab"));
            try
            {
                var view = root.GetComponentInChildren<NetworkHealthBarView>(true);
                view.gameObject.SetActive(true);
                var health = new HealthSample(); view.Bind(health);
                var backing = view.HealthBar.GetComponent<UnityEngine.UI.Image>();
                var fill = view.HealthBar.fillRect.GetComponent<UnityEngine.UI.Image>();
                Assert.That(backing.color, Is.EqualTo(PartyUiTheme.WarmNeutral));
                Assert.That(backing.sprite, Is.Not.Null);
                Assert.That(backing.GetComponent<UnityEngine.UI.Outline>().effectColor, Is.EqualTo(PartyUiTheme.WarmNeutralBorder));
                Assert.That(fill.color, Is.EqualTo(PartyUiTheme.MeadowGreen));
                health.Change(6);
                Assert.That(view.HealthBar.value, Is.EqualTo(6)); Assert.That(view.HealthBar.maxValue, Is.EqualTo(20));
                Assert.That(fill.color, Is.EqualTo(PartyUiTheme.SoftCoral));
                health.Change(7); Assert.That(fill.color, Is.EqualTo(PartyUiTheme.MeadowGreen));
                health.Change(0); Assert.That(fill.color, Is.EqualTo(PartyUiTheme.SoftCoral));
            }
            finally { Object.DestroyImmediate(root); }
        }
        [UnityTest]
        public IEnumerator MenuPreview_UsesRealBeanMeshesWithoutGameplayOrPhysics()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var stage = Object.FindAnyObjectByType<SmallArena.Client.Presentation.MainMenuBackgroundStage>();
            if (!SmallArena.Client.Presentation.MainMenuBackgroundStage.ShouldCreateForCurrentRuntime())
            {
                Assert.That(stage, Is.Null, "Headless startup must not create a visual stage.");
                Assert.That(SmallArena.Client.Presentation.MainMenuBackgroundStage.TryCreateForScene(scene, false), Is.Null);
            }
            else Assert.That(stage, Is.Not.Null, "Graphical startup must create the real 3D stage.");

            stage = stage ?? SmallArena.Client.Presentation.MainMenuBackgroundStage.TryCreateForScene(scene, true);
            Assert.That(stage, Is.Not.Null);
            Assert.That(stage.SharedAtmosphere, Is.Not.Null);
            Assert.That(stage.StageCamera, Is.Not.Null);
            Assert.That(stage.StageCamera.targetTexture, Is.Null, "MainMenu renders directly, without a RenderTexture preview.");
            Assert.That(stage.GetComponentsInChildren<SkinnedMeshRenderer>().Count(r => r.enabled), Is.EqualTo(4));
            foreach (var beanName in new[] { "MainMenuHeroBean", "MainMenuCompanionBean", "MainMenuDinoBean", "MainMenuOtterBean" })
            {
                var bean = stage.transform.Find(beanName);
                Assert.That(bean, Is.Not.Null);
                Assert.That(bean.GetComponentsInChildren<SkinnedMeshRenderer>().Any(m => m.sharedMesh != null && m.enabled), Is.True);
                Assert.That(bean.GetComponentsInChildren<Renderer>(true).Length, Is.GreaterThan(0));
                Assert.That(bean.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            }
            foreach (var root in new[] { stage.transform, stage.SharedAtmosphere.transform })
            {
                Assert.That(root.GetComponentsInChildren<Collider>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<NetworkIdentity>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<NetworkBehaviour>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<SmallArena.Client.Presentation.BeanVisual>(true), Is.Empty);
            }
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            yield return null;
        }
        private sealed class Browser : IRoomBrowserPort
        {
            public RoomSessionMode DirectoryMode { get; private set; } = RoomSessionMode.Lan;
            public RoomSessionMode ActiveSessionMode => RoomSessionMode.Offline;
            public bool OnlineConfigured => false;
            public bool DirectoryBusy => false;
            public bool DirectoryRefreshing => false;
            public string DirectoryStatus => "";
            public string DirectoryListStatus => "";
            public bool SelectDirectoryMode(RoomSessionMode mode) { DirectoryMode = mode; return true; }

            public string CurrentRoomCode => "ABC234";
            public bool IsRoomPublic => true;
            public event Action RoomsDiscovered;
            public bool Browsing;
            public int Creates, Joins, Cancels;
            public Action<RoomJoinFailureReason> Pending;
            public readonly List<RoomListingInfo> Rooms = new List<RoomListingInfo>();
            public void SetBrowsing(bool value) => Browsing = value;
            public void JoinDirectRoom(string host, ushort port = 7777) { }
            public void StartHostedRoom(string roomName = null, bool isPublic = true) => Creates++;
            public bool TryJoinRoomByCode(string code, out RoomJoinFailureReason failure) { failure = RoomJoinFailureReason.RoomNotFound; return false; }
            public void JoinRoomByCode(string code, Action<RoomJoinFailureReason> completed) { Joins++; Pending = completed; }
            public void CancelRoomCodeJoin() => Cancels++;
            public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms() => Rooms;
            public void RefreshDiscoveredRooms() => RoomsDiscovered?.Invoke();
        }
        private static void SelectMode(MultiplayerHubController hub, string method)
        {
            var action = hub.GetType().GetMethod(method);
            Assert.That(action, Is.Not.Null, "Hub must expose the mode action used by its serialized buttons.");
            action.Invoke(hub, null);
        }
        [UnityTest]
        public IEnumerator OnlineUnavailable_StopsLanPolling_AndCannotCreateOrJoin()
        {
            var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
            var screen = hub.GetComponent<MultiplayerHubView>(); var port = new Browser();
            hub.Bind(port); hub.OnlineAuthorized = () => true; OpenLanPanel(); Assert.That(port.Browsing, Is.True);
            SelectMode(hub, "SelectOnline");
            hub.ReportConnectionState(false, "");
            Assert.That(screen.Visible, Is.True);
            Assert.That(screen.StatusText, Does.Contain("unavailable").IgnoreCase);
            Assert.That(port.Browsing, Is.False);
            screen.HostButton.onClick.Invoke(); screen.JoinCodeButton.onClick.Invoke();
            Assert.That(port.Creates + port.Joins, Is.Zero);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            SelectMode(hub, "SelectLan");
            Assert.That(port.Browsing, Is.True);
            Assert.That(screen.HostButton.interactable, Is.True);
            yield return null;
        }
        [UnityTest]
        public IEnumerator ModeSwitch_CancelsPendingJoin_AndLateCompletionCannotReopenLan()
        {
            var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
            var screen = hub.GetComponent<MultiplayerHubView>(); var port = new Browser();
            port.Rooms.Add(new RoomListingInfo("ABC234", "Local Party", "Host", 1));
            hub.Bind(port); hub.OnlineAuthorized = () => true; OpenLanPanel();
            var rowJoin = screen.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Room_ABC234").GetComponentInChildren<UnityEngine.UI.Button>();
            rowJoin.onClick.Invoke(); rowJoin.onClick.Invoke();
            Assert.That(port.Joins, Is.EqualTo(1)); var callback = port.Pending;
            Assert.That(screen.LanButton.interactable || screen.OnlineButton.interactable, Is.False, "Connection modes must not race an active operation.");
            SelectMode(hub, "SelectOnline"); callback(RoomJoinFailureReason.None);
            Assert.That(port.Cancels, Is.GreaterThan(0));
            Assert.That(screen.StatusText, Does.Contain("unavailable").IgnoreCase);
            view.BackButton.onClick.Invoke(); callback(RoomJoinFailureReason.RoomFull);
            Assert.That(screen.Visible || port.Browsing, Is.False);
            yield return null;
        }
        [UnityTest]
        public IEnumerator LobbyExplainsStartGate_AndUsesLeaderForOnlineSession()
        {
            OpenPanel();
            var snapshot = new LobbySnapshot { Phase = LobbyPhase.Waiting, LocalConnectionId = 4,
                Members = new[] { new LobbyMember { ConnectionId = 4, SlotIndex = 0, IsHost = true } } };
            view.Render(snapshot, false, "");
            var reason = view.GetType().GetProperty("StartReason");
            Assert.That(reason, Is.Not.Null);
            Assert.That((string)reason.GetValue(view), Does.Contain("2 players"));
            var setMode = view.GetType().GetMethod("SetOnlineSession"); Assert.That(setMode, Is.Not.Null);
            setMode.Invoke(view, new object[] { true }); view.Render(snapshot, false, "");
            Assert.That(view.SlotName(0), Does.Contain("Leader").And.Not.Contain("Host"));
            snapshot.Members = snapshot.Members.Concat(new[] { new LobbyMember { ConnectionId = 8, SlotIndex = 1, IsReady = true } }).ToArray();
            view.Render(snapshot, false, "");
            Assert.That((string)reason.GetValue(view), Does.Contain("Ready"));
            snapshot.Members[0].IsReady = true; snapshot.CanStart = false; view.Render(snapshot, false, "");
            Assert.That(view.StartButton.interactable, Is.False, "Only server CanStart can enable Start.");
            snapshot.CanStart = true; view.Render(snapshot, false, ""); Assert.That(view.StartButton.interactable, Is.True);
            snapshot.LocalConnectionId = 8; view.Render(snapshot, false, ""); Assert.That(view.StartButton.gameObject.activeSelf, Is.False);
            Assert.That((string)reason.GetValue(view), Does.Contain("Leader"));
            yield return null;
        }
        [UnityTest]
        public IEnumerator OnlineLeaderNotice_TracksServerIdentityWithoutInitialOrReconnectPromotion()
        {
            OpenPanel(); view.SetOnlineSession(true);
            var snapshot = new LobbySnapshot { RoomInstanceId = "epoch-a", Phase = LobbyPhase.Waiting, LocalConnectionId = 8,
                Members = new[] { new LobbyMember { ConnectionId = 4, SlotIndex = 0, PlayerSessionId = "creator", IsHost = true },
                    new LobbyMember { ConnectionId = 8, SlotIndex = 1, PlayerSessionId = "guest" } } };
            view.Render(snapshot, false, "");
            var notice = view.GetComponentsInChildren<TMPro.TMP_Text>(true).SingleOrDefault(t => t.name == "LeadershipNotice");
            Assert.That(notice, Is.Not.Null, "Dedicated lobby needs a visible leadership notice.");
            Assert.That(notice.text, Is.Empty, "First render does not announce a migration.");
            snapshot.Members[0].IsHost = false; snapshot.Members[0].IsDisconnectedGrace = true; snapshot.Members[1].IsHost = true;
            view.Render(snapshot, false, ""); Assert.That(notice.text, Does.Contain("You are now"));
            var message = notice.text;
            snapshot.Members[0].ConnectionId = 12; snapshot.Members[0].IsDisconnectedGrace = false;
            view.Render(snapshot, false, ""); view.Render(snapshot, false, "");
            Assert.That(notice.text, Is.EqualTo(message));
            Assert.That(view.StartButton.gameObject.activeSelf, Is.True, "Returning creator must not reclaim leadership in presentation.");
            snapshot.Members[1].ConnectionId = 14; snapshot.LocalConnectionId = 14;
            view.Render(snapshot, false, ""); Assert.That(notice.text, Is.EqualTo(message), "Same leader session can reconnect with a new connection ID.");
            snapshot.RoomInstanceId = "epoch-b"; view.Render(snapshot, false, ""); Assert.That(notice.text, Is.Empty);
            view.Render(default, false, ""); view.Render(snapshot, false, ""); Assert.That(notice.text, Is.Empty);
            yield return null;
        }

        [UnityTest]
        public IEnumerator LobbyLeaveHint_DistinguishesLanHostGuestAndDedicatedLeader()
        {
            OpenPanel();
            var snapshot = new LobbySnapshot { Phase = LobbyPhase.Waiting, LocalConnectionId = 4,
                Members = new[] { new LobbyMember { ConnectionId = 4, IsHost = true } } };
            view.SetOnlineSession(false); view.Render(snapshot, false, "");
            var hint = view.GetComponentsInChildren<TMPro.TMP_Text>(true).SingleOrDefault(t => t.name == "LeaveHint");
            Assert.That(hint, Is.Not.Null);
            Assert.That(hint.text, Does.Contain("closes the room"));
            snapshot.Members[0].IsHost = false; view.Render(snapshot, false, "");
            Assert.That(hint.text, Does.Contain("host keeps").And.Not.Contain("closes"));
            snapshot.Members[0].IsHost = true; view.SetOnlineSession(true); view.Render(snapshot, false, "");
            Assert.That(hint.text, Does.Contain("dedicated room stays open").And.Not.Contain("closes"));
            view.SetOnlineSession(false); snapshot.IsDedicatedServer = true; view.Render(snapshot, false, "");
            Assert.That(hint.text, Does.Contain("dedicated room stays open").And.Not.Contain("closes"));
            Assert.That(view.SlotName(0), Does.Contain("Leader").And.Not.Contain("Host"));
            snapshot.Members[0].ConnectionId = 5; view.Render(snapshot, false, "");
            var notice = view.GetComponentsInChildren<TMPro.TMP_Text>(true).Single(t => t.name == "LeadershipNotice");
            Assert.That(notice.text, Does.Contain("now the Leader"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ErrorModal_BlocksBackgroundAndRestoresFocus()
        {
            OpenPanel(); EventSystem.current.SetSelectedGameObject(view.BackButton.gameObject);
            view.ShowSessionError("Connection lost. Try again."); yield return null;
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(view.DismissErrorButton.gameObject));
            Assert.That(view.BackButton.IsInteractable(), Is.False);
            view.DismissError(); yield return null;
            Assert.That(view.BackButton.IsInteractable(), Is.True);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(view.BackButton.gameObject));
        }
        [UnityTest]
        public IEnumerator EscapeFromHub_ReturnsFocusToSinglePlayer()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            OpenPanel(); EventSystem.current.SetSelectedGameObject(view.BackButton.gameObject);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            yield return null; yield return null;
            Assert.That(view.ConnectionVisible, Is.False);
            Assert.That(EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("SinglePlayerButton"));
            InputSystem.RemoveDevice(keyboard);
        }
        [UnityTest]
        public IEnumerator OverlappingOverlays_KeepBackgroundBlockedUntilBothClose()
        {
            OpenPanel();
            var loading = new GameObject("Loading test", typeof(RectTransform), typeof(Canvas));
            var reconnect = new GameObject("Reconnect test", typeof(RectTransform), typeof(Canvas));
            try
            {
                loading.AddComponent<ModalFocus>(); reconnect.AddComponent<ModalFocus>();
                Assert.That(view.BackButton.IsInteractable(), Is.False);
                loading.SetActive(false);
                Assert.That(view.BackButton.IsInteractable(), Is.False, "A newer reconnect overlay must retain the UI lock.");
                reconnect.SetActive(false);
                Assert.That(view.BackButton.IsInteractable(), Is.True);
            }
            finally { Object.Destroy(loading); Object.Destroy(reconnect); }
            yield return null;
        }
        [UnityTest]
        public IEnumerator FourRoomRows_CanScrollTheLastJoinButtonIntoView()
        {
            var hub = Object.FindAnyObjectByType<MultiplayerHubController>(); var port = new Browser();
            foreach (var code in new[] { "ABC234", "DEF567", "GHJ789", "KLM234" }) port.Rooms.Add(new RoomListingInfo(code, "Room", "Host", 1));
            hub.Bind(port); hub.OnlineAuthorized = () => true; OpenLanPanel(); yield return null;
            var scroll = hub.GetComponentInChildren<UnityEngine.UI.ScrollRect>();
            Canvas.ForceUpdateCanvases();
            var layout = scroll.content.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            var rows = scroll.content.Cast<Transform>()
                .Where(t => t.gameObject.activeInHierarchy && t.name.StartsWith("Room_", StringComparison.Ordinal))
                .Cast<RectTransform>().ToArray();
            Assert.That(rows.Length, Is.EqualTo(4));
            var requiredHeight = rows.Sum(row => UnityEngine.UI.LayoutUtility.GetPreferredHeight(row))
                + layout.spacing * (rows.Length - 1) + layout.padding.vertical;
            Assert.That(scroll.content.rect.height, Is.GreaterThanOrEqualTo(requiredHeight - 1f),
                "Content must accommodate all four room rows, including spacing and padding.");
            scroll.verticalNormalizedPosition = 0; Canvas.ForceUpdateCanvases();
            var lastJoin = rows.Last().GetComponentInChildren<UnityEngine.UI.Button>();
            Assert.That(lastJoin.IsInteractable(), Is.True);
            var last = lastJoin.GetComponent<RectTransform>();
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, last);
            Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1));
            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1));
        }
        [UnityTest]
        public IEnumerator HigherPriorityReconnect_RemainsInteractiveInBothOpeningOrders()
        {
            OpenPanel();
            foreach (var reconnectFirst in new[] { false, true })
            {
                var loading = new GameObject("Loading priority", typeof(RectTransform), typeof(Canvas)); loading.SetActive(false);
                var reconnect = new GameObject("Reconnect priority", typeof(RectTransform), typeof(Canvas)); reconnect.SetActive(false);
                loading.GetComponent<Canvas>().sortingOrder = 1000; reconnect.GetComponent<Canvas>().sortingOrder = 1100;
                var retry = new GameObject("Retry", typeof(RectTransform), typeof(UnityEngine.UI.Button)); retry.transform.SetParent(reconnect.transform);
                loading.AddComponent<ModalFocus>(); reconnect.AddComponent<ModalFocus>();
                try
                {
                    if (reconnectFirst) { reconnect.SetActive(true); loading.SetActive(true); }
                    else { loading.SetActive(true); reconnect.SetActive(true); }
                    yield return null;
                    Assert.That(retry.GetComponent<UnityEngine.UI.Button>().IsInteractable(), Is.True);
                    Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(retry));
                }
                finally { Object.DestroyImmediate(loading); Object.DestroyImmediate(reconnect); }
            }
        }
        [Test]
        public void UiUpgrade_ToleratesIntermediateHudBeforeLifecycleAndScoreBuilders()
        {
            var builder = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType("SmallArena.Tools.PocketArenaUIBuilder")).First(type => type != null);
            var method = builder.GetMethod("Hud", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var root = new GameObject("Intermediate HUD", typeof(RectTransform));
            var panel = new GameObject("LocalHealthPanel", typeof(RectTransform)); panel.transform.SetParent(root.transform);
            try { Assert.DoesNotThrow(() => method.Invoke(null, new object[] { root.transform })); }
            finally { Object.DestroyImmediate(root); }
        }
        [Test]
        public void RepeatedLifecycleUpgrade_UsesBoundLabelsAndRemovesObsoleteNestedLabels()
        {
            var builder = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType("SmallArena.Tools.PocketArenaUIBuilder")).First(type => type != null);
            var method = builder.GetMethod("Hud", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var root = new GameObject("Repeated HUD", typeof(RectTransform)); root.SetActive(false);
            try
            {
                var plate = new GameObject("ClockPlate", typeof(RectTransform), typeof(UnityEngine.UI.Image)); plate.transform.SetParent(root.transform);
                foreach (var name in new[] { "MatchClock", "MatchPhase" })
                    new GameObject(name, typeof(RectTransform), typeof(TMPro.TextMeshProUGUI)).transform.SetParent(plate.transform);
                var clock = new GameObject("MatchClock", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI)); clock.transform.SetParent(root.transform);
                var phase = new GameObject("MatchPhase", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI)); phase.transform.SetParent(root.transform);
                var lifecycle = root.AddComponent<MatchLifecycleHudView>(); var data = new UnityEditor.SerializedObject(lifecycle);
                data.FindProperty("clockText").objectReferenceValue = clock.GetComponent<TMPro.TextMeshProUGUI>();
                data.FindProperty("phaseText").objectReferenceValue = phase.GetComponent<TMPro.TextMeshProUGUI>(); data.ApplyModifiedPropertiesWithoutUndo();
                method.Invoke(null, new object[] { root.transform });
                Assert.That(root.GetComponentsInChildren<Transform>(true).Count(t => t.name == "MatchClock"), Is.EqualTo(1));
                Assert.That(root.GetComponentsInChildren<Transform>(true).Count(t => t.name == "MatchPhase"), Is.EqualTo(1));
                Assert.That(clock.transform.parent, Is.EqualTo(plate.transform)); Assert.That(phase.transform.parent, Is.EqualTo(plate.transform));
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
#endif
