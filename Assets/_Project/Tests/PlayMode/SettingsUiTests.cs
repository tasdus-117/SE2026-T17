#if UNITY_EDITOR
using System;
using System.Collections;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class SettingsUiTests
    {
        [UnityTearDown]
        public IEnumerator CleanupSceneServices()
        {
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (Mirror.NetworkManager.singleton != null)
            {
                var manager = Mirror.NetworkManager.singleton;
                manager.offlineScene = manager.onlineScene = "";
                if (Mirror.NetworkClient.activeHost) manager.StopHost();
                else if (Mirror.NetworkClient.active) manager.StopClient();
                else if (Mirror.NetworkServer.active) manager.StopServer();
                Object.Destroy(manager.gameObject);
            }
            yield return null;
            Mirror.NetworkManager.ResetStatics(); Mirror.Transport.active = null;
            var scene = SceneManager.GetActiveScene();
            if (scene.name == "MainMenu" || scene.name == "Arena_MVP" || scene.name == "AuthMenu")
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("SettingsUiTests Cleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
        }
        [UnityTest]
        public IEnumerator AuthenticatedSettings_SurviveMatchResultEarlyLeaveAndNextMatch()
        {
            var previousUrl = Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
            var previousRoot = Environment.GetEnvironmentVariable("SMALLARENA_SETTINGS_DIR");
            var root = System.IO.Path.Combine(Application.temporaryCachePath, "SettingsScene." + Guid.NewGuid().ToString("N"));
            var originalVolume = AudioListener.volume;
            var originalVsync = QualitySettings.vSyncCount;
            var snapshot = M6AccountSettingsTests.DirectoryStub.Snapshot(0).Body;
            var revision = 0;
            var writes = 0;
            var offline = false;
            ClientSettingsService otherClient = null;
            ClientKeybindService otherKeys = null;
            var otherStore = new SmallArena.Domain.ClientAuthSessionStore();
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend())
            {
                backend.SettingsRevision = () => revision;
                backend.SettingsResponse = (method, body) =>
                {
                    if (System.Threading.Volatile.Read(ref offline)) return new SmallArena.Domain.ClientHttpResponse { Status = 503, Body = "{}" };
                    if (method == "PUT")
                    {
                        System.Threading.Interlocked.Increment(ref writes);
                        var old = revision++;
                        snapshot = body.Replace("\"revision\":" + old, "\"revision\":" + revision);
                    }
                    return new SmallArena.Domain.ClientHttpResponse { Status = 200, Body = snapshot };
                };
                try
                {
                    if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
                    if (Mirror.NetworkManager.singleton != null) Object.Destroy(Mirror.NetworkManager.singleton.gameObject);
                    yield return null;
                    ClientSettingsService.Shared.Dispose();
                    Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                    Environment.SetEnvironmentVariable("SMALLARENA_SETTINGS_DIR", root);
                    // A different authenticated client already owns a profile in the same install.
                    otherKeys = new ClientKeybindService("SettingsScene.Other." + Guid.NewGuid().ToString("N"));
                    otherClient = new ClientSettingsService("SettingsScene.Other.", false, root, otherKeys);
                    var now = DateTimeOffset.UtcNow;
                    otherStore.SetAuthenticatedSession(new SmallArena.Domain.AuthenticatedUserSession(new string('x',43),
                        "other", "Other", new string('a',43), new string('r',43), now.AddMinutes(15), now.AddHours(1), now.AddHours(8)));
                    otherClient.Activate(new SmallArena.Domain.AuthSessionCoordinator(otherStore, new M6AccountSettingsTests.DirectoryStub()));
                    otherClient.SetFloat(ClientSetting.FieldOfView, 78); otherClient.Flush();
                    Assert.That(otherClient.HasCacheOwnership, Is.True);
                    yield return SceneManager.LoadSceneAsync("AuthMenu");
                    var account = ClientAccountRuntime.EnsureForMenu();
                    var login = account.Auth.LoginAsync("player", "a long test passphrase");
                    yield return WaitFor(() => login.IsCompleted);
                    login.GetAwaiter().GetResult();
                    var settings = ClientSettingsService.Shared;
                    foreach (var channel in Object.FindObjectsByType<ClientAudioChannel>(FindObjectsInactive.Include))
                        channel.Bind(settings, channel.Channel);
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    var user = account.Store.Current.UserId;
                    var generation = account.Store.Generation;
                    yield return SceneManager.LoadSceneAsync("MainMenu");
                    yield return null;
                    var menu = Object.FindAnyObjectByType<MainMenuController>();
                    menu.OnSettingsClicked();
                    var overlay = menu.GetComponent<SettingsOverlayView>();
                    Edit(overlay, 80, 1.6f, .4f, true, true);
                    overlay.Close();
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    Trace("menu edited");
                    menu.OnSinglePlayerClicked();
                    yield return WaitFor(() => SceneManager.GetActiveScene().name == "Arena_MVP");
                    yield return null;
                    Check(80, 1.6f, .4f, true, true);
                    Trace("arena entry");
                    var match = Object.FindAnyObjectByType<InGameMenuController>();
                    Assert.That(match, Is.Not.Null);
                    match.OpenMenu(); match.OpenSettings();
                    overlay = match.GetComponent<SettingsOverlayView>();
                    var savedWrites = writes;
                    Edit(overlay, 87, 2.2f, .6f, false, true);
                    Trace("arena pending");
                    Assert.That(writes, Is.EqualTo(savedWrites));
                    var journal = Array.Find(System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "users"), "*.json"),
                        path => System.IO.File.ReadAllText(path).Contains(user));
                    Assert.That(System.IO.File.ReadAllText(journal), Does.Contain("\"fov\":87").And.Contain("\"pending\":263"));
                    match.ShowMatchEnded();
                    match.GetComponent<InGameMenuView>().ResultReturnButton.onClick.Invoke();
                    yield return WaitFor(() => SceneManager.GetActiveScene().name == "MainMenu" && !SmallArena.Networking.MatchSessionNavigation.IsReturning);
                    yield return null;
                    Trace("result return");
                    Check(87, 2.2f, .6f, false, true);
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    menu = Object.FindAnyObjectByType<MainMenuController>();
                    savedWrites = writes;
                    menu.OnSettingsClicked();
                    overlay = menu.GetComponent<SettingsOverlayView>();
                    if (overlay.IsVisible)
                    {
                        overlay.SelectTab("Gameplay");
                        Assert.That(overlay.Root.Q<Slider>("Fov").value, Is.EqualTo(87));
                    }
                    overlay.Close();
                    Assert.That(writes, Is.EqualTo(savedWrites), "Opening and closing settings must not write defaults.");
                    menu.OnSinglePlayerClicked();
                    yield return WaitFor(() => SceneManager.GetActiveScene().name == "Arena_MVP");
                    yield return null;
                    Check(87, 2.2f, .6f, false, true);
                    match = Object.FindAnyObjectByType<InGameMenuController>();
                    match.OpenMenu(); match.OpenSettings();
                    overlay = match.GetComponent<SettingsOverlayView>();
                    System.Threading.Volatile.Write(ref offline, true);
                    Edit(overlay, 92, 2.6f, .3f, true, false);
                    match.LeaveMatch();
                    yield return WaitFor(() => SceneManager.GetActiveScene().name == "MainMenu" && !SmallArena.Networking.MatchSessionNavigation.IsReturning);
                    yield return null;
                    Trace("outage early leave");
                    Check(92, 2.6f, .3f, true, false);
                    System.Threading.Volatile.Write(ref offline, false);
                    yield return WaitFor(() => settings.SyncStatus == "Synced");

                    // Exercise the actual LAN host match and result-driven Mirror teardown.
                    var manager = (SmallArena.Networking.ArenaNetworkManager)Mirror.NetworkManager.singleton;
                    manager.FixtureAdmission = TestAccount.Identity;
                    manager.SetRoomDirectoryService(new SmallArena.Domain.InMemoryRoomDirectoryService());
                    manager.transport.enabled = false;
                    var transport = manager.gameObject.AddComponent<M1LoopbackTransport>();
                    manager.transport = transport; Mirror.Transport.active = transport;
                    Object.FindAnyObjectByType<MainMenuController>().OnMultiplayerClicked();
                    Object.FindAnyObjectByType<MultiplayerHubController>().SelectLan();
                    Object.FindAnyObjectByType<LobbyRoomView>().HostButton.onClick.Invoke();
                    Object.FindAnyObjectByType<MultiplayerHubView>().HostRoom.Create.onClick.Invoke();
                    yield return WaitFor(() => manager.CurrentRoom.Members?.Length == 1);
                    transport.ConnectVirtual(2);
                    var server = manager.GetComponent<SmallArena.Server.Sessions.ServerLobbyController>();
                    yield return WaitFor(() => server.Room.Count == 2);
                    var lifecycle = manager.GetComponent<SmallArena.Server.Sessions.ServerMatchLifecycleController>();
                    lifecycle.Configure(new SmallArena.Domain.GameplayConfiguration(countdownDurationSeconds: .05,
                        matchDurationSeconds: 5, postMatchDurationSeconds: 30, stageCount: 1),
                        AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
                    transport.SendFromVirtual(2, new SmallArena.Networking.LobbyReadyRequest { IsReady = true });
                    var lobby = Object.FindAnyObjectByType<LobbyRoomView>();
                    lobby.ReadyButton.onClick.Invoke();
                    yield return WaitFor(() => lobby.StartButton.interactable);
                    manager.RequestRoomStart();
                    yield return WaitFor(() => Mirror.NetworkClient.localPlayer != null);
                    transport.SendFromVirtual(2, new Mirror.ReadyMessage());
                    transport.SendFromVirtual(2, new Mirror.AddPlayerMessage());
                    yield return WaitFor(() => manager.ClientBaselineReady && Object.FindAnyObjectByType<InGameMenuController>() != null);
                    Check(92, 2.6f, .3f, true, false);
                    match = Object.FindAnyObjectByType<InGameMenuController>();
                    match.OpenMenu(); match.OpenSettings();
                    Edit(match.GetComponent<SettingsOverlayView>(), 96, 2.8f, .5f, true, true);
                    Trace("LAN match edited");
                    yield return WaitFor(() => lifecycle.Session.Phase == SmallArena.Domain.MatchLifecyclePhase.Ended);
                    yield return WaitFor(() => match.CompetitiveResultVisible);
                    Object.FindAnyObjectByType<MatchResultHudView>().ReturnButton.onClick.Invoke();
                    yield return WaitFor(() => SceneManager.GetActiveScene().name == "MainMenu" &&
                        server.Room.Phase == SmallArena.Networking.LobbyPhase.Waiting);
                    yield return null;
                    Trace("LAN return to lobby");
                    Check(96, 2.8f, .5f, true, true);
                    Assert.That(Mirror.NetworkClient.activeHost, Is.True);
                    manager.LeaveMatch();
                    yield return WaitFor(() => SceneManager.GetActiveScene().name == "MainMenu" && !SmallArena.Networking.MatchSessionNavigation.IsReturning);
                    yield return null;
                    Trace("LAN result return");
                    account.SendMessage("OnApplicationFocus", true);
                    Check(96, 2.8f, .5f, true, true);
                    Assert.That(otherClient.FieldOfView, Is.EqualTo(78));
                    Assert.That(Mirror.NetworkClient.active || Mirror.NetworkServer.active, Is.False);
                    yield return WaitFor(() => settings.SyncStatus == "Synced");

                    settings.ResetScope(false);
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    Assert.That(settings.FieldOfView, Is.EqualTo(60));
                    Assert.That(settings.LookSensitivity, Is.EqualTo(1));
                    Assert.That(settings.MasterVolume, Is.EqualTo(1));
                    Assert.That(settings.ShowFps || settings.ShowPing, Is.False);
                    Assert.That(settings.Resolution.x, Is.EqualTo(1600));

                    settings.SetFloat(ClientSetting.FieldOfView, 85);
                    settings.Flush();
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    var aSnapshot = snapshot; var aRevision = revision;
                    backend.PlayerIdCharacter = 'v'; snapshot = M6AccountSettingsTests.DirectoryStub.Snapshot(0).Body; revision = 0;
                    var switchAccount = account.Auth.LoginAsync("player", "a long test passphrase");
                    yield return WaitFor(() => switchAccount.IsCompleted);
                    switchAccount.GetAwaiter().GetResult();
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    Assert.That(account.Store.Current.UserId, Is.Not.EqualTo(user));
                    Assert.That(settings.FieldOfView, Is.EqualTo(60));
                    Assert.That(settings.Resolution.x, Is.EqualTo(1600));
                    settings.SetFloat(ClientSetting.FieldOfView, 91); settings.Flush();
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    backend.PlayerIdCharacter = 'u'; snapshot = aSnapshot; revision = aRevision;
                    var restoreAccount = account.Auth.LoginAsync("player", "a long test passphrase");
                    yield return WaitFor(() => restoreAccount.IsCompleted);
                    restoreAccount.GetAwaiter().GetResult();
                    yield return WaitFor(() => settings.SyncStatus == "Synced");
                    Assert.That(account.Store.Current.UserId, Is.EqualTo(user));
                    Assert.That(settings.FieldOfView, Is.EqualTo(85));

                    void Edit(SettingsOverlayView view, float fov, float sensitivity, float volume, bool fps, bool ping)
                    {
                        if (view.IsVisible)
                        {
                            view.SelectTab("Gameplay"); view.Root.Q<Slider>("Fov").value = fov;
                            view.SelectTab("Controls"); view.Root.Q<Slider>("Sensitivity").value = sensitivity;
                            view.SelectTab("Audio"); view.Root.Q<Slider>("Master").value = volume * 100;
                            view.SelectTab("Video"); view.Root.Q<Toggle>("ShowFps").value = fps;
                            view.Root.Q<Toggle>("ShowPing").value = ping;
                            view.Root.Q<Toggle>("VSync").value = false;
                            view.Root.Q<DropdownField>("Display").value = "Windowed";
                            view.Root.Q<DropdownField>("Resolution").value = "1600x900";
                        }
                        else
                        {
                            settings.SetFloat(ClientSetting.FieldOfView, fov);
                            settings.SetFloat(ClientSetting.LookSensitivity, sensitivity);
                            settings.SetFloat(ClientSetting.MasterVolume, volume);
                            settings.SetToggle(ClientToggle.ShowFps, fps);
                            settings.SetToggle(ClientToggle.ShowPing, ping);
                            settings.SetToggle(ClientToggle.VSync, false);
                            settings.SetDisplay(false, new Vector2Int(1600, 900));
                        }
                    }
                    void Check(float fov, float sensitivity, float volume, bool fps, bool ping)
                    {
                        Assert.That(ClientSettingsService.Shared, Is.SameAs(settings));
                        Assert.That(ClientAccountRuntime.Instance, Is.SameAs(account));
                        Assert.That(account.Store.Current?.UserId, Is.EqualTo(user));
                        Assert.That(account.Store.Generation, Is.EqualTo(generation));
                        Assert.That(settings.FieldOfView, Is.EqualTo(fov));
                        Assert.That(settings.LookSensitivity, Is.EqualTo(sensitivity).Within(.001f));
                        Assert.That(settings.MasterVolume, Is.EqualTo(volume).Within(.001f));
                        Assert.That(AudioListener.volume, Is.EqualTo(volume).Within(.001f));
                        Assert.That(settings.ShowFps, Is.EqualTo(fps));
                        Assert.That(settings.ShowPing, Is.EqualTo(ping));
                        Assert.That(settings.VSync, Is.False);
                        Assert.That(QualitySettings.vSyncCount, Is.Zero);
                        Assert.That(settings.Fullscreen, Is.False);
                        Assert.That(settings.Resolution.x, Is.EqualTo(1600));
                        var camera = Object.FindAnyObjectByType<SmallArena.Client.Presentation.ThirdPersonCameraController>();
                        if (camera != null)
                        {
                            Assert.That(camera.GetComponent<Camera>().fieldOfView, Is.EqualTo(fov).Within(.1f));
                            var performance = Object.FindAnyObjectByType<PerformanceHudView>();
                            Assert.That(performance, Is.Not.Null);
                            Assert.That(performance.FpsVisible, Is.EqualTo(fps));
                            Assert.That(performance.PingVisible, Is.EqualTo(ping && Mirror.NetworkClient.active));
                        }
                    }
                    void Trace(string step)
                    {
                        var cache = System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "users"), "*.json");
                        var journal = Array.Find(cache, path => System.IO.File.ReadAllText(path).Contains(user));
                        Debug.Log($"Settings scene {step}: instance={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(settings)} user={account.Store.Current?.UserId} gen={account.Store.Generation} fov={settings.FieldOfView} sensitivity={settings.LookSensitivity} master={settings.MasterVolume} status={settings.SyncStatus} serverRevision={revision} local={System.IO.File.ReadAllText(journal)}");
                    }
                }
                finally
                {
                    if (ClientAccountRuntime.Instance != null) Object.DestroyImmediate(ClientAccountRuntime.Instance.gameObject);
                    ClientSettingsService.Shared.Dispose();
                    otherClient?.Dispose(); otherKeys?.Dispose(); otherStore.Clear();
                    Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl);
                    Environment.SetEnvironmentVariable("SMALLARENA_SETTINGS_DIR", previousRoot);
                    var restored = ClientSettingsService.Shared;
                    foreach (var channel in Object.FindObjectsByType<ClientAudioChannel>(FindObjectsInactive.Include)) channel.Bind(restored, channel.Channel);
                    AudioListener.volume = originalVolume; QualitySettings.vSyncCount = originalVsync;
                    if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true);
                }
            }
        }

        private static IEnumerator WaitFor(Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, "Settings scene transition or sync timed out.");
        }
        [Test]
        public void Preferences_PersistClampAndReset_WithoutTouchingAuth()
        {
            var prefix = "SettingsUiTests." + Guid.NewGuid().ToString("N") + ".";
            var keys = new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "SprintFx", "Nameplates", "InvertY", "VSync", "Fullscreen", "Width" };
            try
            {
                using (var settings = new ClientSettingsService(prefix))
                {
                    Assert.That(settings.FieldOfView, Is.EqualTo(60));
                    settings.SetFloat(ClientSetting.FieldOfView, 120); settings.SetFloat(ClientSetting.LookSensitivity, .1f);
                    settings.SetFloat(ClientSetting.MasterVolume, .4f); settings.SetToggle(ClientToggle.InvertY, true);
                    settings.SetToggle(ClientToggle.Nameplates, false); settings.SetDisplay(false, new Vector2Int(1600, 900)); settings.Flush();
                }
                using (var loaded = new ClientSettingsService(prefix))
                {
                    Assert.That(loaded.FieldOfView, Is.EqualTo(100)); Assert.That(loaded.LookSensitivity, Is.EqualTo(.2f));
                    Assert.That(loaded.MasterVolume, Is.EqualTo(.4f)); Assert.That(loaded.InvertY, Is.True);
                    Assert.That(loaded.Nameplates, Is.False); Assert.That(loaded.Resolution, Is.EqualTo(new Vector2Int(1600, 900)));
                    loaded.ResetDefaults(); Assert.That(loaded.FieldOfView, Is.EqualTo(60)); Assert.That(loaded.Nameplates, Is.True);
                    Assert.That(loaded.InvertY, Is.False); Assert.That(loaded.MasterVolume, Is.EqualTo(1));
                }
            }
            finally { foreach (var key in keys) PlayerPrefs.DeleteKey(prefix + key); PlayerPrefs.Save(); }
        }
        [Test]
        public void Theme_LoadsAllSharedStylesAndRequiredClasses()
        {
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/_Project/UI/Styles/SmallArenaTheme.tss");
            Assert.That(theme, Is.Not.Null);
            foreach (var name in new[] { "SaDesignTokens", "SaComponents", "SaLayouts" })
                Assert.That(AssetDatabase.LoadAssetAtPath<StyleSheet>("Assets/_Project/UI/Styles/" + name + ".uss"), Is.Not.Null);
            var tokens = System.IO.File.ReadAllText("Assets/_Project/UI/Styles/SaDesignTokens.uss");
            Assert.That(tokens, Does.Contain("#0C101A").And.Contain("#38BDF8").And.Contain("#7FD1AE").And.Contain("#FB7185").And.Contain("#FBBF24"));
        }
        [Test]
        public void AudioChannels_KeepAuthoredGain_AndUnsubscribeOnDisable()
        {
            var prefix = "SettingsUiTests.Audio.";
            var owner = new GameObject("Settings audio source"); owner.SetActive(false);
            var source = owner.AddComponent<AudioSource>(); source.volume = .8f;
            var channel = owner.AddComponent<ClientAudioChannel>();
            using (var settings = new ClientSettingsService(prefix))
            {
                try
                {
                    channel.Bind(settings, false); owner.SetActive(true);
                    settings.SetFloat(ClientSetting.SfxVolume, .5f); Assert.That(source.volume, Is.EqualTo(.4f).Within(.001f));
                    channel.Bind(settings, true); settings.SetFloat(ClientSetting.UiVolume, .25f);
                    Assert.That(source.volume, Is.EqualTo(.2f).Within(.001f));
                    owner.SetActive(false); Assert.That(source.volume, Is.EqualTo(.8f).Within(.001f));
                    settings.SetFloat(ClientSetting.UiVolume, .1f); Assert.That(source.volume, Is.EqualTo(.8f).Within(.001f));
                }
                finally
                {
                    Object.DestroyImmediate(owner);
                    foreach (var key in new[] { "Fov", "Sensitivity", "Master", "Sfx", "Ui", "SprintFx", "Nameplates", "InvertY", "VSync", "Fullscreen", "Width" }) PlayerPrefs.DeleteKey(prefix + key);
                }
            }
        }
        [UnityTest]
        public IEnumerator Settings_TabsAndResponsiveSheet_RestoreMenuOnClose()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var view = menu.gameObject.AddComponent<SettingsOverlayView>();
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(view.Show(), Is.False); Assert.That(view.Root, Is.Null);
                Assert.That(menu.GetComponents<UIDocument>(), Is.Empty);
            }
            else
            {
                var group = menu.GetComponent<CanvasGroup>(); if (group == null) group = menu.gameObject.AddComponent<CanvasGroup>();
                group.interactable = true; group.blocksRaycasts = true;
                Assert.That(view.Show(), Is.True); yield return null; yield return null;
                Assert.That(group.interactable, Is.False);
                foreach (var size in new[] { new Vector2(1280, 720), new Vector2(1920, 1080) })
                {
                    view.Root.style.width = size.x; view.Root.style.height = size.y;
                    foreach (var tab in new[] { "Gameplay", "Controls", "Video", "Audio" })
                    {
                        view.SelectTab(tab); yield return null; yield return null;
                        Assert.That(view.ActiveTab, Is.EqualTo(tab));
                        var sheet = view.Root.Q("SettingsSheet").worldBound;
                        Assert.That(sheet.width, Is.LessThanOrEqualTo(1021)); Assert.That(sheet.height, Is.LessThanOrEqualTo(641));
                        Assert.That(sheet.xMin, Is.GreaterThanOrEqualTo(0)); Assert.That(sheet.yMin, Is.GreaterThanOrEqualTo(0));
                        Assert.That(sheet.xMax, Is.LessThanOrEqualTo(size.x + 1)); Assert.That(sheet.yMax, Is.LessThanOrEqualTo(size.y + 1));
                        var list = view.Root.Q("SettingsList").worldBound; var info = view.Root.Q("SettingsInfo").worldBound;
                        Assert.That(list.xMax, Is.LessThanOrEqualTo(info.xMin + 1));
                        var rows = view.Root.Query(className: "sa-setting-row").ToList();
                        for (var i = 1; i < rows.Count; i++) Assert.That(rows[i].worldBound.yMin, Is.GreaterThanOrEqualTo(rows[i - 1].worldBound.yMax));
                        Assert.That(view.Root.Q("SettingsClose").worldBound.yMin, Is.GreaterThanOrEqualTo(view.Root.Q("SettingsBody").worldBound.yMax));
                    }
                }
                view.SelectTab("Video");
                var preferences = ClientSettingsService.Shared;
                var fullscreen = preferences.Fullscreen; var resolution = preferences.Resolution;
                try
                {
                    preferences.SetDisplay(!fullscreen, resolution);
                    Assert.That(view.Root.Q<DropdownField>("Display").value, Is.EqualTo(!fullscreen ? "Fullscreen" : "Windowed"));
                }
                finally { preferences.SetDisplay(fullscreen, resolution); }
                view.SelectTab("Gameplay");
                var fov = view.Root.Q<Slider>("Fov"); fov.value = 75;
                Assert.That(ClientSettingsService.Shared.FieldOfView, Is.EqualTo(75));
                view.Close(); Assert.That(group.interactable, Is.True); Assert.That(group.blocksRaycasts, Is.True);
                Assert.That(view.Show(), Is.True); view.SelectTab("Gameplay");
                Assert.That(view.Root.Q<Slider>("Fov").value, Is.EqualTo(75)); view.Close();
                ClientSettingsService.Shared.SetFloat(ClientSetting.FieldOfView, 60);
            }
            var scene = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("SettingsUiTests Cleanup")); yield return SceneManager.UnloadSceneAsync(scene);
        }
        [Test]
        public void LiveSettings_UpdateCameraAndNames_WithoutHidingHealth()
        {
            var settings = ClientSettingsService.Shared; var fov = settings.FieldOfView; var names = settings.Nameplates;
            var cameraObject = new GameObject("Settings camera", typeof(Camera));
            var owner = new GameObject("Remote player", typeof(Mirror.NetworkIdentity), typeof(SmallArena.Networking.NetworkHealth));
            var text = new GameObject("HealthText", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI)).GetComponent<TMPro.TMP_Text>();
            text.transform.SetParent(owner.transform); text.text = "HP: 10/10";
            try
            {
                cameraObject.AddComponent<SmallArena.Client.Presentation.ThirdPersonCameraController>();
                settings.SetFloat(ClientSetting.FieldOfView, 85); Assert.That(cameraObject.GetComponent<Camera>().fieldOfView, Is.EqualTo(85));
                var plate = owner.AddComponent<PlayerNameplateView>(); plate.Bind(owner.GetComponent<SmallArena.Networking.NetworkHealth>(), text);
                settings.SetToggle(ClientToggle.Nameplates, false);
                Assert.That(owner.transform.Find("PlayerNameplate").gameObject.activeSelf, Is.False);
                Assert.That(text.gameObject.activeSelf, Is.True); Assert.That(text.text, Is.EqualTo("HP: 10/10"));
                settings.SetToggle(ClientToggle.Nameplates, true);
                Assert.That(owner.transform.Find("PlayerNameplate").gameObject.activeSelf, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(cameraObject); Object.DestroyImmediate(owner);
                settings.SetFloat(ClientSetting.FieldOfView, fov); settings.SetToggle(ClientToggle.Nameplates, names);
            }
        }
        [Test]
        public void Keybinds_RebindCompositeDetectConflictsPersistAndReset()
        {
            var prefix = "SettingsUiTests.Keybinds." + Guid.NewGuid().ToString("N") + ".";
            try
            {
                using (var kb = new ClientKeybindService(prefix))
                {
                    var up = ClientKeybindService.Entries[0];
                    var down = ClientKeybindService.Entries[1];
                    var jump = ClientKeybindService.Entries[4];
                    Assert.That(kb.GetEffectivePath(up), Is.EqualTo("<Keyboard>/w"));
                    Assert.That(kb.TrySetBinding(jump, "<Keyboard>/escape", out var reservedErr), Is.False);
                    Assert.That(reservedErr, Does.Contain("reserved"));
                    Assert.That(kb.TrySetBinding(up, "<Keyboard>/space", out var conflictErr), Is.False);
                    Assert.That(conflictErr, Does.Contain("Jump"));
                    Assert.That(kb.TrySetBinding(jump, "<Keyboard>/rightShift", out var aliasError), Is.False);
                    Assert.That(aliasError, Does.Contain("Sprint"));
                    Assert.That(kb.GetEffectivePath(up), Is.EqualTo("<Keyboard>/w"));
                    Assert.That(kb.TrySetBinding(up, "<Keyboard>/i", out var okErr), Is.True, okErr);
                    Assert.That(kb.GetEffectivePath(up), Is.EqualTo("<Keyboard>/i"));
                    Assert.That(kb.GetEffectivePath(down), Is.EqualTo("<Keyboard>/s"));
                }
                using (var reloaded = new ClientKeybindService(prefix))
                {
                    Assert.That(reloaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/i"));
                    Assert.That(reloaded.GetEffectivePath(ClientKeybindService.Entries[1]), Is.EqualTo("<Keyboard>/s"));
                    reloaded.ResetDefaults();
                    Assert.That(reloaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/w"));
                }
            }
            finally { PlayerPrefs.DeleteKey(prefix + "Keybinds"); PlayerPrefs.Save(); }
        }
        [Test]
        public void ChargeKeybind_PersistsAlongsideExistingOverridesAndValidatesConflicts()
        {
            var prefix = "SettingsUiTests.Charge." + Guid.NewGuid().ToString("N") + ".";
            var charge = Array.Find(ClientKeybindService.Entries, e => e.Id == "charge");
            Assert.That(charge.Id, Is.EqualTo("charge"));
            try
            {
                using (var keys = new ClientKeybindService(prefix))
                {
                    Assert.That(keys.GetEffectivePath(charge), Is.EqualTo("<Mouse>/rightButton"));
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/escape", out _), Is.False);
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/g", out var conflict), Is.False);
                    Assert.That(conflict, Does.Contain("Throw"));
                    Assert.That(keys.TrySetBinding(ClientKeybindService.Entries[0], "<Keyboard>/i", out _), Is.True);
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/k", out var error), Is.True, error);
                }
                using (var loaded = new ClientKeybindService(prefix))
                {
                    Assert.That(loaded.GetEffectivePath(charge), Is.EqualTo("<Keyboard>/k"));
                    Assert.That(loaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/i"));
                    loaded.ResetDefaults();
                    Assert.That(loaded.GetEffectivePath(charge), Is.EqualTo("<Mouse>/rightButton"));
                    Assert.That(loaded.GetEffectivePath(ClientKeybindService.Entries[0]), Is.EqualTo("<Keyboard>/w"));
                }
            }
            finally { PlayerPrefs.DeleteKey(prefix + "Keybinds"); PlayerPrefs.Save(); }
        }
        [Test]
        public void WeaponIconCatalog_MapsUnarmedAndEverySupportedWeapon()
        {
            Assert.That(WeaponIconCatalog.KeyFor(false, SmallArena.Domain.WeaponMode.Melee, SmallArena.Domain.WeaponKind.Slipper), Is.EqualTo(WeaponIconCatalog.FistKey));
            Assert.That(WeaponIconCatalog.KeyFor(true, SmallArena.Domain.WeaponMode.Melee, SmallArena.Domain.WeaponKind.Slipper), Is.EqualTo(WeaponIconCatalog.SlipperKey));
            Assert.That(WeaponIconCatalog.KeyFor(true, SmallArena.Domain.WeaponMode.Melee, SmallArena.Domain.WeaponKind.Broom), Is.EqualTo(WeaponIconCatalog.BroomKey));
            Assert.That(WeaponIconCatalog.KeyFor(true, SmallArena.Domain.WeaponMode.Ranged, SmallArena.Domain.WeaponKind.FishGun), Is.EqualTo(WeaponIconCatalog.FishGunKey));
        }
        [UnityTest]
        public IEnumerator InteractiveAttackRebind_CapturesAndPersistsRightMouseButton()
        {
            var prefix = "SettingsUiTests.Mouse." + Guid.NewGuid().ToString("N") + ".";
            var mouse = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
            var attack = Array.Find(ClientKeybindService.Entries, e => e.Id == "attack");
            try
            {
                using (var keys = new ClientKeybindService(prefix))
                {
                    var charge = Array.Find(ClientKeybindService.Entries, e => e.Id == "charge");
                    Assert.That(keys.TrySetBinding(attack, "<Mouse>/rightButton", out var conflict), Is.False);
                    Assert.That(conflict, Does.Contain("ChargeThrow"));
                    Assert.That(keys.TrySetBinding(charge, "<Keyboard>/k", out var error), Is.True, error);
                    var complete = false;
                    keys.StartInteractiveRebind(attack, (ok, rebindError) => { Assert.That(ok, Is.True, rebindError); complete = true; });
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right));
                    UnityEngine.InputSystem.InputSystem.Update();
                    var deadline = Time.realtimeSinceStartup + 5;
                    while (!complete && Time.realtimeSinceStartup < deadline) yield return null;
                    Assert.That(complete, Is.True); Assert.That(keys.GetEffectivePath(attack), Is.EqualTo("<Mouse>/rightButton"));
                }
                using (var saved = new ClientKeybindService(prefix)) Assert.That(saved.GetEffectivePath(attack), Is.EqualTo("<Mouse>/rightButton"));
            }
            finally { UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse); PlayerPrefs.DeleteKey(prefix + "Keybinds"); PlayerPrefs.Save(); }
        }
        [UnityTest]
        public IEnumerator Escape_CancelsRebindWithoutClosingSettings_UntilNextPress()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu"); yield return null;
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            var overlay = menu.gameObject.AddComponent<SettingsOverlayView>();
            var graphical = ClientAccountRuntime.CanCreateAccountView;
            if (graphical) { Assert.That(overlay.Show(), Is.True); overlay.SelectTab("Keybind"); }
            var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            var keys = ClientKeybindService.Shared;
            try
            {
                keys.StartInteractiveRebind(Array.Find(ClientKeybindService.Entries, e => e.Id == "jump"), (ok, error) => Assert.That(ok, Is.False));
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
                UnityEngine.InputSystem.InputSystem.Update();
                Assert.That(keys.IsRebinding, Is.False); Assert.That(keys.WasRebindCancelledThisFrame, Is.True);
                overlay.SendMessage("Update"); if (graphical) Assert.That(overlay.IsVisible, Is.True);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                UnityEngine.InputSystem.InputSystem.Update(); yield return null;
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
                UnityEngine.InputSystem.InputSystem.Update(); overlay.SendMessage("Update");
                Assert.That(overlay.IsVisible, Is.False);
            }
            finally { keys.CancelRebind(); overlay.Close(); UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard); }
        }
    }
}
#endif
