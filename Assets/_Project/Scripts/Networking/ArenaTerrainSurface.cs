using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    /// <summary>Builds the deterministic 5-island organic Arena_MVP MeshCollider surface on both server and client.</summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshCollider))]
    public sealed partial class ArenaTerrainSurface : MonoBehaviour
    {
        private const float BottomInset = 0.45f;
        private Mesh generatedMesh;
#if !UNITY_SERVER
        public const string IslandTemplateResourcePath = "Environment/ArenaTerrainIslandTemplate";
        public const string CliffTemplateResourcePath = "Environment/ArenaTerrainCliffTemplate";
        private const int IslandTexSize = 128;
        private const int DetailTexSize = 128;
        private const int CliffTexSize = 128;
        private static Color32[][] cachedIslandPixels;
        private static Color32[] cachedDetailAlbedoPixels;
        private static Color32[] cachedDetailNormalPixels;
        private static Color32[] cachedCliffPixels;
        private static Color32[] cachedCliffNormalPixels;

        private Mesh meadowRenderMesh;
        private Mesh tuftsMesh;
        private Mesh rimDecorMesh;
        private Material[] islandMaterials;
        private Material cliffMaterial;
        private Material tuftMaterial;
        private Material rimRockMaterial;
        private Material flowerMaterial;
        private Texture2D[] islandTextures;
        private Texture2D detailAlbedoTexture;
        private Texture2D detailNormalTexture;
        private Texture2D cliffTexture;
        private Texture2D cliffNormalTexture;
#endif

        private void Awake() => EnsureBuilt();

        public void EnsureBuilt()
        {
            if (generatedMesh != null) return;
            generatedMesh = BuildMesh();
            var meshCollider = GetComponent<MeshCollider>();
            meshCollider.convex = false;
            meshCollider.sharedMesh = generatedMesh;
            if (TryGetComponent<MeshFilter>(out var filter))
                filter.sharedMesh = generatedMesh;
#if !UNITY_SERVER
            if (MeadowVisualAssets.ShouldPresent) ApplyVisuals();
            else
            {
                if (TryGetComponent<MeshRenderer>(out var renderer)) renderer.enabled = false;
                if (filter != null) filter.sharedMesh = null;
            }
#endif
            Physics.SyncTransforms();
        }

        public static Mesh BuildMesh()
        {
            var islandCount = ArenaTerrain.Islands.Count;
            var vertices = new List<Vector3>(6400);
            var uvs = new List<Vector2>(6400);
            var topSubmeshes = new List<int>[islandCount];
            var cliffTriangles = new List<int>(4800);

            for (var i = 0; i < islandCount; i++)
            {
                topSubmeshes[i] = new List<int>(6400);
                AppendIsland(ArenaTerrain.Islands[i], vertices, uvs, topSubmeshes[i], cliffTriangles, normalizedUv: true);
            }

            var mesh = new Mesh { name = "ArenaTerrainSurface" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = islandCount + 1;
            for (var i = 0; i < islandCount; i++)
                mesh.SetTriangles(topSubmeshes[i], i);
            mesh.SetTriangles(cliffTriangles, islandCount);
            mesh.RecalculateNormals();
#if !UNITY_SERVER
            mesh.RecalculateTangents();
#endif
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Builds a single island mesh (submesh 0 = top grass, submesh 1 = cliff) for lightweight presentation stages without altering gameplay terrain.</summary>
        public static Mesh BuildSingleIslandMesh(int islandIndex)
        {
            var island = ArenaTerrain.Islands[islandIndex];
            var vertices = new List<Vector3>(1600);
            var uvs = new List<Vector2>(1600);
            var topTriangles = new List<int>(6400);
            var cliffTriangles = new List<int>(1200);
            AppendIsland(island, vertices, uvs, topTriangles, cliffTriangles, normalizedUv: true);

            var mesh = new Mesh { name = "ArenaTerrainIsland_" + islandIndex };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(topTriangles, 0);
            mesh.SetTriangles(cliffTriangles, 1);
            mesh.RecalculateNormals();
#if !UNITY_SERVER
            mesh.RecalculateTangents();
#endif
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendIsland(ArenaTerrain.IslandShape island, List<Vector3> vertices, List<Vector2> uvs,
            List<int> topTriangles, List<int> cliffTriangles, bool normalizedUv)
        {
            var rings = island.RadialRings;
            var segs = island.AngularSegments;
            var cx = island.CenterX;
            var cz = island.CenterZ;
            var invSizeX = island.SizeX > 1e-6 ? 1.0 / island.SizeX : 0.0;
            var invSizeZ = island.SizeZ > 1e-6 ? 1.0 / island.SizeZ : 0.0;

            Vector2 TopUv(double x, double z) => normalizedUv
                ? new Vector2((float)((x - island.MinX) * invSizeX), (float)((z - island.MinZ) * invSizeZ))
                : new Vector2((float)(x * 0.25), (float)(z * 0.25));

            // Concentric polar top surface (submesh 0: grass) with upward +Y normals.
            var centerIdx = vertices.Count;
            vertices.Add(new Vector3((float)cx, (float)island.HeightAt(cx, cz), (float)cz));
            uvs.Add(TopUv(cx, cz));

            var ringStart = vertices.Count;
            for (var ring = 1; ring <= rings; ring++)
            {
                var frac = ring / (double)rings;
                for (var s = 0; s < segs; s++)
                {
                    var theta = s * 2.0 * System.Math.PI / segs;
                    var r = island.RadiusAt(theta) * frac;
                    var x = cx + r * System.Math.Cos(theta);
                    var z = cz + r * System.Math.Sin(theta);
                    vertices.Add(new Vector3((float)x, (float)island.HeightAt(x, z), (float)z));
                    uvs.Add(TopUv(x, z));
                }
            }

            // Inner fan around center vertex.
            for (var s = 0; s < segs; s++)
            {
                var curr = ringStart + s;
                var next = ringStart + (s + 1) % segs;
                topTriangles.Add(centerIdx); topTriangles.Add(next); topTriangles.Add(curr);
            }

            // Concentric quads between adjacent rings.
            for (var ring = 0; ring < rings - 1; ring++)
            {
                var innerBase = ringStart + ring * segs;
                var outerBase = innerBase + segs;
                for (var s = 0; s < segs; s++)
                {
                    var sNext = (s + 1) % segs;
                    var i0 = innerBase + s;
                    var i1 = innerBase + sNext;
                    var o0 = outerBase + s;
                    var o1 = outerBase + sNext;
                    topTriangles.Add(i0); topTriangles.Add(i1); topTriangles.Add(o1);
                    topTriangles.Add(i0); topTriangles.Add(o1); topTriangles.Add(o0);
                }
            }

            // Curved cliff side wall (submesh 1: rock) with unshared seam vertices for clean normals and continuous UV.
            var botY = (float)ArenaTerrain.IslandBottomY;
            var wallStart = vertices.Count;
            var arcLen = 0f;
            var prevEdge = Vector2.zero;
            for (var s = 0; s <= segs; s++)
            {
                var idx = s % segs;
                var theta = idx * 2.0 * System.Math.PI / segs;
                var cos = System.Math.Cos(theta);
                var sin = System.Math.Sin(theta);
                var rTop = island.RadiusAt(theta);
                var rBot = System.Math.Max(0.5, rTop - BottomInset);
                var tx = cx + rTop * cos;
                var tz = cz + rTop * sin;
                var topY = (float)island.HeightAt(tx, tz);
                var edge2D = new Vector2((float)tx, (float)tz);
                if (s > 0) arcLen += Vector2.Distance(prevEdge, edge2D);
                prevEdge = edge2D;

                var u = arcLen * (normalizedUv ? 0.22f : 0.25f);
                vertices.Add(new Vector3((float)tx, topY, (float)tz));
                uvs.Add(new Vector2(u, normalizedUv ? 1f : topY * 0.4f));
                vertices.Add(new Vector3((float)(cx + rBot * cos), botY, (float)(cz + rBot * sin)));
                uvs.Add(new Vector2(u, normalizedUv ? 0f : botY * 0.4f));
            }
            for (var s = 0; s < segs; s++)
            {
                var top0 = wallStart + s * 2;
                var bot0 = top0 + 1;
                var top1 = top0 + 2;
                var bot1 = top0 + 3;
                cliffTriangles.Add(top0); cliffTriangles.Add(top1); cliffTriangles.Add(bot1);
                cliffTriangles.Add(top0); cliffTriangles.Add(bot1); cliffTriangles.Add(bot0);
            }

            // Watertight bottom cap fan facing -Y.
            var botCenter = vertices.Count;
            vertices.Add(new Vector3((float)cx, botY, (float)cz));
            uvs.Add(new Vector2(0.5f, 0.05f));
            var botRingStart = vertices.Count;
            for (var s = 0; s < segs; s++)
            {
                var theta = s * 2.0 * System.Math.PI / segs;
                var rBot = System.Math.Max(0.5, island.RadiusAt(theta) - BottomInset);
                var bx = cx + rBot * System.Math.Cos(theta);
                var bz = cz + rBot * System.Math.Sin(theta);
                vertices.Add(new Vector3((float)bx, botY, (float)bz));
                uvs.Add(new Vector2((float)(bx * 0.1), 0.05f));
            }
            for (var s = 0; s < segs; s++)
            {
                var curr = botRingStart + s;
                var next = botRingStart + (s + 1) % segs;
                cliffTriangles.Add(botCenter); cliffTriangles.Add(curr); cliffTriangles.Add(next);
            }
        }

#if !UNITY_SERVER
        private static readonly (string, Color, float)[] islandThemes = new[]
            {
                ("ArenaIsland1_Meadow", Color.white, 0.14f),
                ("ArenaIsland2_Sandstone", new Color(0.92f, 0.78f, 0.54f, 1f), 0.11f),
                ("ArenaIsland3_AutumnGrove", new Color(0.76f, 0.72f, 0.36f, 1f), 0.13f),
                ("ArenaIsland4_VolcanicSlate", new Color(0.62f, 0.70f, 0.80f, 1f), 0.18f),
                ("ArenaIsland5_GoldenHighland", new Color(0.88f, 0.76f, 0.42f, 1f), 0.15f)
            };

        private void ApplyVisuals()
        {
            if (!TryGetComponent<MeshRenderer>(out var meshRenderer)) return;
            var fallbackTemplate = meshRenderer.sharedMaterial;
            var islandTemplate = Resources.Load<Material>(IslandTemplateResourcePath) ?? fallbackTemplate;
            var cliffTemplate = Resources.Load<Material>(CliffTemplateResourcePath) ?? fallbackTemplate;

            detailAlbedoTexture = CreateMicroDetailAlbedoTexture();
            detailNormalTexture = CreateMicroDetailNormalTexture();
            cliffTexture = CreateCliffTexture();
            cliffNormalTexture = CreateCliffNormalTexture();

            // Distinct vibrant party-brawler terrain tint per island (harmonious across all 5 stages):
            // 0: Đảo Tát (spring meadow), 1: Đảo Dép (sunlit sandstone), 2: Đảo Chổi (autumn grove),
            // 3: Đảo Súng (alpine slate), 4: Đảo Tổng Lực (golden highland).
            islandTextures = new Texture2D[islandThemes.Length];
            islandMaterials = new Material[islandThemes.Length];
            var allMaterials = new Material[islandThemes.Length + 1];
            for (var i = 0; i < islandThemes.Length; i++)
            {
                if (i != 0) islandTextures[i] = CreateIslandSurfaceTexture(i, ArenaTerrain.Islands[i]);
                var mat = CreateIslandMaterial(i, islandTemplate, islandTextures[i], detailAlbedoTexture, detailNormalTexture);
                islandMaterials[i] = mat;
                allMaterials[i] = mat;
            }

            cliffMaterial = CreateCliffMaterial(cliffTemplate, cliffTexture, cliffNormalTexture);
            allMaterials[islandThemes.Length] = cliffMaterial;

            tuftMaterial = CloneUrpMaterial(fallbackTemplate, "ArenaGrassTufts", new Color(0.36f, 0.72f, 0.28f, 1f), 0.12f, null);
            rimRockMaterial = CloneUrpMaterial(fallbackTemplate, "ArenaRimPebbles", new Color(0.72f, 0.68f, 0.60f, 1f), 0.14f, null);
            flowerMaterial = CloneUrpMaterial(fallbackTemplate, "ArenaMeadowFlowers", new Color(1.00f, 0.94f, 0.68f, 1f), 0.22f, null);
            meshRenderer.sharedMaterials = allMaterials;
            // Keep the original collider mesh intact. Remove only the first island's old visible cliff.
            meadowRenderMesh = Instantiate(generatedMesh);
            var cliffIndices = generatedMesh.GetTriangles(islandThemes.Length);
            var oldMeadowCount = ArenaTerrain.Islands[0].AngularSegments * 9;
            var remainingCliffs = new int[cliffIndices.Length - oldMeadowCount];
            System.Array.Copy(cliffIndices, oldMeadowCount, remainingCliffs, 0, remainingCliffs.Length);
            meadowRenderMesh.SetTriangles(remainingCliffs, islandThemes.Length);
            GetComponent<MeshFilter>().sharedMesh = meadowRenderMesh;

            BuildMeadowCliffs();
            tuftsMesh = BuildGrassTuftsMesh();
            var tuftsObject = new GameObject("GrassTufts", typeof(MeshFilter), typeof(MeshRenderer)) { layer = 0 };
            tuftsObject.transform.SetParent(transform, false);
            tuftsObject.GetComponent<MeshFilter>().sharedMesh = tuftsMesh;
            var tuftsRenderer = tuftsObject.GetComponent<MeshRenderer>();
            tuftsRenderer.sharedMaterial = tuftMaterial;
            tuftsRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            rimDecorMesh = BuildIslandRimDecorMesh();
            var decorObject = new GameObject("IslandRimDecor", typeof(MeshFilter), typeof(MeshRenderer)) { layer = 0 };
            decorObject.transform.SetParent(transform, false);
            decorObject.GetComponent<MeshFilter>().sharedMesh = rimDecorMesh;
            var decorRenderer = decorObject.GetComponent<MeshRenderer>();
            decorRenderer.sharedMaterials = new[] { rimRockMaterial, flowerMaterial };
            decorRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // The menu owns its visual resources independently of the arena scene.
        public static Material[] CreateIslandPresentationMaterials(int islandIndex, Material fallback, List<Texture> textures)
        {
            var surface = islandIndex == 0 ? null : CreateIslandSurfaceTexture(islandIndex, ArenaTerrain.Islands[islandIndex]);
            var detail = CreateMicroDetailAlbedoTexture();
            var detailNormal = CreateMicroDetailNormalTexture();
            var cliff = CreateCliffTexture();
            var cliffNormal = CreateCliffNormalTexture();
            if (surface != null) textures.Add(surface);
            textures.AddRange(new[] { detail, detailNormal, cliff, cliffNormal });
            return new[]
            {
                CreateIslandMaterial(islandIndex, Resources.Load<Material>(IslandTemplateResourcePath) ?? fallback, surface, detail, detailNormal),
                CreateCliffMaterial(Resources.Load<Material>(CliffTemplateResourcePath) ?? fallback, cliff, cliffNormal)
            };
        }

        private static Material CreateIslandMaterial(int index, Material template, Texture2D surface, Texture2D detail, Texture2D normal)
        {
            var theme = islandThemes[index];
            if (index == 0) return new Material(MeadowVisualAssets.Material("Ground")) { name = theme.Item1 };
            var material = CloneUrpMaterial(template, theme.Item1, theme.Item2, theme.Item3, surface);
            ConfigureDetailMaps(material, detail, normal, tile: 6.5f, albedoScale: 1.0f, normalScale: 0.42f);
            return material;
        }

        private static Material CreateCliffMaterial(Material template, Texture2D surface, Texture2D normal)
        {
            var material = CloneUrpMaterial(template, "ArenaCliffSurface", new Color(0.66f, 0.62f, 0.56f, 1f), 0.10f, surface);
            ConfigureNormalMap(material, normal, bumpScale: 0.78f);
            return material;
        }

        private static Material CloneUrpMaterial(Material template, string name, Color color, float smoothness, Texture2D map)
        {
            var mat = template != null
                ? new Material(template)
                : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.name = name;
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            mat.SetFloat("_Smoothness", smoothness);
            if (map != null)
            {
                mat.SetTexture("_BaseMap", map);
                mat.SetTexture("_MainTex", map);
            }
            return mat;
        }

        private static void ConfigureNormalMap(Material mat, Texture2D normalMap, float bumpScale)
        {
            if (mat == null || normalMap == null) return;
            if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", normalMap);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpScale);
            mat.EnableKeyword("_NORMALMAP");
        }

        private static void ConfigureDetailMaps(Material mat, Texture2D detailAlbedo, Texture2D detailNormal,
            float tile, float albedoScale, float normalScale)
        {
            if (mat == null) return;
            if (detailAlbedo != null && mat.HasProperty("_DetailAlbedoMap"))
            {
                mat.SetTexture("_DetailAlbedoMap", detailAlbedo);
                mat.SetTextureScale("_DetailAlbedoMap", new Vector2(tile, tile));
                if (mat.HasProperty("_DetailAlbedoMapScale")) mat.SetFloat("_DetailAlbedoMapScale", albedoScale);
            }
            if (detailNormal != null && mat.HasProperty("_DetailNormalMap"))
            {
                mat.SetTexture("_DetailNormalMap", detailNormal);
                if (mat.HasProperty("_DetailNormalMapScale")) mat.SetFloat("_DetailNormalMapScale", normalScale);
            }
            mat.EnableKeyword("_DETAIL_MULX2");
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            var t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float TileableValueNoise(float u, float v, int period, int seed)
        {
            var fx = u * period;
            var fy = v * period;
            var x0 = Mathf.FloorToInt(fx) % period; if (x0 < 0) x0 += period;
            var y0 = Mathf.FloorToInt(fy) % period; if (y0 < 0) y0 += period;
            var x1 = (x0 + 1) % period;
            var y1 = (y0 + 1) % period;
            var tx = fx - Mathf.Floor(fx); tx = tx * tx * (3f - 2f * tx);
            var ty = fy - Mathf.Floor(fy); ty = ty * ty * (3f - 2f * ty);
            float Hash(int hx, int hy)
            {
                var h = (hx * 374761393) ^ (hy * 668265263) ^ (seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0x7fffffff) / (float)0x7fffffff;
            }
            var a = Mathf.Lerp(Hash(x0, y0), Hash(x1, y0), tx);
            var b = Mathf.Lerp(Hash(x0, y1), Hash(x1, y1), tx);
            return Mathf.Lerp(a, b, ty);
        }

        /// <summary>Generates a world-aligned 128x128 stylized biome map per island with height/slope shading and crisp edge-gap border.</summary>
        private static Texture2D CreateIslandSurfaceTexture(int islandIndex, ArenaTerrain.IslandShape island)
        {
            const int size = IslandTexSize;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "ArenaIslandTex_" + islandIndex,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            if (cachedIslandPixels == null)
                cachedIslandPixels = new Color32[ArenaTerrain.Islands.Count][];

            var pixels = cachedIslandPixels[islandIndex];
            if (pixels == null)
            {
                pixels = GenerateIslandPixels(islandIndex, island, size);
                cachedIslandPixels[islandIndex] = pixels;
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Color32[] GenerateIslandPixels(int islandIndex, ArenaTerrain.IslandShape island, int size)
        {
            // Palette accents multiplied cleanly against each island's URP Lit _BaseColor.
            Color lowTone, midTone, highTone, slopeTone, rimSoilTone, rimEdgeHighlight;
            switch (islandIndex)
            {
                case 0: // Spring Meadow (Đảo Tát)
                    lowTone = new Color(0.66f, 0.84f, 0.62f);
                    midTone = new Color(0.86f, 0.96f, 0.76f);
                    highTone = new Color(1.00f, 1.00f, 0.80f);
                    slopeTone = new Color(0.84f, 0.79f, 0.60f);
                    rimSoilTone = new Color(1.00f, 0.76f, 0.56f);
                    rimEdgeHighlight = new Color(1.00f, 0.90f, 0.72f);
                    break;
                case 1: // Sunlit Sandstone Coast (Đảo Dép)
                    lowTone = new Color(0.76f, 0.86f, 0.72f); // subtle coastal sage pockets
                    midTone = new Color(0.95f, 0.92f, 0.82f);
                    highTone = new Color(1.00f, 0.99f, 0.90f);
                    slopeTone = new Color(0.88f, 0.76f, 0.64f);
                    rimSoilTone = new Color(0.98f, 0.90f, 0.80f);
                    rimEdgeHighlight = new Color(1.00f, 0.97f, 0.90f);
                    break;
                case 2: // Autumn Harvest Grove (Đảo Chổi)
                    lowTone = new Color(0.62f, 0.84f, 0.66f); // deeper jade crater basin
                    midTone = new Color(0.92f, 0.90f, 0.72f);
                    highTone = new Color(1.00f, 0.94f, 0.68f); // sunny honey-gold rim
                    slopeTone = new Color(0.96f, 0.72f, 0.54f);
                    rimSoilTone = new Color(1.00f, 0.70f, 0.50f);
                    rimEdgeHighlight = new Color(1.00f, 0.86f, 0.66f);
                    break;
                case 3: // Alpine Mist-Slate Ridge (Đảo Súng)
                    lowTone = new Color(0.74f, 0.80f, 0.90f);
                    midTone = new Color(0.84f, 0.92f, 0.94f);
                    highTone = new Color(0.98f, 1.00f, 0.98f); // sunlit pale crest
                    slopeTone = new Color(0.66f, 0.72f, 0.82f);
                    rimSoilTone = new Color(0.94f, 0.96f, 0.98f);
                    rimEdgeHighlight = new Color(1.00f, 1.00f, 1.00f);
                    break;
                default: // Royal Golden Highland (Đảo Tổng Lực)
                    lowTone = new Color(0.74f, 0.84f, 0.64f);
                    midTone = new Color(0.94f, 0.94f, 0.76f);
                    highTone = new Color(1.00f, 0.99f, 0.82f);
                    slopeTone = new Color(0.88f, 0.78f, 0.62f);
                    rimSoilTone = new Color(0.98f, 0.92f, 0.78f);
                    rimEdgeHighlight = new Color(1.00f, 0.98f, 0.88f);
                    break;
            }

            // Single-pass height grid & angular radius LUT eliminate redundant trig/height evaluations during scene load.
            var heights = new float[size * size];
            for (var py = 0; py < size; py++)
            {
                var wz = island.MinZ + ((py + 0.5) / size) * island.SizeZ;
                var row = py * size;
                for (var px = 0; px < size; px++)
                {
                    var wx = island.MinX + ((px + 0.5) / size) * island.SizeX;
                    heights[row + px] = (float)island.HeightAt(wx, wz);
                }
            }

            const int lutSize = 512;
            var radiusLut = new float[lutSize];
            for (var k = 0; k < lutSize; k++)
                radiusLut[k] = Mathf.Max(0.001f, (float)island.RadiusAt(k * (System.Math.PI * 2.0) / lutSize));

            var invStepX = (float)(size / (2.0 * island.SizeX));
            var invStepZ = (float)(size / (2.0 * island.SizeZ));
            var invTwoPi = lutSize / (Mathf.PI * 2f);

            var pixels = new Color32[size * size];
            var seedOffset = islandIndex * 97 + 13;
            for (var py = 0; py < size; py++)
            {
                var v = (py + 0.5f) / size;
                var wz = (float)(island.MinZ + v * island.SizeZ);
                var lz = wz - (float)island.CenterZ;
                var row = py * size;
                var rowPrev = (py > 0 ? py - 1 : 0) * size;
                var rowNext = (py + 1 < size ? py + 1 : size - 1) * size;

                for (var px = 0; px < size; px++)
                {
                    var u = (px + 0.5f) / size;
                    var wx = (float)(island.MinX + u * island.SizeX);
                    var lx = wx - (float)island.CenterX;

                    var h = heights[row + px];
                    var pxPrev = px > 0 ? px - 1 : 0;
                    var pxNext = px + 1 < size ? px + 1 : size - 1;
                    var hx = (heights[row + pxNext] - heights[row + pxPrev]) * invStepX;
                    var hz = (heights[rowNext + px] - heights[rowPrev + px]) * invStepZ;
                    var slope = Mathf.Sqrt(hx * hx + hz * hz);

                    var distFromCenter = Mathf.Sqrt(lx * lx + lz * lz);
                    var ang = Mathf.Atan2(lz, lx);
                    if (ang < 0f) ang += Mathf.PI * 2f;
                    var lutIdx = (int)(ang * invTwoPi) & (lutSize - 1);
                    var rNorm = distFromCenter / radiusLut[lutIdx];

                    // Painterly multi-octave grass/stone dappling
                    var broad = TileableValueNoise(u, v, 5, seedOffset + 7);
                    var medium = TileableValueNoise(u, v, 11, seedOffset + 23);
                    var fine = TileableValueNoise(u, v, 24, seedOffset + 59);
                    var paintNoise = broad * 0.50f + medium * 0.32f + fine * 0.18f;

                    // Height-driven stylized ramp (sunny high ground vs cool valleys)
                    var hNorm = Mathf.Clamp01((h + 0.35f) / 1.15f);
                    var toneT = Mathf.Clamp01(hNorm * 0.72f + (paintNoise - 0.5f) * 0.38f);
                    var col = toneT < 0.5f
                        ? Color.Lerp(lowTone, midTone, toneT * 2f)
                        : Color.Lerp(midTone, highTone, (toneT - 0.5f) * 2f);

                    // Slope-exposed rocky/earthy patches
                    var slopeMask = SmoothStep(0.14f, 0.36f, slope + (medium - 0.5f) * 0.08f);
                    col = Color.Lerp(col, slopeTone, slopeMask * 0.55f);

                    // Island-specific landmark accents so each stage feels memorable immediately
                    if (islandIndex == 0)
                    {
                        // Subtle worn sunny arena ring on Center Island
                        var ring = 1f - SmoothStep(0.15f, 1.15f, Mathf.Abs(distFromCenter - 4.2f));
                        col = Color.Lerp(col, rimSoilTone, ring * 0.24f * (0.65f + 0.35f * medium));
                    }
                    else if (islandIndex == 1)
                    {
                        // Soft wind-rippled sandstone bands
                        var ripple = Mathf.Sin((u * 14f + v * 6f + broad * 1.4f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                        col = Color.Lerp(col, highTone, ripple * 0.12f);
                    }
                    else if (islandIndex == 4)
                    {
                        // Ceremonial sunlit stone terrace ring around the stepped plateau
                        var terrace = 1f - SmoothStep(0.10f, 0.85f, Mathf.Abs(distFromCenter - 4.9f));
                        col = Color.Lerp(col, rimEdgeHighlight, terrace * 0.30f);
                    }

                    // Crisp stylized rim border (rNorm 0.83..1.0) so players clearly read island edges & void gaps!
                    var rimJitter = (medium - 0.5f) * 0.045f;
                    var rimZone = SmoothStep(0.82f, 0.92f, rNorm + rimJitter);
                    var rimLip = SmoothStep(0.93f, 0.99f, rNorm + rimJitter * 0.5f);
                    var innerCrease = SmoothStep(0.84f, 0.89f, rNorm + rimJitter) * (1f - SmoothStep(0.89f, 0.93f, rNorm + rimJitter));
                    col = Color.Lerp(col, col * 0.84f, innerCrease * 0.35f);
                    col = Color.Lerp(col, rimSoilTone, rimZone * 0.74f);
                    col = Color.Lerp(col, rimEdgeHighlight, rimLip * 0.52f);

                    var micro = Mathf.Lerp(0.93f, 1.06f, fine);
                    pixels[row + px] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(col.r * micro * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(col.g * micro * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(col.b * micro * 255f), 0, 255),
                        255);
                }
            }
            return pixels;
        }

        /// <summary>Linear-space neutral (0.5) centered stylized brushwork micro-detail albedo for URP _DETAIL_MULX2.</summary>
        private static Texture2D CreateMicroDetailAlbedoTexture()
        {
            const int size = DetailTexSize;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: true)
            {
                name = "ArenaTerrainDetailAlbedo",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            if (cachedDetailAlbedoPixels == null)
            {
                var pixels = new Color32[size * size];
                for (var y = 0; y < size; y++)
                {
                    var v = y / (float)size;
                    for (var x = 0; x < size; x++)
                    {
                        var u = x / (float)size;
                        var tuft = TileableValueNoise(u, v, 10, 131) * 0.52f
                            + TileableValueNoise(u, v, 22, 167) * 0.32f
                            + TileableValueNoise(u, v, 44, 199) * 0.16f;
                        var val = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(108f, 148f, tuft)), 0, 255);
                        pixels[y * size + x] = new Color32(val, val, val, 255);
                    }
                }
                cachedDetailAlbedoPixels = pixels;
            }
            tex.SetPixels32(cachedDetailAlbedoPixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        /// <summary>Tileable tangent-space micro-detail normal map compatible with URP desktop UnpackNormalAG and RGB decoders.</summary>
        private static Texture2D CreateMicroDetailNormalTexture()
        {
            const int size = DetailTexSize;
            if (cachedDetailNormalPixels == null)
            {
                var heights = new float[size * size];
                for (var y = 0; y < size; y++)
                {
                    var v = y / (float)size;
                    for (var x = 0; x < size; x++)
                    {
                        var u = x / (float)size;
                        heights[y * size + x] = TileableValueNoise(u, v, 10, 131) * 0.55f
                            + TileableValueNoise(u, v, 24, 173) * 0.30f
                            + TileableValueNoise(u, v, 48, 223) * 0.15f;
                    }
                }
                cachedDetailNormalPixels = EncodeNormalPixels(heights, size, strength: 2.2f, tileV: true);
            }
            return CreateNormalTextureFromPixels("ArenaTerrainDetailNormal", cachedDetailNormalPixels, size);
        }

        /// <summary>Layered stylized cliff rock texture with turf overhang shadow at v=1, chiseled strata, and abyss taper at v=0.</summary>
        private static Texture2D CreateCliffTexture()
        {
            const int size = CliffTexSize;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "ArenaCliffTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            if (cachedCliffPixels == null)
            {
                var pixels = new Color32[size * size];
                var upperLit = new Color(0.86f, 0.80f, 0.72f);
                var midStrata = new Color(0.68f, 0.64f, 0.59f);
                var shadowCrevice = new Color(0.42f, 0.43f, 0.49f);
                var overhangTurf = new Color(0.38f, 0.56f, 0.30f);

                for (var y = 0; y < size; y++)
                {
                    var v = y / (float)size;
                    for (var x = 0; x < size; x++)
                    {
                        var u = x / (float)size;
                        var warp = (TileableValueNoise(u, v, 6, 401) - 0.5f) * 0.08f;
                        var vWarped = Mathf.Clamp01(v + warp);

                        var tierPhase = (vWarped * 4.5f) % 1f;
                        var ledgeTop = SmoothStep(0.70f, 0.94f, tierPhase);
                        var ledgeUnder = 1f - SmoothStep(0.0f, 0.22f, tierPhase);

                        var crackField = TileableValueNoise(u, v * 0.65f, 12, 439);
                        var crack = 1f - SmoothStep(0.0f, 0.09f, Mathf.Abs(crackField - 0.5f));
                        var rockGrain = TileableValueNoise(u, v, 20, 463) * 0.6f + TileableValueNoise(u, v, 40, 491) * 0.4f;

                        var col = Color.Lerp(midStrata, upperLit, ledgeTop * 0.72f + rockGrain * 0.22f);
                        col = Color.Lerp(col, shadowCrevice, Mathf.Clamp01(ledgeUnder * 0.62f + crack * 0.52f));

                        var lipWave = (TileableValueNoise(u, 0.25f, 10, 521) - 0.5f) * 0.045f;
                        var rimShadow = SmoothStep(0.76f, 0.86f, v + lipWave) * (1f - SmoothStep(0.86f, 0.93f, v + lipWave));
                        var turfLip = SmoothStep(0.89f, 0.95f, v + lipWave);
                        col = Color.Lerp(col, shadowCrevice * 0.78f, rimShadow * 0.70f);
                        col = Color.Lerp(col, overhangTurf, turfLip * 0.85f);

                        var bottomAO = 1f - SmoothStep(0.0f, 0.24f, v);
                        col = Color.Lerp(col, shadowCrevice * 0.65f, bottomAO * 0.65f);

                        pixels[y * size + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(col.r * 255f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(col.g * 255f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(col.b * 255f), 0, 255),
                            255);
                    }
                }
                cachedCliffPixels = pixels;
            }
            tex.SetPixels32(cachedCliffPixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Texture2D CreateCliffNormalTexture()
        {
            const int size = CliffTexSize;
            if (cachedCliffNormalPixels == null)
            {
                var heights = new float[size * size];
                for (var y = 0; y < size; y++)
                {
                    var v = y / (float)size;
                    for (var x = 0; x < size; x++)
                    {
                        var u = x / (float)size;
                        var warp = (TileableValueNoise(u, v, 6, 401) - 0.5f) * 0.08f;
                        var vWarped = Mathf.Clamp01(v + warp);
                        var tierPhase = (vWarped * 4.5f) % 1f;
                        var strataH = SmoothStep(0.08f, 0.88f, tierPhase) * 0.55f;
                        var crack = 1f - SmoothStep(0.0f, 0.09f, Mathf.Abs(TileableValueNoise(u, v * 0.65f, 12, 439) - 0.5f));
                        var facet = TileableValueNoise(u, v, 16, 463) * 0.35f;
                        heights[y * size + x] = Mathf.Clamp01(strataH + facet - crack * 0.35f);
                    }
                }
                cachedCliffNormalPixels = EncodeNormalPixels(heights, size, strength: 3.4f, tileV: false);
            }
            return CreateNormalTextureFromPixels("ArenaCliffNormal", cachedCliffNormalPixels, size);
        }

        /// <summary>Encodes tangent-space normals as (R=nx, G=ny, B=nz, A=255) so URP UnpackNormalAG (a*r) and RGB decoders both reconstruct exact normals.</summary>
        private static Color32[] EncodeNormalPixels(float[] heights, int size, float strength, bool tileV)
        {
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var ym = tileV ? (y - 1 + size) % size : Mathf.Max(0, y - 1);
                var yp = tileV ? (y + 1) % size : Mathf.Min(size - 1, y + 1);
                for (var x = 0; x < size; x++)
                {
                    var xm = (x - 1 + size) % size;
                    var xp = (x + 1) % size;
                    var dx = (heights[y * size + xp] - heights[y * size + xm]) * strength;
                    var dy = (heights[yp * size + x] - heights[ym * size + x]) * strength;
                    var n = new Vector3(-dx, -dy, 1f).normalized;
                    var bx = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
                    var by = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);
                    var bz = (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(bx, by, bz, 255);
                }
            }
            return pixels;
        }

        private static Texture2D CreateNormalTextureFromPixels(string name, Color32[] pixels, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true, linear: true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Mesh BuildGrassTuftsMesh()
        {
            var rng = new System.Random(17052026);
            var vertices = new List<Vector3>(4800);
            var normals = new List<Vector3>(4800);
            var triangles = new List<int>(4800);
            const double margin = 1.05;

            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
            {
                var island = ArenaTerrain.Islands[i];
                var distribution = i == 0 ? ArenaTerrain.BaselineMeadow : island;
                var targetCount = i == 0 ? 64 : (i == 1 || i == 3) ? 18 : 48;
                var placed = 0;
                for (var attempt = 0; attempt < targetCount * 8 && placed < targetCount; attempt++)
                {
                    var x = distribution.MinX + rng.NextDouble() * distribution.SizeX;
                    var z = distribution.MinZ + rng.NextDouble() * distribution.SizeZ;
                    if (!distribution.Contains(x, z, margin)) continue;
                    if (i == 0) { x *= ArenaTerrain.MeadowScale; z *= ArenaTerrain.MeadowScale; }
                    placed++;
                    var baseY = (float)island.HeightAt(x, z) - 0.02f;
                    var h = 0.19f + (float)rng.NextDouble() * 0.14f;
                    var w = 0.085f + (float)rng.NextDouble() * 0.04f;
                    var angle = (float)(rng.NextDouble() * System.Math.PI);
                    var root = new Vector3((float)x, baseY, (float)z);
                    if (i == 0) continue;
                    AppendBlade(root, w, h, angle, vertices, normals, triangles);
                    AppendBlade(root, w * 0.95f, h * 0.90f, angle + 0.85f, vertices, normals, triangles);
                    AppendBlade(root, w * 0.92f, h * 0.82f, angle + 1.75f, vertices, normals, triangles);
                    AppendBlade(root, w * 0.85f, h * 0.72f, angle + 2.55f, vertices, normals, triangles);
                }
            }

            var mesh = new Mesh { name = "ArenaGrassTuftsMesh" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendBlade(Vector3 root, float halfWidth, float height, float angle,
            List<Vector3> vertices, List<Vector3> normals, List<int> triangles)
        {
            var dx = Mathf.Cos(angle) * halfWidth;
            var dz = Mathf.Sin(angle) * halfWidth;
            var leanX = -Mathf.Sin(angle) * height * 0.22f;
            var leanZ = Mathf.Cos(angle) * height * 0.22f;
            var a = new Vector3(root.x - dx, root.y, root.z - dz);
            var b = new Vector3(root.x + dx, root.y, root.z + dz);
            var tip = new Vector3(root.x + leanX, root.y + height, root.z + leanZ);
            // Separate vertices per face with upward-biased normals prevent opposing-face normal cancellation.
            var nUp = new Vector3(leanX * 0.45f, 1f, leanZ * 0.45f).normalized;
            var i = vertices.Count;
            vertices.Add(a); vertices.Add(tip); vertices.Add(b);
            normals.Add(Vector3.up); normals.Add(nUp); normals.Add(Vector3.up);
            triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);

            var j = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(tip);
            normals.Add(Vector3.up); normals.Add(Vector3.up); normals.Add(nUp);
            triangles.Add(j); triangles.Add(j + 1); triangles.Add(j + 2);
        }

        /// <summary>Client-only low-profile rim border pebbles (submesh 0) & tiny stylized meadow blossoms (submesh 1), zero colliders.</summary>
        private static Mesh BuildIslandRimDecorMesh()
        {
            var rng = new System.Random(20261216);
            var vertices = new List<Vector3>(2400);
            var rockTriangles = new List<int>(3200);
            var flowerTriangles = new List<int>(1200);

            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
            {
                var island = ArenaTerrain.Islands[i];
                var distribution = i == 0 ? ArenaTerrain.BaselineMeadow : island;
                // Subtle stylized border pebbles perched along the rim band (rNorm ~ 0.87..0.93) to frame jump edges cleanly.
                var rimPebbleClusters = i == 0 ? 18 : 14;
                for (var c = 0; c < rimPebbleClusters; c++)
                {
                    var theta = (c + 0.15 + rng.NextDouble() * 0.70) * (System.Math.PI * 2.0) / rimPebbleClusters;
                    var rFrac = 0.87 + rng.NextDouble() * 0.055;
                    var r = island.RadiusAt(theta) * rFrac;
                    var px = island.CenterX + r * System.Math.Cos(theta);
                    var pz = island.CenterZ + r * System.Math.Sin(theta);
                    if (!island.Contains(px, pz, 0.45)) continue;

                    var py = (float)island.HeightAt(px, pz) - 0.02f;
                    var rx = 0.16f + (float)rng.NextDouble() * 0.16f;
                    var ry = 0.07f + (float)rng.NextDouble() * 0.07f;
                    var rz = 0.14f + (float)rng.NextDouble() * 0.14f;
                    var yaw = (float)(rng.NextDouble() * System.Math.PI * 2.0);
                    if (i != 0) AppendStylizedPebble(new Vector3((float)px, py, (float)pz), new Vector3(rx, ry, rz), yaw, vertices, rockTriangles);

                    // Companion smaller pebble tucked beside main stone
                    if (c % 2 == 0)
                    {
                        var ox = (float)(px + System.Math.Cos(yaw) * (rx * 1.15f));
                        var oz = (float)(pz + System.Math.Sin(yaw) * (rx * 1.15f));
                        if (island.Contains(ox, oz, 0.40))
                        {
                            var oy = (float)island.HeightAt(ox, oz) - 0.015f;
                            if (i != 0) AppendStylizedPebble(new Vector3(ox, oy, oz), new Vector3(rx * 0.58f, ry * 0.65f, rz * 0.58f), yaw + 1.1f, vertices, rockTriangles);
                        }
                    }
                }

                // Cheerful tiny meadow flower blossoms on grassy islands (0: Meadow, 2: Autumn, 4: Golden Highland).
                if (i == 0 || i == 2 || i == 4)
                {
                    var flowerCount = i == 0 ? 28 : 20;
                    var placed = 0;
                    for (var attempt = 0; attempt < flowerCount * 6 && placed < flowerCount; attempt++)
                    {
                        var x = distribution.MinX + rng.NextDouble() * distribution.SizeX;
                        var z = distribution.MinZ + rng.NextDouble() * distribution.SizeZ;
                        if (!distribution.Contains(x, z, 1.35)) continue;
                        if (i == 0) { x *= ArenaTerrain.MeadowScale; z *= ArenaTerrain.MeadowScale; }
                        placed++;
                        var fy = (float)island.HeightAt(x, z) + 0.055f + (float)rng.NextDouble() * 0.045f;
                        var fRad = 0.075f + (float)rng.NextDouble() * 0.045f;
                        var fYaw = (float)(rng.NextDouble() * System.Math.PI * 2.0);
                        if (i == 0) continue;
                        AppendTinyFlower(new Vector3((float)x, fy, (float)z), fRad, fYaw, vertices, flowerTriangles);
                    }
                }
            }

            var mesh = new Mesh { name = "ArenaIslandRimDecorMesh" };
            mesh.SetVertices(vertices);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(rockTriangles, 0);
            mesh.SetTriangles(flowerTriangles, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendStylizedPebble(Vector3 center, Vector3 radii, float yaw, List<Vector3> vertices, List<int> triangles)
        {
            const int sides = 6;
            var baseIdx = vertices.Count;
            var topIdx = baseIdx;
            vertices.Add(center + new Vector3(0f, radii.y, 0f));

            var cosY = Mathf.Cos(yaw);
            var sinY = Mathf.Sin(yaw);
            for (var s = 0; s < sides; s++)
            {
                var a = s * Mathf.PI * 2f / sides;
                var lx = Mathf.Cos(a) * radii.x;
                var lz = Mathf.Sin(a) * radii.z;
                var wx = lx * cosY - lz * sinY;
                var wz = lx * sinY + lz * cosY;
                vertices.Add(center + new Vector3(wx * 0.72f, radii.y * 0.64f, wz * 0.72f));
                vertices.Add(center + new Vector3(wx, 0f, wz));
            }

            for (var s = 0; s < sides; s++)
            {
                var sNext = (s + 1) % sides;
                var u0 = baseIdx + 1 + s * 2;
                var b0 = u0 + 1;
                var u1 = baseIdx + 1 + sNext * 2;
                var b1 = u1 + 1;
                triangles.Add(topIdx); triangles.Add(u1); triangles.Add(u0);
                triangles.Add(u0); triangles.Add(u1); triangles.Add(b1);
                triangles.Add(u0); triangles.Add(b1); triangles.Add(b0);
            }
        }

        private static void AppendTinyFlower(Vector3 center, float radius, float yaw, List<Vector3> vertices, List<int> triangles)
        {
            // 5-petal stylized star blossom facing gently upward
            const int petals = 5;
            var centerIdx = vertices.Count;
            vertices.Add(center + new Vector3(0f, 0.012f, 0f));

            for (var p = 0; p < petals; p++)
            {
                var a = yaw + p * (Mathf.PI * 2f / petals);
                var aMid = a + Mathf.PI / petals;
                var outer = center + new Vector3(Mathf.Cos(a) * radius, 0.025f, Mathf.Sin(a) * radius);
                var notch = center + new Vector3(Mathf.Cos(aMid) * radius * 0.42f, 0.008f, Mathf.Sin(aMid) * radius * 0.42f);
                vertices.Add(outer);
                vertices.Add(notch);
            }

            var ringCount = petals * 2;
            for (var k = 0; k < ringCount; k++)
            {
                var curr = centerIdx + 1 + k;
                var next = centerIdx + 1 + (k + 1) % ringCount;
                triangles.Add(centerIdx); triangles.Add(next); triangles.Add(curr);
            }
        }
#endif

        private void OnDestroy()
        {
            if (generatedMesh != null) { Destroy(generatedMesh); generatedMesh = null; }
#if !UNITY_SERVER
            foreach (var asset in meadowAssets) Destroy(asset);
            if (meadowRenderMesh != null) Destroy(meadowRenderMesh);
            if (tuftsMesh != null) { Destroy(tuftsMesh); tuftsMesh = null; }
            if (rimDecorMesh != null) { Destroy(rimDecorMesh); rimDecorMesh = null; }
            if (islandMaterials != null)
            {
                for (var i = 0; i < islandMaterials.Length; i++)
                    if (islandMaterials[i] != null) Destroy(islandMaterials[i]);
                islandMaterials = null;
            }
            if (cliffMaterial != null) { Destroy(cliffMaterial); cliffMaterial = null; }
            if (tuftMaterial != null) { Destroy(tuftMaterial); tuftMaterial = null; }
            if (rimRockMaterial != null) { Destroy(rimRockMaterial); rimRockMaterial = null; }
            if (flowerMaterial != null) { Destroy(flowerMaterial); flowerMaterial = null; }
            if (islandTextures != null)
            {
                for (var i = 0; i < islandTextures.Length; i++)
                    if (islandTextures[i] != null) Destroy(islandTextures[i]);
                islandTextures = null;
            }
            if (detailAlbedoTexture != null) { Destroy(detailAlbedoTexture); detailAlbedoTexture = null; }
            if (detailNormalTexture != null) { Destroy(detailNormalTexture); detailNormalTexture = null; }
            if (cliffTexture != null) { Destroy(cliffTexture); cliffTexture = null; }
            if (cliffNormalTexture != null) { Destroy(cliffNormalTexture); cliffNormalTexture = null; }
#endif
        }
    }
}
