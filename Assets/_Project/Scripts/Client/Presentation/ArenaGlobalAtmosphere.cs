using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmallArena.Client.Presentation
{
    /// <summary>Builds and owns ENV-02 global skybox, fog, ambient lighting, void cloud sea, drifting cloud rings, and distant scenery.</summary>
    [DisallowMultipleComponent]
    public sealed class ArenaGlobalAtmosphere : MonoBehaviour
    {
        public const float FogStartDistance = 65f;
        public const float FogEndDistance = 380f;

        private readonly List<Mesh> ownedMeshes = new List<Mesh>(4);
        private readonly List<Material> ownedMaterials = new List<Material>(5);
        private readonly List<Texture> ownedTextures = new List<Texture>(1);

        public IReadOnlyList<Mesh> OwnedMeshes => ownedMeshes;
        public IReadOnlyList<Material> OwnedMaterials => ownedMaterials;
        public IReadOnlyList<Texture> OwnedTextures => ownedTextures;

#if !UNITY_SERVER
        private const float InnerCloudDriftDegPerSec = 0.55f;
        private const float OuterCloudDriftDegPerSec = 0.30f;

        private static readonly Color FogHorizonColor = new Color(0.66f, 0.81f, 0.93f, 1f);
        private static readonly Color SkyTintColor = new Color(0.24f, 0.56f, 0.90f, 1f);
        private static readonly Color AmbientSky = new Color(0.52f, 0.73f, 0.95f, 1f);
        private static readonly Color AmbientEquator = new Color(0.65f, 0.76f, 0.85f, 1f);
        private static readonly Color AmbientGround = new Color(0.40f, 0.46f, 0.54f, 1f);

        private static readonly Vector3[] IcoVerts;
        private static readonly int[] IcoTris =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
            1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
            4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1
        };

        private struct RenderSettingsSnapshot
        {
            public Material Skybox;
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

        private bool built;
        private bool hasSnapshot;
        private RenderSettingsSnapshot previousSettings;
        private Transform innerCloudRing;
        private Transform outerCloudRing;
        private float innerCloudYawDeg;
        private float outerCloudYawDeg;

        static ArenaGlobalAtmosphere()
        {
            var t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            IcoVerts = new[]
            {
                new Vector3(-1f,  t,  0f).normalized, new Vector3( 1f,  t,  0f).normalized,
                new Vector3(-1f, -t,  0f).normalized, new Vector3( 1f, -t,  0f).normalized,
                new Vector3( 0f, -1f,  t).normalized, new Vector3( 0f,  1f,  t).normalized,
                new Vector3( 0f, -1f, -t).normalized, new Vector3( 0f,  1f, -t).normalized,
                new Vector3( t,  0f, -1f).normalized, new Vector3( t,  0f,  1f).normalized,
                new Vector3(-t,  0f, -1f).normalized, new Vector3(-t,  0f,  1f).normalized
            };
        }

        internal static void ResetStaticState() => activeOwner = null;

        public void Build()
        {
            if (built) return;
            built = true;

            ApplyRenderSettings();
            BuildVoidCloudDeck();
            BuildCloudRings();
            BuildDistantScenery();
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            innerCloudYawDeg = (innerCloudYawDeg + InnerCloudDriftDegPerSec * dt) % 360f;
            outerCloudYawDeg = (outerCloudYawDeg + OuterCloudDriftDegPerSec * dt) % 360f;
            if (innerCloudRing != null)
                innerCloudRing.localRotation = Quaternion.Euler(0f, innerCloudYawDeg, 0f);
            if (outerCloudRing != null)
                outerCloudRing.localRotation = Quaternion.Euler(0f, outerCloudYawDeg, 0f);
        }

        private void ApplyRenderSettings()
        {
            previousSettings = new RenderSettingsSnapshot
            {
                Skybox = RenderSettings.skybox,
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
            hasSnapshot = true;
            activeOwner = this;

            var skyboxMat = CreateStylizedSkyboxMaterial(previousSettings.Skybox);
            if (skyboxMat != null)
            {
                ownedMaterials.Add(skyboxMat);
                RenderSettings.skybox = skyboxMat;
            }

            if (RenderSettings.sun == null)
            {
                var lights = FindObjectsByType<Light>();
                for (var i = 0; i < lights.Length; i++)
                {
                    if (lights[i].type == LightType.Directional)
                    {
                        RenderSettings.sun = lights[i];
                        break;
                    }
                }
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
        }

        private static Material CreateStylizedSkyboxMaterial(Material template)
        {
            Material mat = null;
            if (template != null && template.shader != null)
            {
                mat = new Material(template);
            }
            else
            {
                var shader = Shader.Find("Skybox/Procedural") ?? Shader.Find("Universal Render Pipeline/Unlit");
                if (shader != null) mat = new Material(shader);
            }
            if (mat == null) return null;

            mat.name = "ArenaStylizedSkybox";
            if (mat.HasProperty("_SkyTint")) mat.SetColor("_SkyTint", SkyTintColor);
            if (mat.HasProperty("_GroundColor")) mat.SetColor("_GroundColor", FogHorizonColor);
            if (mat.HasProperty("_AtmosphereThickness")) mat.SetFloat("_AtmosphereThickness", 0.75f);
            if (mat.HasProperty("_SunSize")) mat.SetFloat("_SunSize", 0.045f);
            if (mat.HasProperty("_SunSizeConvergence")) mat.SetFloat("_SunSizeConvergence", 5.0f);
            if (mat.HasProperty("_Exposure")) mat.SetFloat("_Exposure", 1.15f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", SkyTintColor);
            return mat;
        }

        private void BuildVoidCloudDeck()
        {
            var mesh = new Mesh { name = "VoidCloudDeckMesh" };
            var vertices = new List<Vector3>(320);
            var uvs = new List<Vector2>(320);
            var triangles = new List<int>(1350);

            var upperY = (float)ArenaTerrain.IslandBottomY - 11.8f; // -14.0m
            var lowerY = (float)ArenaTerrain.IslandBottomY - 25.8f; // -28.0m
            AppendCloudDisc(upperY, 340f, 0.65f, 5, 24, 0.0f, vertices, uvs, triangles);
            AppendCloudDisc(lowerY, 420f, 0.95f, 5, 24, 1.3f, vertices, uvs, triangles);

            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ownedMeshes.Add(mesh);

            var cloudTex = CreateVoidCloudTexture();
            ownedTextures.Add(cloudTex);

            var mat = CreateUrpUnlitTransparentMaterial("ArenaVoidCloudDeck", new Color(0.86f, 0.93f, 0.98f, 0.78f), cloudTex);
            ownedMaterials.Add(mat);

            CreateRenderChild("VoidCloudDeck", mesh, mat);
        }

        private static void AppendCloudDisc(float baseY, float radius, float waveAmp, int rings, int segments, float phase,
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var centerIdx = vertices.Count;
            vertices.Add(new Vector3(0f, baseY, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));

            var ringStart = vertices.Count;
            for (var r = 1; r <= rings; r++)
            {
                var frac = r / (float)rings;
                var dist = radius * frac;
                for (var s = 0; s < segments; s++)
                {
                    var theta = s * (Mathf.PI * 2f) / segments;
                    var cos = Mathf.Cos(theta);
                    var sin = Mathf.Sin(theta);
                    var wave = Mathf.Sin(theta * 3f + phase) * Mathf.Cos(frac * Mathf.PI * 2f + phase) * waveAmp;
                    vertices.Add(new Vector3(cos * dist, baseY + wave, sin * dist));
                    uvs.Add(new Vector2(0.5f + cos * frac * 0.5f, 0.5f + sin * frac * 0.5f));
                }
            }

            for (var s = 0; s < segments; s++)
            {
                var curr = ringStart + s;
                var next = ringStart + (s + 1) % segments;
                triangles.Add(centerIdx); triangles.Add(next); triangles.Add(curr);
            }

            for (var r = 0; r < rings - 1; r++)
            {
                var innerBase = ringStart + r * segments;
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
        }

        private static Texture2D CreateVoidCloudTexture()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "ArenaVoidCloudTex",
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
                    var radial = Mathf.Sqrt(dx * dx + dy * dy);
                    var edgeFade = 1f - SmoothStep(0.52f, 0.98f, radial);
                    var wisp = ValueNoise2D(u, v, 5, 17) * 0.6f + ValueNoise2D(u, v, 11, 41) * 0.4f;
                    var alpha = Mathf.Clamp01(edgeFade * Mathf.Lerp(0.58f, 1.0f, wisp));
                    var tint = Mathf.Lerp(0.90f, 1.0f, wisp);
                    var r = (byte)Mathf.RoundToInt(tint * 238f);
                    var g = (byte)Mathf.RoundToInt(tint * 246f);
                    var b = (byte)Mathf.RoundToInt(tint * 255f);
                    var a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * size + x] = new Color32(r, g, b, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private void BuildCloudRings()
        {
            var cloudMat = CreateUrpLitMaterial("ArenaCloudRing", new Color(0.95f, 0.97f, 1.0f, 1f), 0.04f);
            ownedMaterials.Add(cloudMat);

            var minSafeRadius = Mathf.Max(85f, (float)ArenaTerrain.TotalHalfExtent + 44f);
            var innerMesh = BuildCloudRingMesh("CloudRingInnerMesh", count: 10, minRadius: minSafeRadius, maxRadius: 142f, minY: -8f, maxY: 22f, seed: 20261214);
            var outerMesh = BuildCloudRingMesh("CloudRingOuterMesh", count: 12, minRadius: 150f, maxRadius: 218f, minY: -10f, maxY: 34f, seed: 20261229);
            ownedMeshes.Add(innerMesh);
            ownedMeshes.Add(outerMesh);

            innerCloudRing = CreateRenderChild("CloudRingInner", innerMesh, cloudMat).transform;
            outerCloudRing = CreateRenderChild("CloudRingOuter", outerMesh, cloudMat).transform;
        }

        private static Mesh BuildCloudRingMesh(string meshName, int count, float minRadius, float maxRadius, float minY, float maxY, int seed)
        {
            var rng = new System.Random(seed);
            var vertices = new List<Vector3>(count * 5 * IcoVerts.Length);
            var triangles = new List<int>(count * 5 * IcoTris.Length);

            for (var i = 0; i < count; i++)
            {
                var baseAngle = (i + (float)rng.NextDouble() * 0.65f) * (Mathf.PI * 2f) / count;
                var radius = Mathf.Lerp(minRadius, maxRadius, (float)rng.NextDouble());
                var y = Mathf.Lerp(minY, maxY, (float)rng.NextDouble());
                var center = new Vector3(Mathf.Cos(baseAngle) * radius, y, Mathf.Sin(baseAngle) * radius);
                var tangent = new Vector3(-Mathf.Sin(baseAngle), 0f, Mathf.Cos(baseAngle));
                var normal = new Vector3(Mathf.Cos(baseAngle), 0f, Mathf.Sin(baseAngle));
                var scale = Mathf.Lerp(5.5f, 10.5f, (float)rng.NextDouble());

                // Central + flanking stylized low-poly puffs form one cohesive cloud silhouette.
                AppendIcospherePuff(center, new Vector3(scale * 1.45f, scale * 0.62f, scale * 1.05f), vertices, triangles);
                AppendIcospherePuff(center + tangent * (scale * 1.05f) + new Vector3(0f, -scale * 0.12f, 0f),
                    new Vector3(scale * 1.05f, scale * 0.48f, scale * 0.85f), vertices, triangles);
                AppendIcospherePuff(center - tangent * (scale * 1.02f) + new Vector3(0f, -scale * 0.14f, 0f),
                    new Vector3(scale * 0.98f, scale * 0.46f, scale * 0.82f), vertices, triangles);
                AppendIcospherePuff(center + tangent * (scale * 0.35f) + normal * (scale * 0.32f) + new Vector3(0f, scale * 0.28f, 0f),
                    new Vector3(scale * 0.88f, scale * 0.50f, scale * 0.78f), vertices, triangles);
                AppendIcospherePuff(center - tangent * (scale * 0.42f) - normal * (scale * 0.28f) + new Vector3(0f, scale * 0.18f, 0f),
                    new Vector3(scale * 0.80f, scale * 0.44f, scale * 0.72f), vertices, triangles);
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendIcospherePuff(Vector3 center, Vector3 radii, List<Vector3> vertices, List<int> triangles)
        {
            var baseIndex = vertices.Count;
            for (var i = 0; i < IcoVerts.Length; i++)
            {
                var v = IcoVerts[i];
                vertices.Add(new Vector3(center.x + v.x * radii.x, center.y + v.y * radii.y, center.z + v.z * radii.z));
            }
            for (var i = 0; i < IcoTris.Length; i++)
                triangles.Add(baseIndex + IcoTris[i]);
        }

        private void BuildDistantScenery()
        {
            var mesh = new Mesh { name = "DistantSceneryMesh" };
            var vertices = new List<Vector3>(800);
            var rockTriangles = new List<int>(2400);
            var capTriangles = new List<int>(600);

            // 7 deterministic low-detail floating islands/pillars around R = 140m..285m blending into 65m-380m fog.
            var specs = new[]
            {
                (angleDeg:  24f, dist: 155f, y:   8f, topR: 15f, depth: 24f, capH: 2.2f, spire: true),
                (angleDeg:  76f, dist: 215f, y:  16f, topR: 20f, depth: 34f, capH: 2.8f, spire: true),
                (angleDeg: 132f, dist: 175f, y:  -4f, topR: 13f, depth: 21f, capH: 1.8f, spire: false),
                (angleDeg: 188f, dist: 255f, y:  20f, topR: 23f, depth: 40f, capH: 3.1f, spire: true),
                (angleDeg: 236f, dist: 145f, y:   4f, topR: 12f, depth: 20f, capH: 1.7f, spire: false),
                (angleDeg: 286f, dist: 280f, y:  14f, topR: 24f, depth: 38f, capH: 3.0f, spire: true),
                (angleDeg: 334f, dist: 205f, y:  -8f, topR: 16f, depth: 26f, capH: 2.1f, spire: false)
            };

            for (var i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                var rad = s.angleDeg * Mathf.Deg2Rad;
                var center = new Vector3(Mathf.Cos(rad) * s.dist, s.y, Mathf.Sin(rad) * s.dist);
                AppendDistantIsland(center, s.topR, s.depth, s.capH, i + 1, vertices, rockTriangles, capTriangles);
                if (s.spire)
                {
                    var offset = new Vector3(-Mathf.Sin(rad) * (s.topR * 1.35f), -s.depth * 0.18f, Mathf.Cos(rad) * (s.topR * 1.35f));
                    AppendDistantIsland(center + offset, s.topR * 0.42f, s.depth * 0.72f, s.capH * 0.55f, i + 21, vertices, rockTriangles, capTriangles);
                }
            }

            mesh.SetVertices(vertices);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(rockTriangles, 0);
            mesh.SetTriangles(capTriangles, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            ownedMeshes.Add(mesh);

            var rockMat = CreateUrpLitMaterial("ArenaDistantRock", new Color(0.45f, 0.52f, 0.61f, 1f), 0.06f);
            var capMat = CreateUrpLitMaterial("ArenaDistantCap", new Color(0.43f, 0.59f, 0.47f, 1f), 0.05f);
            ownedMaterials.Add(rockMat);
            ownedMaterials.Add(capMat);

            CreateRenderChild("DistantScenery", mesh, new[] { rockMat, capMat });
        }

        private static void AppendDistantIsland(Vector3 center, float topRadius, float rockDepth, float capHeight, int variant,
            List<Vector3> vertices, List<int> rockTriangles, List<int> capTriangles)
        {
            const int sides = 10;
            var topCenter = vertices.Count;
            vertices.Add(new Vector3(center.x, center.y + capHeight, center.z));

            var rimStart = vertices.Count;
            var midStart = rimStart + sides;
            for (var s = 0; s < sides; s++)
            {
                var theta = s * (Mathf.PI * 2f) / sides;
                var jitter = 1f + 0.16f * Mathf.Sin(theta * 2f + variant) + 0.10f * Mathf.Cos(theta * 3f + variant * 1.7f);
                var r = topRadius * jitter;
                vertices.Add(new Vector3(center.x + Mathf.Cos(theta) * r, center.y, center.z + Mathf.Sin(theta) * r));
            }
            for (var s = 0; s < sides; s++)
            {
                var theta = s * (Mathf.PI * 2f) / sides + 0.15f;
                var jitter = 0.62f + 0.10f * Mathf.Cos(theta * 3f + variant);
                var r = topRadius * jitter;
                vertices.Add(new Vector3(center.x + Mathf.Cos(theta) * r, center.y - rockDepth * 0.45f, center.z + Mathf.Sin(theta) * r));
            }

            var tipIdx = vertices.Count;
            vertices.Add(new Vector3(center.x, center.y - rockDepth, center.z));

            for (var s = 0; s < sides; s++)
            {
                var sNext = (s + 1) % sides;
                var r0 = rimStart + s;
                var r1 = rimStart + sNext;
                var m0 = midStart + s;
                var m1 = midStart + sNext;

                // Top cap (+Y facing)
                capTriangles.Add(topCenter); capTriangles.Add(r1); capTriangles.Add(r0);

                // Upper cliff skirt + lower tapered spire
                rockTriangles.Add(r0); rockTriangles.Add(r1); rockTriangles.Add(m1);
                rockTriangles.Add(r0); rockTriangles.Add(m1); rockTriangles.Add(m0);
                rockTriangles.Add(m0); rockTriangles.Add(m1); rockTriangles.Add(tipIdx);
            }
        }

        private GameObject CreateRenderChild(string childName, Mesh mesh, Material material)
            => CreateRenderChild(childName, mesh, new[] { material });

        private GameObject CreateRenderChild(string childName, Mesh mesh, Material[] materials)
        {
            var child = new GameObject(childName, typeof(MeshFilter), typeof(MeshRenderer));
            child.layer = 0;
            child.transform.SetParent(transform, false);
            child.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return child;
        }

        private static Material CreateUrpLitMaterial(string name, Color color, float smoothness)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var mat = new Material(shader) { name = name };
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            return mat;
        }

        private static Material CreateUrpUnlitTransparentMaterial(string name, Color color, Texture2D map)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
            var mat = new Material(shader) { name = name };
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            if (map != null)
            {
                mat.SetTexture("_BaseMap", map);
                mat.SetTexture("_MainTex", map);
            }
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            var t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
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
            if (hasSnapshot && activeOwner == this)
            {
                RenderSettings.skybox = previousSettings.Skybox;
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
        }
#endif
    }
}
