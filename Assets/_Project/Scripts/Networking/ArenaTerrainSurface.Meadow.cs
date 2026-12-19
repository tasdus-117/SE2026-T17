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

        private void BuildMeadowCliffs()
        {
            var meadow = new GameObject("StarterMeadowDecor");
            meadow.transform.SetParent(transform, false);
            var island = ArenaTerrain.Islands[0];
            var stone = MeadowVisualAssets.Material("Cliff");
            var water = new Material(Resources.Load<Material>("Environment/StarterMeadowWater")) { name = "MeadowWater" };
            water.SetTexture("_NoiseTex", cliffTexture);
            meadowAssets.Add(water);
            AddMeadowMesh(meadow.transform, MeadowVisualAssets.Mesh("Edge"), MeadowVisualAssets.Material("Edge"), false).name = "MeadowEdge";
            var lod = meadow.AddComponent<LODGroup>();
            var lods = new LOD[3];
            for (int i = 0; i < lods.Length; i++)
            {
                var cliff = AddMeadowMesh(meadow.transform, MeadowVisualAssets.Mesh("Cliff_LOD" + i), stone, false);
                cliff.name = "MeadowCliff_LOD" + i;
                lods[i] = new LOD(i == 0 ? .82f : i == 1 ? .48f : 0f, new Renderer[]
                {
                    cliff,
                    AddMeadowMesh(meadow.transform, FallsMesh(island, 1.415f, false, 2 - i), water),
                    AddMeadowMesh(meadow.transform, FallsMesh(island, .454f, true, 2 - i), water)
                });
            }
            lod.SetLODs(lods);
            lod.RecalculateBounds();
        }

        private MeshRenderer AddMeadowMesh(Transform parent, Mesh mesh, Material material, bool owned = true)
        {
            if (owned) meadowAssets.Add(mesh);
            var child = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
            child.transform.SetParent(parent, false);
            child.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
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
                ? new[] { new Vector2(-.35f,.05f), new Vector2(.48f,-.25f), new Vector2(.72f,-2.85f),
                    new Vector2(.45f,-3.1f), new Vector2(1.05f,-3.38f), new Vector2(1.15f,-4.2f), new Vector2(1.5f,-13f) }
                : new[] { new Vector2(-.4f,.05f), new Vector2(.28f,-.12f), new Vector2(.62f,-.85f),
                    new Vector2(.76f,-3.4f), new Vector2(.94f,-8f), new Vector2(1.6f,-14f) };
            int columns = detail == 2 ? 5 : 3;
            float width = cascade ? 1.72f : 1.92f;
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
