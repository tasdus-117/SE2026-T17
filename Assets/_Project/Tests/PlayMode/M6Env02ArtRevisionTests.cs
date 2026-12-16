#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.Presentation;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6Env02ArtRevisionTests
    {
        private const string ArenaScenePath = "Assets/_Project/Scenes/Arena_MVP.unity";
        private Scene loadedArena;

        [UnityTearDown]
        public IEnumerator CleanupScene()
        {
            if (loadedArena.IsValid() && loadedArena.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("M6Env02ArtRevision_Cleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(loadedArena);
                loadedArena = default;
            }
        }

        [UnityTest]
        public IEnumerator UpgradedSubsystems_SpawnWithValidCustomShadersAndPalette()
        {
            yield return LoadArena();

            var palette = ArenaEnvironmentPalette.LoadOrNull();
            Assert.That(palette, Is.Not.Null, "ArenaEnvironmentPalette.asset must exist in Resources/Environment.");
            Assert.That(palette.StylizedSkyShader, Is.Not.Null);
            Assert.That(palette.SoftCloudShader, Is.Not.Null);
            Assert.That(palette.CloudOceanShader, Is.Not.Null);
            Assert.That(palette.DistantMountainShader, Is.Not.Null);
            Assert.That(palette.WaterfallRibbonShader, Is.Not.Null);

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);
            Assert.That(env.gameObject.name, Is.EqualTo("WorldEnvironment"));
            Assert.That(env.Atmosphere, Is.Not.Null);

            Assert.That(env.transform.Find("CloudOcean/UpperBillows"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudOcean/DeepAbyss"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudSystem/CumulusInner"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudSystem/CumulusOuter"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudSystem/CirrusStreaks"), Is.Not.Null);
            Assert.That(env.transform.Find("HorizonMountains/MidRange"), Is.Not.Null);
            Assert.That(env.transform.Find("HorizonMountains/FarRange"), Is.Not.Null);
            Assert.That(env.transform.Find("DistantIslands/FloatingIslands"), Is.Not.Null);
            Assert.That(env.transform.Find("DistantIslands/DistantWaterfalls"), Is.Not.Null);

            Assert.That(RenderSettings.skybox, Is.Not.Null);
            Assert.That(RenderSettings.skybox.shader, Is.Not.Null);
            Assert.That(RenderSettings.skybox.shader.name, Is.EqualTo(ArenaEnvironmentPalette.StylizedSkyShaderName));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
            Assert.That(RenderSettings.fog, Is.True);
            Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.Linear));
            Assert.That(RenderSettings.fogStartDistance, Is.EqualTo(ArenaGlobalAtmosphere.FogStartDistance).Within(0.01f));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(ArenaGlobalAtmosphere.FogEndDistance).Within(0.01f));

            var renderers = env.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var r in renderers)
            {
                Assert.That(r.sharedMaterials, Is.Not.Empty, r.name);
                foreach (var mat in r.sharedMaterials)
                {
                    Assert.That(mat, Is.Not.Null, r.name);
                    Assert.That(mat.shader, Is.Not.Null, r.name);
                    Assert.That(mat.shader.name, Is.Not.EqualTo("Hidden/InternalErrorShader"), $"Pink error shader on {r.name}");
                }
            }
        }

        [UnityTest]
        public IEnumerator WorldEnvironment_EnforcesZeroPhysicsZeroNetworkIdentityLayerZeroAndLayer6Isolation()
        {
            yield return LoadArena();

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);

            Assert.That(env.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<NetworkIdentity>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Light>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Camera>(true), Is.Empty);

            var envLayer = LayerMask.NameToLayer("Environment");
            Assert.That(envLayer, Is.EqualTo(6));
            foreach (var t in env.GetComponentsInChildren<Transform>(true))
            {
                Assert.That(t.gameObject.layer, Is.EqualTo(0), t.name);
                Assert.That(t.gameObject.layer, Is.Not.EqualTo(envLayer), t.name);
            }

            var arenaGeometry = loadedArena.GetRootGameObjects().Single(o => o.name == "ArenaGeometry");
            Assert.That(arenaGeometry.GetComponentsInChildren<Collider>(true).Count(c => c.gameObject.layer == envLayer), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator WorldEnvironment_MeetsTriangleDrawCallVramAndDistantClearanceBudgets()
        {
            yield return LoadArena();

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            var renderers = env.GetComponentsInChildren<MeshRenderer>(true);
            var totalTris = 0;
            var totalDrawCalls = 0;

            foreach (var r in renderers)
            {
                var mf = r.GetComponent<MeshFilter>();
                Assert.That(mf, Is.Not.Null, r.name);
                Assert.That(mf.sharedMesh, Is.Not.Null, r.name);
                Assert.That(r.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off), r.name);
                Assert.That(r.receiveShadows, Is.False, r.name);
                totalTris += mf.sharedMesh.triangles.Length / 3;
                totalDrawCalls += mf.sharedMesh.subMeshCount;
            }

            // Verify distant islands and horizon mountains stay well outside >= 100m from origin.
            foreach (var path in new[] { "DistantIslands/FloatingIslands", "DistantIslands/DistantWaterfalls", "HorizonMountains/MidRange", "HorizonMountains/FarRange" })
            {
                var mesh = env.transform.Find(path).GetComponent<MeshFilter>().sharedMesh;
                foreach (var v in mesh.vertices)
                {
                    var dist = Mathf.Sqrt(v.x * v.x + v.z * v.z);
                    Assert.That(dist, Is.GreaterThanOrEqualTo(100f), $"{path} vertex at R={dist:F1}m must be >= 100m.");
                }
            }

            // Verify CloudOcean stays well below FallHeight (-5.0m).
            foreach (var path in new[] { "CloudOcean/UpperBillows", "CloudOcean/DeepAbyss" })
            {
                var mesh = env.transform.Find(path).GetComponent<MeshFilter>().sharedMesh;
                Assert.That(mesh.vertices.Max(v => v.y), Is.LessThan(-10f), $"{path} must stay below FallHeight.");
            }

            var vramBytes = 0L;
            foreach (var tex in env.Atmosphere.OwnedTextures)
                if (tex is Texture2D t2d)
                    vramBytes += (long)(t2d.width * t2d.height * 4 * 1.3333f); // RGBA32 + mipmap chain

            Debug.Log($"[ENV-02 ArtRevision Budget] TotalTris={totalTris}, Renderers={renderers.Length}, DrawCalls={totalDrawCalls}, TextureVRAM={vramBytes / (1024f * 1024f):F2}MB");
            Assert.That(totalTris, Is.GreaterThan(2000).And.LessThanOrEqualTo(ArenaGlobalAtmosphere.TriangleBudget));
            Assert.That(renderers.Length, Is.LessThanOrEqualTo(ArenaGlobalAtmosphere.RendererBudget));
            Assert.That(totalDrawCalls, Is.LessThanOrEqualTo(ArenaGlobalAtmosphere.RendererBudget));
            Assert.That(vramBytes, Is.LessThanOrEqualTo(4L * 1024L * 1024L));
        }

        [UnityTest]
        public IEnumerator RenderSettingsIncludingSun_RestoresCleanlyOnUnloadAndSceneTransition()
        {
            var testScene = SceneManager.CreateScene("M6Env02_RestoreTestScene");
            SceneManager.SetActiveScene(testScene);
            yield return null;

            var originalSkybox = RenderSettings.skybox;
            var originalSun = RenderSettings.sun;
            var originalFog = RenderSettings.fog;
            var originalAmbient = RenderSettings.ambientMode;

            var tempSunGo = new GameObject("TempSun");
            SceneManager.MoveGameObjectToScene(tempSunGo, testScene);
            var tempSun = tempSunGo.AddComponent<Light>();
            tempSun.type = LightType.Directional;

            var env = ArenaWorldEnvironment.TryCreateForScene(testScene, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);
            Assert.That(RenderSettings.sun, Is.SameAs(tempSun));
            Assert.That(RenderSettings.skybox, Is.Not.SameAs(originalSkybox));

            var nextScene = SceneManager.CreateScene("M6Env02_MainMenuSim");
            SceneManager.SetActiveScene(nextScene);
            yield return SceneManager.UnloadSceneAsync(testScene);
            yield return null;

            Assert.That(RenderSettings.skybox, Is.SameAs(originalSkybox));
            Assert.That(RenderSettings.sun, Is.SameAs(originalSun));
            Assert.That(RenderSettings.fog, Is.EqualTo(originalFog));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(originalAmbient));
        }

        [UnityTest]
        public IEnumerator HeadlessMode_SpawnsZeroVisualsAndLeavesRenderSettingsUntouched()
        {
            var headlessScene = SceneManager.CreateScene("M6Env02_HeadlessTest");
            SceneManager.SetActiveScene(headlessScene);
            yield return null;

            var prevSky = RenderSettings.skybox;
            var prevSun = RenderSettings.sun;
            var prevFog = RenderSettings.fog;

            var env = ArenaWorldEnvironment.TryCreateForScene(headlessScene, hasGraphicsDevice: false);
            Assert.That(env, Is.Null);
            Assert.That(headlessScene.GetRootGameObjects(), Is.Empty);
            Assert.That(RenderSettings.skybox, Is.SameAs(prevSky));
            Assert.That(RenderSettings.sun, Is.SameAs(prevSun));
            Assert.That(RenderSettings.fog, Is.EqualTo(prevFog));

            var cleanup = SceneManager.CreateScene("M6Env02_HeadlessAfter");
            SceneManager.SetActiveScene(cleanup);
            yield return SceneManager.UnloadSceneAsync(headlessScene);
        }

        private IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync(ArenaScenePath, LoadSceneMode.Single);
            loadedArena = SceneManager.GetSceneByPath(ArenaScenePath);
            yield return null;
            Assert.That(loadedArena.IsValid() && loadedArena.isLoaded, Is.True);
        }

        [Test]
        public void UpgradedBeanPrefab_HasSculptedHierarchyAccessories_AndZeroPhysics()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
            Assert.That(prefab, Is.Not.Null);
            Assert.That(prefab.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<NetworkIdentity>(true), Is.Empty);

            foreach (var path in new[]
            {
                "Body", "BellyPatch", "Ear0", "Ear1", "Curl", "CurlTip",
                "MiniPack/PackBody", "MiniPack/PackEmblem",
                "Face/Eye0/EyeRim", "Face/Eye1/EyeRim",
                "Face/Pupil0/CatchlightMain", "Face/Pupil1/CatchlightMain",
                "Face/Cheek0", "Face/Cheek1", "Face/SmileMesh", "Face/OneTooth",
                "Arm0", "Arm1", "Foot0", "Foot1", "WeaponSocket"
            })
            {
                Assert.That(prefab.transform.Find(path), Is.Not.Null, "Missing upgraded Bean visual part: " + path);
            }

            var slotColors = new System.Collections.Generic.HashSet<Color>();
            foreach (var slotName in new[] { "Mint", "Peach", "Cream", "Lavender" })
            {
                var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>($"Assets/_Project/Art/Bean/{slotName}.mat");
                Assert.That(mat, Is.Not.Null, slotName);
                Assert.That(mat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                slotColors.Add(mat.GetColor("_BaseColor"));
            }
            Assert.That(slotColors.Count, Is.EqualTo(4), "All 4 Bean slot materials must stay visually distinct.");

            foreach (var partPath in new[] { "Body", "Arm0", "Foot0" })
            {
                var mesh = prefab.transform.Find(partPath).GetComponent<MeshFilter>().sharedMesh;
                Assert.That(mesh, Is.Not.Null, partPath);
                Assert.That(mesh.vertexCount, Is.GreaterThan(0), partPath);
                Assert.That(mesh.triangles.Length, Is.GreaterThan(0), partPath);
                var verts = mesh.vertices;
                var norms = mesh.normals;
                var outwardSamples = 0;
                for (var i = 0; i < verts.Length; i++)
                {
                    if (verts[i].sqrMagnitude < 0.01f || Mathf.Abs(verts[i].y) > 0.45f) continue;
                    Assert.That(Vector3.Dot(norms[i], verts[i]), Is.GreaterThan(0.15f), $"{partPath} mesh normals must face outward.");
                    outwardSamples++;
                }
                Assert.That(outwardSamples, Is.GreaterThan(20), partPath);
            }

            // Verify SmileMesh sits strictly in front of the sculpted Body torso so it is never depth-occluded.
            var bodyTransform = prefab.transform.Find("Body");
            var bodyVerts = bodyTransform.GetComponent<MeshFilter>().sharedMesh.vertices;
            var maxBodyFrontZAtSmileBand = 0f;
            foreach (var bv in bodyVerts)
            {
                var p = bodyTransform.localPosition + Vector3.Scale(bv, bodyTransform.localScale);
                if (p.z > 0f && Mathf.Abs(p.x) <= 0.12f && p.y >= -0.28f && p.y <= -0.02f)
                    maxBodyFrontZAtSmileBand = Mathf.Max(maxBodyFrontZAtSmileBand, p.z);
            }
            var smileVerts = prefab.transform.Find("Face/SmileMesh").GetComponent<MeshFilter>().sharedMesh.vertices;
            Assert.That(smileVerts[0].z, Is.GreaterThan(maxBodyFrontZAtSmileBand + 0.005f),
                "Smile center must sit strictly in front of the sculpted Body front surface.");

            // Verify Curl tube normals point radially outward from its spline centerline.
            var curlMesh = prefab.transform.Find("Curl").GetComponent<MeshFilter>().sharedMesh;
            Assert.That(curlMesh, Is.Not.Null);
            const int curlSegments = 18;
            const int curlSides = 12;
            Assert.That(curlMesh.vertexCount, Is.EqualTo((curlSegments + 1) * curlSides));
            var curlVerts = curlMesh.vertices;
            var curlNorms = curlMesh.normals;
            for (var seg = 0; seg <= curlSegments; seg++)
            {
                var t = seg / (float)curlSegments;
                var center = new Vector3(0.30f * t * t, 0.66f + 0.62f * t - 0.34f * t * t, 0.02f * Mathf.Sin(t * Mathf.PI));
                for (var side = 0; side < curlSides; side++)
                {
                    var idx = seg * curlSides + side;
                    Assert.That(Vector3.Dot(curlNorms[idx], curlVerts[idx] - center), Is.GreaterThan(0.01f),
                        $"Curl vertex {idx} normal must face radially outward.");
                }
            }
        }

        [UnityTest]
        public IEnumerator UpgradedFiveIslands_HaveDistinctBiomeMapsNormalMapsAndZeroColliderRimDecor()
        {
            yield return LoadArena();

            var arenaGeometry = loadedArena.GetRootGameObjects().Single(o => o.name == "ArenaGeometry");
            var floor = arenaGeometry.transform.Find("Floor");
            Assert.That(floor, Is.Not.Null);

            var renderer = floor.GetComponent<MeshRenderer>();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(6));
            var baseMaps = new System.Collections.Generic.HashSet<Texture>();
            for (var i = 0; i < 5; i++)
            {
                var mat = renderer.sharedMaterials[i];
                Assert.That(mat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                var map = mat.GetTexture("_BaseMap");
                Assert.That(map, Is.Not.Null, $"Island {i} must have a procedural _BaseMap.");
                baseMaps.Add(map);
                Assert.That(mat.GetTexture("_DetailNormalMap"), Is.Not.Null, $"Island {i} must bind a detail normal map.");
            }
            Assert.That(baseMaps.Count, Is.EqualTo(5), "Each island must receive its own biome/rim procedural texture.");

            var cliffMat = renderer.sharedMaterials[5];
            Assert.That(cliffMat.GetTexture("_BaseMap"), Is.Not.Null);
            Assert.That(cliffMat.GetTexture("_BumpMap"), Is.Not.Null);

            var rimDecor = floor.Find("IslandRimDecor");
            Assert.That(rimDecor, Is.Not.Null, "Client islands must spawn decorative IslandRimDecor.");
            Assert.That(rimDecor.gameObject.layer, Is.EqualTo(0));
            Assert.That(rimDecor.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(rimDecor.GetComponent<MeshFilter>().sharedMesh.subMeshCount, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator TerrainTemplateMaterials_ExistInResourcesWithUrpLitKeywords_AndPreserveSharedTemplates()
        {
            var islandTemplate = Resources.Load<Material>(SmallArena.Networking.ArenaTerrainSurface.IslandTemplateResourcePath);
            var cliffTemplate = Resources.Load<Material>(SmallArena.Networking.ArenaTerrainSurface.CliffTemplateResourcePath);

            Assert.That(islandTemplate, Is.Not.Null, "ArenaTerrainIslandTemplate.mat must exist in Resources/Environment for standalone builds.");
            Assert.That(cliffTemplate, Is.Not.Null, "ArenaTerrainCliffTemplate.mat must exist in Resources/Environment for standalone builds.");

            Assert.That(islandTemplate.shader, Is.Not.Null);
            Assert.That(islandTemplate.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(islandTemplate.IsKeywordEnabled("_DETAIL_MULX2"), Is.True, "Island template must serialize _DETAIL_MULX2 so standalone builds keep detail variants.");
            Assert.That(islandTemplate.GetTexture("_DetailAlbedoMap"), Is.Not.Null);
            Assert.That(islandTemplate.GetTexture("_DetailNormalMap"), Is.Not.Null);
            Assert.That(islandTemplate.GetFloat("_DetailAlbedoMapScale"), Is.EqualTo(1f).Within(0.001f));

            Assert.That(cliffTemplate.shader, Is.Not.Null);
            Assert.That(cliffTemplate.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(cliffTemplate.IsKeywordEnabled("_NORMALMAP"), Is.True, "Cliff template must serialize _NORMALMAP so standalone builds keep normal-map variants.");
            Assert.That(cliffTemplate.GetTexture("_BumpMap"), Is.Not.Null);

            var islandDetailBefore = islandTemplate.GetTexture("_DetailAlbedoMap");
            var cliffBumpBefore = cliffTemplate.GetTexture("_BumpMap");

            yield return LoadArena();

            var arenaGeometry = loadedArena.GetRootGameObjects().Single(o => o.name == "ArenaGeometry");
            var floorRenderer = arenaGeometry.transform.Find("Floor").GetComponent<MeshRenderer>();
            for (var i = 0; i < 5; i++)
            {
                var mat = floorRenderer.sharedMaterials[i];
                Assert.That(mat, Is.Not.SameAs(islandTemplate), "Runtime island material must clone template rather than mutate shared asset.");
                Assert.That(mat.IsKeywordEnabled("_DETAIL_MULX2"), Is.True);
            }
            var cliffMat = floorRenderer.sharedMaterials[5];
            Assert.That(cliffMat, Is.Not.SameAs(cliffTemplate), "Runtime cliff material must clone template rather than mutate shared asset.");
            Assert.That(cliffMat.IsKeywordEnabled("_NORMALMAP"), Is.True);

            Assert.That(islandTemplate.GetTexture("_DetailAlbedoMap"), Is.SameAs(islandDetailBefore));
            Assert.That(cliffTemplate.GetTexture("_BumpMap"), Is.SameAs(cliffBumpBefore));
        }
    }
}
#endif
