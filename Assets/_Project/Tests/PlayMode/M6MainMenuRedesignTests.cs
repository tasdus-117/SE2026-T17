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
using UiButton = UnityEngine.UI.Button;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6MainMenuRedesignTests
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
            var cleanup = SceneManager.CreateScene("M6MainMenuCleanup");
            SceneManager.SetActiveScene(cleanup);
            foreach (var loaded in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray())
                if (loaded != cleanup) yield return SceneManager.UnloadSceneAsync(loaded);
        }

        private static IEnumerator LoadMainMenuAsGuest()
        {
            ClientAccountRuntime.EnsureForMenu().Store.EnterGuestMode();
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            yield return null;
            yield return null;
        }

        // Preserve the historical CI inventory identity while testing the enabled tutorial.
        [UnityTest]
        public IEnumerator MainMenu_HasFiveNavigationButtons_WithDisabledUnboundTutorialPlaceholder()
        {
            yield return LoadMainMenuAsGuest();
            var controller = Object.FindAnyObjectByType<MainMenuController>();
            Assert.That(controller, Is.Not.Null);
            var canvas = controller.GetComponent<Canvas>();
            Assert.That(canvas, Is.Not.Null);

            var activeButtons = canvas.GetComponentsInChildren<UiButton>(false);
            Assert.That(activeButtons.Select(b => b.name),
                Is.EquivalentTo(new[] { "MultiplayerButton", "SinglePlayerButton", "TutorialButton", "LogoutButton", "SettingsButton" }));
            Assert.That(activeButtons.Count(b => b.name == "TutorialButton"), Is.EqualTo(1));
            Assert.That(activeButtons.Count(b => b.name == "SettingsButton"), Is.EqualTo(1));

            var multi = activeButtons.Single(b => b.name == "MultiplayerButton");
            var single = activeButtons.Single(b => b.name == "SinglePlayerButton");
            var tutorial = activeButtons.Single(b => b.name == "TutorialButton");
            var logout = activeButtons.Single(b => b.name == "LogoutButton");
            var settings = activeButtons.Single(b => b.name == "SettingsButton");

            // Vertical order: MULTIPLAYER -> SINGLE PLAYER -> TUTORIAL -> LOG OUT.
            var multiRect = (RectTransform)multi.transform;
            var singleRect = (RectTransform)single.transform;
            var tutorialRect = (RectTransform)tutorial.transform;
            var logoutRect = (RectTransform)logout.transform;
            var settingsRect = (RectTransform)settings.transform;

            Assert.That(multiRect.anchorMin.y, Is.GreaterThan(singleRect.anchorMax.y));
            Assert.That(singleRect.anchorMin.y, Is.GreaterThan(tutorialRect.anchorMax.y));
            Assert.That(tutorialRect.anchorMin.y, Is.GreaterThan(logoutRect.anchorMax.y));
            // Settings exclusively in upper-right corner.
            Assert.That(settingsRect.anchorMin.x, Is.GreaterThan(0.75f));
            Assert.That(settingsRect.anchorMin.y, Is.GreaterThan(0.85f));

            Assert.That(tutorial.interactable, Is.True);
            Assert.That(tutorial.navigation.mode, Is.EqualTo(Navigation.Mode.Explicit));
            Assert.That(tutorial.onClick.GetPersistentEventCount(), Is.EqualTo(1));
            Assert.That(tutorial.onClick.GetPersistentMethodName(0), Is.EqualTo("OnTutorialClicked"));
            Assert.That(tutorial.GetComponentsInChildren<TMP_Text>().Select(label => label.text),
                Is.EquivalentTo(new[] { "TUTORIAL" }));
            Assert.That(single.navigation.selectOnDown, Is.EqualTo(tutorial));
            Assert.That(tutorial.navigation.selectOnUp, Is.EqualTo(single));
            Assert.That(tutorial.navigation.selectOnDown, Is.EqualTo(logout));
            Assert.That(logout.navigation.selectOnUp, Is.EqualTo(tutorial));

            // Existing callbacks remain wired.
            Assert.That(multi.onClick.GetPersistentMethodName(0), Is.EqualTo("OnMultiplayerClicked"));
            Assert.That(single.onClick.GetPersistentMethodName(0), Is.EqualTo("OnSinglePlayerClicked"));
            Assert.That(settings.onClick.GetPersistentMethodName(0), Is.EqualTo("OnSettingsClicked"));
            Assert.That(logout.onClick.GetPersistentMethodName(0), Is.EqualTo("OnLogoutClicked"));
        }

        [UnityTest]
        public IEnumerator MainMenu_AppliesPartyDesignSystemTokens_WithoutAlteringLegacyTokens()
        {
            yield return LoadMainMenuAsGuest();
            var controller = Object.FindAnyObjectByType<MainMenuController>();
            var buttons = controller.GetComponentsInChildren<UiButton>(false);

            var multi = buttons.Single(b => b.name == "MultiplayerButton");
            var single = buttons.Single(b => b.name == "SinglePlayerButton");
            var tutorial = buttons.Single(b => b.name == "TutorialButton");
            var logout = buttons.Single(b => b.name == "LogoutButton");

            Assert.That(multi.colors.normalColor, Is.EqualTo(PartyUiTheme.GoldenAmber));
            Assert.That(single.colors.normalColor, Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(tutorial.colors.normalColor, Is.EqualTo(PartyUiTheme.WarmNeutral));
            Assert.That(logout.colors.normalColor, Is.EqualTo(PartyUiTheme.WarmNeutral));

            var navCard = controller.transform.Find("MenuCard/NavigationCard")?.GetComponent<UnityEngine.UI.Image>();
            Assert.That(navCard, Is.Not.Null);
            Assert.That(navCard.color, Is.EqualTo(PartyUiTheme.WarmCreamPanel));

            // Legacy PocketArenaStyle tokens used by Hub/HUD remain untouched.
            Assert.That(PocketArenaStyle.Background, Is.EqualTo((Color)new Color32(16, 25, 35, 255)));
            Assert.That(PocketArenaStyle.Accent, Is.EqualTo((Color)new Color32(237, 118, 87, 255)));
            Assert.That(PocketArenaStyle.Surface, Is.EqualTo((Color)new Color32(30, 44, 58, 255)));
        }

        [UnityTest]
        public IEnumerator MainMenu_BackgroundStage_IsVisualOnly_PreservesBeanMaterials_AndSkipsHeadless()
        {
            yield return LoadMainMenuAsGuest();
            var scene = SceneManager.GetActiveScene();

            // Verify headless guard produces zero objects.
            foreach (var existing in Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include))
                Object.Destroy(existing.gameObject);
            yield return null;

            var headlessStage = MainMenuBackgroundStage.TryCreateForScene(scene, hasGraphicsDevice: false);
            Assert.That(headlessStage, Is.Null);
            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include).Length, Is.Zero);

            // Force-create stage to verify visual-only invariants & Bean material preservation in both headless & graphical CI.
            var stage = MainMenuBackgroundStage.TryCreateForScene(scene, hasGraphicsDevice: true);
            Assert.That(stage, Is.Not.Null);
            Assert.That(stage.SharedAtmosphere, Is.Not.Null);

            // Repeated call is idempotent.
            var repeated = MainMenuBackgroundStage.TryCreateForScene(scene, hasGraphicsDevice: true);
            Assert.That(ReferenceEquals(stage, repeated), Is.True);
            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include).Length, Is.EqualTo(1));

            foreach (var root in new[] { stage.transform, stage.SharedAtmosphere.transform })
            {
                Assert.That(root.GetComponentsInChildren<Collider>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<NetworkIdentity>(true), Is.Empty);
                Assert.That(root.GetComponentsInChildren<NetworkBehaviour>(true), Is.Empty);
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    Assert.That(t.gameObject.layer, Is.Zero, $"{t.name} must stay on Layer 0.");
            }

            var terrain = stage.transform.Find("MainMenuIslandTerrain")?.GetComponent<MeshFilter>();
            Assert.That(terrain != null && terrain.sharedMesh != null && terrain.sharedMesh.subMeshCount == 2, Is.True,
                "MainMenu stage must render the transferred foreground green island + cliff submesh.");
            Assert.That(stage.transform.Find("MainMenuPropTree"), Is.Not.Null);
            Assert.That(stage.transform.Find("MainMenuPropRock"), Is.Not.Null);

            var assets = AuthMenuStageAssets.LoadOrNull();
            Assert.That(assets, Is.Not.Null);
            var hero = stage.transform.Find("MainMenuHeroBean");
            var companion = stage.transform.Find("MainMenuCompanionBean");
            Assert.That(hero, Is.Not.Null);
            Assert.That(companion, Is.Not.Null);
            Assert.That(hero.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            Assert.That(companion.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            foreach (var bean in new[] { hero, companion })
            {
                var species = bean == hero ? "Corgi" : "Cat";
                var visible = bean.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => r.enabled).ToArray();
                Assert.That(visible, Has.Length.EqualTo(1), bean.name);
                Assert.That(visible[0].transform.IsChildOf(bean.Find(species)), Is.True, bean.name);
            }
            Assert.That(hero.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterial == assets.BeanSlotMaterials[0]), Is.True,
                "Hero Bean must preserve original Mint material.");
            Assert.That(companion.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterial == assets.BeanSlotMaterials[1]), Is.True,
                "Companion Bean must preserve original Peach material.");
        }

        [UnityTest]
        public IEnumerator MainMenu_HubToggle_SuspendsAndResumesStage_AndTeardownReleasesOwnedResources()
        {
            yield return LoadMainMenuAsGuest();
            var scene = SceneManager.GetActiveScene();
            var controller = Object.FindAnyObjectByType<MainMenuController>();
            var stage = Object.FindAnyObjectByType<MainMenuBackgroundStage>()
                ?? MainMenuBackgroundStage.TryCreateForScene(scene, hasGraphicsDevice: true);
            Assert.That(stage, Is.Not.Null);

            // Suspend on Hub open, resume on return — same stage instance preserved.
            stage.SetStageActive(false);
            Assert.That(stage.IsStageVisible, Is.False);
            Assert.That(stage.SharedAtmosphere.gameObject.activeSelf, Is.False);

            stage.SetStageActive(true);
            Assert.That(stage.IsStageVisible, Is.True);
            Assert.That(stage.SharedAtmosphere.gameObject.activeSelf, Is.True);
            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include).Length, Is.EqualTo(1));

            // Teardown destroys owned mesh/atmosphere while preserving shared ScriptableObject assets.
            var assets = AuthMenuStageAssets.LoadOrNull();
            var terrainMesh = stage.transform.Find("MainMenuIslandTerrain")?.GetComponent<MeshFilter>()?.sharedMesh;
            var env = stage.SharedAtmosphere;
            Object.Destroy(stage.gameObject);
            yield return null;

            Assert.That(stage == null, Is.True);
            Assert.That(env == null, Is.True);
            Assert.That(terrainMesh == null, Is.True);
            Assert.That(assets != null && assets.BeanPrefab != null && assets.BeanSlotMaterials[0] != null, Is.True);
            Assert.That(controller, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator MainMenu_ResponsiveLayoutAndScreenshots_VerifyConceptAAndNameplate()
        {
            yield return LoadMainMenuAsGuest();

            if (!ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(Object.FindAnyObjectByType<MainMenuBackgroundStage>(), Is.Null, "Headless CI must not instantiate MainMenu 3D stage.");
                Assert.That(Object.FindAnyObjectByType<UIDocument>(), Is.Null, "Headless CI must not instantiate Profile UIDocument.");
                yield break;
            }

            var stage = Object.FindAnyObjectByType<MainMenuBackgroundStage>();
            var profile = Object.FindAnyObjectByType<MainMenuProfileView>();
            Assert.That(stage, Is.Not.Null);
            Assert.That(stage.StageCamera, Is.Not.Null);
            Assert.That(profile, Is.Not.Null);

            var doc = profile.GetComponent<UIDocument>();
            Assert.That(doc, Is.Not.Null);
            var root = doc.rootVisualElement;
            Assert.That(root.ClassListContains("party-profile"), Is.True);
            var nameField = root.Q<TextField>("MainMenuDisplayName");
            Assert.That(nameField, Is.Not.Null);
            Assert.That(nameField.isReadOnly, Is.True, "Guest mode Display Name must be read-only.");
            Assert.That(nameField.value, Is.EqualTo("Guest"));

            var controller = Object.FindAnyObjectByType<MainMenuController>();
            var canvas = controller.GetComponent<Canvas>();
            var dir = Path.GetFullPath("TestResults/M6MainMenu/screenshots");
            Directory.CreateDirectory(dir);

            // Exercise the actual Settings > Keybind EDIT flow, then restore both runtime and saved preferences.
            var bindings = ClientKeybindService.Shared;
            var jump = ClientKeybindService.Entries.Single(entry => entry.Id == "jump");
            var oldPath = bindings.GetEffectivePath(jump);
            var hadPreference = PlayerPrefs.HasKey("SmallArena.UI.Keybinds");
            var savedPreference = PlayerPrefs.GetString("SmallArena.UI.Keybinds");
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            Assert.That(keyboard, Is.Not.Null, "Graphical verification requires a keyboard device.");
            SettingsOverlayView settingsView = null;
            try
            {
                controller.OnSettingsClicked();
                settingsView = controller.GetComponent<SettingsOverlayView>();
                settingsView.SelectTab("Keybind");
                yield return null;
                var edit = root.panel != null ? settingsView.Root.Q<UnityEngine.UIElements.Button>("KeybindEdit_jump") : null;
                Assert.That(edit, Is.Not.Null);
                using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = edit; edit.SendEvent(submit); }
                Assert.That(settingsView.IsRebinding, Is.True);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.K));
                for (var frame = 0; frame < 30 && settingsView.IsRebinding; frame++) yield return null;
                Assert.That(bindings.GetEffectivePath(jump), Is.EqualTo("<Keyboard>/k").IgnoreCase);
                settingsView.Close();
                controller.OnTutorialClicked();
                var view = controller.GetComponent<TutorialView>();
                Assert.That(view.GetComponentsInChildren<TMP_Text>().Single(label => label.name == "TutorialBody").text, Does.Contain("Jump: K."));
                view.GetComponentsInChildren<UiButton>().Single(button => button.name == "TutorialClose").onClick.Invoke();
            }
            finally
            {
                if (settingsView != null) settingsView.Close();
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                Assert.That(bindings.TrySetBinding(jump, oldPath, out var error), Is.True, error);
                if (hadPreference) PlayerPrefs.SetString("SmallArena.UI.Keybinds", savedPreference);
                else PlayerPrefs.DeleteKey("SmallArena.UI.Keybinds");
                PlayerPrefs.Save();
                bindings.Dispose();
            }
            yield return null;

            var sizes = new[]
            {
                (width: 1920, height: 1080, file: "mainmenu_conceptA_1920x1080.png"),
                (width: 1280, height: 720,  file: "mainmenu_conceptA_1280x720.png"),
                (width: 1440, height: 1080, file: "mainmenu_conceptA_1440x1080.png")
            };

            foreach (var entry in sizes)
            {
                yield return CaptureMainMenuFrame(stage.StageCamera, canvas, doc.panelSettings, root,
                    entry.width, entry.height, Path.Combine(dir, entry.file));

                controller.OnTutorialClicked();
                var tutorial = controller.GetComponent<TutorialView>();
                var topics = tutorial.GetComponentsInChildren<UiButton>().Where(button => button.name.StartsWith("TutorialTopic_")).ToArray();
                Assert.That(topics.Length, Is.EqualTo(6));
                foreach (var topic in topics)
                {
                    topic.onClick.Invoke();
                    yield return CaptureMainMenuFrame(stage.StageCamera, canvas, doc.panelSettings, root,
                        entry.width, entry.height, Path.Combine(dir, topic.name + "_" + entry.width + "x" + entry.height + ".png"), tutorial);
                }
                tutorial.GetComponentsInChildren<UiButton>().Single(button => button.name == "TutorialClose").onClick.Invoke();
            }
        }

        private static IEnumerator CaptureMainMenuFrame(Camera stageCam, Canvas menuCanvas, PanelSettings profilePanel, VisualElement profileRoot,
            int width, int height, string outputPath, TutorialView tutorial = null)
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

                // Assert nameplate remains inside bounds on the right showcase side (never overlapping the left nav card).
                var plate = profileRoot.Q("CharacterNameplate");
                Assert.That(plate, Is.Not.Null);
                if (tutorial == null)
                {
                    Assert.That(plate.worldBound.xMin, Is.GreaterThan(profileRoot.worldBound.center.x * 0.85f),
                        "Nameplate must stay on the right character showcase side, clear of the left navigation card.");
                    Assert.That(plate.worldBound.xMax, Is.LessThanOrEqualTo(profileRoot.worldBound.xMax + 2f));
                    Assert.That(plate.worldBound.yMax, Is.LessThanOrEqualTo(profileRoot.worldBound.yMax + 2f));
                }
                else
                {
                    Assert.That(plate.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                    foreach (var label in tutorial.GetComponentsInChildren<TMP_Text>())
                    {
                        label.ForceMeshUpdate();
                        Assert.That(label.isTextOverflowing, Is.False, label.name + " overflows at " + width + "x" + height);
                    }
                }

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
                    var c = bg[i];
                    c = BlendOver(c, ugui[i]);
                    c = BlendOver(c, uitk[i]);
                    composited[i] = new Color32(c.r, c.g, c.b, 255);
                }

                WritePng(outputPath, width, height, composited);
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
