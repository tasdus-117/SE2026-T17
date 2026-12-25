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
using SmallArena.Server.Sessions;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using ToolkitButton = UnityEngine.UIElements.Button;
using UiButton = UnityEngine.UI.Button;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M7_2_GuestOfflineLanTests : LobbyTestFixture
    {
        [UnityTearDown]
        public IEnumerator ClearGuestRuntime()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AuthMenu_PlayAsGuest_WorksWithNullAuth_DisplaysGuestIdentity_AndSignInReturnsToAuthWithoutHttp()
        {
            var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
            Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", "");
            try
            {
                if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
                yield return null;

                yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
                yield return null;

                var runtime = ClientAccountRuntime.EnsureForMenu();
                Assert.That(runtime.Auth, Is.Null, "Test exercises VPS unconfigured / Auth == null.");

                if (ClientAccountRuntime.CanCreateAccountView)
                {
                    var accountView = Object.FindAnyObjectByType<ClientAccountView>();
                    Assert.That(accountView, Is.Not.Null);
                    var root = accountView.GetComponent<UIDocument>().rootVisualElement;
                    var guestBtn = root.Q<ToolkitButton>("AuthGuest");
                    Assert.That(guestBtn, Is.Not.Null);
                    Assert.That(guestBtn.enabledSelf, Is.True, "Play as Guest must stay enabled even when Auth == null.");
                    Assert.That(root.Q<Label>("AuthGuestHint")?.text, Does.Contain("Offline & LAN"));
                    using (var click = NavigationSubmitEvent.GetPooled()) { click.target = guestBtn; guestBtn.SendEvent(click); }
                }
                else
                {
                    Assert.That(runtime.EnterGuestMode(), Is.True);
                }

                yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && Object.FindAnyObjectByType<MainMenuController>() != null);
                yield return null;

                Assert.That(runtime.IsGuest, Is.True);
                Assert.That(runtime.OnlineAuthorized, Is.False);
                Assert.That(runtime.HasLocalOrLanSession, Is.True);
                Assert.That(runtime.Store.Current, Is.Null);
                Assert.That(runtime.ActiveDisplayName, Does.Match("^Guest-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$"));
                Assert.That(AuthMenuController.RedirectUnsignedMainMenu(false), Is.False, "Guest must remain in MainMenu.");

                var mainMenu = Object.FindAnyObjectByType<MainMenuController>();
                var headerIdentity = mainMenu.GetComponentsInChildren<TMP_Text>(true).Single(t => t.name == "HeaderIdentity");
                Assert.That(headerIdentity.text, Is.EqualTo(runtime.ActiveDisplayName));

                var logoutButton = mainMenu.GetComponentsInChildren<UiButton>(true).Single(b => b.name == "LogoutButton");
                Assert.That(logoutButton.GetComponentInChildren<TMP_Text>(true).text, Is.EqualTo("SIGN IN"));

                if (ClientAccountRuntime.CanCreateAccountView)
                {
                    yield return Until(() => Object.FindAnyObjectByType<MainMenuProfileView>()?.GetComponent<UIDocument>() != null);
                    var profileRoot = Object.FindAnyObjectByType<MainMenuProfileView>().GetComponent<UIDocument>().rootVisualElement;
                    var nameLabel = profileRoot.Q<Label>("AccountDisplayName");
                    var editBtn = profileRoot.Q<ToolkitButton>("EditDisplayName");
                    Assert.That(nameLabel.text, Is.EqualTo(runtime.ActiveDisplayName));
                    Assert.That(editBtn.style.display.value, Is.EqualTo(DisplayStyle.None));
                    Assert.That(editBtn.enabledSelf, Is.False);
                }

                // Clicking SIGN IN opens confirmation and returns cleanly to AuthMenu without HTTP calls.
                logoutButton.onClick.Invoke();
                Assert.That(ConfirmDialogView.Active, Is.Not.Null);
                Assert.That(ConfirmDialogView.Active.ConfirmButton.GetComponentInChildren<TMP_Text>(true).text, Is.EqualTo("SIGN IN"));
                ConfirmDialogView.Active.ConfirmButton.onClick.Invoke();

                yield return Until(() => SceneManager.GetActiveScene().name == "AuthMenu");
                Assert.That(runtime.IsGuest, Is.False);
                Assert.That(runtime.HasLocalOrLanSession, Is.False);
                Assert.That(runtime.Store.Guest, Is.Null);
            }
            finally
            {
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl);
                manager = null;
            }
        }

        [UnityTest]
        public IEnumerator Guest_CanEnterSingleplayerTutorialAndLocalSettings_WithoutCloudSyncOrAccountCacheLeak()
        {
            var settingsDir = Path.Combine(Application.temporaryCachePath, "M72GuestSettings_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var previousSettingsDir = Environment.GetEnvironmentVariable("SMALLARENA_SETTINGS_DIR");
            Environment.SetEnvironmentVariable("SMALLARENA_SETTINGS_DIR", settingsDir);
            ClientSettingsService.Shared.Dispose();
            try
            {
                var runtime = ClientAccountRuntime.Ensure(manager);
                Assert.That(runtime.EnterGuestMode(), Is.True);
                Assert.That(runtime.IsGuest, Is.True);
                Assert.That(ClientAccountRuntime.RequirePlayer(), Is.True);

                // Local Settings: device + in-memory session adjustments work, zero account cache files created.
                var settings = ClientSettingsService.Shared;
                Assert.That(settings.SyncStatus, Is.EqualTo("Sign in to sync"));
                settings.SetFloat(ClientSetting.FieldOfView, 78f);
                settings.SetDisplay(false, new Vector2Int(1600, 900));
                settings.Flush();
                Assert.That(settings.FieldOfView, Is.EqualTo(78f));
                Assert.That(settings.Resolution, Is.EqualTo(new Vector2Int(1600, 900)));
                Assert.That(Directory.Exists(Path.Combine(settingsDir, "users")), Is.False, "Guest must never create account settings cache files.");
                Assert.That(settings.SyncStatus, Is.EqualTo("Sign in to sync"));

                // Tutorial launches cleanly for Guest.
                Object.FindAnyObjectByType<MainMenuController>().OnTutorialClicked();
                yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && Object.FindAnyObjectByType<TutorialView>() != null);
                var hud = Object.FindAnyObjectByType<NetworkHealthHUD>();
                Assert.That(hud.PlayerName, Is.EqualTo(runtime.ActiveDisplayName));

                // Return to MainMenu and launch Singleplayer.
                Object.FindAnyObjectByType<InGameMenuController>().LeaveMatch();
                yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && Object.FindAnyObjectByType<MainMenuController>() != null);
                Object.FindAnyObjectByType<MainMenuController>().OnSinglePlayerClicked();
                yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && Object.FindAnyObjectByType<TutorialView>() == null);
                Assert.That(Object.FindAnyObjectByType<NetworkHealthHUD>().PlayerName, Is.EqualTo(runtime.ActiveDisplayName));

                // Exiting Guest resets in-memory non-device values cleanly.
                Object.FindAnyObjectByType<InGameMenuController>().LeaveMatch();
                yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu");
                runtime.ExitGuestToAuth();
                yield return Until(() => SceneManager.GetActiveScene().name == "AuthMenu");
                Assert.That(settings.FieldOfView, Is.EqualTo(ClientSettingsService.DefaultFov));
            }
            finally
            {
                ClientSettingsService.Shared.Dispose();
                Environment.SetEnvironmentVariable("SMALLARENA_SETTINGS_DIR", previousSettingsDir);
                if (Directory.Exists(settingsDir)) Directory.Delete(settingsDir, true);
                manager = null;
            }
        }

        [UnityTest]
        public IEnumerator Guest_OpensMultiplayerHubInLan_BlockedFromOnlineAndDedicated_SignInReturnsToAuth()
        {
            var onlinePosts = 0;
            manager.ConfigureOnlineDirectory("http://127.0.0.1:8080", (method, path, body, reply) =>
            {
                if (method == "POST") onlinePosts++;
                reply(200, "{\"rooms\":[]}");
                return () => { };
            });
            manager.FixtureAdmission = null;
            yield return null;

            var runtime = ClientAccountRuntime.Ensure(manager);
            Assert.That(runtime.EnterGuestMode(), Is.True);

            OpenPanel();
            var hub = Object.FindAnyObjectByType<MultiplayerHubController>();
            var hubView = hub.GetComponent<MultiplayerHubView>();

            // Guest opens directly into LAN with working Host + Direct Connect.
            Assert.That(hub.OnlineSelected, Is.False);
            Assert.That(manager.DirectoryMode, Is.EqualTo(RoomSessionMode.Lan));
            Assert.That(hubView.HostButton.interactable, Is.True);
            Assert.That(hubView.DirectConnect.Open.interactable, Is.True);

            // Clicking Online blocks Guest and shows working Sign In + Switch to LAN.
            hub.SelectOnline();
            Assert.That(hub.OnlineSelected, Is.True);
            Assert.That(hubView.HostButton.interactable, Is.False);
            Assert.That(hubView.JoinCodeButton.interactable, Is.False);
            Assert.That(hubView.StatusText, Does.Contain("Sign in"));
            Assert.That(hubView.SignInButton.gameObject.activeInHierarchy, Is.True);
            Assert.That(hubView.SwitchToLanButton.gameObject.activeInHierarchy, Is.True);

            // Direct manager bypass in Online mode still fails closed for Guest.
            manager.StartHostedRoom("Guest Online Attempt", true);
            Assert.That(onlinePosts, Is.Zero);
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            Assert.That(manager.ConnectionStatus, Does.Contain("Sign in"));

            // Switch back to LAN restores LAN controls.
            hubView.SwitchToLanButton.onClick.Invoke();
            Assert.That(hub.OnlineSelected, Is.False);
            Assert.That(hubView.HostButton.interactable, Is.True);

            // Sign In from Online gate returns cleanly to AuthMenu and clears Guest state.
            hub.SelectOnline();
            hubView.SignInButton.onClick.Invoke();
            yield return Until(() => SceneManager.GetActiveScene().name == "AuthMenu");
            Assert.That(runtime.IsGuest, Is.False);
            Assert.That(onlinePosts, Is.Zero);
            manager = null;
        }

        [UnityTest]
        public IEnumerator Guest_OfflineLanListenServer_HostJoinReadyStartMatchReconnectAndTeardown_WithoutVps()
        {
            var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
            Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", "");
            try
            {
                manager.FixtureAdmission = null;
                var runtime = ClientAccountRuntime.Ensure(manager);
                Assert.That(runtime.Auth, Is.Null, "No VPS configured.");
                Assert.That(runtime.EnterGuestMode(), Is.True);
                var hostGuestName = runtime.ActiveDisplayName;
                var hostGuestId = runtime.Store.Guest.GuestId;

                var proofCalls = 0;
                manager.IssueLanProof = (_, __) => { proofCalls++; return System.Threading.Tasks.Task.FromResult<string>(null); };
                manager.ConsumeLanProof = (_, __) => { proofCalls++; return System.Threading.Tasks.Task.FromResult<VerifiedPlayerIdentity?>(null); };

                // Host LAN room via Hub as Guest with zero VPS/HTTP calls.
                OpenPanel();
                var hubView = Object.FindAnyObjectByType<MultiplayerHubView>();
                hubView.HostButton.onClick.Invoke();
                Assert.That(hubView.HostRoom.IsOpen, Is.True);
                hubView.HostRoom.Create.onClick.Invoke();

                yield return Until(() => server.Room.Count == 1 && manager.CurrentRoom.Members?.Length == 1);
                Assert.That(proofCalls, Is.Zero, "Guest LAN host must not call backend LAN proof endpoints.");
                var hostMember = server.Room.Members.Single();
                Assert.That(hostMember.IsHost, Is.True);
                Assert.That(hostMember.DisplayName, Is.EqualTo(hostGuestName));
                Assert.That(hostMember.UserId, Is.EqualTo(hostGuestId));

                // Remote offline Guest peer joins using empty ticket after receiving LanChallenge.
                var sawEmptyHostChallenge = false;
                SessionCredentialAssignedMessage peerCredential = default;
                transport.MessageToVirtual += (connId, msgId, reader) =>
                {
                    if (connId == 2 && msgId == NetworkMessages.GetId<LanChallenge>())
                    {
                        var challenge = reader.Read<LanChallenge>();
                        sawEmptyHostChallenge = Guid.TryParseExact(challenge.Nonce, "N", out _) && string.IsNullOrEmpty(challenge.HostUserId);
                    }
                    else if (connId == 2 && msgId == NetworkMessages.GetId<SessionCredentialMessage>())
                    {
                        peerCredential = reader.Read<SessionCredentialMessage>().Value;
                    }
                };
                transport.ConnectResumeVirtual(2);
                transport.Pump();
                yield return Until(() => sawEmptyHostChallenge);
                transport.SendFromVirtual(2, new LobbyAdmissionRequest
                {
                    Version = LobbyAdmissionRequest.CurrentVersion,
                    RoomCode = manager.CurrentRoomCode,
                    RoomInstanceId = manager.RoomInstanceId,
                    AdmissionTicket = ""
                });

                yield return Until(() => server.Room.Count == 2 && !string.IsNullOrEmpty(peerCredential.ReconnectToken));
                Assert.That(proofCalls, Is.Zero);
                var peerMember = server.Room.Members.Single(m => m.ConnectionId == 2);
                Assert.That(peerMember.DisplayName, Does.Match("^Guest-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$"));
                Assert.That(peerMember.DisplayName, Is.Not.EqualTo(hostMember.DisplayName));
                Assert.That(peerMember.UserId, Is.Not.EqualTo(hostMember.UserId));
                Assert.That(peerCredential.UserId, Is.EqualTo(peerMember.UserId));

                // Forged non-empty ticket on LAN Listen Server is still rejected.
                transport.ConnectResumeVirtual(3);
                transport.Pump();
                transport.SendFromVirtual(3, new LobbyAdmissionRequest
                {
                    Version = LobbyAdmissionRequest.CurrentVersion,
                    RoomCode = manager.CurrentRoomCode,
                    RoomInstanceId = manager.RoomInstanceId,
                    AdmissionTicket = new string('x', 43)
                });
                yield return Until(() => transport.RejectionTo(3) != null);
                Assert.That(server.Room.Count, Is.EqualTo(2));

                // Ready / Start -> Match enters InProgress -> Peer disconnects & retains reconnect slot.
                var lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
                lifecycle.Configure(new GameplayConfiguration(countdownDurationSeconds: 0.05, matchDurationSeconds: 30,
                    postMatchDurationSeconds: 30, stageCount: 1),
                    AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));

                ReadyRemote(2, true);
                view.ReadyButton.onClick.Invoke();
                yield return Until(() => server.Room.CanStart);
                manager.RequestRoomStart();

                yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && NetworkClient.localPlayer != null);
                transport.SendFromVirtual(2, new ReadyMessage());
                transport.SendFromVirtual(2, new AddPlayerMessage());
                yield return Until(() => lifecycle.Session?.Phase == MatchLifecyclePhase.InProgress);

                // Peer drops unexpectedly -> retained in grace window bound to server-assigned Guest UserId.
                transport.DisconnectVirtual(2);
                transport.Pump();
                var reconnect = manager.GetComponent<ServerReconnectController>();
                yield return Until(() => reconnect.Tracker.Find(peerCredential.PlayerSessionId)?.State == SessionConnectionState.DisconnectedGrace);

                // Peer reconnects with assigned credential + server-assigned Guest UserId -> receives baseline snapshot.
                var receivedBaseline = false;
                transport.MessageToVirtual += (connId, msgId, reader) =>
                {
                    if (connId == 4 && msgId == NetworkMessages.GetId<ReconnectBaselineMessage>()) receivedBaseline = true;
                };
                transport.ConnectResumeVirtual(4);
                transport.Pump();
                transport.SendFromVirtual(4, new ReconnectAttemptMessage
                {
                    Value = new ReconnectAttemptRequest
                    {
                        Version = ReconnectProtocol.Version,
                        RoomCode = peerCredential.RoomCode,
                        RoomInstanceId = peerCredential.RoomInstanceId,
                        PlayerSessionId = peerCredential.PlayerSessionId,
                        ReconnectToken = peerCredential.ReconnectToken,
                        UserId = peerCredential.UserId,
                        RequestId = Guid.NewGuid().ToString("N")
                    }
                });
                transport.SendFromVirtual(4, new ReadyMessage());
                yield return Until(() => receivedBaseline);

                // Clean teardown.
                manager.offlineScene = "";
                manager.StopHost();
                yield return null;
                Assert.That(NetworkServer.active || NetworkClient.active, Is.False);
            }
            finally
            {
                Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl);
            }
        }
    }
}
#endif
