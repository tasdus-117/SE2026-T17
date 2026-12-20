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
            TestAccount.Login(ClientAccountRuntime.EnsureForMenu());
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

            Assert.That(multi.colors, Is.EqualTo(single.colors));
            Assert.That(controller.GetComponentsInChildren<RectTransform>(true).Any(r => r.name == "NameplateAnchor" && r.gameObject.activeSelf), Is.False);
            Assert.That(controller.transform.Find("MenuCard/MenuHeader/IdentityPill"), Is.Not.Null);
            Assert.That(single.colors.normalColor, Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(tutorial.colors.normalColor, Is.EqualTo(PartyUiTheme.GoldenAmber));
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

            // On graphical runs use the exact stage initialized by MainMenuController.Start.
            var stage = Object.FindAnyObjectByType<MainMenuBackgroundStage>();
            Assert.That(MainMenuBackgroundStage.TryCreateForScene(scene, false), Is.Null);
            if (MainMenuBackgroundStage.ShouldCreateForCurrentRuntime()) Assert.That(stage, Is.Not.Null);
            else Assert.That(stage, Is.Null);
            stage = stage ?? MainMenuBackgroundStage.TryCreateForScene(scene, true);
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
                "MainMenu stage must render the production Island 02 + cliff submesh.");
            Assert.That(stage.transform.Find("MainMenuPropTree"), Is.Null);
            Assert.That(stage.transform.Find("MainMenuPropRock"), Is.Null);

            var assets = AuthMenuStageAssets.LoadOrNull();
            Assert.That(assets, Is.Not.Null);
            Assert.That(terrain.sharedMesh.name, Is.EqualTo("ArenaTerrainIsland_1"));
            var materials = terrain.GetComponent<MeshRenderer>().sharedMaterials;
            Assert.That(materials[0].name, Is.EqualTo("ArenaIsland2_Sandstone"));
            Assert.That(materials[0].GetTexture("_BaseMap"), Is.Not.Null);
            Assert.That(materials[0].GetTexture("_DetailNormalMap"), Is.Not.Null);
            Assert.That(materials[0].IsKeywordEnabled("_DETAIL_MULX2"), Is.True);
            var distant = stage.SharedAtmosphere.transform.Find("DistantIslands/FloatingIslands").GetComponent<MeshFilter>().sharedMesh;
            Assert.That(distant.colors.Length, Is.EqualTo(distant.vertexCount), "Use the production vertex-colored island mesh.");
            var waterfall = stage.SharedAtmosphere.transform.Find("DistantIslands/DistantWaterfalls").GetComponent<MeshRenderer>();
            Assert.That(waterfall.sharedMaterial.GetFloat("_ScrollSpeed"), Is.EqualTo(0.17f).Within(0.001f));
            var names = new[] { "MainMenuHeroBean", "MainMenuCompanionBean", "MainMenuDinoBean", "MainMenuOtterBean" };
            var species = new[] { "Corgi", "Cat", "Dino", "Otter" };
            var bodies = new SkinnedMeshRenderer[4];
            for (var i = 0; i < names.Length; i++)
            {
                var bean = stage.transform.Find(names[i]);
                Assert.That(bean, Is.Not.Null);
                Assert.That(bean.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
                var visible = bean.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => r.enabled).ToArray();
                Assert.That(visible, Has.Length.EqualTo(1), bean.name);
                Assert.That(visible[0].transform.IsChildOf(bean.Find(species[i])), Is.True, bean.name);
                var source = assets.BeanPrefab.transform.Find(species[i]).GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.That(visible[0].sharedMesh, Is.EqualTo(source.sharedMesh));
                Assert.That(visible[0].sharedMaterials, Is.EqualTo(source.sharedMaterials), species[i]);
                // The legacy registry has Lavender and Cream reversed relative to production slots.
                var slotMaterial = assets.BeanSlotMaterials[i < 2 ? i : 5 - i];
                Assert.That(bean.GetComponentsInChildren<Renderer>(true).Any(r => r.sharedMaterial == slotMaterial), Is.True, species[i]);
                bodies[i] = visible[0];
            }
            Assert.That(stage.GetComponentsInChildren<SkinnedMeshRenderer>().Count(r => r.enabled), Is.EqualTo(4));
            var sun = stage.transform.Find("MainMenuKeyLight").GetComponent<Light>();
            Assert.That(sun.intensity, Is.EqualTo(2f));
            Assert.That(sun.useColorTemperature, Is.True);
            Assert.That(sun.colorTemperature, Is.EqualTo(5000f));
            Assert.That(sun.shadowStrength, Is.EqualTo(1f));
            Assert.That(stage.GetComponentsInChildren<LODGroup>(true), Is.Empty, "Production characters use their skinned meshes directly.");
            var camera = stage.StageCamera;
            var cameraData = camera.GetComponent("UniversalAdditionalCameraData");
            Assert.That(cameraData, Is.Not.Null);
            Assert.That(cameraData.GetType().GetProperty("renderPostProcessing").GetValue(cameraData), Is.True);
            var volume = scene.GetRootGameObjects().Single(go => go.name == "Global Volume").GetComponent("Volume");
            Assert.That(volume, Is.Not.Null);
            var sharedProfile = volume.GetType().GetField("sharedProfile").GetValue(volume) as ScriptableObject;
            Assert.That(sharedProfile, Is.Not.Null);
            Assert.That(sharedProfile.name, Is.EqualTo("SampleSceneProfile"));
            var bake = new Mesh();
            try
            {
                foreach (var aspect in new[] { 4f / 3f, 16f / 9f, 1366f / 768f, 3440f / 1440f })
                {
                    camera.aspect = aspect;
                    yield return null;
                    var heads = new Vector2[bodies.Length];
                    var faces = new Vector3[bodies.Length];
                    var meshes = new Vector3[bodies.Length][];
                    var triangles = new int[bodies.Length][];
                    for (var i = 0; i < bodies.Length; i++)
                    {
                        var body = bodies[i];
                        body.BakeMesh(bake, false);
                        var points = bake.vertices.Select(v => body.transform.position + body.transform.rotation * v).ToArray();
                        meshes[i] = points;
                        triangles[i] = bake.triangles;
                        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
                        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
                        foreach (var point in points)
                        {
                            var screen = camera.WorldToViewportPoint(point);
                            Assert.That(screen.z, Is.GreaterThan(0f), species[i]);
                            min = Vector2.Min(min, screen);
                            max = Vector2.Max(max, screen);
                        }
                        var head = body.bones.Single(b => b.name == "mixamorig:Head");
                        var headTop = head.Find("mixamorig:HeadTop_End");
                        faces[i] = headTop != null ? Vector3.Lerp(head.position, headTop.position, 0.45f) : head.position;
                        heads[i] = camera.WorldToViewportPoint(faces[i]);
                        var clearance = MeasureGroundClearance(body, bake, terrain);
                        Debug.Log($"R02 {aspect:F3} {species[i]}: x={min.x:F3}..{max.x:F3}, y={min.y:F3}..{max.y:F3}, height={max.y-min.y:F3}, head={heads[i]}, sole={clearance:F4} m");
                        Assert.That(stage.transform.Find(names[i]).localScale, Is.EqualTo(Vector3.one), species[i]);
                        Assert.That(clearance, Is.InRange(-0.005f, 0.012f), species[i]);
                        if (Mathf.Abs(aspect - 16f / 9f) < 0.001f)
                            Assert.That(max.y - min.y, Is.InRange(i == 0 || i == 3 ? 0.40f : 0.32f, i == 0 || i == 3 ? 0.45f : 0.38f), species[i]);
                        Assert.That(min.x, Is.GreaterThan(0.38f), $"{species[i]}: left menu at {aspect}");
                        Assert.That(max.x, Is.LessThan(1f), $"{species[i]}: screen edge at {aspect}");
                        Assert.That(min.y, Is.GreaterThan(0f), $"{species[i]}: bottom edge at {aspect}");
                        Assert.That(max.y, Is.LessThan(0.86f), $"{species[i]}: account header at {aspect}");
                    }
                    if (Mathf.Abs(aspect - 16f / 9f) < 0.001f)
                    {
                        for (var i = 0; i < heads.Length; i++)
                        for (var j = i + 1; j < heads.Length; j++)
                            Assert.That(Vector2.Scale(heads[i] - heads[j], new Vector2(aspect, 1f)).magnitude, Is.GreaterThan(0.14f), $"Projected heads {species[i]} and {species[j]}");
                        for (var i = 0; i < faces.Length; i++)
                        for (var j = 0; j < faces.Length; j++)
                        {
                            if (i == j) continue;
                            Assert.That(OccludesFace(camera.transform.position, faces[i], meshes[j], triangles[j]), Is.False, $"{species[j]} blocks the face of {species[i]}");
                        }
                    }
                    // The cached contact heights must still keep the soles on the mesh across idle yaw extrema and intermediate samples.
                    yield return null;
                    for (var i = 0; i < bodies.Length; i++)
                    {
                        bodies[i].BakeMesh(bake, false);
                        Assert.That(MeasureGroundClearance(bodies[i], bake, terrain), Is.InRange(-0.005f, 0.012f), species[i]);
                    }
                    if (Mathf.Abs(aspect - 16f / 9f) < 0.001f)
                    {
                        var actorsField = typeof(MainMenuBackgroundStage).GetField("idleActors", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var list = (System.Collections.IList)actorsField.GetValue(stage);
                        var actorType = list[0].GetType();
                        var baseRotField = actorType.GetField("BaseRotation");
                        var groundYField = actorType.GetField("GroundY");
                        var leftYField = actorType.GetField("LeftGroundY");
                        var rightYField = actorType.GetField("RightGroundY");
                        var swayField = actorType.GetField("SwayDegrees");
                        var targetField = actorType.GetField("Target");
                        foreach (var wave in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
                        {
                            for (var i = 0; i < bodies.Length; i++)
                            {
                                var a = list[i];
                                var target = (Transform)targetField.GetValue(a);
                                var gY = (float)groundYField.GetValue(a);
                                var lY = (float)leftYField.GetValue(a);
                                var rY = (float)rightYField.GetValue(a);
                                var sway = (float)swayField.GetValue(a);
                                var baseRot = (Quaternion)baseRotField.GetValue(a);
                                var pos = target.position;
                                pos.y = Mathf.Lerp(gY, wave < 0f ? lY : rY, Mathf.Abs(wave));
                                target.SetPositionAndRotation(pos, baseRot * Quaternion.Euler(0f, wave * sway, 0f));
                                bodies[i].BakeMesh(bake, false);
                                Assert.That(MeasureGroundClearance(bodies[i], bake, terrain), Is.InRange(-0.005f, 0.012f), $"{species[i]} wave={wave}");
                            }
                        }
                        // FIX-02 (R01-F01): failed placement preserves last valid pose/caches and guards projection against unplaced actors.
                        var triField = typeof(MainMenuBackgroundStage).GetField("terrainTriangles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var layoutMethod = typeof(MainMenuBackgroundStage).GetMethod("LayoutActors", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var projMethod = typeof(MainMenuBackgroundStage).GetMethod("TryProjectedBounds", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        var savedTris = (int[])triField.GetValue(stage);
                        var beforePositions = bodies.Select(b => b.transform.parent.parent.position).ToArray();
                        try
                        {
                            triField.SetValue(stage, System.Array.Empty<int>());
                            layoutMethod.Invoke(stage, null);
                            for (var i = 0; i < bodies.Length; i++)
                            {
                                var afterPos = bodies[i].transform.parent.parent.position;
                                Assert.That(afterPos, Is.EqualTo(beforePositions[i]), $"{species[i]} must preserve last valid placement on failed surface query.");
                                Assert.That(float.IsNaN(afterPos.y), Is.False, species[i]);
                            }
                            var unplaced = System.Activator.CreateInstance(actorType);
                            var args = new object[] { unplaced, default(Rect) };
                            Assert.That((bool)projMethod.Invoke(stage, args), Is.False, "TryProjectedBounds must reject unplaced/degenerate actor state.");
                        }
                        finally { triField.SetValue(stage, savedTris); }
                    }
                }
            }
            finally { camera.ResetAspect(); Object.Destroy(bake); }
        }

        private static bool OccludesFace(Vector3 origin, Vector3 face, Vector3[] vertices, int[] triangles)
        {
            var direction = (face - origin).normalized;
            var faceDistance = Vector3.Distance(origin, face);
            for (var i = 0; i < triangles.Length; i += 3)
            {
                var a = vertices[triangles[i]];
                var edge1 = vertices[triangles[i + 1]] - a;
                var edge2 = vertices[triangles[i + 2]] - a;
                var p = Vector3.Cross(direction, edge2);
                var determinant = Vector3.Dot(edge1, p);
                if (Mathf.Abs(determinant) < 0.000001f) continue;
                var fromA = origin - a;
                var u = Vector3.Dot(fromA, p) / determinant;
                if (u < 0f || u > 1f) continue;
                var q = Vector3.Cross(fromA, edge1);
                var v = Vector3.Dot(direction, q) / determinant;
                if (v < 0f || u + v > 1f) continue;
                var distance = Vector3.Dot(edge2, q) / determinant;
                if (distance > 0f && distance < faceDistance) return true;
            }
            return false;
        }

        private static float MeasureGroundClearance(SkinnedMeshRenderer body, Mesh baked, MeshFilter terrain)
        {
            var points = baked.vertices.Select(v => body.transform.position + body.transform.rotation * v).ToArray();
            var lowest = points.Min(v => v.y);
            var top = terrain.sharedMesh.vertices.Select(terrain.transform.TransformPoint).ToArray();
            var indices = terrain.sharedMesh.GetTriangles(0);
            var clearance = float.PositiveInfinity;
            foreach (var point in points.Where(v => v.y <= lowest + 0.10f))
            {
                var surface = float.NaN;
                for (var i = 0; i < indices.Length; i += 3)
                {
                    var a = top[indices[i]]; var b = top[indices[i + 1]]; var c = top[indices[i + 2]];
                    var denominator = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Mathf.Abs(denominator) < 0.000001f) continue;
                    var u = ((b.z - c.z) * (point.x - c.x) + (c.x - b.x) * (point.z - c.z)) / denominator;
                    var v = ((c.z - a.z) * (point.x - c.x) + (a.x - c.x) * (point.z - c.z)) / denominator;
                    if (u < -0.00001f || v < -0.00001f || u + v > 1.00001f) continue;
                    surface = u * a.y + v * b.y + (1f - u - v) * c.y;
                    break;
                }
                Assert.That(float.IsNaN(surface), Is.False, "Sole must be above the rendered top submesh.");
                clearance = Mathf.Min(clearance, point.y - surface);
            }
            return clearance;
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

            // Suspend on Hub open, resume on return â€” same stage instance preserved.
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
            var materials = stage.OwnedMaterials.ToArray();
            var textures = stage.OwnedTextures.ToArray();
            Object.Destroy(stage.gameObject);
            yield return null;

            Assert.That(stage == null, Is.True);
            Assert.That(env == null, Is.True);
            Assert.That(terrainMesh == null, Is.True);
            Assert.That(assets != null && assets.BeanPrefab != null && assets.BeanSlotMaterials[0] != null, Is.True);
            Assert.That(controller, Is.Not.Null);
            Assert.That(materials.All(m => m == null), Is.True);
            Assert.That(textures.All(t => t == null), Is.True);
            var recreated = MainMenuBackgroundStage.TryCreateForScene(scene, true);
            Assert.That(recreated.GetComponentsInChildren<SkinnedMeshRenderer>().Count(r => r.enabled), Is.EqualTo(4));
            Assert.That(Object.FindObjectsByType<MainMenuBackgroundStage>(FindObjectsInactive.Include), Has.Length.EqualTo(1));
            Assert.That(Object.FindObjectsByType<ArenaWorldEnvironment>(FindObjectsInactive.Include), Has.Length.EqualTo(1));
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
            Assert.That(nameField.isReadOnly, Is.True, "A missing service cannot save profile changes.");
            Assert.That(nameField.value, Is.EqualTo("Player"));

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
            }
            finally
            {
                if (settingsView != null) settingsView.Close();
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                Assert.That(bindings.TrySetBinding(jump, oldPath, out var error), Is.True, error);
                Assert.That(PlayerPrefs.HasKey("SmallArena.UI.Keybinds"), Is.EqualTo(hadPreference));
                Assert.That(PlayerPrefs.GetString("SmallArena.UI.Keybinds"), Is.EqualTo(savedPreference));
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
            }
        }

        private static IEnumerator CaptureMainMenuFrame(Camera stageCam, Canvas menuCanvas, PanelSettings profilePanel, VisualElement profileRoot,
            int width, int height, string outputPath)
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
                Assert.That(plate.worldBound.xMin, Is.GreaterThan(profileRoot.worldBound.center.x * 0.85f),
                    "Nameplate must stay on the right character showcase side, clear of the left navigation card.");
                Assert.That(plate.worldBound.xMax, Is.LessThanOrEqualTo(profileRoot.worldBound.xMax + 2f));
                Assert.That(plate.worldBound.yMax, Is.LessThanOrEqualTo(profileRoot.worldBound.yMax + 2f));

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
