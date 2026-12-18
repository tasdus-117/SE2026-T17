#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkHubRoomListScrollTests : LobbyTestFixture
    {
        private sealed class Browser : IRoomBrowserPort
        {
            public RoomSessionMode DirectoryMode => RoomSessionMode.Lan;
            public RoomSessionMode ActiveSessionMode => RoomSessionMode.Offline;
            public bool OnlineConfigured => false;
            public bool DirectoryBusy => false;
            public bool DirectoryRefreshing { get; set; }
            public string DirectoryStatus => "";
            public string DirectoryListStatus => "";
            public string CurrentRoomCode => "";
            public bool IsRoomPublic => true;
            public event Action RoomsDiscovered;
            public readonly List<RoomListingInfo> Rooms = new List<RoomListingInfo>();
            public bool SelectDirectoryMode(RoomSessionMode mode) => mode == RoomSessionMode.Lan;
            public void SetBrowsing(bool active) { }
            public void JoinDirectRoom(string host, ushort port = 7777) { }
            public void StartHostedRoom(string roomName = null, bool isPublic = true) { }
            public bool TryJoinRoomByCode(string code, out RoomJoinFailureReason failure) { failure = RoomJoinFailureReason.RoomNotFound; return false; }
            public void JoinRoomByCode(string code, Action<RoomJoinFailureReason> completed) => completed(RoomJoinFailureReason.RoomNotFound);
            public void CancelRoomCodeJoin() { }
            public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms() => Rooms;
            public void RefreshDiscoveredRooms() => RoomsDiscovered?.Invoke();
        }
        private MultiplayerHubView Open(Browser browser, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var alphabet = RoomCodeGenerator.Alphabet;
                var code = "AAA" + alphabet[i / 1024 % 32] + alphabet[i / 32 % 32] + alphabet[i % 32];
                browser.Rooms.Add(new RoomListingInfo(code, "Room " + i, "Host", 1));
            }
            var controller = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>();
            controller.Bind(browser); controller.OnlineAuthorized = () => true; OpenPanel();
            return controller.GetComponent<MultiplayerHubView>();
        }
        private static RectTransform[] Rows(ScrollRect scroll) => scroll.content.Cast<Transform>()
            .Where(row => row.gameObject.activeSelf && row.name.StartsWith("Room_", StringComparison.Ordinal)).Cast<RectTransform>().ToArray();
        private static void AssertInsideViewport(ScrollRect scroll, RectTransform row)
        {
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, row);
            Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1));
            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1));
        }
        [UnityTest] public IEnumerator EightRowsHaveIndependentLayout_AndScrollbarRevealsLastRoom()
        {
            var hub = Open(new Browser(), 8); yield return null; Canvas.ForceUpdateCanvases();
            var scroll = hub.GetComponentInChildren<ScrollRect>(); var rows = Rows(scroll);
            Assert.That(hub.RowCount, Is.EqualTo(8)); Assert.That(rows.Length, Is.EqualTo(8));
            Assert.That(scroll.viewport.GetComponent<RectMask2D>(), Is.Not.Null);
            Assert.That(scroll.content.GetComponent<ContentSizeFitter>().verticalFit, Is.EqualTo(ContentSizeFitter.FitMode.PreferredSize));
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));
            for (var i = 1; i < rows.Length; i++)
            {
                var upper = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.content, rows[i - 1]);
                var lower = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.content, rows[i]);
                Assert.That(upper.min.y, Is.GreaterThanOrEqualTo(lower.max.y), "Room rows must never overlap.");
            }
            Assert.That(scroll.verticalScrollbar.gameObject.activeInHierarchy && scroll.verticalScrollbar.IsInteractable(), Is.True);
            Assert.That(scroll.verticalScrollbar.direction, Is.EqualTo(Scrollbar.Direction.BottomToTop));
            Assert.That(scroll.GetComponent<Image>().raycastTarget, Is.True, "The background must receive wheel/drag input between room buttons.");
            var offset = scroll.content.anchoredPosition.y;
            scroll.OnScroll(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { scrollDelta = new Vector2(0, -1) });
            Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(offset));
            scroll.verticalScrollbar.value = 0; yield return null; Canvas.ForceUpdateCanvases();
            AssertInsideViewport(scroll, rows.Last());
        }
        [UnityTest] public IEnumerator PollRefreshReusesRows_AndPreservesPositionAndNormalizedScroll()
        {
            var browser = new Browser(); var hub = Open(browser, 8); yield return null;
            var scroll = hub.GetComponentInChildren<ScrollRect>(); scroll.verticalNormalizedPosition = .35f;
            scroll.StopMovement(); yield return null;
            var offset = scroll.content.anchoredPosition.y; var normalized = scroll.verticalNormalizedPosition;
            var instances = Rows(scroll);
            var first = browser.Rooms[0]; browser.Rooms[0] = new RoomListingInfo(first.RoomCode, "Updated", "Host", 2);
            for (var poll = 0; poll < 3; poll++)
            {
                browser.DirectoryRefreshing = poll % 2 == 0;
                browser.RefreshDiscoveredRooms(); yield return null; Canvas.ForceUpdateCanvases();
                Assert.That(Rows(scroll), Is.EqualTo(instances));
                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(offset).Within(.1f));
                Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(normalized).Within(.001f));
                Assert.That(hub.HostButton.interactable && hub.JoinCodeButton.interactable, Is.True);
            }
        }
        [UnityTest] public IEnumerator BrowserCapAndShrinkingListClampOffsetWithoutOverflowOrStaleRows()
        {
            var browser = new Browser(); var hub = Open(browser, 80); yield return null;
            var scroll = hub.GetComponentInChildren<ScrollRect>();
            Assert.That(hub.RowCount, Is.EqualTo(64)); Assert.That(Rows(scroll).Length, Is.EqualTo(64));
            scroll.verticalNormalizedPosition = 0; scroll.StopMovement(); yield return null;
            browser.Rooms.RemoveRange(8, browser.Rooms.Count - 8); browser.RefreshDiscoveredRooms(); yield return null;
            Assert.That(hub.RowCount, Is.EqualTo(8)); Assert.That(Rows(scroll).Length, Is.EqualTo(8));
            Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(0).Within(.001f));
            AssertInsideViewport(scroll, Rows(scroll).Last());
            browser.Rooms.RemoveRange(2, 6); browser.RefreshDiscoveredRooms(); yield return null;
            Assert.That(Rows(scroll).Length, Is.EqualTo(2));
            Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(0).Within(.1f));
            Assert.That(scroll.content.rect.height, Is.LessThan(scroll.viewport.rect.height));
        }
    }
}
#endif
