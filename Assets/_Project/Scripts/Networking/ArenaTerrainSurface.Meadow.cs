#if !UNITY_SERVER
using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmallArena.Networking
{
    public sealed partial class ArenaTerrainSurface
    {
        private readonly List<Object> meadowAssets = new List<Object>();

        private static Color32[] MeadowPaving(ArenaTerrain.IslandShape island, int size)
        {
            var pixels = new Color32[size * size];
            Color grass = new Color32(155, 202, 96, 255);
            Color stone = new Color32(221, 201, 160, 255);
            Color grout = new Color32(183, 166, 123, 255);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((float)island.MinX + x * (float)island.SizeX / (size - 1),
                    (float)island.MinZ + y * (float)island.SizeZ / (size - 1));
                float r = p.magnitude;
                float angle = Mathf.Atan2(p.y, p.x);
                float row = Mathf.Floor(r / 1.08f);
                float arc = (angle + Mathf.PI) / (2f * Mathf.PI) * 24 + row * .5f;
                bool joint = Mathf.Abs(r / 1.08f - Mathf.Round(r / 1.08f)) < .023f ||
                    r > 1.1f && Mathf.Abs(arc - Mathf.Round(arc)) * r < .11f;
                float star = .45f + .63f * Mathf.Pow(Mathf.Abs(Mathf.Cos(angle * 2f)), 6f);
                var paving = joint || r < star ? grout : stone;
                float noise = Mathf.PerlinNoise(p.x * 2f + 71f, p.y * 2f + 92f);
                pixels[y * size + x] = Color.Lerp(paving, grass, Mathf.SmoothStep(0, 1, (r - 5.65f) / .65f))
                    * Mathf.Lerp(.92f, 1.05f, noise);
                pixels[y * size + x].a = 255;
            }
            return pixels;
        }

        private static Color32[] meadowNormalPixels;

        private static Texture2D CreateMeadowNormal()
        {
            const int size = 512;
            if (meadowNormalPixels == null)
            {
                var heights = new float[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        heights[y * size + x] = TileableValueNoise(x / (float)size, y / (float)size, 28, 739)
                            + .35f * TileableValueNoise(x / (float)size, y / (float)size, 56, 743);
                meadowNormalPixels = EncodeNormalPixels(heights, size, 2.4f, tileV: true);
            }
            var normal = CreateNormalTextureFromPixels("MeadowNormal", meadowNormalPixels, size);
            normal.anisoLevel = 4;
            normal.filterMode = FilterMode.Trilinear;
            return normal;
        }

        private void BuildMeadowCliffs(Material template)
        {
            var meadow = new GameObject("StarterMeadowDecor");
            meadow.transform.SetParent(transform, false);
            var island = ArenaTerrain.Islands[0];
            var moss = CloneUrpMaterial(template, "MeadowMoss", new Color32(112, 146, 74, 255), .08f, cliffTexture);
            var soil = CloneUrpMaterial(template, "MeadowSoil", new Color32(182, 154, 121, 255), .08f, cliffTexture);
            var stone = CloneUrpMaterial(template, "MeadowStone", new Color32(139, 133, 128, 255), .08f, cliffTexture);
            var palette = new[] { moss, soil, stone };
            var normal = CreateMeadowNormal();
            meadowAssets.Add(normal);
            foreach (var material in palette)
            {
                ConfigureNormalMap(material, normal, .6f);
                meadowAssets.Add(material);
            }
            var lod = meadow.AddComponent<LODGroup>();
            lod.SetLODs(new[]
            {
                new LOD(.42f, new Renderer[] { AddMeadowMesh(meadow.transform, CliffMesh(island, 128), palette) }),
                new LOD(.18f, new Renderer[] { AddMeadowMesh(meadow.transform, CliffMesh(island, 64), palette) }),
                new LOD(.01f, new Renderer[] { AddMeadowMesh(meadow.transform, CliffMesh(island, 28), palette) })
            });
            lod.RecalculateBounds();
            var shader = Shader.Find("SmallArena/Environment/WaterfallRibbon");
            if (shader == null) return;
            var water = new Material(shader) { name = "MeadowWater" };
            water.SetTexture("_NoiseTex", cliffTexture);
            meadowAssets.Add(water);
            AddMeadowMesh(meadow.transform, FallsMesh(island, .47f, false), water);
            AddMeadowMesh(meadow.transform, FallsMesh(island, 1.36f, true), water);
        }

        private MeshRenderer AddMeadowMesh(Transform parent, Mesh mesh, params Material[] materials)
        {
            meadowAssets.Add(mesh);
            var child = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
            child.transform.SetParent(parent, false);
            child.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
        }

        private static Mesh CliffMesh(ArenaTerrain.IslandShape island, int segments)
        {
            float[] depth = { .04f, .24f, .7f, 1.38f, 2.45f, 3.22f, 4.07f, 4.72f, 5.8f, 6.34f, 6.85f };
            float[] scale = { .998f, 1.017f, 1.009f, 1.005f, 1.001f, .90f, .88f, .72f, .48f, .28f, .10f };
            int[] bands = { 0, 0, 1, 1, 2, 2, 0, 2, 2, 2 };
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new[] { new List<int>(), new List<int>(), new List<int>() };
            for (int ring = 0; ring < depth.Length; ring++)
            for (int i = 0; i <= segments; i++)
            {
                float angle = (i % segments) * 2 * Mathf.PI / segments;
                float boundary = (float)island.RadiusAt(angle);
                float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                float contour = Mathf.Sin(7 * angle + ring * .8f) + .4f * Mathf.Cos(13 * angle - ring);
                float r = boundary * scale[ring] + contour * Mathf.Min(Mathf.Max(0f, ring - 4) * .18f, .35f);
                float y = (float)island.HeightAt(c * boundary, s * boundary) - depth[ring];
                y += ring < 2 ? 0f : .12f * contour;
                vertices.Add(new Vector3(c * r + Mathf.Max(0, ring - 4) * .15f, y, s * r));
                uv.Add(new Vector2(16f * i / segments, depth[ring] * .7f));
                if (ring == 0 || i == segments) continue;
                int lower = ring * (segments + 1) + i;
                int upper = lower - segments - 1;
                var band = triangles[bands[ring - 1]];
                band.Add(upper); band.Add(upper + 1); band.Add(lower + 1);
                band.Add(upper); band.Add(lower + 1); band.Add(lower);
            }
            int last = (depth.Length - 1) * (segments + 1);
            for (int i = 1; i < segments - 1; i++)
            {
                triangles[2].Add(last); triangles[2].Add(last + i); triangles[2].Add(last + i + 1);
            }
            int chips = segments >= 64 ? 9 : 4;
            for (int i = 0; i < chips; i++)
            {
                float angle = .43f + i * 2.399963f;
                float radius = (float)island.RadiusAt(angle) * (.56f + .09f * (i % 4));
                var position = new Vector3(Mathf.Cos(angle) * radius, -5.3f - (i % 4) * .82f, Mathf.Sin(angle) * radius);
                int start = vertices.Count;
                float size = .47f + .14f * (i % 3);
                AppendStylizedPebble(position, new Vector3(size, size * 1.55f, size * .8f), angle, vertices, triangles[2]);
                for (int j = start; j < vertices.Count; j++)
                    uv.Add(new Vector2(vertices[j].x, vertices[j].y));
            }
            // The upper ribbon lands on this moss ledge before spilling over the lip.
            const float terraceAngle = 1.36f;
            float edge = (float)island.RadiusAt(terraceAngle);
            var terrace = new Vector3(Mathf.Cos(terraceAngle) * (edge + .08f), 0, Mathf.Sin(terraceAngle) * (edge + .08f));
            terrace.y = (float)island.HeightAt(terrace.x, terrace.z) - 3.32f;
            int terraceStart = vertices.Count;
            AppendStylizedPebble(terrace, new Vector3(1.7f, .42f, .85f), .2f, vertices, triangles[0]);
            for (int i = terraceStart; i < vertices.Count; i++)
                uv.Add(new Vector2(vertices[i].x, vertices[i].z));
            return FinishMeadowMesh("MeadowCliff_" + segments, vertices, uv, triangles);
        }

        private static Mesh FallsMesh(ArenaTerrain.IslandShape island, float angle, bool cascade)
        {
            var outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var across = Vector3.Cross(Vector3.up, outward);
            float r = (float)island.RadiusAt(angle);
            var lip = outward * r;
            lip.y = (float)island.HeightAt(lip.x, lip.z);
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            var route = cascade
                ? new[] { new Vector2(-.35f,.05f), new Vector2(.35f,-.25f), new Vector2(.55f,-2.85f),
                    new Vector2(.22f,-3.1f), new Vector2(.9f,-3.38f), new Vector2(1.15f,-4.2f), new Vector2(1.5f,-13f) }
                : new[] { new Vector2(-.4f,.05f), new Vector2(.28f,-.12f), new Vector2(.62f,-.85f),
                    new Vector2(.76f,-3.4f), new Vector2(.94f,-8f), new Vector2(1.6f,-14f) };
            for (int i = 0; i < route.Length; i++)
            for (int j = 0; j <= 4; j++)
            {
                float u = j / 4f;
                var point = lip + outward * (route[i].x + .17f * Mathf.Sin(u * Mathf.PI)) + Vector3.up * route[i].y;
                vertices.Add(point + across * ((u - .5f) * (cascade ? 1.28f : 1.65f)));
                uv.Add(new Vector2(u, -route[i].y / 14f));
                if (i == 0 || j == 4) continue;
                int a = (i - 1) * 5 + j, b = i * 5 + j;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
            }
            return FinishMeadowMesh(cascade ? "MeadowCascade" : "MeadowWaterfall", vertices, uv, new[] { triangles });
        }

        private static Mesh FinishMeadowMesh(string name, List<Vector3> vertices, List<Vector2> uv, List<int>[] triangles)
        {
            var mesh = new Mesh { name = name, subMeshCount = triangles.Length };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
#endif
