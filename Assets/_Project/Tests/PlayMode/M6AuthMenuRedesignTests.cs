#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using UnityEngine;
using UnityEngine.Rendering;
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
            foreach (var stage in Object.FindObjectsByType<AuthMenuBackgroundStage>(FindObjectsInactive.Include))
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
        public IEnumerator AuthMenu_ContainsRequiredAuthenticationControls()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var assets = Resources.Load<AuthMenuStageAssets>(AuthMenuStageAssets.ResourcePath);
            Assert.That(assets, Is.Not.Null, "AuthMenuStageAssets resource must exist.");
            Assert.That(assets.BeanPrefab, Is.Not.Null, "Authentic Bean.prefab reference must be assigned.");
            Assert.That(assets.FloorTemplate, Is.Not.Null, "Authentic terrain material template must be assigned.");
            Assert.That(assets.BeanSlotMaterials, Is.Not.Null.And.Length.GreaterThanOrEqualTo(2));

            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(AuthMenuController.ShouldRouteToAuth(false, default), Is.False);
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                yield break;
            }

            var view = Object.FindAnyObjectByType<ClientAccountView>();
            Assert.That(view, Is.Not.Null);
            Assert.That(view.GateVisible, Is.True);
            var doc = view.GetComponent<UIDocument>();
            Assert.That(doc, Is.Not.Null);
            var root = doc.rootVisualElement;
            Assert.That(root.ClassListContains("auth-redesign"), Is.True);

            var gate = root.Q("AccountGate");
            var panel = root.Q<ScrollView>("AuthPanel");
            var card = root.Q("AccountCard");
            var username = root.Q<TextField>("AuthUsername");
            var usernameError = root.Q<Label>("AuthUsernameError");
            var password = root.Q<TextField>("AuthPassword");
            var passwordError = root.Q<Label>("AuthPasswordError");
            var feedback = root.Q<Label>("AuthFeedback");
            var submit = root.Q<ToolkitButton>("AuthSubmit");
            var guest = root.Q<ToolkitButton>("AuthGuest");
            var showcase = root.Q("AuthShowcase");

            Assert.That(gate, Is.Not.Null);
            Assert.That(panel, Is.Not.Null);
            Assert.That(card, Is.Not.Null);
            Assert.That(username, Is.Not.Null);
            Assert.That(usernameError, Is.Not.Null);
            Assert.That(password, Is.Not.Null);
            Assert.That(password.isPasswordField, Is.True);
            Assert.That(passwordError, Is.Not.Null);
            Assert.That(feedback, Is.Not.Null);
            Assert.That(submit, Is.Not.Null);
            Assert.That(guest, Is.Not.Null);
            Assert.That(showcase, Is.Not.Null);

            Assert.That(submit.text, Is.EqualTo("Sign In"));
            Assert.That(guest.text, Is.EqualTo("Continue as Guest"));
            Assert.That(submit.enabledSelf, Is.False, "Submit must stay disabled while fields are empty.");

            // Switch to Register and verify existing validation rules stay intact.
            view.SelectMode(true);
            yield return null;
            Assert.That(submit.text, Is.EqualTo("Create Account"));
            username.value = "bean_player";
            password.value = "short";
            yield return null;
            Assert.That(submit.enabledSelf, Is.False);
            Assert.That(passwordError.text, Is.Not.Empty);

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

            var scene = SceneManager.GetActiveScene();
            var stage = AuthMenuBackgroundStage.TryCreateForScene(scene, hasGraphicsDevice: true);
            Assert.That(stage, Is.Not.Null);
            var envBefore = Object.FindAnyObjectByType<ArenaWorldEnvironment>();
            Assert.That(envBefore, Is.Not.Null);

            // Calling TryCreateForScene again must reuse the existing stage (idempotent).
            var repeated = AuthMenuBackgroundStage.TryCreateForScene(scene, hasGraphicsDevice: true);
            Assert.That(ReferenceEquals(stage, repeated), Is.True);

            if (ClientAccountRuntime.CanCreateAccountView)
            {
                var view = Object.FindAnyObjectByType<ClientAccountView>();
                Assert.That(view, Is.Not.Null);
                view.SelectMode(true);
                yield return null;
                view.SelectMode(false);
                yield return null;
                view.SelectMode(true);
                yield return null;
            }

            var stages = Object.FindObjectsByType<AuthMenuBackgroundStage>(FindObjectsInactive.Include);
            var envs = Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include);
            var cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include);
            Assert.That(stages.Length, Is.EqualTo(1));
            Assert.That(ReferenceEquals(stages[0], stage), Is.True);
            Assert.That(envs.Length, Is.EqualTo(1));
            Assert.That(ReferenceEquals(envs[0], envBefore), Is.True);
            Assert.That(cameras.Length, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AuthMenu_Background_IsVisualOnly()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;

            var stage = AuthMenuBackgroundStage.TryCreateForScene(SceneManager.GetActiveScene(), hasGraphicsDevice: true);
            Assert.That(stage, Is.Not.Null);
            var env = Object.FindAnyObjectByType<ArenaWorldEnvironment>();
            Assert.That(env, Is.Not.Null);

            var roots = new[] { stage.transform, env.transform };
            foreach (var root in roots)
            {
                Assert.That(root.GetComponentsInChildren<Collider>(true).Length, Is.EqualTo(0), "No colliders allowed in AuthMenu background.");
                Assert.That(root.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(0), "No rigidbodies allowed in AuthMenu background.");
                Assert.That(root.GetComponentsInChildren<NetworkIdentity>(true).Length, Is.EqualTo(0), "No NetworkIdentity allowed in AuthMenu background.");
                Assert.That(root.GetComponentsInChildren<NetworkBehaviour>(true).Length, Is.EqualTo(0), "No NetworkBehaviour allowed in AuthMenu background.");
                foreach (var child in root.GetComponentsInChildren<Transform>(true))
                    Assert.That(child.gameObject.layer, Is.EqualTo(0), $"Background object {child.name} must stay on Layer 0 (Default).");
            }

            var terrain = stage.transform.Find("AuthIslandTerrain");
            Assert.That(terrain, Is.Not.Null);
            var terrainFilter = terrain.GetComponent<MeshFilter>();
            var terrainRenderer = terrain.GetComponent<MeshRenderer>();
            Assert.That(terrainFilter != null && terrainFilter.sharedMesh != null && terrainFilter.sharedMesh.vertexCount > 0, Is.True);
            Assert.That(terrainFilter.sharedMesh.subMeshCount, Is.EqualTo(2), "AuthMenu stage must contain only one playable green island plus its cliff.");
            Assert.That(terrainRenderer.sharedMaterials.Length, Is.EqualTo(2));

            var tree = stage.transform.Find("AuthPropTree");
            var rock = stage.transform.Find("AuthPropRock");
            Assert.That(tree, Is.Not.Null, "AuthMenu stage must include one scenic tree.");
            Assert.That(rock, Is.Not.Null, "AuthMenu stage must include one scenic rock.");
            Assert.That(tree.GetComponentsInChildren<MeshRenderer>(true).Length, Is.GreaterThanOrEqualTo(5));
            Assert.That(rock.GetComponentsInChildren<MeshRenderer>(true).Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(tree.GetComponentsInChildren<MonoBehaviour>(true).Length, Is.EqualTo(0));
            Assert.That(rock.GetComponentsInChildren<MonoBehaviour>(true).Length, Is.EqualTo(0));

            var hero = stage.transform.Find("AuthHeroBean");
            var companion = stage.transform.Find("AuthCompanionBean");
            Assert.That(hero, Is.Not.Null);
            Assert.That(companion, Is.Not.Null);
            Assert.That(hero.GetComponentsInChildren<MeshRenderer>(true).Length, Is.GreaterThanOrEqualTo(1));
            Assert.That(companion.GetComponentsInChildren<MeshRenderer>(true).Length, Is.GreaterThanOrEqualTo(1));
            Assert.That(hero.GetComponentsInChildren<MonoBehaviour>(true).Length, Is.EqualTo(0), "Hero Bean must have no gameplay scripts.");
            Assert.That(companion.GetComponentsInChildren<MonoBehaviour>(true).Length, Is.EqualTo(0), "Companion Bean must have no gameplay scripts.");
        }

        [UnityTest]
        public IEnumerator AuthMenu_HeadlessMode_DoesNotCreateVisualResources()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;

            // Remove any stage that a graphical AuthMenuController.Start() may have created before testing headless guard.
            foreach (var existing in Object.FindObjectsByType<AuthMenuBackgroundStage>(FindObjectsInactive.Include))
                Object.Destroy(existing.gameObject);
            yield return null;

            var skyBefore = RenderSettings.skybox;
            var fogBefore = RenderSettings.fog;

            var stage = AuthMenuBackgroundStage.TryCreateForScene(SceneManager.GetActiveScene(), hasGraphicsDevice: false);
            Assert.That(stage, Is.Null);
            Assert.That(Object.FindObjectsByType<AuthMenuBackgroundStage>(FindObjectsInactive.Include).Length, Is.EqualTo(0));
            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include).Length, Is.EqualTo(0));
            Assert.That(RenderSettings.skybox, Is.EqualTo(skyBefore));
            Assert.That(RenderSettings.fog, Is.EqualTo(fogBefore));
        }

        [UnityTest]
        public IEnumerator AuthMenu_Teardown_ReleasesOwnedResources()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;

            foreach (var existing in Object.FindObjectsByType<AuthMenuBackgroundStage>(FindObjectsInactive.Include))
                Object.Destroy(existing.gameObject);
            yield return null;

            var assets = Resources.Load<AuthMenuStageAssets>(AuthMenuStageAssets.ResourcePath);
            var mainCam = Camera.main;
            var camOrthoBefore = mainCam != null && mainCam.orthographic;
            var camMaskBefore = mainCam != null ? mainCam.cullingMask : 0;
            var skyBefore = RenderSettings.skybox;
            var fogBefore = RenderSettings.fog;
            var sunBefore = RenderSettings.sun;
            var ambientBefore = RenderSettings.ambientMode;

            var stage = AuthMenuBackgroundStage.TryCreateForScene(SceneManager.GetActiveScene(), hasGraphicsDevice: true);
            Assert.That(stage, Is.Not.Null);
            var terrainMesh = stage.transform.Find("AuthIslandTerrain")?.GetComponent<MeshFilter>()?.sharedMesh;
            var env = Object.FindAnyObjectByType<ArenaWorldEnvironment>();
            Assert.That(terrainMesh, Is.Not.Null);
            Assert.That(env, Is.Not.Null);

            Object.Destroy(stage.gameObject);
            yield return null;

            Assert.That(stage == null, Is.True);
            Assert.That(env == null, Is.True);
            Assert.That(terrainMesh == null, Is.True, "Owned procedural terrain mesh must be destroyed on teardown.");
            Assert.That(assets != null && assets.BeanPrefab != null && assets.FloorTemplate != null, Is.True, "Shared ScriptableObject assets must not be destroyed.");
            Assert.That(RenderSettings.skybox, Is.EqualTo(skyBefore));
            Assert.That(RenderSettings.fog, Is.EqualTo(fogBefore));
            Assert.That(RenderSettings.sun, Is.EqualTo(sunBefore));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(ambientBefore));
            if (mainCam != null)
            {
                Assert.That(mainCam.orthographic, Is.EqualTo(camOrthoBefore));
                Assert.That(mainCam.cullingMask, Is.EqualTo(camMaskBefore));
            }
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
            Assert.That(view, Is.Not.Null);
            var doc = view.GetComponent<UIDocument>();
            var root = doc.rootVisualElement;
            var stage = Object.FindAnyObjectByType<AuthMenuBackgroundStage>();
            Assert.That(stage, Is.Not.Null);
            Assert.That(stage.StageCamera, Is.Not.Null);
            var dir = Path.GetFullPath("TestResults/M6AuthMenu/screenshots");
            Directory.CreateDirectory(dir);

            var sizes = new[]
            {
                (width: 1920, height: 1080, loginShot: "after_auth_login_1920x1080.png", regShot: "after_auth_register_1920x1080.png"),
                (width: 1280, height: 720,  loginShot: "after_auth_login_1280x720.png",  regShot: "after_auth_register_1280x720.png"),
                (width: 1440, height: 1080, loginShot: "after_auth_non_16_9.png",        regShot: (string)null)
            };

            var first = true;
            foreach (var entry in sizes)
            {
                if (!first) view.SelectMode(false);
                first = false;
                yield return CaptureExactResolution(stage.StageCamera, doc.panelSettings, root, entry.width, entry.height, "Login", Path.Combine(dir, entry.loginShot));

                if (entry.regShot != null)
                {
                    view.SelectMode(true);
                    yield return CaptureExactResolution(stage.StageCamera, doc.panelSettings, root, entry.width, entry.height, "Register", Path.Combine(dir, entry.regShot));
                }
            }

            // Capture validation error state at exact 1920x1080.
            view.SelectMode(true);
            var userField = root.Q<TextField>("AuthUsername");
            var passField = root.Q<TextField>("AuthPassword");
            userField.value = "a";
            passField.value = "short";
            yield return null;
            Assert.That(userField.ClassListContains("invalid"), Is.True);
            Assert.That(passField.ClassListContains("invalid"), Is.True);
            Assert.That(root.Q<Label>("AuthPasswordError").text, Is.Not.Empty);
            yield return CaptureExactResolution(stage.StageCamera, doc.panelSettings, root, 1920, 1080, "ValidationError", Path.Combine(dir, "after_auth_validation_error.png"));
        }

        private static IEnumerator CaptureExactResolution(Camera cam, PanelSettings panelSettings, VisualElement root,
            int width, int height, string mode, string outputPath)
        {
            var camRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            var uiRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            camRt.Create();
            uiRt.Create();

            var prevTarget = panelSettings.targetTexture;
            var prevClear = panelSettings.clearColor;
            var prevClearColor = panelSettings.colorClearValue;
            var prevCamTarget = cam.targetTexture;

            try
            {
                root.style.width = StyleKeyword.Auto;
                root.style.height = StyleKeyword.Auto;
                panelSettings.targetTexture = uiRt;
                panelSettings.clearColor = true;
                panelSettings.colorClearValue = Color.clear;

                // Wait two frames for UI Toolkit ScaleWithScreenSize layout & offscreen panel render at exact WxH.
                yield return null;
                yield return null;
                AssertControlsWithinBounds(root, width, height, mode);

                yield return new WaitForEndOfFrame();

                cam.targetTexture = camRt;
                cam.Render();
                cam.targetTexture = prevCamTarget;

                var camPixels = ReadRenderTexture(camRt, width, height);
                var uiPixels = ReadRenderTexture(uiRt, width, height);
                var composited = new Color32[width * height];
                for (var i = 0; i < composited.Length; i++)
                {
                    var bg = camPixels[i];
                    var fg = uiPixels[i];
                    var invA = 255 - fg.a;
                    // UI Toolkit offscreen RT uses SrcAlpha/OneMinusSrcAlpha color + One/OneMinusSrcAlpha alpha (premultiplied RGB).
                    var r = fg.r + (bg.r * invA + 127) / 255;
                    var g = fg.g + (bg.g * invA + 127) / 255;
                    var b = fg.b + (bg.b * invA + 127) / 255;
                    composited[i] = new Color32(
                        (byte)(r > 255 ? 255 : r),
                        (byte)(g > 255 ? 255 : g),
                        (byte)(b > 255 ? 255 : b),
                        255);
                }

                WritePng(outputPath, width, height, composited);
                Assert.That(File.Exists(outputPath), Is.True, $"Screenshot missing: {outputPath}");
            }
            finally
            {
                cam.targetTexture = prevCamTarget;
                panelSettings.targetTexture = prevTarget;
                panelSettings.clearColor = prevClear;
                panelSettings.colorClearValue = prevClearColor;
                camRt.Release();
                uiRt.Release();
                Object.Destroy(camRt);
                Object.Destroy(uiRt);
            }
        }

        private static Color32[] ReadRenderTexture(RenderTexture rt, int width, int height)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            var pixels = tex.GetPixels32();
            RenderTexture.active = prev;
            Object.Destroy(tex);
            return pixels;
        }

        private static void AssertControlsWithinBounds(VisualElement root, int width, int height, string mode)
        {
            var panel = root.Q<ScrollView>("AuthPanel");
            var username = root.Q<TextField>("AuthUsername");
            var password = root.Q<TextField>("AuthPassword");
            var submit = root.Q<ToolkitButton>("AuthSubmit");
            var guest = root.Q<ToolkitButton>("AuthGuest");
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel.worldBound.width, Is.GreaterThanOrEqualTo(580f), $"{mode} {width}x{height} enlarged card width (~1.3x)");
            Assert.That(panel.worldBound.height, Is.GreaterThanOrEqualTo(720f), $"{mode} {width}x{height} enlarged card height (~1.3x)");
            Assert.That(panel.worldBound.xMin, Is.GreaterThanOrEqualTo(root.worldBound.xMin - 1f), $"{mode} {width}x{height} left bound");
            Assert.That(panel.worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax + 1f), $"{mode} {width}x{height} right bound");
            Assert.That(panel.worldBound.yMin, Is.GreaterThanOrEqualTo(root.worldBound.yMin - 1f), $"{mode} {width}x{height} top bound");
            Assert.That(panel.worldBound.yMax, Is.LessThanOrEqualTo(root.worldBound.yMax + 1f), $"{mode} {width}x{height} bottom bound");
            Assert.That(username.worldBound.height, Is.GreaterThan(40f), $"{mode} {width}x{height} username visible");
            Assert.That(password.worldBound.height, Is.GreaterThan(40f), $"{mode} {width}x{height} password visible");
            Assert.That(submit.worldBound.height, Is.GreaterThan(45f), $"{mode} {width}x{height} submit visible");
            Assert.That(guest.worldBound.height, Is.GreaterThan(45f), $"{mode} {width}x{height} guest visible");
            Assert.That(guest.worldBound.yMax, Is.LessThanOrEqualTo(panel.contentViewport.worldBound.yMax + 2f), $"{mode} {width}x{height} guest fits without clipping");
        }

        private static void WritePng(string path, int width, int height, Color32[] pixels)
        {
            using (var ms = new MemoryStream())
            {
                ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                WriteBE(ihdr, 0, width); WriteBE(ihdr, 4, height);
                ihdr[8] = 8; ihdr[9] = 6;
                WriteChunk(ms, "IHDR", ihdr);

                byte[] idat;
                using (var z = new MemoryStream())
                {
                    z.WriteByte(0x78); z.WriteByte(0x01);
                    uint s1 = 1, s2 = 0;
                    using (var deflate = new DeflateStream(z, CompressionMode.Compress, true))
                    {
                        var row = new byte[1 + width * 4];
                        for (var y = height - 1; y >= 0; y--)
                        {
                            row[0] = 0;
                            var rowBase = y * width;
                            for (var x = 0; x < width; x++)
                            {
                                var c = pixels[rowBase + x];
                                var o = 1 + x * 4;
                                row[o] = c.r; row[o + 1] = c.g; row[o + 2] = c.b; row[o + 3] = 255;
                            }
                            deflate.Write(row, 0, row.Length);
                            for (var i = 0; i < row.Length; i++) { s1 = (s1 + row[i]) % 65521; s2 = (s2 + s1) % 65521; }
                        }
                    }
                    var adler = new byte[4]; WriteBE(adler, 0, (int)((s2 << 16) | s1));
                    z.Write(adler, 0, 4);
                    idat = z.ToArray();
                }
                WriteChunk(ms, "IDAT", idat);
                WriteChunk(ms, "IEND", Array.Empty<byte>());
                File.WriteAllBytes(path, ms.ToArray());
            }
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; WriteBE(len, 0, data.Length); s.Write(len, 0, 4);
            var tag = System.Text.Encoding.ASCII.GetBytes(type); s.Write(tag, 0, 4);
            s.Write(data, 0, data.Length);
            var crc = Crc32(tag, data);
            var crcBytes = new byte[4]; WriteBE(crcBytes, 0, (int)crc); s.Write(crcBytes, 0, 4);
        }

        private static void WriteBE(byte[] buf, int offset, int v)
        {
            buf[offset] = (byte)(v >> 24); buf[offset + 1] = (byte)(v >> 16);
            buf[offset + 2] = (byte)(v >> 8); buf[offset + 3] = (byte)v;
        }

        private static uint Crc32(byte[] a, byte[] b)
        {
            uint crc = 0xffffffffu;
            foreach (var buf in new[] { a, b })
                for (var i = 0; i < buf.Length; i++)
                {
                    crc ^= buf[i];
                    for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
                }
            return crc ^ 0xffffffffu;
        }
    }
}
#endif
