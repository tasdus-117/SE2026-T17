#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Server.Sessions;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkLobbyStartAndPostMatchReturnTests : LobbyTestFixture
    {
        [UnityTest]
        public IEnumerator LanProof_RequiresVerifiedIdentityAndRejectsForgedTicket()
        {
            OpenLanPanel();
            manager.FixtureAdmission = null;
            string expected = null, seenHost = null;
            var hostId = TestAccount.Identity(0).UserId;
            var proof = new string('t', 43);
            manager.ClientUserId = () => hostId;
            manager.IssueLanProof = (challenge, hostUserId) => { expected = challenge; seenHost = hostUserId; return System.Threading.Tasks.Task.FromResult(proof); };
            var held = new System.Threading.Tasks.TaskCompletionSource<SmallArena.Domain.VerifiedPlayerIdentity?>();
            manager.ConsumeLanProof = (challenge, ticket) =>
            {
                if (ticket == new string('d', 43)) return held.Task;
                return System.Threading.Tasks.Task.FromResult<SmallArena.Domain.VerifiedPlayerIdentity?>(
                    challenge == expected && seenHost == hostId && ticket == proof ? TestAccount.Identity(0) : (SmallArena.Domain.VerifiedPlayerIdentity?)null);
            };
            manager.StartHostedRoom();
            yield return Until(() => server.Room.Count == 1);
            Assert.That(expected, Has.Length.EqualTo(32));
            Assert.That(seenHost, Is.EqualTo(hostId));
            Assert.That(server.Room.Members.Single().UserId, Is.EqualTo(hostId));
            transport.ConnectResumeVirtual(2); transport.Pump();
            transport.SendFromVirtual(2, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, AdmissionTicket = proof });
            yield return Until(() => transport.RejectionTo(2) != null);
            Assert.That(server.Room.Count, Is.EqualTo(1));
            // Disconnect before async verify completes must not admit the peer.
            transport.ConnectResumeVirtual(3); transport.Pump();
            transport.SendFromVirtual(3, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, AdmissionTicket = new string('d', 43) });
            transport.DisconnectVirtual(3); transport.Pump();
            held.SetResult(TestAccount.Identity(3));
            yield return null;
            Assert.That(server.Room.Count, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator LanHostAndJoiner_ReplicateConfiguredDisplayNamesWithoutAccountIdentity()
        {
            OpenLanPanel(); manager.ClientDisplayName = () => "Unverified";
            manager.FixtureAdmission = id => new SmallArena.Domain.VerifiedPlayerIdentity(id.ToString().PadLeft(43,'u'),
                "player", id == 0 ? "LAN Hero" : "LAN Friend", new string('s',43));
            view.HostButton.onClick.Invoke();
            Object.FindAnyObjectByType<MultiplayerHubView>().HostRoom.Create.onClick.Invoke();
            yield return Until(() => manager.CurrentRoom.Members?.Length == 1);
            Assert.That(view.SlotName(0), Does.Contain("LAN Hero (Host)").And.Not.Contain("Player 1"));
            transport.ConnectResumeVirtual(2); transport.Pump();
            transport.SendFromVirtual(2, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion });
            yield return Until(() => manager.CurrentRoom.Members?.Length == 2);
            Assert.That(view.SlotName(1), Does.Contain("LAN Friend"));
            Assert.That(manager.CurrentRoom.Members.All(m => !string.IsNullOrEmpty(m.UserId)), Is.True);
            transport.ConnectResumeVirtual(3); transport.Pump();
            transport.SendFromVirtual(3, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion });
            yield return Until(() => manager.CurrentRoom.Members?.Length == 3);
            Assert.That(view.SlotName(2), Does.Contain("LAN Friend").And.Not.Contain("Unverified"));
        }
        [UnityTest]
        public IEnumerator LanNativeClient_TransmitsConfiguredDisplayNameBeforeAdmission()
        {
            manager.onlineScene = ""; manager.autoCreatePlayer = false;
            manager.FixtureAdmission = id => new SmallArena.Domain.VerifiedPlayerIdentity(new string('u',43),
                "player", "LAN Joiner", new string('s',43));
            manager.StartServer(); manager.StartClient();
            yield return Until(() => manager.CurrentRoom.Members?.Length == 1);
            Assert.That(view.SlotName(0), Does.Contain("LAN Joiner"));
            Assert.That(server.Room.Members.Single().DisplayName, Is.EqualTo("LAN Joiner"));
        }
        [UnityTest]
        public IEnumerator ReadyPalette_FollowsServerReadinessLeaderAndMemberCount()
        {
            yield return Host();
            var waiting = view.StartButton.colors.disabledColor;
            Assert.That(view.StartButton.interactable, Is.False);
            Connect(2); yield return Until(() => server.Room.Count == 2);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable);
            var ready = view.StartButton.colors;
            Assert.That(ready.normalColor, Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(ready.normalColor, Is.Not.EqualTo(waiting));
            Assert.That(ready.highlightedColor, Is.Not.EqualTo(waiting));
            Assert.That(ready.pressedColor, Is.Not.EqualTo(waiting));
            Assert.That(ready.selectedColor, Is.Not.EqualTo(waiting));
            Assert.That(view.StartButton.GetComponentInChildren<TMP_Text>().color, Is.EqualTo(PartyUiTheme.SurfaceHighlight));
            var guest = manager.CurrentRoom; guest.LocalConnectionId = 2;
            view.Render(guest, false, "");
            Assert.That(view.StartButton.gameObject.activeSelf || view.StartButton.interactable, Is.False);
            Assert.That(view.StartButton.colors.disabledColor, Is.EqualTo(waiting));
            view.Render(manager.CurrentRoom, false, "");
            transport.DisconnectVirtual(2);
            yield return Until(() => manager.CurrentRoom.Members.Length == 1);
            Assert.That(view.StartButton.interactable, Is.False);
            Assert.That(view.StartButton.colors.disabledColor, Is.EqualTo(waiting));
            Assert.That(view.StartButton.GetComponentInChildren<TMP_Text>().color, Is.EqualTo(PartyUiTheme.DisabledText));
        }

        [UnityTest]
        public IEnumerator HostReturnAfterRealMatchEnd_SendsPostMatchClosure()
        {
            yield return EndHostMatch();
            var closed = false;
            transport.MessageToVirtual += (_, kind, reader) =>
            {
                if (kind == NetworkMessages.GetId<HostedRoomClosedMessage>()) closed = reader.Read<HostedRoomClosedMessage>().MatchEnded;
            };
            // Same public navigation boundary as the result panel's Return to Menu button.
            manager.LeaveMatch();
            yield return Until(() => closed);
            yield return Until(() => !MatchSessionNavigation.IsReturning);
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            Assert.That(Object.FindAnyObjectByType<LobbyRoomView>().ErrorVisible, Is.False);
            manager = (ArenaNetworkManager)NetworkManager.singleton;
        }

        private IEnumerator EndHostMatch()
        {
            yield return Host(); Connect(2); yield return Until(() => server.Room.Count == 2);
            var lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(countdownDurationSeconds: .05, matchDurationSeconds: .5,
                postMatchDurationSeconds: 30, stageCount: 1),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart();
            yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.Ended);
        }

        [UnityTest] public IEnumerator CallerOwnedStopHost_Waiting_DoesNotNavigate()
        { yield return Host(); yield return StopWithoutNavigation(true); }
        [UnityTest] public IEnumerator CallerOwnedStopHost_Ended_DoesNotNavigate()
        { yield return EndHostMatch(); yield return StopWithoutNavigation(true); }
        [UnityTest] public IEnumerator CallerOwnedStopClient_Waiting_DoesNotNavigate()
            => GuestDisconnect(MatchLifecyclePhase.WaitingForPlayers, false, true);
        [UnityTest] public IEnumerator CallerOwnedStopClient_Ended_DoesNotNavigate()
            => GuestDisconnect(MatchLifecyclePhase.Ended, false, true);

        private IEnumerator StopWithoutNavigation(bool host)
        {
            var originalScene = SceneManager.GetActiveScene();
            var reloads = 0;
            UnityEngine.Events.UnityAction<Scene, LoadSceneMode> loaded = (scene, _) => { if (scene.name == "MainMenu") reloads++; };
            SceneManager.sceneLoaded += loaded;
            try
            {
                manager.offlineScene = "";
                if (host) manager.StopHost(); else manager.StopClient();
                transport.Pump();
                for (var frame = 0; frame < 45; frame++)
                {
                    Assert.That(MatchSessionNavigation.IsReturning, Is.False, "Caller owns teardown, not navigation.");
                    Assert.That(Object.FindObjectsByType<MatchSessionNavigation>(FindObjectsInactive.Include), Is.Empty);
                    yield return null;
                }
                Assert.That(reloads, Is.Zero);
                Assert.That(SceneManager.GetActiveScene().handle, Is.EqualTo(originalScene.handle));
                Assert.That(manager != null, Is.True);
                Assert.That(NetworkClient.active || manager.IsReconnecting || manager.ReconnectFailed || manager.HasReconnectCredentials, Is.False);
                Assert.That(manager.CurrentRoom.Phase, Is.EqualTo(LobbyPhase.Offline));
                Assert.That(MatchSessionNavigation.TakeNotice(), Is.Null.Or.Empty);
            }
            finally { SceneManager.sceneLoaded -= loaded; }
        }

        [UnityTest] public IEnumerator GuestExplicitPostMatchNotice_ReturnsToHubWithoutModal()
            => GuestDisconnect(MatchLifecyclePhase.WaitingForPlayers, true);
        [UnityTest] public IEnumerator GuestEndedSocketLoss_AfterReplicaDestruction_ReturnsToHubWithoutModal()
            => GuestDisconnect(MatchLifecyclePhase.Ended, false);
        [UnityTest] public IEnumerator GuestLobbySocketLoss_ShowsNotice()
            => GuestDisconnect(MatchLifecyclePhase.WaitingForPlayers, false);
        [UnityTest] public IEnumerator GuestCountdownSocketLoss_ShowsNotice()
            => GuestDisconnect(MatchLifecyclePhase.Countdown, false);
        [UnityTest] public IEnumerator GuestInProgressSocketLoss_ShowsNotice()
            => GuestDisconnect(MatchLifecyclePhase.InProgress, false);

        private IEnumerator GuestDisconnect(MatchLifecyclePhase phase, bool explicitClosure, bool callerOwned = false)
        {
            manager.onlineScene = ""; manager.autoCreatePlayer = false;
            Object.DontDestroyOnLoad(manager.gameObject);
            manager.StartServer(); manager.StartClient();
            yield return Until(() => manager.CurrentRoom.Members?.Length == 1);
            Assert.That(NetworkClient.activeHost, Is.False);
            if (phase != MatchLifecyclePhase.WaitingForPlayers)
            {
                // Publish through real Mirror SyncVars, then remove the replica before disconnect.
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab");
                if (!NetworkClient.prefabs.ContainsKey(prefab.GetComponent<NetworkIdentity>().assetId)) NetworkClient.RegisterPrefab(prefab);
                NetworkClient.Ready();
                yield return Until(() => NetworkServer.connections[1].isReady);
                var state = Object.Instantiate(prefab); NetworkServer.Spawn(state);
                var session = new MatchSessionRuntime("disconnect-policy", new GameplayConfiguration(
                    countdownDurationSeconds: 1, matchDurationSeconds: 1, stageCount: 1));
                session.AddParticipant("one", 1, 0, 0); session.AddParticipant("two", 2, 1, 0);
                session.LockRoster(0); session.BindSpawn(1, 0); session.BindSpawn(2, 0); session.Tick(0);
                if (phase != MatchLifecyclePhase.Countdown) session.Tick(1);
                if (phase == MatchLifecyclePhase.Ended) session.Tick(2);
                Assert.That(session.Phase, Is.EqualTo(phase));
                state.GetComponent<NetworkMatchController>().Publish(session, 2);
                yield return Until(() => NetworkClient.spawned.Values.Any(i => i.GetComponent<NetworkMatchController>()?.Phase == phase));
                NetworkServer.Destroy(state);
                yield return Until(() => !NetworkClient.spawned.Values.Any(i => i.GetComponent<NetworkMatchController>() != null));
            }
            if (callerOwned)
            {
                yield return StopWithoutNavigation(false);
                NetworkServer.Shutdown();
                yield break;
            }
            if (explicitClosure)
            {
                NetworkServer.connections[1].Send(new HostedRoomClosedMessage { MatchEnded = true });
                yield return Until(() => MatchSessionNavigation.IsReturning);
            }
            // Stop only the fixture server: the native client must observe the transport callback itself.
            transport.ClientDisconnect(); transport.Pump(); NetworkServer.Shutdown();
            yield return Until(() => !MatchSessionNavigation.IsReturning && SceneManager.GetActiveScene().name == "MainMenu"
                && Object.FindAnyObjectByType<LobbyRoomView>() != null);
            yield return null;
            var returned = Object.FindAnyObjectByType<LobbyRoomView>();
            var expectedNotice = !explicitClosure && phase != MatchLifecyclePhase.Ended;
            Assert.That(returned.ErrorVisible, Is.EqualTo(expectedNotice));
            Assert.That(returned.GetComponent<MultiplayerHubView>().Visible, Is.True);
            Assert.That(Object.FindObjectsByType<ReconnectOverlay>().Any(o => o.IsVisible), Is.False);
            if (expectedNotice)
            {
                Assert.That(returned.ErrorMessage, Does.Contain("Connection lost"));
                var card = returned.GetComponentsInChildren<UnityEngine.UI.Image>(true).Single(i => i.name == "ErrorCard");
                Assert.That(card.color, Is.EqualTo(PartyUiTheme.WarmCream));
                Assert.That(card.GetComponent<UnityEngine.UI.Outline>().effectColor, Is.EqualTo(PartyUiTheme.SoftCoral));
                Assert.That(returned.DismissErrorButton.colors.normalColor, Is.EqualTo(PartyUiTheme.GoldenAmber));
            }
            manager = (ArenaNetworkManager)NetworkManager.singleton;
        }
    }
}
#endif
