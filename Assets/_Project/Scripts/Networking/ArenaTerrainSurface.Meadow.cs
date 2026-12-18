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

        private void BuildMeadowCliffs(Material template)
        {
            var meadow = new GameObject("StarterMeadowDecor");
            meadow.transform.SetParent(transform, false);
            var island = ArenaTerrain.Islands[0];
            var moss = CloneUrpMaterial(template, "MeadowMoss", new Color32(112, 146, 74, 255), .08f, cliffTexture);
            var soil = CloneUrpMaterial(template, "MeadowSoil", new Color32(182, 154, 121, 255), .08f, cliffTexture);
            var stone = CloneUrpMaterial(template, "MeadowStone", new Color32(139, 133, 128, 255), .08f, cliffTexture);
            var palette = new[] { moss, soil, stone };
            var normal = Resources.Load<Texture2D>("Environment/StarterMeadowNormal");
            foreach (var material in palette)
            {
                ConfigureNormalMap(material, normal, .6f);
                meadowAssets.Add(material);
            }
            var water = new Material(Resources.Load<Material>("Environment/StarterMeadowWater")) { name = "MeadowWater" };
            water.SetTexture("_NoiseTex", cliffTexture);
            meadowAssets.Add(water);
            var drop = AddMeadowMesh(meadow.transform, FallsMesh(island, .47f, false, 2), water);
            var cascade = AddMeadowMesh(meadow.transform, FallsMesh(island, 1.36f, true, 2), water);
            var mediumDrop = AddMeadowMesh(meadow.transform, FallsMesh(island, .47f, false, 1), water);
            var mediumCascade = AddMeadowMesh(meadow.transform, FallsMesh(island, 1.36f, true, 1), water);
            var distantDrop = AddMeadowMesh(meadow.transform, FallsMesh(island, .47f, false, 0), water);
            var distantCascade = AddMeadowMesh(meadow.transform, FallsMesh(island, 1.36f, true, 0), water);
            var lod = meadow.AddComponent<LODGroup>();
            lod.SetLODs(new[]
            {
                new LOD(.48f, new Renderer[] { AddMeadowMesh(meadow.transform, CliffMesh(island, 96), palette), drop, cascade }),
                new LOD(.20f, new Renderer[] { AddMeadowMesh(meadow.transform, CliffMesh(island, 48), palette), mediumDrop, mediumCascade }),
                new LOD(0f, new Renderer[] { AddMeadowMesh(meadow.transform, CliffMesh(island, 24), palette), distantDrop, distantCascade })
            });
            lod.RecalculateBounds();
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
            int chips = segments >= 48 ? 9 : 4;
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
            if (segments >= 48)
            {
                for (int cluster = 0; cluster < 6; cluster++)
                {
                    float angle = cluster * 2.399963f + .98f;
                    float radius = (float)island.RadiusAt(angle) * .88f;
                    var point = new Vector3(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius);
                    point.y = (float)island.HeightAt(point.x, point.z) - .035f;
                    for (int lobe = -1; lobe <= 1; lobe++)
                    {
                        int start = vertices.Count;
                        AppendStylizedPebble(point + new Vector3(lobe * .16f, 0, lobe * .08f),
                            new Vector3(.23f, lobe == 0 ? .32f : .22f, .22f), angle, vertices, triangles[0]);
                        for (int i = start; i < vertices.Count; i++)
                            uv.Add(new Vector2(vertices[i].x, vertices[i].z));
                    }
                }
                for (int i = 0; i < 13; i++)
                {
                    float a = .16f + i * 2.399963f;
                    var direction = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    float r = (float)island.RadiusAt(a);
                    var basePoint = direction * (r * 1.018f);
                    float top = (float)island.HeightAt(direction.x * r, direction.z * r);
                    var sway = Vector3.Cross(Vector3.up, direction) * (.08f + .024f * (i % 3));
                    int first = vertices.Count;
                    for (int j = 0; j < 5; j++)
                    {
                        float t = j / 4f;
                        var center = basePoint - Vector3.up * (t * (1.1f + i % 4 * .28f) - top)
                            + sway * Mathf.Sin(t * Mathf.PI) - direction * (.11f * t);
                        var width = sway * (1 - .85f * t);
                        vertices.Add(center - width); vertices.Add(center + width);
                        uv.Add(new Vector2(0, t)); uv.Add(new Vector2(.2f, t));
                        if (j == 0) continue;
                        int k = first + (j - 1) * 2;
                        triangles[0].Add(k); triangles[0].Add(k + 2); triangles[0].Add(k + 3);
                        triangles[0].Add(k); triangles[0].Add(k + 3); triangles[0].Add(k + 1);
                    }
                }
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

        private static Mesh FallsMesh(ArenaTerrain.IslandShape island, float angle, bool cascade, int detail)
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
            int columns = detail == 2 ? 5 : 3;
            float width = cascade ? 1.28f : 1.65f;
            for (int i = 0; i < route.Length; i++)
            for (int j = 0; j < columns; j++)
            {
                float u = j / (float)(columns - 1);
                var point = lip + outward * (route[i].x + .17f * Mathf.Sin(u * Mathf.PI)) + Vector3.up * route[i].y;
                vertices.Add(point + across * ((u - .5f) * width));
                uv.Add(new Vector2(u, 1 + route[i].y / 14f));
                if (i == 0 || j == columns - 1) continue;
                int a = (i - 1) * columns + j, b = i * columns + j;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
            }
            var effects = new List<Vector2>(vertices.Count);
            for (int i = 0; i < vertices.Count; i++) effects.Add(Vector2.zero);
            if (detail > 0)
            {
                var source = lip - outward * .55f;
                source.y = (float)island.HeightAt(source.x, source.z) + .08f;
                AppendFoam(source, width, .95f);
                if (detail == 2) AppendMist(source + Vector3.up * .26f, width * .92f);
                if (cascade)
                {
                    var impact = lip + outward * .45f - Vector3.up * 3.05f;
                    AppendFoam(impact, width * 1.35f, .52f);
                    if (detail == 2) AppendMist(impact + Vector3.up * .32f, width * 1.28f);
                }
            }
            var suffix = detail == 2 ? "" : detail == 1 ? "_Medium" : "_Far";
            var mesh = FinishMeadowMesh((cascade ? "MeadowCascade" : "MeadowWaterfall") + suffix,
                vertices, uv, new[] { triangles });
            mesh.SetUVs(1, effects);
            // Billboards expand in the vertex shader, so their CPU bounds must include that displacement.
            if (detail == 2)
            {
                var bounds = mesh.bounds;
                bounds.Expand(3f);
                mesh.bounds = bounds;
            }
            return mesh;

            void AppendFoam(Vector3 center, float span, float depth)
            {
                int start = vertices.Count, sides = detail == 2 ? 10 : 6;
                vertices.Add(center);
                uv.Add(Vector2.one * .5f);
                effects.Add(Vector2.right);
                for (int j = 0; j < sides; j++)
                {
                    float a = j * Mathf.PI * 2 / sides;
                    vertices.Add(center + outward * (Mathf.Cos(a) * depth) + across * (Mathf.Sin(a) * span * .5f));
                    uv.Add(new Vector2(.5f + .5f * Mathf.Sin(a), .5f + .5f * Mathf.Cos(a)));
                    effects.Add(Vector2.right);
                    triangles.Add(start);
                    triangles.Add(start + j + 1);
                    triangles.Add(start + (j + 1) % sides + 1);
                }
            }

            void AppendMist(Vector3 center, float size)
            {
                int start = vertices.Count;
                for (int j = 0; j < 4; j++)
                {
                    var corner = new Vector2(j % 2, j / 2);
                    vertices.Add(center + new Vector3((corner.x - .5f) * size, (corner.y - .5f) * size * .48f, 0));
                    uv.Add(corner);
                    effects.Add(new Vector2(2, size));
                }
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
                triangles.Add(start + 1); triangles.Add(start + 2); triangles.Add(start + 3);
            }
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
