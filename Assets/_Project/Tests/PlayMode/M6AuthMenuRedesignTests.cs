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
            Assert.That(root.Q("AuthGuest"), Is.Null);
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
                    Assert.That(submit.worldBound.yMax,Is.LessThanOrEqualTo(root.Q<ScrollView>("AuthPanel").contentViewport.worldBound.yMax + 2));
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
            Assert.That(guest, Is.Null);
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
