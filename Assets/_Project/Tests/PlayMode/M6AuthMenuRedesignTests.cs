#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using ToolkitButton = UnityEngine.UIElements.Button;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6AuthMenuRedesignTests
    {
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var stage in Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include))
                if (stage != null) Object.Destroy(stage.gameObject);
            foreach (var env in Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include))
                if (env != null) Object.Destroy(env.gameObject);
            if (ClientAccountRuntime.Instance != null) Object.Destroy(ClientAccountRuntime.Instance.gameObject);
            if (NetworkManager.singleton != null) Object.Destroy(NetworkManager.singleton.gameObject);
            yield return null;
            NetworkManager.ResetStatics();
            Transport.active = null;
            var cleanup = SceneManager.CreateScene("M6AuthMenuCleanup");
            SceneManager.SetActiveScene(cleanup);
            foreach (var loaded in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray())
                if (loaded != cleanup) yield return SceneManager.UnloadSceneAsync(loaded);
        }

        [UnityTest]
        public IEnumerator AuthMusicControl_ChangesOnlyBgmAndResetsOnSceneEntry()
        {
            using (var backend = new ClientAuthOnlineHubTests.LoopbackAuthBackend())
            {
                var previousUrl = System.Environment.GetEnvironmentVariable("SMALLARENA_DIRECTORY_URL");
                System.Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", backend.Url);
                try
                {
                    yield return SceneManager.LoadSceneAsync("AuthMenu");
                    yield return null;
                    if (!ClientAccountRuntime.CanCreateAccountView)
                    {
                        Assert.That(Object.FindAnyObjectByType<ClientAccountView>(), Is.Null);
                        yield break;
                    }
                    var view = Object.FindAnyObjectByType<ClientAccountView>();
                    var root = view.GetComponent<UIDocument>().rootVisualElement;
                    var button = root.Q<ToolkitButton>("AuthMusicButton");
                    var slider = root.Q<SliderInt>("AuthMusicVolume");
                    var popover = root.Q("AuthMusicPopover");
                    var settings = ClientSettingsService.Shared;
                    var music = settings.MusicVolume;
                    var master = settings.MasterVolume; var sfx = settings.SfxVolume; var ui = settings.UiVolume;
                    var changes = 0; System.Action changed = () => changes++;
                    var prefsMusic = PlayerPrefs.GetFloat("SmallArena.UI.Music", -1);
                    var cacheRoot = System.Environment.GetEnvironmentVariable("SMALLARENA_SETTINGS_DIR");
                    var devicePath = System.IO.Path.Combine(string.IsNullOrWhiteSpace(cacheRoot)
                        ? System.IO.Path.Combine(Application.temporaryCachePath, "Settings") : cacheRoot, "device.json");
                    var deviceBefore = System.IO.File.Exists(devicePath) ? System.IO.File.ReadAllText(devicePath) : null;
                    settings.Changed += changed;
                    try
                    {
                        var audio = ClientAudioController.Instance;
                        Assert.That(audio, Is.Not.Null);
                        var channels = audio.GetComponentsInChildren<ClientAudioChannel>();
                        var bgm = channels.Where(c => c.Channel == AudioChannelKind.Music).Select(c => c.GetComponent<AudioSource>()).ToArray();
                        Assert.That(bgm.Length, Is.EqualTo(2));
                        yield return WaitForMusic(() => Mathf.Abs(bgm.Max(source => source.volume) - .5f) < .01f);
                        var playing = bgm.Single(source => source.isPlaying);
                        var clip = playing.clip;
                        Assert.That(slider.value, Is.EqualTo(50));
                        Assert.That(popover.style.display.value, Is.EqualTo(DisplayStyle.None));
                        foreach (var size in new[] { new Vector2Int(1920,1080), new Vector2Int(1280,720), new Vector2Int(1440,1080) })
                        {
                            using (var scope = new GameViewResolutionScope(size.x, size.y))
                            {
                                yield return GameViewResolutionScope.Ready(size.x, size.y);
                                // Leaving a text field can show its validation error; measure after focus settles.
                                button.Focus();
                                var prior = root.Q("AccountCard").worldBound;
                                var stableFrames = 0;
                                yield return WaitForMusic(() =>
                                {
                                    var current = root.Q("AccountCard").worldBound;
                                    stableFrames = current == prior ? stableFrames + 1 : 0;
                                    prior = current;
                                    return stableFrames >= 3;
                                });
                                var card = root.Q("AccountCard").worldBound;
                                ClickMusic(button); yield return null;
                                Assert.That(root.Q("AccountCard").worldBound, Is.EqualTo(card));
                                Assert.That(popover.worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax + 1));
                                Assert.That(popover.worldBound.xMin, Is.GreaterThan(root.Q("AccountCard").worldBound.xMax));
                                ClickMusic(button);
                            }
                        }
                        yield return null;
                        ClickMusic(button);
                        yield return null;
                        Assert.That(popover.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                        Assert.That(popover.worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax + 1));
                        slider.value = 0;
                        Assert.That(button.ClassListContains("auth-music-silent"), Is.True);
                        Assert.That(bgm.All(source => source.volume == 0), Is.True);
                        ClickMusic(button); ClickMusic(button);
                        Assert.That(slider.value, Is.Zero);
                        Assert.That(playing.isPlaying, Is.True);
                        slider.value = 35;
                        Assert.That(button.ClassListContains("auth-music-silent"), Is.False);
                        Assert.That(playing.volume, Is.EqualTo(.35f).Within(.02f));
                        using (var escape = KeyDownEvent.GetPooled('\0', KeyCode.Escape, EventModifiers.None))
                        { escape.target = slider; slider.SendEvent(escape); }
                        Assert.That(popover.style.display.value, Is.EqualTo(DisplayStyle.None));
                        ClickMusic(button);
                        using (var outside = PointerDownEvent.GetPooled())
                        { outside.target = root.Q("AccountCard"); root.Q("AccountCard").SendEvent(outside); }
                        Assert.That(popover.style.display.value, Is.EqualTo(DisplayStyle.None));
                        view.SelectMode(true); view.SelectMode(false);
                        Assert.That(slider.value, Is.EqualTo(35));
                        view.Open();
                        Assert.That(slider.value, Is.EqualTo(35), "Repeated Open within the same AuthMenu visit must preserve selected volume.");
                        Assert.That(playing.volume, Is.EqualTo(.35f).Within(.02f));
                        ClientAudioController.ClearAuthMenuMusicVolume(new object());
                        Assert.That(playing.volume, Is.EqualTo(.35f).Within(.02f), "Stale view cleanup must not clear the active AuthMenu override.");
                        backend.RejectLogins();
                        root.Q<TextField>("AuthUsername").value = "player";
                        root.Q<TextField>("AuthPassword").value = "a long test passphrase";
                        ClickMusic(root.Q<ToolkitButton>("AuthSubmit"));
                        yield return WaitForMusic(() => root.Q<Label>("AuthFeedback").text.Contains("credentials invalid"));
                        Assert.That(slider.value, Is.EqualTo(35));
                        Assert.That(settings.MusicVolume, Is.EqualTo(music));
                        Assert.That(settings.MasterVolume, Is.EqualTo(master));
                        Assert.That(settings.SfxVolume, Is.EqualTo(sfx));
                        Assert.That(settings.UiVolume, Is.EqualTo(ui));
                        Assert.That(changes, Is.Zero);
                        Assert.That(PlayerPrefs.GetFloat("SmallArena.UI.Music", -1), Is.EqualTo(prefsMusic));
                        Assert.That(System.IO.File.Exists(devicePath) ? System.IO.File.ReadAllText(devicePath) : null, Is.EqualTo(deviceBefore));
                        Assert.That(audio.GetComponentsInChildren<AudioSource>().Length, Is.EqualTo(channels.Length));
                        Assert.That(playing.clip, Is.SameAs(clip));
                        backend.RejectLogins(false);
                        slider.value = 0;
                        root.Q<TextField>("AuthPassword").value = "a long test passphrase";
                        ClickMusic(root.Q<ToolkitButton>("AuthSubmit"));
                        yield return WaitForMusic(() => SceneManager.GetActiveScene().name == "MainMenu");
                        yield return WaitForMusic(() => Mathf.Abs(playing.volume - music) < .02f);
                        Assert.That(playing.clip, Is.SameAs(clip));
                        Assert.That(Object.FindObjectsByType<UIDocument>().Any(doc => doc.rootVisualElement.Q("AuthMusicButton") != null), Is.False);
                        ClientAccountRuntime.Instance.SignOutToAuth();
                        yield return WaitForMusic(() => SceneManager.GetActiveScene().name == "AuthMenu" && Object.FindAnyObjectByType<ClientAccountView>() != null);
                        yield return null;
                        var reopened = Object.FindAnyObjectByType<ClientAccountView>().GetComponent<UIDocument>().rootVisualElement;
                        Assert.That(reopened.Q<SliderInt>("AuthMusicVolume").value, Is.EqualTo(50));
                        yield return WaitForMusic(() => Mathf.Abs(playing.volume - .5f) < .01f);
                    }
                    finally { settings.Changed -= changed; }
                }
                finally { System.Environment.SetEnvironmentVariable("SMALLARENA_DIRECTORY_URL", previousUrl); }
            }
        }
        private static void ClickMusic(ToolkitButton button)
        {
            using (var click = NavigationSubmitEvent.GetPooled()) { click.target = button; button.SendEvent(click); }
        }
        private static IEnumerator WaitForMusic(System.Func<bool> condition)
        {
            var deadline = Time.realtimeSinceStartup + 15;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True);
        }

        [UnityTest]
        public IEnumerator AccountOnlyPanel_UsesResponsiveKeyboardForm()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu");
            yield return null;
            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(Object.FindAnyObjectByType<ClientAccountView>(), Is.Null);
                yield break;
            }
            var view = Object.FindAnyObjectByType<ClientAccountView>();
            var root = view.GetComponent<UIDocument>().rootVisualElement;
            Assert.That(root.Q<ToolkitButton>("AuthGuest"), Is.Not.Null);
            foreach (var size in new[] { new Vector2Int(1920,1080), new Vector2Int(1600,900), new Vector2Int(1280,720),
                new Vector2Int(1440,1080), new Vector2Int(2560,1080), new Vector2Int(1366,768), new Vector2Int(2560,1440), new Vector2Int(3440,1440) })
            using (var scope = new GameViewResolutionScope(size.x,size.y))
            {
                yield return GameViewResolutionScope.Ready(size.x,size.y);
                foreach (var register in new[] { false,true })
                {
                    view.SelectMode(register);
                    yield return null;
                    var submit = root.Q<ToolkitButton>("AuthSubmit");
                    var guest = root.Q<ToolkitButton>("AuthGuest");
                    Assert.That(submit.worldBound.yMax,Is.LessThanOrEqualTo(root.Q<ScrollView>("AuthPanel").contentViewport.worldBound.yMax + 2));
                    Assert.That(guest.worldBound.yMax,Is.LessThanOrEqualTo(root.Q<ScrollView>("AuthPanel").contentViewport.worldBound.yMax + 2));
                    Assert.That(root.Q<TextField>("AuthPassword").worldBound.yMax, Is.LessThan(submit.worldBound.yMin));
                    if (size.x != 1366 && size.x != 3440)
                    {
                        yield return new WaitForEndOfFrame();
                        scope.Capture(System.IO.Path.GetFullPath($"TestResults/UI09/screenshots/auth_{register}_{size.x}x{size.y}.png"));
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator AuthMenu_ContainsRequiredAuthenticationControls()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var keyArt = Resources.Load<Texture2D>(ClientAccountView.StaticKeyArtResourcePath);
            Assert.That(keyArt, Is.Not.Null, "Approved AuthMenuKeyArt resource must exist.");
            Assert.That(keyArt.width, Is.EqualTo(1672));
            Assert.That(keyArt.height, Is.EqualTo(941));
            var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(UnityEditor.AssetDatabase.GetAssetPath(keyArt));
            Assert.That(importer.sRGBTexture, Is.True);
            Assert.That(importer.mipmapEnabled, Is.False);
            Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Bilinear));
            Assert.That(importer.maxTextureSize, Is.EqualTo(2048));
            Assert.That(importer.npotScale, Is.EqualTo(UnityEditor.TextureImporterNPOTScale.None));
            Assert.That(importer.textureCompression, Is.EqualTo(UnityEditor.TextureImporterCompression.CompressedHQ));

            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(AuthMenuController.ShouldRouteToAuth(false, default), Is.False);
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                yield break;
            }

            var view = Object.FindAnyObjectByType<ClientAccountView>();
            Assert.That(view, Is.Not.Null);
            Assert.That(view.GateVisible, Is.True);
            var root = view.GetComponent<UIDocument>().rootVisualElement;
            Assert.That(root.ClassListContains("auth-redesign"), Is.True);

            var backdrop = root.Q("AuthStaticBackdrop");
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(backdrop.pickingMode, Is.EqualTo(PickingMode.Ignore));
            Assert.That(backdrop.resolvedStyle.backgroundImage.texture, Is.EqualTo(keyArt));

            var username = root.Q<TextField>("AuthUsername");
            var password = root.Q<TextField>("AuthPassword");
            var submit = root.Q<ToolkitButton>("AuthSubmit");
            var guest = root.Q<ToolkitButton>("AuthGuest");
            Assert.That(username, Is.Not.Null);
            Assert.That(password, Is.Not.Null);
            Assert.That(password.isPasswordField, Is.True);
            Assert.That(submit.text, Is.EqualTo("Sign In"));
            Assert.That(guest, Is.Not.Null);
            Assert.That(guest.text, Is.EqualTo("Play as Guest"));
            Assert.That(guest.enabledSelf, Is.True);
            Assert.That(root.Q<Label>("AuthGuestHint")?.text, Does.Contain("Offline & LAN"));
            Assert.That(submit.enabledSelf, Is.False);

            view.SelectMode(true);
            yield return null;
            Assert.That(submit.text, Is.EqualTo("Create Account"));
            username.value = "bean_player";
            password.value = "valid-long-passphrase-15";
            yield return null;
            Assert.That(submit.enabledSelf, Is.True);
        }

        [UnityTest]
        public IEnumerator AuthMenu_SwitchingForms_PreservesBackgroundInstance()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include), Is.Empty);
            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include), Is.Empty);
            Assert.That(Object.FindObjectsByType<Camera>(FindObjectsInactive.Include).Length, Is.EqualTo(1));

            if (!ClientAccountRuntime.CanCreateAccountView) yield break;

            var view = Object.FindAnyObjectByType<ClientAccountView>();
            var root = view.GetComponent<UIDocument>().rootVisualElement;
            var backdropBefore = root.Q("AuthStaticBackdrop");
            Assert.That(backdropBefore, Is.Not.Null);

            view.SelectMode(true);
            yield return null;
            view.SelectMode(false);
            yield return null;

            var backdropAfter = root.Q("AuthStaticBackdrop");
            Assert.That(ReferenceEquals(backdropBefore, backdropAfter), Is.True);
            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include), Is.Empty);
        }

        [UnityTest]
        public IEnumerator AuthMenu_Background_IsVisualOnly()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            var scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                Assert.That(root.GetComponentsInChildren<Collider>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<NetworkIdentity>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<NetworkBehaviour>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<BeanVisual>(true), Is.Empty);
            }
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
            Assert.That(Object.FindAnyObjectByType<MainMenuBackgroundStage>(), Is.Null);
            if (!ClientAccountRuntime.CanCreateAccountView)
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
            else
            {
                var backdrop = Object.FindAnyObjectByType<UIDocument>().rootVisualElement.Q("AuthStaticBackdrop");
                Assert.That(backdrop, Is.Not.Null);
                Assert.That(backdrop.pickingMode, Is.EqualTo(PickingMode.Ignore));
                Assert.That(backdrop.resolvedStyle.backgroundImage.texture,
                    Is.SameAs(Resources.Load<Texture2D>(ClientAccountView.StaticKeyArtResourcePath)));
            }
        }

        [UnityTest]
        public IEnumerator AuthMenu_Teardown_ReleasesOwnedResources()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            var view = Object.FindAnyObjectByType<ClientAccountView>();
            var document = Object.FindAnyObjectByType<UIDocument>();
            var keyArt = Resources.Load<Texture2D>(ClientAccountView.StaticKeyArtResourcePath);
            Assert.That(keyArt, Is.Not.Null);
            if (ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(view, Is.Not.Null);
                Assert.That(document, Is.Not.Null);
            }
            var authScene = SceneManager.GetActiveScene();
            var empty = SceneManager.CreateScene("M6AuthMenuTeardownTarget");
            SceneManager.SetActiveScene(empty);
            yield return SceneManager.UnloadSceneAsync(authScene);
            yield return null;
            Assert.That(view == null, Is.True);
            Assert.That(document == null, Is.True);
            Assert.That(keyArt != null, Is.True, "Teardown must preserve the shared key-art asset.");
            Assert.That(Object.FindAnyObjectByType<MainMenuBackgroundStage>(), Is.Null);
            Assert.That(Object.FindAnyObjectByType<ArenaWorldEnvironment>(), Is.Null);
        }

        [UnityTest]
        public IEnumerator AuthMenu_HeadlessMode_DoesNotCreateVisualResources()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;

            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include), Is.Empty);
            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include), Is.Empty);
            if (!ClientAccountRuntime.CanCreateAccountView)
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
        }

        [UnityTest]
        public IEnumerator AuthMenu_ResponsiveLayout_PreservesRequiredControls()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                yield break;
            }

            var view = Object.FindAnyObjectByType<ClientAccountView>();
            var root = view.GetComponent<UIDocument>().rootVisualElement;
            foreach (var size in new[] { new Vector2(1920, 1080), new Vector2(1440, 1080) })
            {
                root.style.width = size.x;
                root.style.height = size.y;
                yield return null;
                yield return null;
                var panel = root.Q<ScrollView>("AuthPanel");
                var primary = root.Q<ToolkitButton>("AuthSubmit");
                Assert.That(panel.worldBound.width, Is.GreaterThanOrEqualTo(580f));
                Assert.That(panel.worldBound.xMin, Is.GreaterThanOrEqualTo(root.worldBound.xMin - 1f));
                Assert.That(panel.worldBound.yMax, Is.LessThanOrEqualTo(root.worldBound.yMax + 1f));
                Assert.That(primary.worldBound.yMax, Is.LessThanOrEqualTo(panel.contentViewport.worldBound.yMax + 2f));
            }
        }
    }
}
#endif
