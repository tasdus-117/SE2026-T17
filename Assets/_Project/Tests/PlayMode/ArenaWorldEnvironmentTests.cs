using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client.Presentation;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    public sealed class ArenaWorldEnvironmentTests
    {
        private const string ArenaScenePath = "Assets/_Project/Scenes/Arena_MVP.unity";
        private Scene loadedArena;

        [UnityTearDown]
        public IEnumerator CleanupLoadedScene()
        {
            if (loadedArena.IsValid() && loadedArena.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("ArenaWorldEnvironmentTests_Cleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(loadedArena);
                loadedArena = default;
            }
        }

        [UnityTest]
        public IEnumerator GraphicalClient_SpawnsWorldEnvironment_WithinTriangleAndAtmosphereBudgets()
        {
            yield return LoadArenaScene();

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);
            Assert.That(env.gameObject.name, Is.EqualTo("WorldEnvironment"));
            Assert.That(env.gameObject.scene, Is.EqualTo(loadedArena));
            Assert.That(env.Atmosphere, Is.Not.Null);

            // Idempotent: second call returns the existing scene instance.
            var duplicate = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(duplicate, Is.SameAs(env));

            var cloudOcean = env.transform.Find("CloudOcean/UpperBillows");
            var innerRing = env.transform.Find("CloudSystem/CumulusInner");
            var outerRing = env.transform.Find("CloudSystem/CumulusOuter");
            var distant = env.transform.Find("DistantIslands/FloatingIslands");
            Assert.That(cloudOcean, Is.Not.Null);
            Assert.That(innerRing, Is.Not.Null);
            Assert.That(outerRing, Is.Not.Null);
            Assert.That(distant, Is.Not.Null);

            var renderers = env.GetComponentsInChildren<MeshRenderer>(true);
            Assert.That(renderers.Length, Is.LessThanOrEqualTo(ArenaGlobalAtmosphere.RendererBudget));
            var totalTriangles = 0;
            foreach (var renderer in renderers)
            {
                var filter = renderer.GetComponent<MeshFilter>();
                Assert.That(filter, Is.Not.Null, renderer.name);
                Assert.That(filter.sharedMesh, Is.Not.Null, renderer.name);
                Assert.That(renderer.sharedMaterial, Is.Not.Null, renderer.name);
                Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off), renderer.name);
                Assert.That(renderer.receiveShadows, Is.False, renderer.name);
                totalTriangles += filter.sharedMesh.triangles.Length / 3;
            }

            Assert.That(totalTriangles, Is.GreaterThan(0));
            Assert.That(totalTriangles, Is.LessThanOrEqualTo(ArenaGlobalAtmosphere.TriangleBudget),
                $"ENV-02 triangle budget exceeded: {totalTriangles} > {ArenaGlobalAtmosphere.TriangleBudget}.");

            // CloudOcean sits well below ArenaTerrain.IslandBottomY (-2.2m) around -15m and -28m.
            var upperVerts = cloudOcean.GetComponent<MeshFilter>().sharedMesh.vertices;
            var deepVerts = env.transform.Find("CloudOcean/DeepAbyss").GetComponent<MeshFilter>().sharedMesh.vertices;
            Assert.That(upperVerts.Max(v => v.y), Is.LessThan((float)ArenaTerrain.IslandBottomY - 8f));
            Assert.That(deepVerts.Min(v => v.y), Is.LessThan(-24f));

            // Distant scenery sits far outside playable islands with 2 submeshes.
            var distantMesh = distant.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(distantMesh.subMeshCount, Is.EqualTo(2));
            foreach (var v in distantMesh.vertices)
            {
                var horizontalRadius = Mathf.Sqrt(v.x * v.x + v.z * v.z);
                Assert.That(horizontalRadius, Is.GreaterThan((float)ArenaTerrain.TotalHalfExtent + 45f));
            }

            // Runtime RenderSettings atmosphere tuning.
            Assert.That(RenderSettings.fog, Is.True);
            Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.Linear));
            Assert.That(RenderSettings.fogStartDistance, Is.EqualTo(ArenaGlobalAtmosphere.FogStartDistance).Within(0.01f));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(ArenaGlobalAtmosphere.FogEndDistance).Within(0.01f));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
            Assert.That(RenderSettings.skybox, Is.Not.Null);
            Assert.That(env.Atmosphere.OwnedMaterials, Contains.Item(RenderSettings.skybox));
            Assert.That(RenderSettings.sun, Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator GeneratedEnvironment_HasZeroPhysics_LayerZero_AndZeroLayer6Impact()
        {
            yield return LoadArenaScene();

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);

            var arenaGeometry = loadedArena.GetRootGameObjects().Single(o => o.name == "ArenaGeometry");
            Assert.That(env.transform.IsChildOf(arenaGeometry.transform), Is.False);

            foreach (var t in env.GetComponentsInChildren<Transform>(true))
            {
                Assert.That(t.gameObject.layer, Is.EqualTo(0), t.name);
                Assert.That(t.gameObject.name.StartsWith("Wall"), Is.False, t.name);
            }

            Assert.That(env.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Light>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Camera>(true), Is.Empty);

            var envLayer = LayerMask.NameToLayer("Environment");
            Assert.That(envLayer, Is.EqualTo(6));
            var geometryLayer6Colliders = arenaGeometry.GetComponentsInChildren<Collider>(true)
                .Count(c => c.gameObject.layer == envLayer);
            Assert.That(geometryLayer6Colliders, Is.EqualTo(1));

            foreach (var gap in ArenaTerrain.GapMidpoints)
            {
                Assert.That(Physics.Raycast(new Vector3((float)gap.X, 5f, (float)gap.Z), Vector3.down, 40f, 1 << envLayer),
                    Is.False, $"Jump gap ({gap.X},{gap.Z}) must remain open on Layer 6.");
            }
        }

        [UnityTest]
        public IEnumerator ArenaSky_HasSeparatedIslandsAndCascadesAboveRollingClouds()
        {
            yield return LoadArenaScene();
            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Mesh MeshAt(string path) => env.transform.Find(path).GetComponent<MeshFilter>().sharedMesh;

            // Measure distinct silhouettes from arena center, including the wrap around +/-180 degrees.
            var islands = MeshAt("DistantIslands/FloatingIslands");
            var angles = islands.vertices.Select(v => Mathf.Atan2(v.z, v.x) * Mathf.Rad2Deg).OrderBy(a => a).ToArray();
            var gaps = angles.Zip(angles.Skip(1).Concat(new[] { angles[0] + 360f }), (a, b) => b - a).ToArray();
            Assert.That(gaps.Count(g => g > 8f), Is.InRange(6, 10), "Leave open sky between the distant islands.");
            Assert.That(gaps.Max(), Is.LessThan(75f), "Keep islands visible around the arena.");
            var ocean = MeshAt("CloudOcean/UpperBillows");
            Assert.That(ocean.bounds.size.y, Is.GreaterThan(4f), "Vary the elevation of the cloud banks.");
            var falls = MeshAt("DistantIslands/DistantWaterfalls");
            Assert.That(falls.bounds.min.y, Is.LessThan(ocean.bounds.center.y));
            Assert.That(falls.bounds.max.y, Is.GreaterThan(5f));
        }

        [UnityTest]
        public IEnumerator DriftingClouds_RotateAcrossFrames_WithoutThrowing()
        {
            yield return LoadArenaScene();

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);

            var innerRing = env.transform.Find("CloudSystem/CumulusInner");
            var outerRing = env.transform.Find("CloudSystem/CumulusOuter");
            var innerYawBefore = innerRing.localEulerAngles.y;
            var outerYawBefore = outerRing.localEulerAngles.y;
            var cirrus = env.transform.Find("CloudSystem/CirrusStreaks");
            var cirrusYawBefore = cirrus.localEulerAngles.y;

            var elapsed = 0f;
            var deadline = Time.realtimeSinceStartup + 2f;
            while (elapsed < 0.25f && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                elapsed += Time.deltaTime;
            }

            Assert.That(elapsed, Is.GreaterThanOrEqualTo(0.25f));
            var innerDelta = Mathf.DeltaAngle(innerYawBefore, innerRing.localEulerAngles.y);
            var outerDelta = Mathf.DeltaAngle(outerYawBefore, outerRing.localEulerAngles.y);
            Assert.That(innerDelta, Is.GreaterThan(0.05f));
            Assert.That(outerDelta, Is.GreaterThan(0.02f));
            Assert.That(innerDelta, Is.GreaterThan(outerDelta));
            var cirrusDelta = Mathf.DeltaAngle(cirrusYawBefore, cirrus.localEulerAngles.y);
            Assert.That(cirrusDelta, Is.Positive.And.LessThan(outerDelta));
        }

        [UnityTest]
        public IEnumerator SceneUnloadAndDestroy_FreesRuntimeResources_AndRestoresRenderSettings()
        {
            var testScene = SceneManager.CreateScene("ENV02_CleanupScene");
            SceneManager.SetActiveScene(testScene);
            yield return null;

            var baseline = CaptureRenderSettings();

            var env = ArenaWorldEnvironment.TryCreateForScene(testScene, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);
            Assert.That(env.Atmosphere, Is.Not.Null);

            var ownedMeshes = new List<Mesh>(env.Atmosphere.OwnedMeshes);
            var ownedMaterials = new List<Material>(env.Atmosphere.OwnedMaterials);
            var ownedTextures = new List<Texture>(env.Atmosphere.OwnedTextures);
            Assert.That(ownedMeshes.Count, Is.EqualTo(9));
            Assert.That(ownedMaterials.Count, Is.GreaterThanOrEqualTo(8));
            Assert.That(ownedTextures.Count, Is.EqualTo(2));
            Assert.That(RenderSettings.fog, Is.True);
            Assert.That(RenderSettings.skybox, Is.Not.SameAs(baseline.Skybox));

            var fallbackScene = SceneManager.CreateScene("ENV02_AfterCleanupScene");
            SceneManager.SetActiveScene(fallbackScene);
            yield return SceneManager.UnloadSceneAsync(testScene);
            yield return null;

            foreach (var mesh in ownedMeshes)
                Assert.That(mesh == null, Is.True, "Runtime mesh must be destroyed on scene unload.");
            foreach (var material in ownedMaterials)
                Assert.That(material == null, Is.True, "Runtime material must be destroyed on scene unload.");
            foreach (var texture in ownedTextures)
                Assert.That(texture == null, Is.True, "Runtime texture must be destroyed on scene unload.");

            AssertRenderSettingsEqual(baseline);
        }

        [UnityTest]
        public IEnumerator HeadlessGuard_SpawnsZeroVisuals_AndLeavesRenderSettingsUntouched()
        {
            Assert.That(ArenaWorldEnvironment.ShouldCreateForGraphicsDevice(GraphicsDeviceType.Null), Is.False);
#if !UNITY_SERVER
            Assert.That(ArenaWorldEnvironment.ShouldCreateForGraphicsDevice(GraphicsDeviceType.Direct3D11), Is.True);
#else
            Assert.That(ArenaWorldEnvironment.ShouldCreateForGraphicsDevice(GraphicsDeviceType.Direct3D11), Is.False);
#endif

            var headlessScene = SceneManager.CreateScene("ENV02_HeadlessScene");
            SceneManager.SetActiveScene(headlessScene);
            yield return null;

            var baseline = CaptureRenderSettings();
            var env = ArenaWorldEnvironment.TryCreateForScene(headlessScene, hasGraphicsDevice: false);
            Assert.That(env, Is.Null);
            Assert.That(headlessScene.GetRootGameObjects(), Is.Empty);
            AssertRenderSettingsEqual(baseline);

            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                yield return LoadArenaScene();
                var autoSpawned = loadedArena.GetRootGameObjects()
                    .SelectMany(o => o.GetComponentsInChildren<ArenaWorldEnvironment>(true))
                    .ToArray();
                Assert.That(autoSpawned, Is.Empty,
                    "Headless/-nographics runtime must never auto-spawn WorldEnvironment.");
            }
            else
            {
                var after = SceneManager.CreateScene("ENV02_HeadlessCleanup");
                SceneManager.SetActiveScene(after);
                yield return SceneManager.UnloadSceneAsync(headlessScene);
            }
        }

        private IEnumerator LoadArenaScene()
        {
            yield return SceneManager.LoadSceneAsync(ArenaScenePath, LoadSceneMode.Single);
            loadedArena = SceneManager.GetSceneByPath(ArenaScenePath);
            yield return null;
            Assert.That(loadedArena.IsValid() && loadedArena.isLoaded, Is.True);
            Physics.SyncTransforms();
        }

        private readonly struct RenderSettingsBaseline
        {
            public readonly Material Skybox;
            public readonly bool Fog;
            public readonly FogMode FogMode;
            public readonly Color FogColor;
            public readonly float FogStart;
            public readonly float FogEnd;
            public readonly float FogDensity;
            public readonly AmbientMode AmbientMode;
            public readonly Color AmbientSky;
            public readonly Color AmbientEquator;
            public readonly Color AmbientGround;

            public RenderSettingsBaseline(Material skybox, bool fog, FogMode fogMode, Color fogColor,
                float fogStart, float fogEnd, float fogDensity, AmbientMode ambientMode,
                Color ambientSky, Color ambientEquator, Color ambientGround)
            {
                Skybox = skybox;
                Fog = fog;
                FogMode = fogMode;
                FogColor = fogColor;
                FogStart = fogStart;
                FogEnd = fogEnd;
                FogDensity = fogDensity;
                AmbientMode = ambientMode;
                AmbientSky = ambientSky;
                AmbientEquator = ambientEquator;
                AmbientGround = ambientGround;
            }
        }

        private static RenderSettingsBaseline CaptureRenderSettings() => new RenderSettingsBaseline(
            RenderSettings.skybox,
            RenderSettings.fog,
            RenderSettings.fogMode,
            RenderSettings.fogColor,
            RenderSettings.fogStartDistance,
            RenderSettings.fogEndDistance,
            RenderSettings.fogDensity,
            RenderSettings.ambientMode,
            RenderSettings.ambientSkyColor,
            RenderSettings.ambientEquatorColor,
            RenderSettings.ambientGroundColor);

        private static void AssertRenderSettingsEqual(RenderSettingsBaseline expected)
        {
            Assert.That(RenderSettings.skybox, Is.SameAs(expected.Skybox));
            Assert.That(RenderSettings.fog, Is.EqualTo(expected.Fog));
            Assert.That(RenderSettings.fogMode, Is.EqualTo(expected.FogMode));
            Assert.That(RenderSettings.fogColor, Is.EqualTo(expected.FogColor));
            Assert.That(RenderSettings.fogStartDistance, Is.EqualTo(expected.FogStart).Within(0.001f));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(expected.FogEnd).Within(0.001f));
            Assert.That(RenderSettings.fogDensity, Is.EqualTo(expected.FogDensity).Within(0.001f));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(expected.AmbientMode));
            Assert.That(RenderSettings.ambientSkyColor, Is.EqualTo(expected.AmbientSky));
            Assert.That(RenderSettings.ambientEquatorColor, Is.EqualTo(expected.AmbientEquator));
            Assert.That(RenderSettings.ambientGroundColor, Is.EqualTo(expected.AmbientGround));
        }
    }
}
