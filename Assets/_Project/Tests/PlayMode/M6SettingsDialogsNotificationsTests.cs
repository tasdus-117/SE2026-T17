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
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.UIElements;
using Button = UnityEngine.UI.Button;
using Image = UnityEngine.UI.Image;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6SettingsDialogsNotificationsTests : UiInputTestFixture
    {
        private Keyboard virtualKeyboard;
        private float savedFov;
        private float savedSensitivity;
        private bool savedFovCaptured;
        private InputSettings.UpdateMode savedInputUpdateMode;

        public override void Setup()
        {
            base.Setup();
            savedInputUpdateMode = InputSystem.settings.updateMode;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            virtualKeyboard = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
            savedFov = ClientSettingsService.Shared.FieldOfView;
            savedSensitivity = ClientSettingsService.Shared.LookSensitivity;
            savedFovCaptured = true;
            ConfirmDialogView.DismissActive();
            NotificationBannerView.ClearAll();
            MatchSessionNavigation.ClearNotice();
        }

        [UnityTearDown]
        public IEnumerator CleanupScene()
        {
            ConfirmDialogView.DismissActive();
            NotificationBannerView.ClearAll();
            MatchSessionNavigation.ClearNotice();
            ClientSettingsService.Shared.Activate(null);
            if (savedFovCaptured)
            {
                ClientSettingsService.Shared.SetFloat(ClientSetting.FieldOfView, savedFov);
                ClientSettingsService.Shared.SetFloat(ClientSetting.LookSensitivity, savedSensitivity);
                ClientSettingsService.Shared.Flush();
                savedFovCaptured = false;
            }
            InputSystem.settings.updateMode = savedInputUpdateMode;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (NetworkManager.singleton != null) Object.Destroy(NetworkManager.singleton.gameObject);
            if (NotificationBannerView.Instance != null) Object.Destroy(NotificationBannerView.Instance.gameObject);
            yield return null;
            NetworkManager.ResetStatics();
            Transport.active = null;
            var active = SceneManager.GetActiveScene();
            if (active.name == "MainMenu" || active.name == "Arena_MVP")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("M6Ui06Cleanup"));
                yield return SceneManager.UnloadSceneAsync(active);
            }
        }

        private static IEnumerator Until(Func<bool> predicate, float timeoutSeconds = 8f)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, "Timed out waiting for condition.");
        }

        private IEnumerator PressEscapeAndRelease(MonoBehaviour receiver)
        {
            Press(virtualKeyboard.escapeKey);
            if (receiver != null && receiver.isActiveAndEnabled) receiver.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
            yield return null;
            Release(virtualKeyboard.escapeKey);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SettingsOverlay_MainMenuAndMatchMenu_ApplyPartyThemePersistAndRestoreFocus()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            Assert.That(menu, Is.Not.Null);
            var settingsBtn = menu.GetComponentsInChildren<Button>(true).First(b => b.name == "SettingsButton");
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(settingsBtn.gameObject);

            menu.OnSettingsClicked();
            yield return null;
            var overlay = menu.GetComponent<SettingsOverlayView>();
            Assert.That(overlay, Is.Not.Null);

            if (ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(overlay.IsVisible, Is.True);
                Assert.That(overlay.Root.ClassListContains("party-settings"), Is.True);

                foreach (var size in new[] { new Vector2(1280, 720), new Vector2(1366, 768), new Vector2(1600, 900), new Vector2(1440, 1080), new Vector2(1920, 1080), new Vector2(2560, 1440), new Vector2(3440, 1440) })
                {
                    overlay.Root.style.width = size.x;
                    overlay.Root.style.height = size.y;
                    foreach (var tab in new[] { "Gameplay", "Controls", "Keybind", "Video", "Audio" })
                    {
                        overlay.SelectTab(tab);
                        yield return null;
                        yield return null;
                        var sheet = overlay.Root.Q("SettingsSheet").worldBound;
                        Assert.That(sheet.width, Is.LessThanOrEqualTo(1021f));
                        Assert.That(sheet.height, Is.LessThanOrEqualTo(641f));
                        Assert.That(sheet.xMin, Is.GreaterThanOrEqualTo(-1f));
                        Assert.That(sheet.xMax, Is.LessThanOrEqualTo(size.x + 1f));
                        Assert.That(sheet.yMin, Is.GreaterThanOrEqualTo(-1f));
                        Assert.That(sheet.yMax, Is.LessThanOrEqualTo(size.y + 1f));
                    }
                }

                overlay.SelectTab("Gameplay");
                overlay.Root.Q<UnityEngine.UIElements.Slider>("Fov").value = 78f;
                Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(78f).Within(0.01f));

                yield return PressEscapeAndRelease(overlay);
                Assert.That(overlay.IsVisible, Is.False);
                if (EventSystem.current != null)
                    Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(settingsBtn.gameObject));
            }
            else
            {
                Assert.That(overlay.IsVisible, Is.False);
            }

            // Verify Match Menu settings open/close & repeated activation in Arena_MVP
            yield return SceneManager.LoadSceneAsync("Arena_MVP");
            yield return null;
            var matchMenu = Object.FindAnyObjectByType<InGameMenuController>();
            var matchView = matchMenu.GetComponent<InGameMenuView>();
            matchMenu.OpenMenu();
            yield return null;
            for (var i = 0; i < 3; i++)
            {
                matchMenu.OpenSettings();
                yield return null;
                if (ClientAccountRuntime.CanCreateAccountView)
                {
                    Assert.That(matchMenu.IsSettingsOpen, Is.True);
                    matchMenu.GetComponent<SettingsOverlayView>().Close();
                    yield return null;
                }
                Assert.That(matchMenu.IsSettingsOpen, Is.False);
                Assert.That(matchView.PauseVisible, Is.True);
            }
        }

        [Serializable] private sealed class PersistedProfile { public PersistedNumbers current = null; }
        [Serializable] private sealed class PersistedNumbers { public float fov = 0, sensitivity = 0; }

        [UnityTest]
        public IEnumerator SettingsNumericInput_UpdatesSliderClampsValidatesAndPersists()
        {
            if (!ClientAccountRuntime.CanCreateAccountView) yield break;
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var store = new SmallArena.Domain.ClientAuthSessionStore();
            var now = DateTimeOffset.UtcNow;
            var id = Guid.NewGuid().ToString("N").PadRight(43,'n');
            store.SetAuthenticatedSession(new SmallArena.Domain.AuthenticatedUserSession(id,"tester","Tester",
                new string('a',43),new string('r',43),now.AddMinutes(15),now.AddHours(1),now.AddHours(8)));
            ClientSettingsService.Shared.Activate(new SmallArena.Domain.AuthSessionCoordinator(store,
                new M6AccountSettingsTests.DirectoryStub { Offline = true }));
            var path = Path.Combine(Application.temporaryCachePath, "Settings", "users",
                BitConverter.ToString(System.Text.Encoding.UTF8.GetBytes(id)).Replace("-", "") + ".json");
            PersistedNumbers Stored()
            {
                ClientSettingsService.Shared.Flush();
                return JsonUtility.FromJson<PersistedProfile>(File.ReadAllText(path)).current;
            }
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            menu.OnSettingsClicked();
            yield return null;
            var overlay = menu.GetComponent<SettingsOverlayView>();
            overlay.SelectTab("Gameplay");
            var slider = overlay.Root.Q<UnityEngine.UIElements.Slider>("Fov");
            var input = overlay.Root.Q<TextField>("Fov_Value");
            Assert.That(input, Is.Not.Null, "The setting value must remain keyboard-editable.");
            Assert.That(input.isReadOnly, Is.False);
            yield return null;
            var valueText = input.Q<TextElement>();
            Assert.That(valueText.text, Is.EqualTo(slider.value.ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(valueText.visible, Is.True);
            Assert.That(valueText.worldBound.height, Is.GreaterThanOrEqualTo(valueText.resolvedStyle.fontSize));
            Assert.That(valueText.contentRect.height, Is.GreaterThanOrEqualTo(valueText.resolvedStyle.fontSize), "Numeric glyphs need an unclipped content box.");

            input.Focus();
            input.value = "75";
            input.Blur();
            yield return null;
            Assert.That(slider.value, Is.EqualTo(75).Within(0.01f));
            Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(75).Within(0.01f));
            Assert.That(Stored().fov, Is.EqualTo(75).Within(0.01f));

            var settingsChanges = 0;
            Action observeChange = () => settingsChanges++;
            ClientSettingsService.Shared.Changed += observeChange;
            try
            {
                foreach (var rejected in new[] { "NaN", "Infinity", "-Infinity", "1e9999", "-1e9999", "", "invalid" })
                {
                    input.Focus();
                    input.value = rejected;
                    Assert.That(slider.value, Is.EqualTo(75), rejected);
                    Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(75), rejected);
                    Assert.That(Stored().fov, Is.EqualTo(75), rejected);
                    Assert.That(settingsChanges, Is.Zero, rejected);
                    input.Blur();
                    yield return null;
                    yield return null;
                    Assert.That(input.value, Is.EqualTo("75"), "Invalid input must restore the previous valid display: " + rejected);
                    Assert.That(slider.value, Is.EqualTo(75), rejected);
                    Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(75), rejected);
                    Assert.That(Stored().fov, Is.EqualTo(75), rejected);
                    Assert.That(settingsChanges, Is.Zero, rejected);
                }
            }
            finally { ClientSettingsService.Shared.Changed -= observeChange; }

            input.Focus();
            input.value = "999";
            input.Blur();
            yield return null;
            Assert.That(slider.value, Is.EqualTo(100).Within(0.01f));
            Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(100).Within(0.01f));

            input.Focus();
            input.value = "-999";
            input.Blur();
            yield return null;
            Assert.That(slider.value, Is.EqualTo(60));
            Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(60));
            Assert.That(Stored().fov, Is.EqualTo(60));

            slider.value = 100;
            input.Focus();
            input.value = "";
            input.Blur();
            yield return null;
            Assert.That(slider.value, Is.EqualTo(100).Within(0.01f), "Empty input must not overwrite the last valid value.");
            Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(100).Within(0.01f));
            input.Focus();
            input.value = "invalid";
            input.Blur();
            yield return null;
            Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(100).Within(0.01f));

            slider.value = 60;
            Assert.That(input.value, Is.EqualTo("60"));
            Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(60).Within(0.01f));

            overlay.SelectTab("Controls");
            var sensitivity = overlay.Root.Q<UnityEngine.UIElements.Slider>("Sensitivity");
            var sensitivityInput = overlay.Root.Q<TextField>("Sensitivity_Value");
            sensitivityInput.Focus();
            sensitivityInput.value = "1.7";
            sensitivityInput.Blur();
            yield return null;
            Assert.That(sensitivity.value, Is.EqualTo(1.7f).Within(0.001f));
            Assert.That(sensitivityInput.value, Is.EqualTo("1.7"));
            Assert.That(ClientSettingsService.Shared.LookSensitivity, Is.EqualTo(1.7f).Within(0.001f));
            Assert.That(Stored().sensitivity, Is.EqualTo(1.7f).Within(0.001f));
            sensitivityInput.Focus();
            sensitivityInput.value = "0.2";
            sensitivityInput.Blur();
            yield return null;
            Assert.That(sensitivity.value, Is.EqualTo(0.2f).Within(0.001f));
            Assert.That(ClientSettingsService.Shared.LookSensitivity, Is.EqualTo(0.2f).Within(0.001f));
            sensitivityInput.Focus();
            sensitivityInput.value = "3.0";
            sensitivityInput.Blur();
            yield return null;
            Assert.That(sensitivity.value, Is.EqualTo(3f).Within(0.001f));
            Assert.That(ClientSettingsService.Shared.LookSensitivity, Is.EqualTo(3f).Within(0.001f));
            if (!Application.isBatchMode)
                foreach (var size in new[] { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(1600, 900), new Vector2Int(1366, 768), new Vector2Int(2560, 1440), new Vector2Int(3440, 1440) })
                using (var resolution = new GameViewResolutionScope(size.x, size.y))
                {
                    yield return GameViewResolutionScope.Ready(size.x, size.y);
                    yield return new WaitForEndOfFrame();
                    var sync = overlay.Root.Q("SettingsSync").worldBound;
                    Assert.That(sync.width, Is.Positive);
                    Assert.That(sync.xMin, Is.GreaterThanOrEqualTo(overlay.Root.Q("SettingsReset").worldBound.xMax));
                    Assert.That(sync.xMax, Is.LessThanOrEqualTo(overlay.Root.Q("SettingsClose").worldBound.xMin));
                    Assert.That(sync.yMax, Is.LessThanOrEqualTo(overlay.Root.worldBound.yMax));
                    if (size.x != 1920 && size.x != 1280) continue;
                    foreach (var tab in new[] { "Gameplay", "Controls", "Audio" })
                    {
                        overlay.SelectTab(tab);
                        yield return new WaitForEndOfFrame();
                        if (tab == "Audio")
                        {
                            foreach (var volume in new[] { "Master", "Sfx", "Ui" })
                            {
                                var volumeInput = overlay.Root.Q<TextField>(volume + "_Value");
                                Assert.That(volumeInput.isReadOnly, Is.False);
                                Assert.That(volumeInput.Q<TextElement>().text, Is.Not.Empty);
                                Assert.That(volumeInput.Q<TextElement>().contentRect.height, Is.GreaterThanOrEqualTo(volumeInput.resolvedStyle.fontSize));
                            }
                            yield return new WaitForEndOfFrame();
                            resolution.Capture(Path.GetFullPath($"TestResults/UI09/screenshots/settings_{tab}_{size.x}x{size.y}.png"));
                            continue;
                        }
                        var name = tab == "Gameplay" ? "Fov" : "Sensitivity";
                        var text = tab == "Gameplay" ? "75" : "1.7";
                        var field = overlay.Root.Q<TextField>(name + "_Value");
                        field.Focus(); field.SelectAll();
                        foreach (var character in text)
                            using (var key = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, character = character }))
                                field.panel.focusController.focusedElement.SendEvent(key);
                        field.Blur();
                        yield return null;
                        Assert.That(field.value, Is.EqualTo(text), "Keyboard entry must reach the live TextField.");
                        Assert.That(overlay.Root.Q<UnityEngine.UIElements.Slider>(name).value,
                            Is.EqualTo(float.Parse(text, System.Globalization.CultureInfo.InvariantCulture)).Within(.001f));
                        Assert.That(name == "Fov" ? Stored().fov : Stored().sensitivity,
                            Is.EqualTo(float.Parse(text, System.Globalization.CultureInfo.InvariantCulture)).Within(.001f));
                        yield return new WaitForEndOfFrame();
                        resolution.Capture(Path.GetFullPath($"TestResults/UI09/screenshots/settings_{tab}_{size.x}x{size.y}.png"));
                    }
                }
            overlay.Close();
            store.Clear();
        }

        [UnityTest]
        public IEnumerator MatchResults_CloseSettingsAndOwnedConfirmation_WithoutLeavingMatch()
        {
            foreach (var competitive in new[] { true, false })
            {
                yield return SceneManager.LoadSceneAsync("Arena_MVP");
                yield return null;
                var menu = Object.FindAnyObjectByType<InGameMenuController>();
                var view = menu.GetComponent<InGameMenuView>();
                menu.OpenMenu();
                menu.OpenSettings();
                Assert.That(menu.IsSettingsOpen, Is.EqualTo(ClientAccountRuntime.CanCreateAccountView));
                var calls = 0;
                var dialog = ConfirmDialogView.Show(menu, "LEAVE MATCH", "Leave this match?", "LEAVE", "CANCEL", () => calls++);
                Assert.That(dialog, Is.Not.Null);
                if (competitive) menu.SetCompetitiveResultVisible(true);
                else menu.ShowMatchResult(true);
                Assert.That(menu.IsSettingsOpen, Is.False, "Settings must not obscure the authoritative result.");
                Assert.That(ConfirmDialogView.IsAnyOpen, Is.False, "A stale leave dialog must not cover match results.");
                Assert.That(calls, Is.Zero, "Result cleanup must not confirm a leave action.");
                Assert.That(view.PauseVisible, Is.False);
                Assert.That(competitive ? menu.CompetitiveResultVisible : view.ResultVisible, Is.True);
                Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Arena_MVP"));
            }
        }

        [UnityTest]
        public IEnumerator ConfirmDialog_BlocksBackgroundPreventsDuplicatesAndRestoresFocus()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var logoutBtn = menu.GetComponentsInChildren<Button>(true).First(b => b.name == "LogoutButton");
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(logoutBtn.gameObject);

            var confirmCount = 0;
            var cancelCount = 0;
            var first = ConfirmDialogView.Show("LOG OUT", "Sign out and return to the account screen?", "LOG OUT", "CANCEL",
                () => confirmCount++, () => cancelCount++);
            yield return null;
            Assert.That(first, Is.Not.Null);
            Assert.That(ConfirmDialogView.IsAnyOpen, Is.True);
            Assert.That(first.ConfirmButton.colors.normalColor, Is.EqualTo(PartyUiTheme.SoftCoral));
            Assert.That(first.CancelButton.colors.normalColor, Is.EqualTo(PartyUiTheme.WarmNeutral));
            Assert.That(logoutBtn.IsInteractable(), Is.False, "Underlying menu button must be blocked by ModalFocus.");

            // Duplicate dialog call must be rejected while active
            var duplicate = ConfirmDialogView.Show("DUPLICATE", "Should not open", "YES", "NO", () => confirmCount++);
            Assert.That(duplicate, Is.Null);

            // Escape cancels and restores focus to logoutBtn
            yield return PressEscapeAndRelease(first);
            Assert.That(ConfirmDialogView.IsAnyOpen, Is.False);
            Assert.That(cancelCount, Is.EqualTo(1));
            Assert.That(confirmCount, Is.EqualTo(0));
            Assert.That(logoutBtn.IsInteractable(), Is.True);
            if (EventSystem.current != null)
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(logoutBtn.gameObject));

            // Rapid double-confirm invokes callback exactly once
            var second = ConfirmDialogView.Show("LEAVE ROOM", "Leaving closes the room.", "LEAVE ROOM", "CANCEL", () => confirmCount++);
            yield return null;
            second.Confirm();
            second.Confirm();
            yield return null;
            Assert.That(confirmCount, Is.EqualTo(1));
            Assert.That(ConfirmDialogView.IsAnyOpen, Is.False);
        }

        [UnityTest]
        public IEnumerator ConfirmationOwnership_UnrelatedControllerDisableCannotDismissMenuConfirmation()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var dialog = ConfirmDialogView.Show(menu, "LOG OUT", "Confirm sign out?", "LOG OUT", "CANCEL", () => { });
            Assert.That(dialog, Is.Not.Null);

            var unrelated = Object.FindAnyObjectByType<LobbyRoomController>();
            Assert.That(unrelated, Is.Not.Null);
            unrelated.enabled = false;
            Assert.That(ConfirmDialogView.Active, Is.EqualTo(dialog));
            Assert.That(dialog.IsOpen, Is.True);

            menu.enabled = false;
            Assert.That(ConfirmDialogView.IsAnyOpen, Is.False, "Only the dialog owner should dismiss during teardown.");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Notifications_DeduplicateSanitizeSecretsAndNeverBlockInput()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;

            var sanitized = NotificationBannerView.SanitizeMessage("Auth failed: Bearer secret-token-123\n  at Foo.Bar()");
            Assert.That(sanitized, Does.Not.Contain("secret-token-123"));
            Assert.That(sanitized, Does.Not.Contain("Foo.Bar"));
            Assert.That(sanitized, Does.Contain("[redacted]"));

            var synthetic = "Response {\"access_token\":\"ACCESS CANARY\", \"refresh_token\":\"REFRESH CANARY\", \"password\":\"PASSWORD CANARY\", \"secret\": \"SECRET CANARY\"}\nAuthorization: Bearer HEADER CANARY\nSystem.Exception: failed\r\n   at Namespace.Type.Method() in C:\\repo\\file.cs:line 42\r\n   at Namespace.Other()";
            var cleaned = NotificationBannerView.SanitizeMessage(synthetic);
            foreach (var canary in new[] { "ACCESS CANARY", "REFRESH CANARY", "PASSWORD CANARY", "SECRET CANARY", "HEADER CANARY", "Namespace.Type", "file.cs" })
                Assert.That(cleaned, Does.Not.Contain(canary), "Sanitized notification leaked synthetic input: " + canary);
            Assert.That(cleaned, Does.Contain("[redacted]"));

            Assert.That(NotificationBannerView.Show(NotificationSeverity.Success, "Room code copied to clipboard.", 4f), Is.True);
            Assert.That(NotificationBannerView.Show(NotificationSeverity.Success, "Room code copied to clipboard.", 4f), Is.False, "Duplicate toast must be deduplicated.");
            Assert.That(NotificationBannerView.Show(NotificationSeverity.Info, "You are now the Leader.", 4f), Is.True);
            Assert.That(NotificationBannerView.Show(NotificationSeverity.Warning, "Session expired. Sign in again for Online rooms.", 4f), Is.True);
            Assert.That(NotificationBannerView.Show(NotificationSeverity.Error, "Unable to reach room directory.", 4f), Is.True);
            yield return null;

            var host = NotificationBannerView.Instance;
            Assert.That(host, Is.Not.Null);
            Assert.That(host.ActiveCount, Is.EqualTo(3), "Visible toast stack must stay bounded at 3.");
            var group = host.GetComponent<CanvasGroup>();
            Assert.That(group.blocksRaycasts, Is.False);
            Assert.That(group.interactable, Is.False);
            NotificationBannerView.ClearAll();
            Assert.That(host.ActiveCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ConnectionAndLoadingOverlays_RenderPartyStyleAndDeterminateReconnectProgress()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var manager = Object.FindAnyObjectByType<ArenaNetworkManager>();
            Assert.That(manager, Is.Not.Null);
            ArenaLoadingOverlay.Observe(manager);
            ReconnectOverlay.Observe(manager);

            var loading = manager.GetComponent<ArenaLoadingOverlay>();
            Assert.That(loading, Is.Not.Null);
            loading.SendMessage("Show");
            yield return null;
            Assert.That(loading.IsVisible, Is.True);
            var loadingCanvas = GameObject.Find("Arena loading overlay");
            Assert.That(loadingCanvas, Is.Not.Null);
            Assert.That(loadingCanvas.transform.Find("Loading/LoadingCard/ProgressTrack/ProgressIndicator"), Is.Not.Null);
            Assert.That(loadingCanvas.transform.Find("Loading/LoadingCard/Subtitle"), Is.Not.Null);
            loading.SendMessage("Hide");
            yield return null;
            Assert.That(loading.IsVisible, Is.False);

            var reconnect = manager.GetComponent<ReconnectOverlay>();
            Assert.That(reconnect, Is.Not.Null);
            reconnect.SendMessage("Create");
            yield return null;
            var reconnectCanvas = manager.transform.Find("Reconnect overlay");
            Assert.That(reconnectCanvas, Is.Not.Null);
            Assert.That(reconnectCanvas.Find("Reconnect/Title"), Is.Not.Null);
            Assert.That(reconnectCanvas.Find("Reconnect/ProgressTrack/ProgressFill"), Is.Not.Null);
            var leaveBtn = reconnectCanvas.Find("Reconnect/Leave Match").GetComponent<Button>();
            Assert.That(leaveBtn.colors.normalColor, Is.EqualTo(PartyUiTheme.SoftCoral));
        }

        [UnityTest]
        public IEnumerator RepeatedActivationAndSceneTeardown_LeakZeroOverlaysOrStaleSelection()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();

            for (var i = 0; i < 3; i++)
            {
                var dlg = ConfirmDialogView.Show("LOG OUT", "Confirm cycle " + i, "LOG OUT", "CANCEL", () => { });
                yield return null;
                Assert.That(ConfirmDialogView.IsAnyOpen, Is.True);
                dlg.Cancel();
                yield return null;
                Assert.That(ConfirmDialogView.IsAnyOpen, Is.False);
            }

            // Open a confirm dialog and immediately unload/switch scene to verify zero leaks
            ConfirmDialogView.Show("LOG OUT", "Teardown check", "LOG OUT", "CANCEL", () => { });
            NotificationBannerView.Show(NotificationSeverity.Info, "Transient banner", 3f);
            yield return SceneManager.LoadSceneAsync("Arena_MVP");
            yield return null;
            Assert.That(ConfirmDialogView.IsAnyOpen, Is.False);
            Assert.That(ConfirmDialogView.Active, Is.Null);
        }

        [UnityTest]
        public IEnumerator GraphicalFixtures_CaptureFiveRepresentativeScreenshots()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu");
            yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            Assert.That(menu, Is.Not.Null);

            if (!ClientAccountRuntime.CanCreateAccountView)
                yield break;

            // 1. Settings on MainMenu (1920x1080)
            menu.OnSettingsClicked();
            yield return null;
            yield return null;
            yield return Capture(1920, 1080, "settings_mainmenu_1920x1080.png");
            yield return Capture(1280, 720, "settings_mainmenu_1280x720.png");
            menu.GetComponent<SettingsOverlayView>().Close();
            yield return null;

            // 2. Confirm Dialog on MainMenu (1920x1080)
            ConfirmDialogView.Show("LOG OUT", "Sign out of your account and return to the account screen?", "LOG OUT", "CANCEL", () => { });
            yield return null;
            yield return Capture(1920, 1080, "dialog_confirm_1920x1080.png");
            ConfirmDialogView.DismissActive();
            yield return null;

            // 3. Notifications stack (1920x1080)
            NotificationBannerView.ClearAll();
            NotificationBannerView.Show(NotificationSeverity.Success, "Room code copied to clipboard.", 10f);
            NotificationBannerView.Show(NotificationSeverity.Warning, "Session expired. Sign in again for Online rooms.", 10f);
            NotificationBannerView.Show(NotificationSeverity.Error, "Unable to reach room directory. Please retry.", 10f);
            yield return new WaitForSecondsRealtime(0.25f);
            yield return Capture(1920, 1080, "notifications_1920x1080.png");
            NotificationBannerView.ClearAll();
            yield return null;

            // 4. Connection / Reconnect Overlay at 1280x720
            var manager = Object.FindAnyObjectByType<ArenaNetworkManager>();
            ReconnectOverlay.Observe(manager);
            var reconnect = manager.GetComponent<ReconnectOverlay>();
            reconnect.SendMessage("Create");
            var reconnectCanvas = manager.transform.Find("Reconnect overlay");
            if (reconnectCanvas != null)
            {
                reconnectCanvas.gameObject.SetActive(true);
                var statusText = reconnectCanvas.Find("Reconnect/Status")?.GetComponent<TMP_Text>();
                if (statusText != null) statusText.text = "Reconnecting to arena session...\n9.5s remaining";
                var fill = reconnectCanvas.Find("Reconnect/ProgressTrack/ProgressFill") as RectTransform;
                if (fill != null) fill.anchorMax = new Vector2(0.63f, 0.88f);
            }
            yield return null;
            yield return Capture(1280, 720, "overlay_connection_1280x720.png");
            if (reconnectCanvas != null) reconnectCanvas.gameObject.SetActive(false);
            yield return null;

            // 5. Settings over Match Menu in Arena_MVP (1920x1080)
            yield return SceneManager.LoadSceneAsync("Arena_MVP");
            yield return null;
            var matchMenu = Object.FindAnyObjectByType<InGameMenuController>();
            matchMenu.OpenMenu();
            yield return null;
            matchMenu.OpenSettings();
            yield return null;
            yield return null;
            var matchSettings = matchMenu.GetComponent<SettingsOverlayView>();
            matchSettings.SelectTab("Audio");
            yield return null;
            yield return null;
            yield return Capture(1920, 1080, "settings_matchmenu_1920x1080.png");
            matchSettings.Close();
            matchMenu.Resume();
        }

        private static IEnumerator Capture(int width, int height, string fileName)
        {
            var sceneCam = Camera.main ?? Object.FindAnyObjectByType<Camera>();
            var uiCameraObject = new GameObject("Ui06ScreenshotCamera", typeof(Camera));
            var uiCamera = uiCameraObject.GetComponent<Camera>();
            uiCamera.orthographic = true;
            uiCamera.clearFlags = sceneCam != null ? CameraClearFlags.Depth : CameraClearFlags.SolidColor;
            uiCamera.backgroundColor = new Color(37f / 255f, 61f / 255f, 96f / 255f, 1f);
            uiCamera.cullingMask = 1 << 31;
            uiCamera.nearClipPlane = 0.1f;
            uiCamera.farClipPlane = 100f;

            var oldMask = sceneCam != null ? sceneCam.cullingMask : 0;
            if (sceneCam != null) sceneCam.cullingMask &= ~(1 << 31);

            var layers = new Dictionary<GameObject, int>();
            var target = new RenderTexture(width, height, 24); target.Create();
            var sceneTarget = new RenderTexture(width, height, 24); sceneTarget.Create();
            GameObject background = null;
            if (sceneCam != null)
            {
                background = new GameObject("Ui06ScreenshotBg", typeof(RectTransform), typeof(Canvas), typeof(RawImage));
                background.layer = 31;
                var bgCanvas = background.GetComponent<Canvas>();
                bgCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                bgCanvas.worldCamera = uiCamera;
                bgCanvas.planeDistance = 20f;
                bgCanvas.sortingOrder = -1000;
                var raw = background.GetComponent<RawImage>();
                raw.texture = sceneTarget;
                raw.raycastTarget = false;
            }

            var previousActive = RenderTexture.active;
            var oldCamTarget = sceneCam != null ? sceneCam.targetTexture : null;
            var canvases = Object.FindObjectsByType<Canvas>().Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
            var oldCameras = canvases.Select(c => c.worldCamera).ToArray();
            var oldPlanes = canvases.Select(c => c.planeDistance).ToArray();
            var uiDocuments = Object.FindObjectsByType<UIDocument>().Where(d => d.panelSettings != null && d.rootVisualElement != null && d.rootVisualElement.visible).ToArray();
            var uiTargets = new List<RenderTexture>();
            var oldUiTargets = new List<RenderTexture>();
            var overlays = new List<GameObject>();
            Texture2D pixels = null;
            try
            {
                if (sceneCam != null) sceneCam.targetTexture = sceneTarget;
                uiCamera.targetTexture = target;
                foreach (var canvas in canvases)
                {
                    foreach (var node in canvas.GetComponentsInChildren<Transform>(true))
                    {
                        layers[node.gameObject] = node.gameObject.layer;
                        node.gameObject.layer = 31;
                    }
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = uiCamera;
                    canvas.planeDistance = 10f;
                }
                foreach (var document in uiDocuments)
                {
                    var rt = new RenderTexture(width, height, 0); rt.Create();
                    uiTargets.Add(rt);
                    oldUiTargets.Add(document.panelSettings.targetTexture);
                    document.panelSettings.targetTexture = rt;
                    var go = new GameObject("Ui06ToolkitComposite", typeof(RectTransform), typeof(Canvas), typeof(RawImage));
                    overlays.Add(go);
                    var canvas = go.GetComponent<Canvas>();
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = uiCamera;
                    canvas.planeDistance = 5f;
                    canvas.sortingOrder = Mathf.RoundToInt(document.panelSettings.sortingOrder);
                    go.layer = 31;
                    var raw = go.GetComponent<RawImage>();
                    raw.texture = rt;
                    raw.raycastTarget = false;
                    var rect = (RectTransform)go.transform;
                    rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                }
                yield return null;
                yield return null;
                Canvas.ForceUpdateCanvases();
                yield return new WaitForEndOfFrame();

                if (sceneCam != null) sceneCam.Render();
                uiCamera.Render();
                RenderTexture.active = target;
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../TestResults/M6SettingsDialogsNotifications/screenshots"));
                Directory.CreateDirectory(dir);
                UiTestPng.WritePng(Path.Combine(dir, fileName), width, height, pixels.GetPixels32());
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (sceneCam != null) { sceneCam.targetTexture = oldCamTarget; sceneCam.cullingMask = oldMask; }
                uiCamera.targetTexture = null;
                foreach (var entry in layers) if (entry.Key != null) entry.Key.layer = entry.Value;
                Object.Destroy(uiCameraObject);
                for (var i = 0; i < canvases.Length; i++)
                {
                    if (canvases[i] == null) continue;
                    canvases[i].renderMode = RenderMode.ScreenSpaceOverlay;
                    canvases[i].worldCamera = oldCameras[i];
                    canvases[i].planeDistance = oldPlanes[i];
                }
                for (var i = 0; i < uiDocuments.Length; i++)
                {
                    if (uiDocuments[i] != null && uiDocuments[i].panelSettings != null)
                        uiDocuments[i].panelSettings.targetTexture = oldUiTargets[i];
                    uiTargets[i].Release();
                    Object.Destroy(uiTargets[i]);
                    Object.Destroy(overlays[i]);
                }
                if (background != null) Object.Destroy(background);
                sceneTarget.Release(); Object.Destroy(sceneTarget);
                target.Release(); Object.Destroy(target);
                if (pixels != null) Object.Destroy(pixels);
            }
        }
    }
}
#endif
