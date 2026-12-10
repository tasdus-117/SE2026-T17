using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    /// <summary>Builds the deterministic 5-island Arena_MVP MeshCollider surface on both server and client.</summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshCollider))]
    public sealed class ArenaTerrainSurface : MonoBehaviour
    {
        private const float BottomInset = 0.25f;
        private Mesh generatedMesh;
#if !UNITY_SERVER
        private Mesh tuftsMesh;
        private Material grassMaterial;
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
            var vertices = new List<Vector3>(3200);
            var uvs = new List<Vector2>(3200);
            var topTriangles = new List<int>(12000);
            var cliffTriangles = new List<int>(4000);

            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
                AppendIsland(ArenaTerrain.Islands[i], vertices, uvs, topTriangles, cliffTriangles);

            var mesh = new Mesh { name = "ArenaTerrainSurface" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(topTriangles, 0);
            mesh.SetTriangles(cliffTriangles, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendIsland(ArenaTerrain.IslandRect island, List<Vector3> vertices, List<Vector2> uvs,
            List<int> topTriangles, List<int> cliffTriangles)
        {
            var segX = island.SegmentsX;
            var segZ = island.SegmentsZ;
            var strideX = segX + 1;
            var strideZ = segZ + 1;
            var topStart = vertices.Count;

            for (var iz = 0; iz < strideZ; iz++)
            {
                var z = island.MinZ + island.SizeZ * iz / segZ;
                for (var ix = 0; ix < strideX; ix++)
                {
                    var x = island.MinX + island.SizeX * ix / segX;
                    vertices.Add(new Vector3((float)x, (float)ArenaTerrain.Height(x, z), (float)z));
                    uvs.Add(new Vector2((float)(x * 0.25), (float)(z * 0.25)));
                }
            }

            for (var iz = 0; iz < segZ; iz++)
            {
                for (var ix = 0; ix < segX; ix++)
                {
                    var v00 = topStart + iz * strideX + ix;
                    var v10 = v00 + 1;
                    var v01 = v00 + strideX;
                    var v11 = v01 + 1;
                    topTriangles.Add(v00); topTriangles.Add(v01); topTriangles.Add(v11);
                    topTriangles.Add(v00); topTriangles.Add(v11); topTriangles.Add(v10);
                }
            }

            var botY = (float)ArenaTerrain.IslandBottomY;
            var botMinX = (float)island.MinX + BottomInset;
            var botMaxX = (float)island.MaxX - BottomInset;
            var botMinZ = (float)island.MinZ + BottomInset;
            var botMaxZ = (float)island.MaxZ - BottomInset;

            AppendWallX(island, island.MaxZ, botMaxZ, botMinX, botMaxX, botY, outwardPositiveZ: true, vertices, uvs, cliffTriangles);
            AppendWallX(island, island.MinZ, botMinZ, botMinX, botMaxX, botY, outwardPositiveZ: false, vertices, uvs, cliffTriangles);
            AppendWallZ(island, island.MaxX, botMaxX, botMinZ, botMaxZ, botY, outwardPositiveX: true, vertices, uvs, cliffTriangles);
            AppendWallZ(island, island.MinX, botMinX, botMinZ, botMaxZ, botY, outwardPositiveX: false, vertices, uvs, cliffTriangles);

            var b00 = vertices.Count;
            vertices.Add(new Vector3(botMinX, botY, botMinZ)); uvs.Add(new Vector2(0, 0));
            vertices.Add(new Vector3(botMaxX, botY, botMinZ)); uvs.Add(new Vector2(1, 0));
            vertices.Add(new Vector3(botMaxX, botY, botMaxZ)); uvs.Add(new Vector2(1, 1));
            vertices.Add(new Vector3(botMinX, botY, botMaxZ)); uvs.Add(new Vector2(0, 1));
            cliffTriangles.Add(b00); cliffTriangles.Add(b00 + 1); cliffTriangles.Add(b00 + 2);
            cliffTriangles.Add(b00); cliffTriangles.Add(b00 + 2); cliffTriangles.Add(b00 + 3);
        }

        private static void AppendWallX(ArenaTerrain.IslandRect island, double edgeZ, float botZ,
            float botMinX, float botMaxX, float botY, bool outwardPositiveZ,
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var segX = island.SegmentsX;
            var start = vertices.Count;
            for (var ix = 0; ix <= segX; ix++)
            {
                var t = ix / (double)segX;
                var x = island.MinX + island.SizeX * t;
                var bx = botMinX + (botMaxX - botMinX) * (float)t;
                var topY = (float)ArenaTerrain.Height(x, edgeZ);
                var u = (float)(x * 0.25);
                vertices.Add(new Vector3((float)x, topY, (float)edgeZ)); uvs.Add(new Vector2(u, topY * 0.4f));
                vertices.Add(new Vector3(bx, botY, botZ)); uvs.Add(new Vector2(u, botY * 0.4f));
            }
            for (var ix = 0; ix < segX; ix++)
            {
                var top0 = start + ix * 2;
                var bot0 = top0 + 1;
                var top1 = top0 + 2;
                var bot1 = top0 + 3;
                if (outwardPositiveZ)
                {
                    triangles.Add(top0); triangles.Add(bot1); triangles.Add(top1);
                    triangles.Add(top0); triangles.Add(bot0); triangles.Add(bot1);
                }
                else
                {
                    triangles.Add(top0); triangles.Add(top1); triangles.Add(bot1);
                    triangles.Add(top0); triangles.Add(bot1); triangles.Add(bot0);
                }
            }
        }

        private static void AppendWallZ(ArenaTerrain.IslandRect island, double edgeX, float botX,
            float botMinZ, float botMaxZ, float botY, bool outwardPositiveX,
            List<Vector3> vertices, List<Vector2> uvs, List<int> triangles)
        {
            var segZ = island.SegmentsZ;
            var start = vertices.Count;
            for (var iz = 0; iz <= segZ; iz++)
            {
                var t = iz / (double)segZ;
                var z = island.MinZ + island.SizeZ * t;
                var bz = botMinZ + (botMaxZ - botMinZ) * (float)t;
                var topY = (float)ArenaTerrain.Height(edgeX, z);
                var u = (float)(z * 0.25);
                vertices.Add(new Vector3((float)edgeX, topY, (float)z)); uvs.Add(new Vector2(u, topY * 0.4f));
                vertices.Add(new Vector3(botX, botY, bz)); uvs.Add(new Vector2(u, botY * 0.4f));
            }
            for (var iz = 0; iz < segZ; iz++)
            {
                var top0 = start + iz * 2;
                var bot0 = top0 + 1;
                var top1 = top0 + 2;
                var bot1 = top0 + 3;
                if (outwardPositiveX)
                {
                    triangles.Add(top0); triangles.Add(top1); triangles.Add(bot1);
                    triangles.Add(top0); triangles.Add(bot1); triangles.Add(bot0);
                }
                else
                {
                    triangles.Add(top0); triangles.Add(bot1); triangles.Add(top1);
                    triangles.Add(top0); triangles.Add(bot0); triangles.Add(bot1);
                }
            }
        }

#if !UNITY_SERVER
        private void ApplyVisuals()
        {
            if (!TryGetComponent<MeshRenderer>(out var meshRenderer)) return;
            var template = meshRenderer.sharedMaterial;
            grassTexture = CreateGrassTexture();
            cliffTexture = CreateCliffTexture();
            grassMaterial = CloneUrpMaterial(template, "ArenaGrassSurface", new Color(0.35f, 0.62f, 0.27f, 1f), 0.12f, grassTexture);
            cliffMaterial = CloneUrpMaterial(template, "ArenaCliffSurface", new Color(0.42f, 0.40f, 0.37f, 1f), 0.08f, cliffTexture);
            tuftMaterial = CloneUrpMaterial(template, "ArenaGrassTufts", new Color(0.28f, 0.56f, 0.22f, 1f), 0.10f, null);
            meshRenderer.sharedMaterials = new[] { grassMaterial, cliffMaterial };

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

        private static Texture2D CreateGrassTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "ArenaGrassTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var patch = Mathf.Sin(x * Mathf.PI * 2f / size) * Mathf.Cos(y * Mathf.PI * 2f / size);
                    var grain = (((x * 73856093) ^ (y * 19349663)) & 31) / 31f - 0.5f;
                    var shade = Mathf.Clamp01(0.86f + patch * 0.08f + grain * 0.14f);
                    var r = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 222f), 0, 255);
                    var g = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 255f), 0, 255);
                    var b = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 204f), 0, 255);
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
            var vertices = new List<Vector3>(1400);
            var triangles = new List<int>(2100);
            const float margin = 0.65f;

            for (var i = 0; i < ArenaTerrain.Islands.Count; i++)
            {
                var island = ArenaTerrain.Islands[i];
                var tuftCount = i == 0 ? 36 : 14;
                for (var t = 0; t < tuftCount; t++)
                {
                    var x = (float)(island.MinX + margin + rng.NextDouble() * (island.SizeX - 2 * margin));
                    var z = (float)(island.MinZ + margin + rng.NextDouble() * (island.SizeZ - 2 * margin));
                    var baseY = (float)ArenaTerrain.Height(x, z) - 0.02f;
                    var h = 0.18f + (float)rng.NextDouble() * 0.14f;
                    var w = 0.09f + (float)rng.NextDouble() * 0.05f;
                    var angle = (float)(rng.NextDouble() * System.Math.PI);
                    AppendBladeQuad(new Vector3(x, baseY, z), w, h, angle, vertices, triangles);
                    AppendBladeQuad(new Vector3(x, baseY, z), w, h * 0.9f, angle + 1.047f, vertices, triangles);
                }
            }

            var mesh = new Mesh { name = "ArenaGrassTuftsMesh" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendBladeQuad(Vector3 root, float halfWidth, float height, float angle,
            List<Vector3> vertices, List<int> triangles)
        {
            var dx = Mathf.Cos(angle) * halfWidth;
            var dz = Mathf.Sin(angle) * halfWidth;
            var i = vertices.Count;
            vertices.Add(new Vector3(root.x - dx, root.y, root.z - dz));
            vertices.Add(new Vector3(root.x + dx, root.y, root.z + dz));
            vertices.Add(new Vector3(root.x, root.y + height, root.z));
            // Double-sided triangle so thin grass blades are visible from any camera angle.
            triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1);
            triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
        }
#endif

        private void OnDestroy()
        {
            if (generatedMesh != null) { Destroy(generatedMesh); generatedMesh = null; }
#if !UNITY_SERVER
            if (tuftsMesh != null) { Destroy(tuftsMesh); tuftsMesh = null; }
            if (grassMaterial != null) { Destroy(grassMaterial); grassMaterial = null; }
            if (cliffMaterial != null) { Destroy(cliffMaterial); cliffMaterial = null; }
            if (tuftMaterial != null) { Destroy(tuftMaterial); tuftMaterial = null; }
            if (grassTexture != null) { Destroy(grassTexture); grassTexture = null; }
            if (cliffTexture != null) { Destroy(cliffTexture); cliffTexture = null; }
#endif
        }
    }
}
