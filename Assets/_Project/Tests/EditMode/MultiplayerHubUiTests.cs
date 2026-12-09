using System;
using System.Collections.Generic;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class MultiplayerHubUiTests
    {
        [TestCase("", 7777)] [TestCase("7778", 7778)]
        public void DirectConnect_UsesExplicitOrDefaultPort_AndLocksOneRequest(string port, int expected)
        {
            var browser = new Browser();
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0); state.JoinDirect(" 127.0.0.1 ", port); state.JoinDirect("localhost", port);
                Assert.That(browser.DirectHost, Is.EqualTo("127.0.0.1"));
                Assert.That(browser.DirectPort, Is.EqualTo(expected)); Assert.That(browser.DirectRequests, Is.EqualTo(1));
                Assert.That(state.Busy, Is.True);
                state.ReportConnectionState(false, "Connection failed"); Assert.That(state.Busy, Is.False);
            }
        }
        [TestCase("", "7777")] [TestCase("127.0.0.1:7778", "7778")]
        [TestCase("localhost", "0")] [TestCase("localhost", "65536")] [TestCase("localhost", "abc")]
        public void InvalidDirectEndpoint_DoesNotStartConnection(string host, string port)
        {
            var browser = new Browser();
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0); state.JoinDirect(host, port);
                Assert.That(browser.DirectRequests, Is.Zero); Assert.That(state.Busy, Is.False);
                Assert.That(state.Status, Does.Contain("Host/IP and Port"));
            }
        }
        private sealed class Browser : IRoomBrowserPort
        {
            public RoomSessionMode DirectoryMode { get; private set; } = RoomSessionMode.Lan;
            public RoomSessionMode ActiveSessionMode => RoomSessionMode.Offline;
            public bool OnlineConfigured => false;
            public bool DirectoryBusy { get; set; }
            public bool DirectoryRefreshing { get; set; }
            public string DirectoryStatus => "";
            public string DirectoryListStatus => "";
            public bool SelectDirectoryMode(RoomSessionMode mode) { DirectoryMode = mode; return true; }

            public string CurrentRoomCode => "ABC234";
            public bool IsRoomPublic => true;
            public event Action RoomsDiscovered;
            public readonly List<RoomListingInfo> Rooms = new List<RoomListingInfo>();
            public int Refreshes, Hosts, Cancels;
            public bool Browsing;
            public string JoinedCode;
            public Action<RoomJoinFailureReason> Pending;
            public void SetBrowsing(bool active) => Browsing = active;
            public string DirectHost; public ushort DirectPort; public int DirectRequests;
            public void JoinDirectRoom(string host, ushort port = 7777)
            { DirectHost = host; DirectPort = port; DirectRequests++; }
            public void StartHostedRoom(string roomName = null, bool isPublic = true) { Assert.That(isPublic, Is.True); Hosts++; }
            public bool TryJoinRoomByCode(string code, out RoomJoinFailureReason reason) { reason = RoomJoinFailureReason.None; return true; }
            public void JoinRoomByCode(string code, Action<RoomJoinFailureReason> completed) { JoinedCode = code; Pending = completed; }
            public void CancelRoomCodeJoin() => Cancels++;
            public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms() => Rooms;
            public void RefreshDiscoveredRooms() { Refreshes++; RoomsDiscovered?.Invoke(); }
        }
        [Test] public void OpenShowsPublicSortedRoomsWithoutHosting_AndPollsOnlyWhileVisible()
        {
            var browser = new Browser();
            browser.Rooms.Add(new RoomListingInfo("DEF567","Second","Host",4));
            browser.Rooms.Add(new RoomListingInfo("ABC234","First","Host",1));
            browser.Rooms.Add(new RoomListingInfo("ZZZ999","Private","Host",1,isPublic:false));
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0); Assert.That(state.Visible && browser.Browsing, Is.True);
                Assert.That(browser.Hosts, Is.Zero); Assert.That(state.Rooms.Count, Is.EqualTo(2));
                Assert.That(state.Rooms[0].RoomCode, Is.EqualTo("ABC234"));
                Assert.That(state.Rooms[1].CurrentPlayers, Is.EqualTo(4));
                state.Tick(1.999); Assert.That(browser.Refreshes, Is.EqualTo(1));
                state.Tick(2); Assert.That(browser.Refreshes, Is.EqualTo(2));
                state.Hide(); state.Tick(20);
                Assert.That(browser.Browsing || state.Visible, Is.False); Assert.That(browser.Refreshes, Is.EqualTo(2));
            }
        }
        [TestCase(1,RoomDirectoryPhase.Lobby,true)]
        [TestCase(4,RoomDirectoryPhase.Lobby,false)]
        [TestCase(1,RoomDirectoryPhase.InMatch,false)]
        public void RowJoinPolicyReflectsCapacityAndPhase(int players,RoomDirectoryPhase phase,bool expected)
            => Assert.That(RoomBrowserState.CanJoin(new RoomListingInfo("ABC234","Room","Host",players,phase)),Is.EqualTo(expected));
        [Test] public void JoinNormalizesCodeAndWaitsForAdmissionRatherThanPretendingJoined()
        {
            var browser = new Browser();
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0); state.Join(" abc234 ");
                Assert.That(browser.JoinedCode, Is.EqualTo("ABC234")); Assert.That(state.Busy, Is.True);
                browser.Pending(RoomJoinFailureReason.None);
                Assert.That(state.Visible && state.Busy, Is.True); Assert.That(state.Status, Is.EqualTo("Connecting..."));
            }
        }
        [TestCase("OBC234")] [TestCase("ABC23")] [TestCase("ABC2345")] [TestCase("")]
        public void InvalidCodeNeverConnects(string code)
        {
            var browser = new Browser();
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0); state.Join(code);
                Assert.That(browser.JoinedCode, Is.Null); Assert.That(state.Busy, Is.False);
                Assert.That(state.Status, Is.EqualTo(RoomBrowserState.FailureText(RoomJoinFailureReason.InvalidCodeFormat)));
            }
        }
        [TestCase(RoomJoinFailureReason.RoomNotFound,"Room not found")]
        [TestCase(RoomJoinFailureReason.RoomFull,"Room is full (4/4)")]
        [TestCase(RoomJoinFailureReason.MatchAlreadyInProgress,"already in progress")]
        [TestCase(RoomJoinFailureReason.DirectoryUnavailable,"directory unavailable")]
        public void ResolveFailuresUnlockControlsAndExplainDistinctCause(RoomJoinFailureReason reason,string expected)
        {
            var browser = new Browser();
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0); state.Join("ABC234"); browser.Pending(reason);
                Assert.That(state.Status, Does.Contain(expected)); Assert.That(state.Busy, Is.False);
            }
        }
        [Test] public void BackCancelsOldJoinCallbackAndDisposeUnsubscribesDiscovery()
        {
            var browser = new Browser(); var state = new RoomBrowserState(browser);
            state.Show(0); state.Join("ABC234"); var late=browser.Pending;
            state.Hide(); state.Show(5); late(RoomJoinFailureReason.RoomFull);
            Assert.That(state.Status, Is.Empty); Assert.That(state.Busy, Is.False);
            var changed=0; state.Changed+=()=>changed++;
            state.Dispose(); browser.RefreshDiscoveredRooms(); Assert.That(changed, Is.Zero);
            Assert.That(browser.Cancels, Is.GreaterThan(0)); Assert.That(browser.Browsing, Is.False);
        }
        [Test] public void RepeatedTerminalFailureStillExplainsSecondAttempt()
        {
            var browser = new Browser();
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0);
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    state.Host(); state.ReportConnectionState(false, "Room directory unavailable. Try again.");
                    Assert.That(state.Busy, Is.False);
                    Assert.That(state.Status, Does.Contain("unavailable"));
                }
            }
        }
        [Test] public void HostIsExplicitPublicAndCannotBeDoubleClicked()
        {
            var browser = new Browser();
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0); state.Host(); state.Host(); Assert.That(browser.Hosts, Is.EqualTo(1));
                state.ReportConnectionState(false,"Room directory unavailable."); Assert.That(state.Busy, Is.False);
            }
        }
        [Test] public void BackgroundRefreshDoesNotLockActions_ButPendingActionSurvivesDisconnectedReports()
        {
            var browser = new Browser { DirectoryRefreshing = true };
            using (var state = new RoomBrowserState(browser))
            {
                state.Show(0);
                foreach (var time in new[] { 2.0, 4.0, 6.0 })
                {
                    state.Tick(time); state.ReportConnectionState(false, "Directory unavailable.");
                    Assert.That(state.IsRefreshing, Is.True); Assert.That(state.Busy, Is.False);
                    Assert.That(state.Status, Is.EqualTo("Directory unavailable."));
                }
                Assert.That(browser.Refreshes, Is.EqualTo(4));
                state.Host(); browser.DirectoryBusy = true;
                state.ReportConnectionState(false, ""); state.Host();
                Assert.That(state.Busy, Is.True); Assert.That(browser.Hosts, Is.EqualTo(1));
                browser.DirectoryBusy = false;
                state.ReportConnectionState(false, "No dedicated rooms available.");
                Assert.That(state.Busy, Is.False); Assert.That(state.IsRefreshing, Is.True);
                state.Hide(); Assert.That(state.Busy, Is.False);
            }
        }
    }
}
