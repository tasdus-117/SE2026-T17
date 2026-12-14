using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    /// <summary>Builds the deterministic 5-island organic Arena_MVP MeshCollider surface on both server and client.</summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshCollider))]
    public sealed class ArenaTerrainSurface : MonoBehaviour
    {
        private const float BottomInset = 0.45f;
        private Mesh generatedMesh;
#if !UNITY_SERVER
        private Mesh tuftsMesh;
        private Material[] islandMaterials;
        private Material cliffMaterial;
        private Material tuftMaterial;
        private Texture2D grassTexture;
        private Texture2D cliffTexture;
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
            ApplyVisuals();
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
                AppendIsland(ArenaTerrain.Islands[i], vertices, uvs, topSubmeshes[i], cliffTriangles);
            }

            var mesh = new Mesh { name = "ArenaTerrainSurface" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = islandCount + 1;
            for (var i = 0; i < islandCount; i++)
                mesh.SetTriangles(topSubmeshes[i], i);
            mesh.SetTriangles(cliffTriangles, islandCount);
            mesh.RecalculateNormals();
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
            AppendIsland(island, vertices, uvs, topTriangles, cliffTriangles);

            var mesh = new Mesh { name = "ArenaTerrainIsland_" + islandIndex };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(topTriangles, 0);
            mesh.SetTriangles(cliffTriangles, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendIsland(ArenaTerrain.IslandShape island, List<Vector3> vertices, List<Vector2> uvs,
            List<int> topTriangles, List<int> cliffTriangles)
        {
            var rings = island.RadialRings;
            var segs = island.AngularSegments;
            var cx = island.CenterX;
            var cz = island.CenterZ;

            // Concentric polar top surface (submesh 0: grass) with upward +Y normals.
            var centerIdx = vertices.Count;
            vertices.Add(new Vector3((float)cx, (float)island.HeightAt(cx, cz), (float)cz));
            uvs.Add(new Vector2((float)(cx * 0.25), (float)(cz * 0.25)));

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
                    uvs.Add(new Vector2((float)(x * 0.25), (float)(z * 0.25)));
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

                var u = arcLen * 0.25f;
                vertices.Add(new Vector3((float)tx, topY, (float)tz));
                uvs.Add(new Vector2(u, topY * 0.4f));
                vertices.Add(new Vector3((float)(cx + rBot * cos), botY, (float)(cz + rBot * sin)));
                uvs.Add(new Vector2(u, botY * 0.4f));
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
            uvs.Add(new Vector2(0.5f, 0.5f));
            var botRingStart = vertices.Count;
            for (var s = 0; s < segs; s++)
            {
                var theta = s * 2.0 * System.Math.PI / segs;
                var rBot = System.Math.Max(0.5, island.RadiusAt(theta) - BottomInset);
                var bx = cx + rBot * System.Math.Cos(theta);
                var bz = cz + rBot * System.Math.Sin(theta);
                vertices.Add(new Vector3((float)bx, botY, (float)bz));
                uvs.Add(new Vector2((float)(bx * 0.1), (float)(bz * 0.1)));
            }
            for (var s = 0; s < segs; s++)
            {
                var curr = botRingStart + s;
                var next = botRingStart + (s + 1) % segs;
                cliffTriangles.Add(botCenter); cliffTriangles.Add(curr); cliffTriangles.Add(next);
            }
        }

#if !UNITY_SERVER
        private void ApplyVisuals()
        {
            if (!TryGetComponent<MeshRenderer>(out var meshRenderer)) return;
            var template = meshRenderer.sharedMaterial;
            grassTexture = CreateGrassTexture();
            cliffTexture = CreateCliffTexture();
            // Distinct terrain tint per island matching its 5-stage theme:
            // 0: Đảo Tát (meadow), 1: Đảo Dép (warm sandstone), 2: Đảo Chổi (autumn grove),
            // 3: Đảo Súng (volcanic slate), 4: Đảo Tổng Lực (golden highland).
            var islandThemes = new[]
            {
                ("ArenaIsland1_Meadow", new Color(0.38f, 0.66f, 0.28f, 1f), 0.08f),
                ("ArenaIsland2_Sandstone", new Color(0.76f, 0.64f, 0.40f, 1f), 0.06f),
                ("ArenaIsland3_AutumnGrove", new Color(0.52f, 0.58f, 0.24f, 1f), 0.08f),
                ("ArenaIsland4_VolcanicSlate", new Color(0.42f, 0.46f, 0.52f, 1f), 0.12f),
                ("ArenaIsland5_GoldenHighland", new Color(0.68f, 0.56f, 0.28f, 1f), 0.09f)
            };
            islandMaterials = new Material[islandThemes.Length];
            var allMaterials = new Material[islandThemes.Length + 1];
            for (var i = 0; i < islandThemes.Length; i++)
            {
                var theme = islandThemes[i];
                islandMaterials[i] = CloneUrpMaterial(template, theme.Item1, theme.Item2, theme.Item3, grassTexture);
                allMaterials[i] = islandMaterials[i];
            }
            cliffMaterial = CloneUrpMaterial(template, "ArenaCliffSurface", new Color(0.45f, 0.43f, 0.39f, 1f), 0.06f, cliffTexture);
            allMaterials[islandThemes.Length] = cliffMaterial;
            tuftMaterial = CloneUrpMaterial(template, "ArenaGrassTufts", new Color(0.32f, 0.62f, 0.24f, 1f), 0.08f, null);
            meshRenderer.sharedMaterials = allMaterials;

            tuftsMesh = BuildGrassTuftsMesh();
            var tuftsObject = new GameObject("GrassTufts", typeof(MeshFilter), typeof(MeshRenderer));
            tuftsObject.layer = 0;
            tuftsObject.transform.SetParent(transform, false);
            tuftsObject.GetComponent<MeshFilter>().sharedMesh = tuftsMesh;
            var tuftsRenderer = tuftsObject.GetComponent<MeshRenderer>();
            tuftsRenderer.sharedMaterial = tuftMaterial;
            tuftsRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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

        private static Texture2D CreateGrassTexture()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "ArenaGrassTex",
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
                    var n = TileableValueNoise(u, v, 4, 11) * 0.50f
                        + TileableValueNoise(u, v, 8, 29) * 0.30f
                        + TileableValueNoise(u, v, 24, 53) * 0.20f;
                    var shade = Mathf.Lerp(0.84f, 1.06f, n);
                    var r = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 218f), 0, 255);
                    var g = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 246f), 0, 255);
                    var b = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 194f), 0, 255);
                    pixels[y * size + x] = new Color32(r, g, b, 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Texture2D CreateCliffTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "ArenaCliffTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var strata = Mathf.Sin(y * Mathf.PI * 6f / size) * 0.10f;
                for (var x = 0; x < size; x++)
                {
                    var grain = (((x * 83492791) ^ (y * 297121507)) & 31) / 31f - 0.5f;
                    var shade = Mathf.Clamp01(0.82f + strata + grain * 0.16f);
                    var r = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 238f), 0, 255);
                    var g = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 230f), 0, 255);
                    var b = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 218f), 0, 255);
                    pixels[y * size + x] = new Color32(r, g, b, 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Mesh BuildGrassTuftsMesh()
        {
            var rng = new System.Random(17052026);
            var vertices = new List<Vector3>(3600);
            var normals = new List<Vector3>(3600);
            var triangles = new List<int>(3600);
            const double margin = 0.85;

            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
            {
                var island = ArenaTerrain.Islands[i];
                var targetCount = i == 0 ? 56 : (i == 1 || i == 3) ? 14 : 42;
                var placed = 0;
                for (var attempt = 0; attempt < targetCount * 8 && placed < targetCount; attempt++)
                {
                    var x = island.MinX + rng.NextDouble() * island.SizeX;
                    var z = island.MinZ + rng.NextDouble() * island.SizeZ;
                    if (!island.Contains(x, z, margin)) continue;
                    placed++;
                    var baseY = (float)island.HeightAt(x, z) - 0.02f;
                    var h = 0.18f + (float)rng.NextDouble() * 0.13f;
                    var w = 0.08f + (float)rng.NextDouble() * 0.04f;
                    var angle = (float)(rng.NextDouble() * System.Math.PI);
                    var root = new Vector3((float)x, baseY, (float)z);
                    AppendBlade(root, w, h, angle, vertices, normals, triangles);
                    AppendBlade(root, w, h * 0.88f, angle + 1.047f, vertices, normals, triangles);
                    AppendBlade(root, w * 0.9f, h * 0.78f, angle + 2.094f, vertices, normals, triangles);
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
            var leanX = -Mathf.Sin(angle) * height * 0.18f;
            var leanZ = Mathf.Cos(angle) * height * 0.18f;
            var a = new Vector3(root.x - dx, root.y, root.z - dz);
            var b = new Vector3(root.x + dx, root.y, root.z + dz);
            var tip = new Vector3(root.x + leanX, root.y + height, root.z + leanZ);
            // Separate vertices per face with upward-biased normals prevent opposing-face normal cancellation.
            var nUp = new Vector3(leanX * 0.5f, 1f, leanZ * 0.5f).normalized;
            var i = vertices.Count;
            vertices.Add(a); vertices.Add(tip); vertices.Add(b);
            normals.Add(Vector3.up); normals.Add(nUp); normals.Add(Vector3.up);
            triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);

            var j = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(tip);
            normals.Add(Vector3.up); normals.Add(Vector3.up); normals.Add(nUp);
            triangles.Add(j); triangles.Add(j + 1); triangles.Add(j + 2);
        }
#endif

        private void OnDestroy()
        {
            if (generatedMesh != null) { Destroy(generatedMesh); generatedMesh = null; }
#if !UNITY_SERVER
            if (tuftsMesh != null) { Destroy(tuftsMesh); tuftsMesh = null; }
            if (islandMaterials != null)
            {
                for (var i = 0; i < islandMaterials.Length; i++)
                    if (islandMaterials[i] != null) Destroy(islandMaterials[i]);
                islandMaterials = null;
            }
            if (cliffMaterial != null) { Destroy(cliffMaterial); cliffMaterial = null; }
            if (tuftMaterial != null) { Destroy(tuftMaterial); tuftMaterial = null; }
            if (grassTexture != null) { Destroy(grassTexture); grassTexture = null; }
            if (cliffTexture != null) { Destroy(cliffTexture); cliffTexture = null; }
#endif
        }
    }
}
