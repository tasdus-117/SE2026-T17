using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.Presentation
{
    /// <summary>Builds and owns the stylized semi-realistic global skybox, fog, lighting, soft cloud system, horizon mountains, distant islands with waterfalls, and undulating cloud ocean.</summary>
    [DisallowMultipleComponent]
    public sealed class ArenaGlobalAtmosphere : MonoBehaviour
    {
        public const float FogStartDistance = 70f;
        public const float FogEndDistance = 650f;
        public const int TriangleBudget = 35000;
        public const int RendererBudget = 22;

        private readonly List<Mesh> ownedMeshes = new List<Mesh>(10);
        private readonly List<Material> ownedMaterials = new List<Material>(10);
        private readonly List<Texture> ownedTextures = new List<Texture>(2);

        public IReadOnlyList<Mesh> OwnedMeshes => ownedMeshes;
        public IReadOnlyList<Material> OwnedMaterials => ownedMaterials;
        public IReadOnlyList<Texture> OwnedTextures => ownedTextures;

#if !UNITY_SERVER
        private const float InnerCloudDriftDegPerSec = 0.38f;
        private const float OuterCloudDriftDegPerSec = 0.22f;
        private const float CirrusDriftDegPerSec = 0.14f;

        // Atmospheric daylight & fog tokens (bright stylized party-brawler daylight)
        private static readonly Color FogHorizonColor = new Color32(203, 231, 248, 255);    // #CBE7F8
        private static readonly Color AmbientSky = new Color32(214, 236, 255, 255);         // #D6ECFF
        private static readonly Color AmbientEquator = new Color32(184, 210, 232, 255);     // #B8D2E8
        private static readonly Color AmbientGround = new Color32(82, 99, 126, 255);        // #52637E

        // Skybox palette
        private static readonly Color SkyZenith = new Color32(30, 124, 245, 255);           // #1E7CF5
        private static readonly Color SkyMid = new Color32(105, 204, 249, 255);             // #69CCF9
        private static readonly Color SkyHorizon = new Color32(230, 246, 255, 255);         // #E6F6FF
        private static readonly Color SkyWarmScatter = new Color32(255, 240, 194, 255);     // #FFF0C2
        private static readonly Color SkyVoidMid = new Color32(59, 83, 120, 255);           // #3B5378
        private static readonly Color SkyVoidDeep = new Color32(29, 39, 77, 255);           // #1D274D
        private static readonly Color SunDiscColor = new Color32(255, 250, 233, 255);       // #FFFAE9
        private static readonly Color SkyCloudWisp = new Color32(254, 253, 246, 255);       // #FEFDF6

        // Soft cloud palette
        private static readonly Color CloudSunTop = new Color32(255, 253, 245, 255);        // #FFFDF5
        private static readonly Color CloudMidtone = new Color32(220, 235, 250, 255);       // #DCEBFA
        private static readonly Color CloudUnderside = new Color32(142, 168, 203, 255);     // #8EA8CB
        private static readonly Color CloudRimGlow = new Color32(255, 246, 216, 255);       // #FFF6D8

        // Cloud ocean palette
        private static readonly Color OceanUpperCrest = new Color32(250, 253, 255, 255);
        private static readonly Color OceanUpperMid = new Color32(185, 220, 244, 255);
        private static readonly Color OceanUpperTrough = new Color32(107, 142, 184, 255);
        private static readonly Color OceanDeepCrest = new Color32(124, 157, 196, 255);
        private static readonly Color OceanDeepMid = new Color32(60, 84, 130, 255);
        private static readonly Color OceanDeepTrough = new Color32(30, 43, 82, 255);       // #1E2B52

        private static readonly Vector3[] SubdivIcoVerts;
        private static readonly int[] SubdivIcoTris;

        private struct RenderSettingsSnapshot
        {
            public Material Skybox;
            public Light Sun;
            public bool Fog;
            public FogMode FogMode;
            public Color FogColor;
            public float FogStart;
            public float FogEnd;
            public float FogDensity;
            public AmbientMode AmbientMode;
            public Color AmbientSky;
            public Color AmbientEquator;
            public Color AmbientGround;
        }

        private static ArenaGlobalAtmosphere activeOwner;
        private static SceneHandle activeOwnerSceneHandle;

        private bool built;
        private bool arena;
        private bool hasSnapshot;
        private SceneHandle owningSceneHandle;
        private RenderSettingsSnapshot previousSettings;
        private Material appliedSkybox;
        private ArenaEnvironmentPalette palette;
        private Vector3 cachedSunDirection = new Vector3(0.321f, 0.766f, -0.557f);
        private Texture2D sharedNoiseTexture;
        private Texture2D sharedCloudPuffTexture;

        private Transform cumulusInnerTransform;
        private Transform cumulusOuterTransform;
        private Transform cirrusTransform;
        private float cumulusInnerYawDeg;
        private float cumulusOuterYawDeg;
        private float cirrusYawDeg;

        static ArenaGlobalAtmosphere()
        {
            BuildSubdividedIcosphere(out SubdivIcoVerts, out SubdivIcoTris);
        }

        internal static void ResetStaticState()
        {
            activeOwner = null;
            activeOwnerSceneHandle = default;
        }

        public void Build()
        {
            if (built) return;
            built = true;
            arena = gameObject.scene.name == ArenaWorldEnvironment.ArenaSceneName || gameObject.scene.name == "MainMenu";

            palette = ArenaEnvironmentPalette.LoadOrNull();
            ApplyRenderSettings();

            sharedNoiseTexture = CreateCloudOceanNoiseTexture(arena);
            ownedTextures.Add(sharedNoiseTexture);
            sharedCloudPuffTexture = CreateSoftCloudPuffTexture();
            ownedTextures.Add(sharedCloudPuffTexture);

            BuildCloudOcean();
            BuildCloudSystem();
            BuildHorizonMountains();
            BuildDistantIslands();
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            cumulusInnerYawDeg = (cumulusInnerYawDeg + InnerCloudDriftDegPerSec * dt) % 360f;
            cumulusOuterYawDeg = (cumulusOuterYawDeg + OuterCloudDriftDegPerSec * dt) % 360f;
            cirrusYawDeg = (cirrusYawDeg + CirrusDriftDegPerSec * dt) % 360f;

            if (cumulusInnerTransform != null)
                cumulusInnerTransform.localRotation = Quaternion.Euler(0f, cumulusInnerYawDeg, 0f);
            if (cumulusOuterTransform != null)
                cumulusOuterTransform.localRotation = Quaternion.Euler(0f, cumulusOuterYawDeg, 0f);
            if (cirrusTransform != null)
                cirrusTransform.localRotation = Quaternion.Euler(0f, cirrusYawDeg, 0f);
        }

        private void ApplyRenderSettings()
        {
            previousSettings = new RenderSettingsSnapshot
            {
                Skybox = RenderSettings.skybox,
                Sun = RenderSettings.sun,
                Fog = RenderSettings.fog,
                FogMode = RenderSettings.fogMode,
                FogColor = RenderSettings.fogColor,
                FogStart = RenderSettings.fogStartDistance,
                FogEnd = RenderSettings.fogEndDistance,
                FogDensity = RenderSettings.fogDensity,
                AmbientMode = RenderSettings.ambientMode,
                AmbientSky = RenderSettings.ambientSkyColor,
                AmbientEquator = RenderSettings.ambientEquatorColor,
                AmbientGround = RenderSettings.ambientGroundColor
            };
            owningSceneHandle = gameObject.scene.handle;
            hasSnapshot = true;
            activeOwner = this;
            activeOwnerSceneHandle = owningSceneHandle;

            var sun = ResolveSunLight();
            if (sun != null)
            {
                RenderSettings.sun = sun;
                cachedSunDirection = (-sun.transform.forward).normalized;
            }

            appliedSkybox = CreateStylizedSkyboxMaterial();
            if (appliedSkybox != null)
            {
                ownedMaterials.Add(appliedSkybox);
                RenderSettings.skybox = appliedSkybox;
            }

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = FogHorizonColor;
            RenderSettings.fogStartDistance = FogStartDistance;
            RenderSettings.fogEndDistance = FogEndDistance;

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = AmbientSky;
            RenderSettings.ambientEquatorColor = AmbientEquator;
            RenderSettings.ambientGroundColor = AmbientGround;

            if (!Application.isBatchMode && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                DynamicGI.UpdateEnvironment();
        }

        private Light ResolveSunLight()
        {
            if (RenderSettings.sun != null) return RenderSettings.sun;
            var lights = FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            for (var i = 0; i < lights.Length; i++)
                if (lights[i].type == LightType.Directional) return lights[i];
            return null;
        }

        private Material CreateStylizedSkyboxMaterial()
        {
            var shader = ArenaEnvironmentPalette.ResolveShader(
                palette,
                palette != null ? palette.StylizedSkyShader : null,
                ArenaEnvironmentPalette.StylizedSkyShaderName,
                "Skybox/Procedural");
            if (shader == null) return null;

            var mat = new Material(shader) { name = "ArenaStylizedSkybox" };
            SetColorIfPresent(mat, "_ZenithColor", arena ? new Color32(51, 119, 233, 255) : SkyZenith);
            SetColorIfPresent(mat, "_MidSkyColor", arena ? new Color32(61, 182, 255, 255) : SkyMid);
            SetColorIfPresent(mat, "_HorizonColor", arena ? new Color32(255, 246, 221, 255) : SkyHorizon);
            SetColorIfPresent(mat, "_WarmScatterColor", SkyWarmScatter);
            SetColorIfPresent(mat, "_VoidHazeColor", FogHorizonColor);
            SetColorIfPresent(mat, "_VoidMidColor", SkyVoidMid);
            SetColorIfPresent(mat, "_VoidDeepColor", SkyVoidDeep);
            SetColorIfPresent(mat, "_SunColor", SunDiscColor);
            SetColorIfPresent(mat, "_CloudWispColor", SkyCloudWisp);
            if (mat.HasProperty("_SunDirection"))
                mat.SetVector("_SunDirection", new Vector4(cachedSunDirection.x, cachedSunDirection.y, cachedSunDirection.z, 0f));
            SetFloatIfPresent(mat, "_SunSize", 0.046f);
            if (arena) SetFloatIfPresent(mat, "_MidHeight", 0.155f);
            SetFloatIfPresent(mat, "_SunHaloSize", arena ? 0.54f : 0.34f);
            SetFloatIfPresent(mat, "_SunIntensity", 1.03f);
            SetFloatIfPresent(mat, "_CloudWispOpacity", arena ? 0.34f : 0.22f);
            SetFloatIfPresent(mat, "_CloudWispSpeed", arena ? 0.004f : 0.014f);
            return mat;
        }

        // -------------------------------------------------------------------------
        // 1. Multi-Layered Undulating Cloud Ocean (WorldEnvironment/CloudOcean)
        // -------------------------------------------------------------------------
        private void BuildCloudOcean()
        {
            var oceanRoot = CreateGroup(transform, "CloudOcean");
            var shader = ArenaEnvironmentPalette.ResolveShader(
                palette,
                palette != null ? palette.CloudOceanShader : null,
                ArenaEnvironmentPalette.CloudOceanShaderName);

            var upperMat = new Material(shader) { name = "ArenaCloudOceanUpper" };
            if (upperMat.HasProperty("_NoiseTex")) upperMat.SetTexture("_NoiseTex", sharedNoiseTexture);
            SetColorIfPresent(upperMat, "_CrestColor", arena ? new Color32(255, 249, 232, 255) : OceanUpperCrest);
            SetColorIfPresent(upperMat, "_MidColor", arena ? new Color32(211, 236, 255, 255) : OceanUpperMid);
            SetColorIfPresent(upperMat, "_TroughColor", arena ? new Color32(135, 172, 223, 255) : OceanUpperTrough);
            SetColorIfPresent(upperMat, "_SunGlowColor", CloudRimGlow);
            if (upperMat.HasProperty("_SunDirection"))
                upperMat.SetVector("_SunDirection", new Vector4(cachedSunDirection.x, cachedSunDirection.y, cachedSunDirection.z, 0f));
            if (upperMat.HasProperty("_ScrollA"))
                upperMat.SetVector("_ScrollA", arena ? new Vector4(0.003f, 0.001f, 5f, 0f) : new Vector4(0.008f, 0.004f, 3.4f, 0f));
            if (upperMat.HasProperty("_ScrollB"))
                upperMat.SetVector("_ScrollB", arena ? new Vector4(0.002f, 0.004f, 12f, 0f) : new Vector4(-0.005f, 0.007f, 6.2f, 0f));
            SetFloatIfPresent(upperMat, "_Opacity", arena ? 1f : 0.82f);
            if (arena) SetFloatIfPresent(upperMat, "_Relief", 1f);
            ownedMaterials.Add(upperMat);

            var deepMat = new Material(shader) { name = "ArenaCloudOceanDeep" };
            if (deepMat.HasProperty("_NoiseTex")) deepMat.SetTexture("_NoiseTex", sharedNoiseTexture);
            SetColorIfPresent(deepMat, "_CrestColor", OceanDeepCrest);
            SetColorIfPresent(deepMat, "_MidColor", OceanDeepMid);
            SetColorIfPresent(deepMat, "_TroughColor", OceanDeepTrough);
            SetColorIfPresent(deepMat, "_SunGlowColor", FogHorizonColor);
            if (deepMat.HasProperty("_SunDirection"))
                deepMat.SetVector("_SunDirection", new Vector4(cachedSunDirection.x, cachedSunDirection.y, cachedSunDirection.z, 0f));
            if (deepMat.HasProperty("_ScrollA")) deepMat.SetVector("_ScrollA", new Vector4(-0.004f, 0.005f, 2.5f, 0f));
            if (deepMat.HasProperty("_ScrollB")) deepMat.SetVector("_ScrollB", new Vector4(0.006f, -0.003f, 4.6f, 0f));
            SetFloatIfPresent(deepMat, "_Opacity", 0.94f);
            ownedMaterials.Add(deepMat);

            var upperMesh = arena
                ? BuildOceanDiscMesh("CloudOceanUpperMesh", -16f, 320f, 3.75f, 48, 128, 0f, true)
                : BuildOceanDiscMesh("CloudOceanUpperMesh", baseY: -15f, radius: 380f, waveAmp: 1.7f, rings: 12, segments: 48, phase: 0.0f);
            var deepMesh = BuildOceanDiscMesh("CloudOceanDeepMesh", baseY: -28f, radius: 480f, waveAmp: 2.5f, rings: 12, segments: 48, phase: 1.7f);
            ownedMeshes.Add(upperMesh);
            ownedMeshes.Add(deepMesh);

            CreateRenderChild(oceanRoot, "UpperBillows", upperMesh, upperMat);
            CreateRenderChild(oceanRoot, "DeepAbyss", deepMesh, deepMat);
        }

        private static Mesh BuildOceanDiscMesh(string meshName, float baseY, float radius, float waveAmp, int rings, int segments, float phase, bool rolling = false)
        {
            var vertices = new List<Vector3>(1 + rings * segments);
            var uvs = new List<Vector2>(1 + rings * segments);
            var colors = new List<Color>(1 + rings * segments);
            var triangles = new List<int>(segments * 3 + (rings - 1) * segments * 6);

            vertices.Add(new Vector3(0f, baseY, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));
            colors.Add(new Color(1f, 1f, 1f, 1f));

            for (var r = 1; r <= rings; r++)
            {
                var frac = r / (float)rings;
                if (rolling) frac *= frac; // Densest under the play area.
                var dist = radius * frac;
                var alphaFade = 1f - SmoothStep(0.68f, 1.0f, frac);
                for (var s = 0; s < segments; s++)
                {
                    var theta = s * (Mathf.PI * 2f) / segments;
                    var cos = Mathf.Cos(theta);
                    var sin = Mathf.Sin(theta);
                    float x = dist * cos, z = dist * sin;
                    var wave = rolling
                        ? (Mathf.Sin(x * .13f) * Mathf.Cos(z * .11f) * .64f + Mathf.Sin(x * .08f + z * .09f) * .36f)
                            * waveAmp * (1f - SmoothStep(.16f, .5f, frac))
                        : (Mathf.Sin(theta * 3f + phase) * 0.6f + Mathf.Cos(theta * 5f - phase * 1.4f) * 0.4f)
                            * Mathf.Sin(frac * Mathf.PI) * waveAmp;
                    vertices.Add(new Vector3(cos * dist, baseY + wave, sin * dist));
                    uvs.Add(new Vector2(0.5f + cos * frac * 0.5f, 0.5f + sin * frac * 0.5f));
                    colors.Add(new Color(1f, 1f, 1f, alphaFade));
                }
            }

            for (var s = 0; s < segments; s++)
            {
                var curr = 1 + s;
                var next = 1 + (s + 1) % segments;
                triangles.Add(0); triangles.Add(next); triangles.Add(curr);
            }

            for (var r = 0; r < rings - 1; r++)
            {
                var innerBase = 1 + r * segments;
                var outerBase = innerBase + segments;
                for (var s = 0; s < segments; s++)
                {
                    var sNext = (s + 1) % segments;
                    var i0 = innerBase + s;
                    var i1 = innerBase + sNext;
                    var o0 = outerBase + s;
                    var o1 = outerBase + sNext;
                    triangles.Add(i0); triangles.Add(i1); triangles.Add(o1);
                    triangles.Add(i0); triangles.Add(o1); triangles.Add(o0);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // -------------------------------------------------------------------------
        // 2. Soft Sun-Lit Cumulus & Cirrus Cloud System (WorldEnvironment/CloudSystem)
        // -------------------------------------------------------------------------
        private void BuildCloudSystem()
        {
            var cloudRoot = CreateGroup(transform, "CloudSystem");
            var shader = ArenaEnvironmentPalette.ResolveShader(
                palette,
                palette != null ? palette.SoftCloudShader : null,
                ArenaEnvironmentPalette.SoftCloudShaderName);

            var cumulusMat = CreateSoftCloudMaterial(shader, "ArenaSoftCumulusMat", opacity: 0.94f);
            var cirrusMat = CreateSoftCloudMaterial(shader, "ArenaSoftCirrusMat", opacity: 0.52f);
            ownedMaterials.Add(cumulusMat);
            ownedMaterials.Add(cirrusMat);

            var minSafeRadius = Mathf.Max(95f, (float)ArenaTerrain.TotalHalfExtent + 52f);
            if (arena)
            {
                SetFloatIfPresent(cumulusMat, "_Bank", 1f);
                if (cumulusMat.HasProperty("_MainTex")) cumulusMat.SetTexture("_MainTex", sharedNoiseTexture);
            }
            var innerMesh = arena ? BuildCloudBanks("CumulusInnerMesh", 9, 218f, 26f, 412)
                : BuildCumulusBankMesh("CumulusInnerMesh", bankCount: 11, minRadius: minSafeRadius, maxRadius: 170f, minY: -5f, maxY: 36f, seed: 20261214);
            var outerMesh = arena ? BuildCloudBanks("CumulusOuterMesh", 14, 295f, -7f, 730)
                : BuildCumulusBankMesh("CumulusOuterMesh", bankCount: 13, minRadius: 178f, maxRadius: 270f, minY: 6f, maxY: 50f, seed: 20261229);
            var cirrusMesh = BuildCirrusStreaksMesh("CirrusStreaksMesh", streakCount: 14, minRadius: 125f, maxRadius: 315f, minY: 66f, maxY: 90f, seed: 20261241);
            ownedMeshes.Add(innerMesh);
            ownedMeshes.Add(outerMesh);
            ownedMeshes.Add(cirrusMesh);

            cumulusInnerTransform = CreateRenderChild(cloudRoot, "CumulusInner", innerMesh, cumulusMat).transform;
            cumulusOuterTransform = CreateRenderChild(cloudRoot, "CumulusOuter", outerMesh, cumulusMat).transform;
            cirrusTransform = CreateRenderChild(cloudRoot, "CirrusStreaks", cirrusMesh, cirrusMat).transform;
        }

        private Material CreateSoftCloudMaterial(Shader shader, string matName, float opacity)
        {
            var mat = new Material(shader) { name = matName };
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", sharedCloudPuffTexture);
            SetColorIfPresent(mat, "_SunTopColor", CloudSunTop);
            SetColorIfPresent(mat, "_MidtoneColor", CloudMidtone);
            SetColorIfPresent(mat, "_UndersideColor", CloudUnderside);
            SetColorIfPresent(mat, "_RimGlowColor", CloudRimGlow);
            if (mat.HasProperty("_SunDirection"))
                mat.SetVector("_SunDirection", new Vector4(cachedSunDirection.x, cachedSunDirection.y, cachedSunDirection.z, 0f));
            SetFloatIfPresent(mat, "_Opacity", opacity);
            return mat;
        }

        private static Mesh BuildCloudBanks(string name, int count, float radius, float baseY, int seed)
        {
            // Tangent cards stay broadside for a full orbit inside the arena. The shader sculpts each silhouette.
            var random = new System.Random(seed);
            float Sample() => (float)random.NextDouble();
            var vertices = new List<Vector3>(count * 4);
            var colors = new List<Color>(count * 4);
            var uvs = new List<Vector2>(count * 4);
            var triangles = new List<int>(count * 6);
            for (var i = 0; i < count; i++)
            {
                var angle = (i + Sample() * .55f) * Mathf.PI * 2f / count;
                var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var foot = radial * (radius + Sample() * 30f) + Vector3.up * (baseY + Sample() * 16f);
                var side = Vector3.Cross(radial, Vector3.up) * (radius * Mathf.Lerp(.18f, .34f, Sample()));
                var height = Vector3.up * (radius * Mathf.Lerp(.11f, .24f, Sample()));
                var shape = new Color(Sample(), Sample(), Sample(), .98f);
                int first = vertices.Count;
                vertices.Add(foot - side);
                vertices.Add(foot + side);
                vertices.Add(foot + side + height);
                vertices.Add(foot - side + height);
                for (int k = 0; k < 4; k++) colors.Add(shape);
                uvs.Add(Vector2.zero); uvs.Add(Vector2.right); uvs.Add(Vector2.one); uvs.Add(Vector2.up);
                triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
                triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        private static Mesh BuildCumulusBankMesh(string meshName, int bankCount, float minRadius, float maxRadius, float minY, float maxY, int seed)
        {
            var rng = new System.Random(seed);
            var vertices = new List<Vector3>(bankCount * 5 * SubdivIcoVerts.Length);
            var uvs = new List<Vector2>(bankCount * 5 * SubdivIcoVerts.Length);
            var colors = new List<Color>(bankCount * 5 * SubdivIcoVerts.Length);
            var triangles = new List<int>(bankCount * 5 * SubdivIcoTris.Length);

            for (var i = 0; i < bankCount; i++)
            {
                var angle = (i + 0.15f + (float)rng.NextDouble() * 0.70f) * (Mathf.PI * 2f) / bankCount;
                var radius = Mathf.Lerp(minRadius, maxRadius, (float)rng.NextDouble());
                var y = Mathf.Lerp(minY, maxY, (float)rng.NextDouble());
                var center = new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
                var yaw = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                var scale = Mathf.Lerp(6.5f, 13.5f, (float)rng.NextDouble());

                var puffCount = 5 + (i % 2);
                for (var p = 0; p < puffCount; p++)
                {
                    Vector3 localOffset;
                    Vector3 radii;
                    if (p == 0)
                    {
                        // Hero center sunlit dome
                        localOffset = new Vector3(0f, scale * 0.14f, 0f);
                        radii = new Vector3(scale * 1.48f, scale * 0.82f, scale * 1.05f);
                    }
                    else if (p == 1)
                    {
                        // Secondary elevated crown puff for classic animated-film cumulus silhouette
                        localOffset = new Vector3(((float)rng.NextDouble() - 0.5f) * scale * 0.9f, scale * 0.42f, ((float)rng.NextDouble() - 0.5f) * scale * 0.45f);
                        radii = new Vector3(scale * 0.96f, scale * 0.68f, scale * 0.84f);
                    }
                    else
                    {
                        var side = (p % 2 == 0 ? 1f : -1f) * Mathf.Lerp(0.75f, 1.45f, (float)rng.NextDouble());
                        localOffset = new Vector3(
                            side * scale * 1.05f,
                            ((float)rng.NextDouble() - 0.42f) * scale * 0.36f,
                            ((float)rng.NextDouble() - 0.5f) * scale * 0.95f);
                        radii = new Vector3(
                            scale * Mathf.Lerp(0.72f, 1.18f, (float)rng.NextDouble()),
                            scale * Mathf.Lerp(0.40f, 0.64f, (float)rng.NextDouble()),
                            scale * Mathf.Lerp(0.62f, 0.96f, (float)rng.NextDouble()));
                    }
                    var puffAlpha = p <= 1 ? 0.97f : Mathf.Lerp(0.78f, 0.94f, (float)rng.NextDouble());
                    AppendSoftCloudPuff(center + yaw * localOffset, radii, yaw, puffAlpha, vertices, uvs, colors, triangles);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendSoftCloudPuff(Vector3 center, Vector3 radii, Quaternion rotation, float alpha,
            List<Vector3> vertices, List<Vector2> uvs, List<Color> colors, List<int> triangles)
        {
            var baseIdx = vertices.Count;
            for (var i = 0; i < SubdivIcoVerts.Length; i++)
            {
                var v = SubdivIcoVerts[i];
                // Flatten cumulus undersides slightly for natural flat-bottom cloud silhouettes.
                var ny = v.y < 0f ? v.y * 0.62f : v.y;
                var local = new Vector3(v.x * radii.x, ny * radii.y, v.z * radii.z);
                vertices.Add(center + rotation * local);
                uvs.Add(new Vector2(v.x * 0.38f + 0.5f, v.z * 0.38f + 0.5f));
                var verticalLight = Mathf.Clamp01(v.y * 0.5f + 0.5f);
                colors.Add(new Color(verticalLight, verticalLight, verticalLight, alpha));
            }
            for (var i = 0; i < SubdivIcoTris.Length; i++)
                triangles.Add(baseIdx + SubdivIcoTris[i]);
        }

        private Mesh BuildCirrusStreaksMesh(string meshName, int streakCount, float minRadius, float maxRadius, float minY, float maxY, int seed)
        {
            var rng = new System.Random(seed);
            var vertices = new List<Vector3>(streakCount * 12);
            var uvs = new List<Vector2>(streakCount * 12);
            var colors = new List<Color>(streakCount * 12);
            var triangles = new List<int>(streakCount * 30);

            for (var i = 0; i < streakCount; i++)
            {
                var angle = (i + (float)rng.NextDouble() * 0.5f) * (Mathf.PI * 2f) / streakCount;
                var radius = Mathf.Lerp(minRadius, maxRadius, (float)rng.NextDouble());
                var y = Mathf.Lerp(minY, maxY, (float)rng.NextDouble());
                var center = new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
                var yaw = Quaternion.Euler(0f, angle * Mathf.Rad2Deg + Mathf.Lerp(-25f, 25f, (float)rng.NextDouble()), 0f);
                var length = Mathf.Lerp(55f, 110f, (float)rng.NextDouble());
                var width = Mathf.Lerp(9f, 18f, (float)rng.NextDouble());

                const int segs = 5;
                var baseIdx = vertices.Count;
                for (var s = 0; s <= segs; s++)
                {
                    var t = s / (float)segs;
                    var xOff = (t - 0.5f) * length;
                    var curveZ = Mathf.Sin(t * Mathf.PI) * width * 0.45f;
                    var taper = Mathf.Sin(t * Mathf.PI);
                    var halfW = width * 0.5f * Mathf.Lerp(0.25f, 1.0f, taper);
                    var alpha = taper;

                    var pLeft = center + yaw * new Vector3(xOff, 0f, curveZ - halfW);
                    var pRight = center + yaw * new Vector3(xOff, 0f, curveZ + halfW);
                    vertices.Add(pLeft);
                    vertices.Add(pRight);
                    // Sample through the transparent fringe so the strip has no hard cropped edges.
                    uvs.Add(new Vector2(t, arena ? 0f : 0.15f));
                    uvs.Add(new Vector2(t, arena ? 1f : 0.85f));
                    colors.Add(new Color(0.95f, 0.95f, 0.95f, alpha));
                    colors.Add(new Color(0.95f, 0.95f, 0.95f, alpha));
                }

                for (var s = 0; s < segs; s++)
                {
                    var i0 = baseIdx + s * 2;
                    var i1 = i0 + 1;
                    var i2 = i0 + 2;
                    var i3 = i0 + 3;
                    // From the arena only the underside is visible. Opposite faces cancel the shared normals.
                    if (!arena)
                    {
                        triangles.Add(i0); triangles.Add(i1); triangles.Add(i2);
                        triangles.Add(i1); triangles.Add(i3); triangles.Add(i2);
                    }
                    triangles.Add(i0); triangles.Add(i2); triangles.Add(i1);
                    triangles.Add(i1); triangles.Add(i2); triangles.Add(i3);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // -------------------------------------------------------------------------
        // 3. Layered Horizon Mountain Silhouettes (WorldEnvironment/HorizonMountains)
        // -------------------------------------------------------------------------
        private void BuildHorizonMountains()
        {
            var mountainRoot = CreateGroup(transform, "HorizonMountains");
            var shader = ArenaEnvironmentPalette.ResolveShader(
                palette,
                palette != null ? palette.DistantMountainShader : null,
                ArenaEnvironmentPalette.DistantMountainShaderName);

            var midMat = CreateMountainMaterial(shader, "ArenaHorizonMountainMid", aerialBlend: 0.42f);
            var farMat = CreateMountainMaterial(shader, "ArenaHorizonMountainFar", aerialBlend: 0.68f);
            ownedMaterials.Add(midMat);
            ownedMaterials.Add(farMat);

            var midMesh = BuildMountainRingMesh("HorizonMountainsMidMesh", 340f, 480f, -45f, arena ? -12f : 26f, arena ? 28f : 88f, 128, 3101);
            var farMesh = BuildMountainRingMesh("HorizonMountainsFarMesh", 560f, 820f, -65f, arena ? -14f : 62f, arena ? 53f : 162f, 128, 4703);
            ownedMeshes.Add(midMesh);
            ownedMeshes.Add(farMesh);

            CreateRenderChild(mountainRoot, "MidRange", midMesh, midMat);
            CreateRenderChild(mountainRoot, "FarRange", farMesh, farMat);
        }

        private Material CreateMountainMaterial(Shader shader, string matName, float aerialBlend)
        {
            var mat = new Material(shader) { name = matName };
            SetColorIfPresent(mat, "_RidgeColor", new Color32(148, 185, 220, 255));
            SetColorIfPresent(mat, "_ShadowColor", new Color32(80, 111, 156, 255));
            SetColorIfPresent(mat, "_SnowColor", new Color32(248, 251, 255, 255));
            SetColorIfPresent(mat, "_HazeColor", FogHorizonColor);
            if (mat.HasProperty("_SunDirection"))
                mat.SetVector("_SunDirection", new Vector4(cachedSunDirection.x, cachedSunDirection.y, cachedSunDirection.z, 0f));
            SetFloatIfPresent(mat, "_AerialBlend", aerialBlend);
            return mat;
        }

        private static Mesh BuildMountainRingMesh(string meshName, float minR, float maxR, float baseY, float minPeakY, float maxPeakY, int segments, int seed)
        {
            const int verticalSteps = 6;
            var stride = segments;
            var vertices = new List<Vector3>(segments * (verticalSteps + 1));
            var colors = new List<Color>(segments * (verticalSteps + 1));
            var triangles = new List<int>(segments * verticalSteps * 6);

            var radii = new float[segments];
            var peaks = new float[segments];
            var peakStrength = new float[segments];
            for (var s = 0; s < segments; s++)
            {
                var u = s / (float)segments;
                var ridge = ValueNoise1D(u, 7, seed) * 0.46f
                    + ValueNoise1D(u, 15, seed + 13) * 0.32f
                    + ValueNoise1D(u, 31, seed + 29) * 0.22f;
                // Carve crisp alpine peaks & sweeping passes
                var sharp = Mathf.Pow(ridge, 1.38f);
                peakStrength[s] = sharp;
                peaks[s] = Mathf.Lerp(minPeakY, maxPeakY, sharp);
                radii[s] = Mathf.Lerp(minR, maxR, ValueNoise1D(u, 11, seed + 47));
            }

            for (var v = 0; v <= verticalSteps; v++)
            {
                var t = v / (float)verticalSteps;
                for (var s = 0; s < segments; s++)
                {
                    var theta = s * (Mathf.PI * 2f) / segments;
                    var ridgePull = Mathf.Sin(t * Mathf.PI) * 10f * (ValueNoise1D(s / (float)segments, 19, seed + 71) - 0.5f);
                    var r = radii[s] + (1f - t) * 32f + ridgePull;
                    var y = Mathf.Lerp(baseY, peaks[s], Mathf.Pow(t, 0.92f));
                    vertices.Add(new Vector3(Mathf.Cos(theta) * r, y, Mathf.Sin(theta) * r));
                    colors.Add(new Color(t, peakStrength[s], t, 1f));
                }
            }

            for (var v = 0; v < verticalSteps; v++)
            {
                var row0 = v * stride;
                var row1 = (v + 1) * stride;
                for (var s = 0; s < segments; s++)
                {
                    var sNext = (s + 1) % segments;
                    var a = row0 + s;
                    var b = row0 + sNext;
                    var c = row1 + s;
                    var d = row1 + sNext;
                    // Inward-facing normals toward the arena center
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(b); triangles.Add(d); triangles.Add(c);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // -------------------------------------------------------------------------
        // 4. Detailed Floating Islands & Waterfalls (WorldEnvironment/DistantIslands)
        // -------------------------------------------------------------------------
        private void BuildDistantIslands()
        {
            var islandsRoot = CreateGroup(transform, "DistantIslands");
            if (gameObject.scene.name == "MainMenu")
            {
                // Keep production meshes and frame the menu-only archipelago in the open upper sky above the characters.
                islandsRoot.localScale = Vector3.one * 0.62f;
                islandsRoot.localPosition = new Vector3(0f, 21f, 95f);
                islandsRoot.localRotation = Quaternion.Euler(0f, -22f, 0f);
            }

            var islandMesh = new Mesh { name = "DistantIslandsMesh" };
            var vertices = new List<Vector3>(arena ? 8000 : 1800);
            var rockTriangles = new List<int>(5200);
            var capTriangles = new List<int>(arena ? 40000 : 1200);

            var wfVertices = new List<Vector3>(120);
            var wfUvs = new List<Vector2>(120);
            var wfTriangles = new List<int>(240);

            // Open gaps between the production island groups leave sky behind the interface.
            var specs = arena ? new[]
            {
                (angleDeg:   9f, dist: 157f, y:  13f, topR: 19f, depth: 23f, capH: 3.6f, spire: false, waterfall: true),
                (angleDeg:  32f, dist: 278f, y:  44f, topR: 15f, depth: 24f, capH: 3.1f, spire: false, waterfall: false),
                (angleDeg:  62f, dist: 144f, y:  16f, topR: 21f, depth: 24f, capH: 4.1f, spire: false, waterfall: true),
                (angleDeg: 111f, dist: 216f, y:  23f, topR: 18f, depth: 29f, capH: 3.3f, spire: false, waterfall: false),
                (angleDeg: 151f, dist: 173f, y:   4f, topR: 16f, depth: 15f, capH: 3.1f, spire: false, waterfall: false),
                (angleDeg: 192f, dist: 258f, y:  38f, topR: 26f, depth: 33f, capH: 5.0f, spire: false, waterfall: true),
                (angleDeg: 244f, dist: 156f, y:  19f, topR: 17f, depth: 24f, capH: 3.2f, spire: false, waterfall: false),
                (angleDeg: 283f, dist: 184f, y:   9f, topR: 24f, depth: 22f, capH: 4.2f, spire: false, waterfall: true),
                (angleDeg: 319f, dist: 268f, y:  31f, topR: 12f, depth: 16f, capH: 2.8f, spire: false, waterfall: false)
            } : new[]
            {
                (angleDeg:  16f, dist: 148f, y:  11f, topR: 18f, depth: 30f, capH: 2.9f, spire: true,  waterfall: true),
                (angleDeg:  48f, dist: 222f, y:  22f, topR: 23f, depth: 40f, capH: 3.4f, spire: true,  waterfall: false),
                (angleDeg:  78f, dist: 158f, y:   4f, topR: 15f, depth: 25f, capH: 2.4f, spire: false, waterfall: true),
                (angleDeg: 112f, dist: 192f, y:  16f, topR: 20f, depth: 34f, capH: 3.0f, spire: true,  waterfall: false),
                (angleDeg: 142f, dist: 146f, y:  -1f, topR: 15f, depth: 24f, capH: 2.3f, spire: false, waterfall: true),
                (angleDeg: 170f, dist: 244f, y:  26f, topR: 25f, depth: 44f, capH: 3.7f, spire: true,  waterfall: false),
                (angleDeg: 204f, dist: 144f, y:   8f, topR: 16f, depth: 26f, capH: 2.4f, spire: true,  waterfall: true),
                (angleDeg: 236f, dist: 254f, y:  19f, topR: 24f, depth: 42f, capH: 3.4f, spire: true,  waterfall: false),
                (angleDeg: 266f, dist: 172f, y:  12f, topR: 19f, depth: 32f, capH: 2.8f, spire: false, waterfall: true),
                (angleDeg: 298f, dist: 212f, y:  -2f, topR: 17f, depth: 28f, capH: 2.5f, spire: true,  waterfall: false),
                (angleDeg: 326f, dist: 160f, y:  15f, topR: 17f, depth: 29f, capH: 2.7f, spire: false, waterfall: true),
                (angleDeg: 350f, dist: 232f, y:  21f, topR: 21f, depth: 36f, capH: 3.1f, spire: true,  waterfall: false)
            };

            var colors = new List<Color>(arena ? vertices.Capacity : 0);
            for (var i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                var rad = s.angleDeg * Mathf.Deg2Rad;
                var center = new Vector3(Mathf.Cos(rad) * s.dist, s.y, Mathf.Sin(rad) * s.dist);
                var first = vertices.Count;
                AppendStratifiedFloatingIsland(center, s.topR, s.depth, s.capH, i + 1, vertices, rockTriangles, capTriangles);
                var inward = new Vector3(-Mathf.Cos(rad), 0f, -Mathf.Sin(rad));
                var lipPos = center + inward * (s.topR * 0.90f) + new Vector3(0f, 0.25f, 0f);
                if (arena)
                {
                    // Anchor the cascade to the actual rim, even on the irregular rock profiles.
                    var reach = 0f;
                    for (var j = first; j < vertices.Count; j++)
                    {
                        var offset = vertices[j] - center;
                        var distance = Vector3.Dot(inward, offset);
                        if (offset.y == 0 && distance > reach)
                        {
                            lipPos = vertices[j];
                            reach = distance;
                        }
                        if (offset.y >= 0)
                        {
                            colors.Add(Color.Lerp(new Color32(70, 160, 80, 255), new Color32(210, 236, 90, 255), offset.y / s.capH).linear);
                        }
                        else
                        {
                            var depth = -offset.y / s.depth;
                            var strata = Mathf.Sin(j * 5f + i);
                            var stone = Color.Lerp(new Color32(211, 151, 103, 255), new Color32(110, 74, 123, 255), depth);
                            colors.Add(stone.linear * (1f + .25f * strata));
                            vertices[j] += Vector3.Cross(inward, Vector3.up) * (Mathf.Sin(i + 1f) * depth * depth * s.topR * .34f)
                                + Vector3.up * (s.depth * .065f * strata);
                        }
                    }
                    AppendGarden(center, inward, s.topR, s.capH, i, vertices, capTriangles, colors);
                }
                if (s.spire)
                {
                    var sideDir = new Vector3(-Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                    var offset = sideDir * (s.topR * 1.48f) + new Vector3(0f, -s.depth * 0.20f, 0f);
                    AppendStratifiedFloatingIsland(center + offset, s.topR * 0.44f, s.depth * 0.72f, s.capH * 0.58f, i + 31, vertices, rockTriangles, capTriangles);
                    var subOffset = -sideDir * (s.topR * 1.28f) + new Vector3(0f, s.capH * 1.1f, 0f);
                    AppendStratifiedFloatingIsland(center + subOffset, s.topR * 0.28f, s.depth * 0.46f, s.capH * 0.44f, i + 67, vertices, rockTriangles, capTriangles);
                }
                if (s.waterfall)
                {
                    // Anchor waterfall on the inward-facing cliff rim cascading down into the cloud ocean.
                    var dropHeight = Mathf.Max(24f, lipPos.y - (-20f));
                    AppendWaterfallRibbon(lipPos, inward, width: s.topR * 0.26f, height: dropHeight, wfVertices, wfUvs, wfTriangles);
                }
            }

            islandMesh.SetVertices(vertices);
            if (arena) islandMesh.SetColors(colors);
            islandMesh.subMeshCount = 2;
            islandMesh.SetTriangles(rockTriangles, 0);
            islandMesh.SetTriangles(capTriangles, 1);
            islandMesh.RecalculateNormals();
            islandMesh.RecalculateBounds();
            ownedMeshes.Add(islandMesh);

            var rockMat = arena ? CreateGardenMaterial() : CreateUrpLitMaterial("ArenaDistantIslandRock", new Color32(138, 166, 202, 255), 0.08f);
            var capMat = arena ? rockMat : CreateUrpLitMaterial("ArenaDistantIslandCap", new Color32(114, 198, 144, 255), 0.08f);
            ownedMaterials.Add(rockMat);
            if (!arena) ownedMaterials.Add(capMat);
            CreateRenderChild(islandsRoot, "FloatingIslands", islandMesh, new[] { rockMat, capMat });

            var wfMesh = new Mesh { name = "DistantWaterfallsMesh" };
            wfMesh.SetVertices(wfVertices);
            wfMesh.SetUVs(0, wfUvs);
            wfMesh.SetTriangles(wfTriangles, 0);
            wfMesh.RecalculateNormals();
            wfMesh.RecalculateBounds();
            ownedMeshes.Add(wfMesh);

            var wfShader = ArenaEnvironmentPalette.ResolveShader(
                palette,
                palette != null ? palette.WaterfallRibbonShader : null,
                ArenaEnvironmentPalette.WaterfallRibbonShaderName);
            var wfMat = new Material(wfShader) { name = "ArenaDistantWaterfallMat" };
            if (wfMat.HasProperty("_NoiseTex")) wfMat.SetTexture("_NoiseTex", sharedNoiseTexture);
            SetColorIfPresent(wfMat, "_WaterColor", new Color32(132, 228, 252, 255));
            SetColorIfPresent(wfMat, "_DeepWaterColor", new Color32(66, 180, 232, 255));
            SetColorIfPresent(wfMat, "_FoamColor", new Color32(251, 254, 255, 255));
            SetFloatIfPresent(wfMat, "_ScrollSpeed", arena ? 0.17f : 0.62f);
            SetFloatIfPresent(wfMat, "_Opacity", 0.82f);
            ownedMaterials.Add(wfMat);
            CreateRenderChild(islandsRoot, "DistantWaterfalls", wfMesh, wfMat);
        }

        private Material CreateGardenMaterial()
        {
            var shader = ArenaEnvironmentPalette.ResolveShader(palette, palette != null ? palette.DistantMountainShader : null,
                ArenaEnvironmentPalette.DistantMountainShaderName);
            var material = CreateMountainMaterial(shader, "ArenaSkyGardens", 0.15f);
            SetFloatIfPresent(material, "_UseVertexTint", 1f);
            return material;
        }

        private static void AppendGarden(Vector3 center, Vector3 inward, float radius, float height, int index,
            List<Vector3> vertices, List<int> triangles, List<Color> colors)
        {
            var side = Vector3.Cross(Vector3.up, inward) * (index % 2 == 0 ? 1 : -1);
            var top = center + Vector3.up * height;

            // All foliage and stones share the cap batch. Work in fractions of this island's radius.
            void Tuft(Vector3 origin, float width, float halfHeight, Color tint)
            {
                int first = vertices.Count;
                var linear = tint.linear;
                foreach (var v in SubdivIcoVerts)
                {
                    vertices.Add(origin + new Vector3(v.x * width, v.y * halfHeight, v.z * width) * radius);
                    colors.Add(linear);
                }
                foreach (var t in SubdivIcoTris) triangles.Add(first + t);
            }

            Color canopy = index % 3 == 0 ? new Color32(255, 151, 120, 255) : new Color32(104, 191, 99, 255);
            Color fresh = index % 3 == 0 ? new Color32(255, 205, 114, 255) : new Color32(182, 221, 98, 255);
            for (var i = 0; i <= index % 3; i++)
            {
                var root = top + side * ((.29f - i * .38f) * radius) - Vector3.up * (height * .23f);
                var crown = root + Vector3.up * ((.51f - .09f * i) * radius);
                Tuft(Vector3.Lerp(root, crown, .4f), .059f, .32f, new Color32(126, 82, 73, 255));
                Tuft(crown, .24f - i * .028f, .26f, canopy);
                var branch = i % 2 == 0 ? side : -side;
                Tuft(crown + (branch + Vector3.up) * (.12f * radius), .17f, .21f, fresh);
                Tuft(crown - branch * (.18f * radius), .15f, .14f, canopy);
            }

            var hedge = top + inward * (.41f * radius) - Vector3.up * (.32f * height);
            Tuft(hedge + side * (.50f * radius), .19f, .15f, new Color32(76, 162, 104, 255));
            Tuft(hedge + side * (.28f * radius), .15f, .13f, fresh);
            Tuft(hedge - side * (.49f * radius), .18f, .18f, new Color32(169, 144, 138, 255));
            Tuft(hedge - side * (.30f * radius), .12f, .10f, new Color32(215, 177, 142, 255));
            for (var k = 0; k < 5; k++)
            {
                var flower = hedge + (side * (.21f + k * .09f) + Vector3.up * (.086f + .04f * (k % 2)) + inward * .14f) * radius;
                Color petals = k % 2 == 0 ? new Color32(255, 245, 178, 255) : new Color32(255, 102, 138, 255);
                var first = vertices.Count;
                vertices.Add(flower + inward * (.015f * radius));
                colors.Add(new Color(1f, .53f, .04f));
                for (var p = 0; p < 10; p++)
                {
                    var angle = p * Mathf.PI / 5f + k;
                    var dir = Vector3.Cross(Vector3.up, inward) * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle);
                    vertices.Add(flower + dir * ((p % 2 == 0 ? .061f : .032f) * radius));
                    colors.Add(petals.linear);
                    triangles.Add(first); triangles.Add(first + 1 + p); triangles.Add(first + 1 + (p + 1) % 10);
                }
            }
        }

        private static void AppendStratifiedFloatingIsland(Vector3 center, float topRadius, float rockDepth, float capHeight, int variant,
            List<Vector3> vertices, List<int> rockTriangles, List<int> capTriangles)
        {
            const int sides = 12;
            // Stratified rings: lush domed cap -> jagged cliff lip -> upper stratum -> mid stratum -> tapered stalactite tip.
            var capCenter = vertices.Count;
            vertices.Add(new Vector3(center.x, center.y + capHeight, center.z));

            var capMidStart = vertices.Count;
            for (var s = 0; s < sides; s++)
            {
                var theta = s * (Mathf.PI * 2f) / sides;
                var jitter = 0.56f + 0.08f * Mathf.Sin(theta * 3f + variant);
                var r = topRadius * jitter;
                vertices.Add(new Vector3(center.x + Mathf.Cos(theta) * r, center.y + capHeight * 0.72f, center.z + Mathf.Sin(theta) * r));
            }

            var rimStart = vertices.Count;
            var strataY = new[] { 0f, -rockDepth * 0.22f, -rockDepth * 0.52f, -rockDepth * 0.80f };
            var strataScale = new[] { 1.00f, 0.86f, 0.56f, 0.24f };
            for (var ring = 0; ring < strataY.Length; ring++)
            {
                for (var s = 0; s < sides; s++)
                {
                    var theta = s * (Mathf.PI * 2f) / sides + ring * 0.12f;
                    var jitter = 1f + 0.18f * Mathf.Sin(theta * 2f + variant + ring * 0.7f)
                        + 0.12f * Mathf.Cos(theta * 3f + variant * 1.7f - ring * 0.5f);
                    var r = topRadius * strataScale[ring] * jitter;
                    var yJitter = ring > 0 ? Mathf.Sin(theta * 4f + variant) * rockDepth * 0.04f : 0f;
                    vertices.Add(new Vector3(center.x + Mathf.Cos(theta) * r, center.y + strataY[ring] + yJitter, center.z + Mathf.Sin(theta) * r));
                }
            }

            var tipIdx = vertices.Count;
            vertices.Add(new Vector3(center.x + Mathf.Sin(variant) * topRadius * 0.08f, center.y - rockDepth, center.z + Mathf.Cos(variant) * topRadius * 0.08f));

            // Domed foliage cap (2 concentric rings)
            for (var s = 0; s < sides; s++)
            {
                var sNext = (s + 1) % sides;
                var cm0 = capMidStart + s;
                var cm1 = capMidStart + sNext;
                var r0 = rimStart + s;
                var r1 = rimStart + sNext;
                capTriangles.Add(capCenter); capTriangles.Add(cm1); capTriangles.Add(cm0);
                capTriangles.Add(cm0); capTriangles.Add(cm1); capTriangles.Add(r1);
                capTriangles.Add(cm0); capTriangles.Add(r1); capTriangles.Add(r0);
            }

            // Stratified craggy rock skirt + stalactite tip
            for (var ring = 0; ring < strataY.Length - 1; ring++)
            {
                var aBase = rimStart + ring * sides;
                var bBase = aBase + sides;
                for (var s = 0; s < sides; s++)
                {
                    var sNext = (s + 1) % sides;
                    var a0 = aBase + s;
                    var a1 = aBase + sNext;
                    var b0 = bBase + s;
                    var b1 = bBase + sNext;
                    rockTriangles.Add(a0); rockTriangles.Add(a1); rockTriangles.Add(b1);
                    rockTriangles.Add(a0); rockTriangles.Add(b1); rockTriangles.Add(b0);
                }
            }

            var lastBase = rimStart + (strataY.Length - 1) * sides;
            for (var s = 0; s < sides; s++)
            {
                var sNext = (s + 1) % sides;
                rockTriangles.Add(lastBase + s); rockTriangles.Add(lastBase + sNext); rockTriangles.Add(tipIdx);
            }
        }

        private static void AppendWaterfallRibbon(Vector3 lipPos, Vector3 outwardDir, float width, float height,
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            const int verticalSegments = 8;
            var right = Vector3.Cross(Vector3.up, outwardDir).normalized;
            var baseIdx = vertices.Count;

            for (var v = 0; v <= verticalSegments; v++)
            {
                var t = v / (float)verticalSegments; // 0 = bottom, 1 = top lip
                var drop = (1f - t) * height;
                // Gentle parabolic arc off the cliff lip
                var arcOut = Mathf.Sin((1f - t) * Mathf.PI * 0.5f) * 2.2f;
                var halfW = width * 0.5f * Mathf.Lerp(1.35f, 0.85f, t);
                var center = lipPos + outwardDir * arcOut - new Vector3(0f, drop, 0f);

                vertices.Add(center - right * halfW);
                vertices.Add(center + right * halfW);
                uvs.Add(new Vector2(0f, t));
                uvs.Add(new Vector2(1f, t));
            }

            for (var v = 0; v < verticalSegments; v++)
            {
                var i0 = baseIdx + v * 2;
                var i1 = i0 + 1;
                var i2 = i0 + 2;
                var i3 = i0 + 3;
                triangles.Add(i0); triangles.Add(i2); triangles.Add(i1);
                triangles.Add(i1); triangles.Add(i2); triangles.Add(i3);
            }
        }

        // -------------------------------------------------------------------------
        // Procedural Textures (Mipmapped, Non-Readable after upload, <= 4.0 MB VRAM)
        // -------------------------------------------------------------------------
        private static Texture2D CreateCloudOceanNoiseTexture(bool linear)
        {
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: linear)
            {
                name = "ArenaCloudOceanNoiseTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var v = y / (float)size;
                for (var x = 0; x < size; x++)
                {
                    var u = x / (float)size;
                    // R: smooth multi-octave billow FBM
                    var fbmA = ValueNoise2D(u, v, 4, 17) * 0.50f
                        + ValueNoise2D(u, v, 8, 41) * 0.32f
                        + ValueNoise2D(u, v, 16, 83) * 0.18f;
                    // G: rounded puffy cloud-pillow ridge field (inverted abs ridge for fluffy cumulus tops)
                    var rawB = ValueNoise2D(u, v, 6, 107) * 0.55f
                        + ValueNoise2D(u, v, 12, 149) * 0.30f
                        + ValueNoise2D(u, v, 24, 193) * 0.15f;
                    var billowRidge = 1f - Mathf.Abs(rawB * 2f - 1f);
                    billowRidge = billowRidge * billowRidge;
                    // B: crisp high-frequency stretched turbulence for sparkling waterfall foam streaks
                    var foam = ValueNoise2D(u, v, 10, 233) * 0.45f
                        + ValueNoise2D(u, v, 20, 277) * 0.35f
                        + ValueNoise2D(u, v, 40, 311) * 0.20f;
                    var r = (byte)Mathf.Clamp(Mathf.RoundToInt(fbmA * 255f), 0, 255);
                    var g = (byte)Mathf.Clamp(Mathf.RoundToInt(billowRidge * 255f), 0, 255);
                    var b = (byte)Mathf.Clamp(Mathf.RoundToInt(foam * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(r, g, b, 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Texture2D CreateSoftCloudPuffTexture()
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "ArenaSoftCloudPuffTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var v = (y + 0.5f) / size;
                var dy = (v - 0.5f) * 2f;
                for (var x = 0; x < size; x++)
                {
                    var u = (x + 0.5f) / size;
                    var dx = (u - 0.5f) * 2f;
                    var dist = Mathf.Sqrt(dx * dx + dy * dy);
                    var billow = ValueNoise2D(u, v, 5, 211) * 0.55f + ValueNoise2D(u, v, 11, 257) * 0.45f;
                    var softEdge = 1f - SmoothStep(0.35f, 0.98f, dist - (billow - 0.5f) * 0.24f);
                    var lum = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(215f, 255f, billow)), 0, 255);
                    var alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(softEdge) * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(lum, lum, lum, alpha);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        // -------------------------------------------------------------------------
        // Helpers & Disposal
        // -------------------------------------------------------------------------
        private static Transform CreateGroup(Transform parent, string groupName)
        {
            var go = new GameObject(groupName) { layer = 0 };
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static GameObject CreateRenderChild(Transform parent, string childName, Mesh mesh, Material material)
            => CreateRenderChild(parent, childName, mesh, new[] { material });

        private static GameObject CreateRenderChild(Transform parent, string childName, Mesh mesh, Material[] materials)
        {
            var child = new GameObject(childName, typeof(MeshFilter), typeof(MeshRenderer)) { layer = 0 };
            child.transform.SetParent(parent, false);
            child.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return child;
        }

        private Material CreateUrpLitMaterial(string matName, Color color, float smoothness)
        {
            var shader = ArenaEnvironmentPalette.ResolveShader(
                palette,
                palette != null ? palette.UrpLitShader : null,
                "Universal Render Pipeline/Lit");
            var mat = new Material(shader) { name = matName };
            SetColorIfPresent(mat, "_BaseColor", color);
            SetColorIfPresent(mat, "_Color", color);
            SetFloatIfPresent(mat, "_Smoothness", smoothness);
            return mat;
        }

        private static void SetColorIfPresent(Material mat, string property, Color value)
        {
            if (mat.HasProperty(property)) mat.SetColor(property, value);
        }

        private static void SetFloatIfPresent(Material mat, string property, float value)
        {
            if (mat.HasProperty(property)) mat.SetFloat(property, value);
        }

        private static void BuildSubdividedIcosphere(out Vector3[] outVerts, out int[] outTris)
        {
            var t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            var verts = new List<Vector3>
            {
                new Vector3(-1f,  t,  0f).normalized, new Vector3( 1f,  t,  0f).normalized,
                new Vector3(-1f, -t,  0f).normalized, new Vector3( 1f, -t,  0f).normalized,
                new Vector3( 0f, -1f,  t).normalized, new Vector3( 0f,  1f,  t).normalized,
                new Vector3( 0f, -1f, -t).normalized, new Vector3( 0f,  1f, -t).normalized,
                new Vector3( t,  0f, -1f).normalized, new Vector3( t,  0f,  1f).normalized,
                new Vector3(-t,  0f, -1f).normalized, new Vector3(-t,  0f,  1f).normalized
            };
            var faces = new[]
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
                1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
                4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1
            };
            var midCache = new Dictionary<long, int>(36);
            int Midpoint(int a, int b)
            {
                var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (midCache.TryGetValue(key, out var idx)) return idx;
                idx = verts.Count;
                verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
                midCache[key] = idx;
                return idx;
            }
            var tris = new List<int>(240);
            for (var i = 0; i < faces.Length; i += 3)
            {
                var v0 = faces[i]; var v1 = faces[i + 1]; var v2 = faces[i + 2];
                var a = Midpoint(v0, v1);
                var b = Midpoint(v1, v2);
                var c = Midpoint(v2, v0);
                tris.Add(v0); tris.Add(a); tris.Add(c);
                tris.Add(v1); tris.Add(b); tris.Add(a);
                tris.Add(v2); tris.Add(c); tris.Add(b);
                tris.Add(a);  tris.Add(b); tris.Add(c);
            }
            outVerts = verts.ToArray();
            outTris = tris.ToArray();
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            var t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float ValueNoise1D(float u, int period, int seed)
        {
            var fx = u * period;
            var x0 = Mathf.FloorToInt(fx) % period; if (x0 < 0) x0 += period;
            var x1 = (x0 + 1) % period;
            var tx = fx - Mathf.Floor(fx); tx = tx * tx * (3f - 2f * tx);
            return Mathf.Lerp(Hash2D(x0, 0, seed), Hash2D(x1, 0, seed), tx);
        }

        private static float ValueNoise2D(float u, float v, int period, int seed)
        {
            var fx = u * period;
            var fy = v * period;
            var x0 = Mathf.FloorToInt(fx) % period; if (x0 < 0) x0 += period;
            var y0 = Mathf.FloorToInt(fy) % period; if (y0 < 0) y0 += period;
            var x1 = (x0 + 1) % period;
            var y1 = (y0 + 1) % period;
            var tx = fx - Mathf.Floor(fx); tx = tx * tx * (3f - 2f * tx);
            var ty = fy - Mathf.Floor(fy); ty = ty * ty * (3f - 2f * ty);
            var a = Mathf.Lerp(Hash2D(x0, y0, seed), Hash2D(x1, y0, seed), tx);
            var b = Mathf.Lerp(Hash2D(x0, y1, seed), Hash2D(x1, y1, seed), tx);
            return Mathf.Lerp(a, b, ty);
        }

        private static float Hash2D(int x, int y, int seed)
        {
            var h = (x * 374761393) ^ (y * 668265263) ^ (seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0x7fffffff) / (float)0x7fffffff;
        }

        private void OnDestroy()
        {
            if (hasSnapshot)
            {
                if (activeOwner == this && activeOwnerSceneHandle == owningSceneHandle)
                {
                    RenderSettings.skybox = previousSettings.Skybox;
                    RenderSettings.sun = previousSettings.Sun != null ? previousSettings.Sun : null;
                    RenderSettings.fog = previousSettings.Fog;
                    RenderSettings.fogMode = previousSettings.FogMode;
                    RenderSettings.fogColor = previousSettings.FogColor;
                    RenderSettings.fogStartDistance = previousSettings.FogStart;
                    RenderSettings.fogEndDistance = previousSettings.FogEnd;
                    RenderSettings.fogDensity = previousSettings.FogDensity;
                    RenderSettings.ambientMode = previousSettings.AmbientMode;
                    RenderSettings.ambientSkyColor = previousSettings.AmbientSky;
                    RenderSettings.ambientEquatorColor = previousSettings.AmbientEquator;
                    RenderSettings.ambientGroundColor = previousSettings.AmbientGround;
                    activeOwner = null;
                    activeOwnerSceneHandle = default;
                }
                else if (appliedSkybox != null && ReferenceEquals(RenderSettings.skybox, appliedSkybox))
                {
                    // Prevent dangling destroyed skybox material reference if another scene took ownership.
                    RenderSettings.skybox = previousSettings.Skybox;
                }
                hasSnapshot = false;
            }

            for (var i = 0; i < ownedMeshes.Count; i++)
                if (ownedMeshes[i] != null) Destroy(ownedMeshes[i]);
            ownedMeshes.Clear();

            for (var i = 0; i < ownedMaterials.Count; i++)
                if (ownedMaterials[i] != null) Destroy(ownedMaterials[i]);
            ownedMaterials.Clear();

            for (var i = 0; i < ownedTextures.Count; i++)
                if (ownedTextures[i] != null) Destroy(ownedTextures[i]);
            ownedTextures.Clear();

            appliedSkybox = null;
            sharedNoiseTexture = null;
            sharedCloudPuffTexture = null;
            cumulusInnerTransform = null;
            cumulusOuterTransform = null;
            cirrusTransform = null;
        }
#endif
    }
}
