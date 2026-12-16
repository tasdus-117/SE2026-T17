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
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using ToolkitButton = UnityEngine.UIElements.Button;
using UiButton = UnityEngine.UI.Button;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6AuthMainBackgroundTransferTests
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
            var cleanup = SceneManager.CreateScene("M6BgTransferCleanup");
            SceneManager.SetActiveScene(cleanup);
            foreach (var loaded in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray())
                if (loaded != cleanup) yield return SceneManager.UnloadSceneAsync(loaded);
        }

        [UnityTest]
        public IEnumerator AuthMenu_UsesApprovedStaticKeyArt_AndAllocatesNo3DStage()
        {
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var keyArt = Resources.Load<Texture2D>(ClientAccountView.StaticKeyArtResourcePath);
            Assert.That(keyArt, Is.Not.Null, "Approved AuthMenuKeyArt.png must resolve from Resources.");
            Assert.That(keyArt.width, Is.EqualTo(1672));
            Assert.That(keyArt.height, Is.EqualTo(941));
            Assert.That(keyArt.mipmapCount, Is.EqualTo(1), "Fullscreen static UI key art must have mipmaps disabled.");
            Assert.That(keyArt.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));

            // AuthMenu must never allocate obsolete 3D stage or ENV-02 atmosphere.
            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include), Is.Empty);
            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include), Is.Empty);

            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null);
                yield break;
            }

            var view = Object.FindAnyObjectByType<ClientAccountView>();
            Assert.That(view, Is.Not.Null);
            var doc = view.GetComponent<UIDocument>();
            var root = doc.rootVisualElement;
            var backdrop = root.Q("AuthStaticBackdrop");
            Assert.That(backdrop, Is.Not.Null);
            Assert.That(backdrop.pickingMode, Is.EqualTo(PickingMode.Ignore), "Static backdrop must never intercept UI input.");
            Assert.That(root.IndexOf(backdrop), Is.Zero, "Static backdrop must render behind all interactive AuthMenu controls.");
            Assert.That(backdrop.resolvedStyle.backgroundImage.texture, Is.EqualTo(keyArt));

            // Existing Login/Register/Guest controls remain intact.
            Assert.That(root.Q<TextField>("AuthUsername"), Is.Not.Null);
            Assert.That(root.Q<TextField>("AuthPassword"), Is.Not.Null);
            Assert.That(root.Q<ToolkitButton>("AuthSubmit"), Is.Not.Null);
            Assert.That(root.Q<ToolkitButton>("AuthGuest"), Is.Not.Null);

            // Capture exact-resolution AuthMenu static key art screenshots.
            var dir = Path.GetFullPath("TestResults/M6BackgroundTransfer/screenshots");
            Directory.CreateDirectory(dir);
            foreach (var entry in new[]
            {
                (w: 1920, h: 1080, name: "authmenu_static_1920x1080.png"),
                (w: 1280, h: 720,  name: "authmenu_static_1280x720.png"),
                (w: 1440, h: 1080, name: "authmenu_static_1440x1080.png")
            })
            {
                yield return CaptureUitkFrame(doc.panelSettings, root, entry.w, entry.h, Path.Combine(dir, entry.name));
            }
        }

        [UnityTest]
        public IEnumerator MainMenu_InitializesTransferredAuthStageConfig_AndPreservesFiveButtonContract()
        {
            ClientAccountRuntime.EnsureForMenu().Store.EnterGuestMode();
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var controller = Object.FindAnyObjectByType<MainMenuController>();
            Assert.That(controller, Is.Not.Null);
            var buttons = controller.GetComponent<Canvas>().GetComponentsInChildren<UiButton>(false);
            Assert.That(buttons.Select(b => b.name),
                Is.EquivalentTo(new[] { "MultiplayerButton", "SinglePlayerButton", "TutorialButton", "LogoutButton", "SettingsButton" }));
            var tutorial = buttons.Single(b => b.name == "TutorialButton");
            Assert.That(tutorial.interactable, Is.True);
            Assert.That(tutorial.navigation.mode, Is.EqualTo(Navigation.Mode.Explicit));
            Assert.That(tutorial.onClick.GetPersistentMethodName(0), Is.EqualTo("OnTutorialClicked"));

            var stage = Object.FindAnyObjectByType<MainMenuBackgroundStage>()
                ?? MainMenuBackgroundStage.TryCreateForScene(SceneManager.GetActiveScene(), hasGraphicsDevice: true);
            Assert.That(stage, Is.Not.Null);
            Assert.That(stage.StageCamera, Is.Not.Null);
            Assert.That(Vector3.Distance(stage.StageCamera.transform.position, MainMenuBackgroundStage.DefaultCameraPosition), Is.LessThan(0.01f));
            Assert.That(stage.StageCamera.fieldOfView, Is.EqualTo(MainMenuBackgroundStage.DefaultCameraFov).Within(0.01f));

            // Transferred original AuthMenu terrain (single green island + cliff) + tree + rock + Mint/Peach Beans.
            var terrain = stage.transform.Find("MainMenuIslandTerrain")?.GetComponent<MeshFilter>();
            Assert.That(terrain != null && terrain.sharedMesh != null && terrain.sharedMesh.subMeshCount == 2, Is.True);
            var tree = stage.transform.Find("MainMenuPropTree");
            var rock = stage.transform.Find("MainMenuPropRock");
            Assert.That(tree, Is.Not.Null);
            Assert.That(rock, Is.Not.Null);
            Assert.That(tree.localPosition.x, Is.EqualTo(0.05f).Within(0.01f));
            Assert.That(rock.localPosition.x, Is.EqualTo(6.15f).Within(0.01f));

            var assets = AuthMenuStageAssets.LoadOrNull();
            var hero = stage.transform.Find("MainMenuHeroBean");
            var companion = stage.transform.Find("MainMenuCompanionBean");
            Assert.That(hero, Is.Not.Null);
            Assert.That(companion, Is.Not.Null);
            Assert.That(hero.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            Assert.That(companion.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            Assert.That(hero.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterial == assets.BeanSlotMaterials[0]), Is.True);
            Assert.That(companion.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterial == assets.BeanSlotMaterials[1]), Is.True);

            if (!ClientAccountRuntime.CanCreateAccountView) yield break;

            // Capture exact-resolution MainMenu transferred-stage screenshots.
            var profile = Object.FindAnyObjectByType<MainMenuProfileView>();
            Assert.That(profile, Is.Not.Null);
            var profileDoc = profile.GetComponent<UIDocument>();
            var dir = Path.GetFullPath("TestResults/M6BackgroundTransfer/screenshots");
            Directory.CreateDirectory(dir);
            foreach (var entry in new[]
            {
                (w: 1920, h: 1080, name: "mainmenu_transferred_1920x1080.png"),
                (w: 1280, h: 720,  name: "mainmenu_transferred_1280x720.png"),
                (w: 1440, h: 1080, name: "mainmenu_transferred_1440x1080.png")
            })
            {
                yield return CaptureMainMenuFrame(stage.StageCamera, controller.GetComponent<Canvas>(),
                    profileDoc.panelSettings, entry.w, entry.h, Path.Combine(dir, entry.name));
            }
        }

        [UnityTest]
        public IEnumerator Transitions_AuthToMainToAuth_AndHubToggle_MaintainCleanStageLifecycle()
        {
            // 1. AuthMenu: zero 3D stage.
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include), Is.Empty);
            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include), Is.Empty);

            // 2. AuthMenu -> MainMenu: initializes transferred 3D stage (graphical) or skips (headless).
            ClientAccountRuntime.EnsureForMenu().Store.EnterGuestMode();
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include), Is.Empty);
                var forced = MainMenuBackgroundStage.TryCreateForScene(SceneManager.GetActiveScene(), hasGraphicsDevice: true);
                Assert.That(forced, Is.Not.Null);
                forced.SetStageActive(false);
                Assert.That(forced.IsStageVisible, Is.False);
                forced.SetStageActive(true);
                Assert.That(forced.IsStageVisible, Is.True);
            }
            else
            {
                var stages = Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include);
                Assert.That(stages.Length, Is.EqualTo(1));
                var controller = Object.FindAnyObjectByType<MainMenuController>();
                controller.SetPreviewCameraActive(false);
                Assert.That(stages[0].IsStageVisible, Is.False);
                controller.SetPreviewCameraActive(true);
                Assert.That(stages[0].IsStageVisible, Is.True);
                Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include).Length, Is.EqualTo(1));
            }

            // 3. MainMenu -> AuthMenu: tears down MainMenu stage cleanly; AuthMenu stays static with zero 3D stage.
            var ownedMesh = Object.FindAnyObjectByType<MainMenuBackgroundStage>()?.transform.Find("MainMenuIslandTerrain")?.GetComponent<MeshFilter>()?.sharedMesh;
            yield return SceneManager.LoadSceneAsync("AuthMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;

            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include), Is.Empty);
            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include), Is.Empty);
            if (ownedMesh != null) Assert.That(ownedMesh == null, Is.True, "MainMenu owned terrain mesh must be destroyed on scene unload.");

            // 4. Repeat MainMenu -> AuthMenu to confirm zero duplicates or leaks.
            ClientAccountRuntime.EnsureForMenu().Store.EnterGuestMode();
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            yield return null;
            if (ClientAccountRuntime.CanCreateAccountView)
                Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include).Length, Is.EqualTo(1));
        }

        private static IEnumerator CaptureUitkFrame(PanelSettings panelSettings, VisualElement root, int width, int height, string outputPath)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            rt.Create();
            var prevTarget = panelSettings.targetTexture;
            var prevClear = panelSettings.clearColor;
            var prevClearColor = panelSettings.colorClearValue;
            try
            {
                root.style.width = StyleKeyword.Auto;
                root.style.height = StyleKeyword.Auto;
                panelSettings.targetTexture = rt;
                panelSettings.clearColor = true;
                panelSettings.colorClearValue = new Color(0.063f, 0.098f, 0.137f, 1f);
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                var pixels = ReadRenderTexture(rt, width, height);
                UiTestPng.WritePng(outputPath, width, height, pixels);
                Assert.That(File.Exists(outputPath), Is.True);
            }
            finally
            {
                panelSettings.targetTexture = prevTarget;
                panelSettings.clearColor = prevClear;
                panelSettings.colorClearValue = prevClearColor;
                rt.Release();
                Object.Destroy(rt);
            }
        }

        private static IEnumerator CaptureMainMenuFrame(Camera stageCam, Canvas menuCanvas, PanelSettings profilePanel, int width, int height, string outputPath)
        {
            var camRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            var uiCamRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            var uitkRt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            camRt.Create(); uiCamRt.Create(); uitkRt.Create();

            var prevCamTarget = stageCam.targetTexture;
            var prevRenderMode = menuCanvas.renderMode;
            var prevWorldCam = menuCanvas.worldCamera;
            var prevPlaneDist = menuCanvas.planeDistance;
            var prevPanelTarget = profilePanel.targetTexture;
            var prevClear = profilePanel.clearColor;
            var prevClearColor = profilePanel.colorClearValue;

            var uiCamGo = new GameObject("TempUguiCaptureCam", typeof(Camera));
            var uiCam = uiCamGo.GetComponent<Camera>();
            uiCam.clearFlags = CameraClearFlags.SolidColor;
            uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            uiCam.cullingMask = 1 << 5;
            uiCam.orthographic = true;
            uiCam.nearClipPlane = 0.1f;
            uiCam.farClipPlane = 100f;
            uiCam.targetTexture = uiCamRt;

            try
            {
                menuCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                menuCanvas.worldCamera = uiCam;
                menuCanvas.planeDistance = 10f;
                profilePanel.targetTexture = uitkRt;
                profilePanel.clearColor = true;
                profilePanel.colorClearValue = Color.clear;

                yield return null;
                yield return null;
                Canvas.ForceUpdateCanvases();
                yield return new WaitForEndOfFrame();

                stageCam.targetTexture = camRt;
                stageCam.Render();
                stageCam.targetTexture = prevCamTarget;
                uiCam.Render();

                var bg = ReadRenderTexture(camRt, width, height);
                var ugui = ReadRenderTexture(uiCamRt, width, height);
                var uitk = ReadRenderTexture(uitkRt, width, height);
                var composited = new Color32[width * height];
                for (var i = 0; i < composited.Length; i++)
                {
                    var c = BlendOver(BlendOver(bg[i], ugui[i]), uitk[i]);
                    composited[i] = new Color32(c.r, c.g, c.b, 255);
                }
                UiTestPng.WritePng(outputPath, width, height, composited);
                Assert.That(File.Exists(outputPath), Is.True);
            }
            finally
            {
                stageCam.targetTexture = prevCamTarget;
                menuCanvas.renderMode = prevRenderMode;
                menuCanvas.worldCamera = prevWorldCam;
                menuCanvas.planeDistance = prevPlaneDist;
                profilePanel.targetTexture = prevPanelTarget;
                profilePanel.clearColor = prevClear;
                profilePanel.colorClearValue = prevClearColor;
                Object.Destroy(uiCamGo);
                camRt.Release(); uiCamRt.Release(); uitkRt.Release();
                Object.Destroy(camRt); Object.Destroy(uiCamRt); Object.Destroy(uitkRt);
            }
        }

        private static Color32 BlendOver(Color32 bg, Color32 fg)
        {
            var invA = 255 - fg.a;
            var r = fg.r + (bg.r * invA + 127) / 255;
            var g = fg.g + (bg.g * invA + 127) / 255;
            var b = fg.b + (bg.b * invA + 127) / 255;
            return new Color32((byte)(r > 255 ? 255 : r), (byte)(g > 255 ? 255 : g), (byte)(b > 255 ? 255 : b), 255);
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

    }

    internal static class UiTestPng
    {
        internal static void WritePng(string path, int width, int height, Color32[] pixels)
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
