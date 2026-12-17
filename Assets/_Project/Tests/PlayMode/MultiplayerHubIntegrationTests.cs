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
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace SmallArena.Tests.PlayMode
{
    public sealed class MultiplayerHubIntegrationTests : LobbyTestFixture
    {
        private sealed class Browser : IRoomBrowserPort
        {
            public RoomSessionMode DirectoryMode { get; private set; } = RoomSessionMode.Lan;
            public RoomSessionMode ActiveSessionMode => RoomSessionMode.Offline;
            public bool OnlineConfigured => DirectoryMode == RoomSessionMode.Online;
            public bool DirectoryBusy => false;
            public bool DirectoryRefreshing => false;
            public string DirectoryStatus => "";
            public string DirectoryListStatus => "";
            public bool SelectDirectoryMode(RoomSessionMode mode) { DirectoryMode = mode; return true; }

            public string CurrentRoomCode => "ABC234";
            public bool IsRoomPublic => true;
            public event Action RoomsDiscovered;
            public readonly List<RoomListingInfo> Rooms = new List<RoomListingInfo>();
            public int Refreshes;
            public bool Browsing;
            public void SetBrowsing(bool active) => Browsing=active;
            public string DirectHost; public ushort DirectPort; public int DirectCalls;
            public void JoinDirectRoom(string host, ushort port = 7777) { DirectHost = host; DirectPort = port; DirectCalls++; }
            public void StartHostedRoom(string roomName=null,bool isPublic=true) { }
            public bool TryJoinRoomByCode(string code,out RoomJoinFailureReason failure) { failure=RoomJoinFailureReason.RoomNotFound; return false; }
            public void JoinRoomByCode(string code,Action<RoomJoinFailureReason> completed) => completed(RoomJoinFailureReason.RoomNotFound);
            public void CancelRoomCodeJoin() { }
            public IReadOnlyList<RoomListingInfo> GetDiscoveredPublicRooms() => Rooms;
            public void RefreshDiscoveredRooms() { Refreshes++; RoomsDiscovered?.Invoke(); }
        }
        private sealed class Observer : NetworkConnectionToClient
        {
            public Observer(int id) : base(id) { isAuthenticated=true; }
            protected override void SendToTransport(ArraySegment<byte> data,int channelId=Channels.Reliable) { }
            public override void Disconnect() { }
        }
        [UnityTest] public IEnumerator DirectPanel_ValidatesPortAndSubmitsOnceWithoutLegacyAddressPanel()
        {
            var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>();
            var browser = new Browser(); hub.Bind(browser); hub.OnlineAuthorized = () => true; OpenPanel();
            var direct = hub.GetComponent<MultiplayerHubView>().DirectConnect;
            direct.Open.onClick.Invoke(); direct.Host.text = " 127.0.0.1 "; direct.Port.text = "0";
            direct.Connect.onClick.Invoke();
            Assert.That(browser.DirectCalls, Is.Zero); Assert.That(direct.Status.text, Does.Contain("Host/IP and Port"));
            direct.Port.text = "7778"; direct.Connect.onClick.Invoke(); direct.Connect.onClick.Invoke();
            Assert.That(browser.DirectCalls, Is.EqualTo(1)); Assert.That(browser.DirectHost, Is.EqualTo("127.0.0.1"));
            Assert.That(browser.DirectPort, Is.EqualTo(7778)); Assert.That(direct.Connect.interactable, Is.False);
            hub.ReportConnectionState(false, "Unable to join");
            Assert.That(direct.Connect.interactable, Is.True); Assert.That(direct.Status.text, Does.Contain("Unable to join"));
            direct.Cancel.onClick.Invoke(); yield return null;
        }
        private static ushort FreePort()
        {
            using(var socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
                return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
        }
        [UnityTest] public IEnumerator MultiplayerOpensHubWithoutHosting_AndBackStopsPolling()
        {
            var hub=UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>();
            var screen=hub.GetComponent<MultiplayerHubView>(); var browser=new Browser(); hub.Bind(browser); hub.OnlineAuthorized=()=>true;
            OpenLanPanel();
            Assert.That(screen.Visible && view.ConnectionVisible,Is.True);
            Assert.That(NetworkServer.active || NetworkClient.active,Is.False);
            Assert.That(screen.CharacterPreviewSlot.name,Is.EqualTo("CharacterPreviewSlot"));
            Assert.That(screen.RoomCodeInput.characterLimit,Is.EqualTo(6));
            Assert.That(view.Address.gameObject.activeInHierarchy,Is.False,"Raw IP entry must be hidden from players.");
            var refreshes=browser.Refreshes;
            screen.RefreshButton.onClick.Invoke(); Assert.That(browser.Refreshes,Is.GreaterThan(refreshes));
            view.BackButton.onClick.Invoke(); refreshes=browser.Refreshes;
            yield return new WaitForSecondsRealtime(2.1f);
            Assert.That(screen.Visible || browser.Browsing,Is.False); Assert.That(browser.Refreshes,Is.EqualTo(refreshes));
        }
        [UnityTest] public IEnumerator PublicRowsShowCodeCapacityPhase_AndDisableFullOrInGameJoin()
        {
            var hub=UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>(); var screen=hub.GetComponent<MultiplayerHubView>();
            var browser=new Browser();
            browser.SelectDirectoryMode(RoomSessionMode.Online);
            browser.Rooms.Add(new RoomListingInfo("ABC234","Open Room","Host A",1));
            browser.Rooms.Add(new RoomListingInfo("DEF567","Full Room","Host B",4));
            browser.Rooms.Add(new RoomListingInfo("GHJ789","Playing Room","Host C",2,RoomDirectoryPhase.InMatch));
            hub.Bind(browser); hub.OnlineAuthorized=()=>true; OpenPanel(); yield return null;
            Assert.That(screen.RowCount,Is.EqualTo(3));
            foreach(var code in new[]{"ABC234","DEF567","GHJ789"})
            {
                var row=screen.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Room_"+code);
                var text=row.Find("Details").GetComponent<TextMeshProUGUI>().text;
                Assert.That(text,Does.Contain(code));
                Assert.That(row.GetComponentInChildren<Button>().interactable,Is.EqualTo(code=="ABC234"));
                var occupancy=row.Find("PlayersCount").GetComponent<TextMeshProUGUI>();
                var phase=row.Find("RoomPhase").GetComponent<TextMeshProUGUI>();
                Assert.That(occupancy.gameObject.activeInHierarchy && phase.gameObject.activeInHierarchy,Is.True);
                Assert.That(occupancy.text,Is.EqualTo(code=="DEF567"?"4/4":code=="GHJ789"?"2/4":"1/4"));
                Assert.That(phase.text,Is.EqualTo(code=="GHJ789"?"IN-GAME":code=="DEF567"?"FULL":"WAITING"));
            }
            screen.RoomCodeInput.text="abc234";
            Assert.That(screen.RoomCodeInput.text,Is.EqualTo("ABC234"));
            screen.JoinCodeButton.onClick.Invoke(); Assert.That(screen.StatusText,Does.Contain("Room not found"));
            screen.RoomCodeInput.text="OBC234"; screen.JoinCodeButton.onClick.Invoke();
            Assert.That(screen.StatusText,Does.Contain("valid 6-character"));
        }
        [UnityTest] public IEnumerator HostRoomShowsAuthoritativeCodeAndCopyConfirmation()
        {
            yield return Host();
            var hub=UnityEngine.Object.FindAnyObjectByType<MultiplayerHubView>();
            Assert.That(hub.Visible,Is.False); Assert.That(view.RoomVisible,Is.True);
            Assert.That(RoomCodeGenerator.IsValid(view.DisplayedRoomCode),Is.True);
            Assert.That(view.DisplayedRoomCode,Is.EqualTo(manager.CurrentRoom.RoomCode));
            // LAN lobby hides room code UI; Online Public lobby displays authoritative code and Copy Code confirmation.
            Assert.That(view.RoomCodeControlsVisible,Is.False);
            view.SetOnlineSession(true); view.SetRoomVisibility(true); view.Render(manager.CurrentRoom,false,"");
            Assert.That(view.RoomCodeControlsVisible,Is.True);
            var before=GUIUtility.systemCopyBuffer;
            try
            {
                view.CopyCodeButton.onClick.Invoke();
                Assert.That(GUIUtility.systemCopyBuffer,Is.EqualTo(view.DisplayedRoomCode));
                Assert.That(view.CopyCodeButton.GetComponentInChildren<TextMeshProUGUI>().text,Is.EqualTo("Copied!"));
                yield return new WaitForSecondsRealtime(2.1f);
                Assert.That(view.CopyCodeButton.GetComponentInChildren<TextMeshProUGUI>().text,Is.EqualTo("Copy Code"));
            }
            finally { GUIUtility.systemCopyBuffer=before; }
        }
        [UnityTest] public IEnumerator JoinFocus_SurvivesBackgroundRosterChange_AndFallsBackWhenRoomDisappears()
        {
            var hub = UnityEngine.Object.FindAnyObjectByType<MultiplayerHubController>();
            var screen = hub.GetComponent<MultiplayerHubView>(); var browser = new Browser();
            browser.Rooms.Add(new RoomListingInfo("ABC234", "A", "Host", 1));
            browser.Rooms.Add(new RoomListingInfo("DEF567", "B", "Host", 1));
            hub.Bind(browser); hub.OnlineAuthorized = () => true; OpenLanPanel();
            Button JoinA() => screen.GetComponentsInChildren<Transform>(true).Single(t => t.name == "Room_ABC234" && t.gameObject.activeInHierarchy).GetComponentInChildren<Button>();
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(JoinA().gameObject);
            browser.Rooms[1] = new RoomListingInfo("DEF567", "B", "Host", 2);
            browser.RefreshDiscoveredRooms();
            var selected = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
            Assert.That(selected, Is.EqualTo(JoinA().gameObject), $"Updating another room must preserve the keyboard join target. Expected id={JoinA().gameObject.GetEntityId()}, active={JoinA().IsActive()}, interactable={JoinA().IsInteractable()}; actual id={selected?.GetEntityId()}, active={selected?.activeInHierarchy}, parent={selected?.transform.parent.name}");
            browser.Rooms.RemoveAt(0); browser.RefreshDiscoveredRooms();
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.EqualTo(screen.HostButton.gameObject));
            yield return null;
        }
        [UnityTest] public IEnumerator NativeClientJoinsFromHubCodeOnlyAndDisplaysSameRoomCode()
        {
            // One static Mirror client: an admitted server observer represents the other room member.
            transport.enabled=false;
            manager.transport=manager.GetComponents<Transport>().Single(t=>t!=transport);
            manager.transport.enabled=true; Transport.active=manager.transport;
            manager.DiscoveryPort=FreePort(); ((PortTransport)manager.transport).Port=FreePort();
            manager.SetRoomDirectoryService(new LanRoomDirectoryService(manager.DiscoveryPort));
            manager.StartServer();
            var peer=new Observer(999999); NetworkServer.connections.Add(peer.connectionId,peer); manager.OnServerConnect(peer);
            RoomAdmissionTestMessages.Send(manager.transport,peer.connectionId);
            yield return Until(()=>server.Room.Count==1);
            var code=manager.CurrentRoomCode;
            using(var browser=new LanRoomDirectoryService(manager.DiscoveryPort))
            {
                browser.Refresh(); yield return Until(()=>browser.ResolveRoomCode(code).Success);
                OpenPanel(); var hub=UnityEngine.Object.FindAnyObjectByType<MultiplayerHubView>();
                yield return Until(()=>hub.RowCount==1);
                manager.networkAddress="invalid.example";
                var rowJoin=hub.GetComponentsInChildren<Transform>(true).Single(t=>t.name=="Room_"+code).GetComponentInChildren<Button>();
                rowJoin.onClick.Invoke();
                yield return Until(()=>manager.CurrentRoom.Members?.Length==2 && view.RoomVisible);
                Assert.That(NetworkClient.isConnected,Is.True); Assert.That(server.Room.Count,Is.EqualTo(2));
                Assert.That(view.DisplayedRoomCode,Is.EqualTo(code)); Assert.That(hub.Visible,Is.False);
                Assert.That(manager.networkAddress,Is.Not.EqualTo("invalid.example"));
            }
        }
    }
}
#endif
