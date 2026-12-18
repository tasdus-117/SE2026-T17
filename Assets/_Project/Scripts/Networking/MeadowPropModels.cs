#if !UNITY_SERVER
using System.Collections.Generic;
using UnityEngine;

namespace SmallArena.Networking
{
    // Original meter-scale V2 meshes. Trees are authored at reference size; placement applies 0.60 once.
    internal static class MeadowPropModels
    {
        public const float TreeScale = .60f;

        public static Mesh Build(int variant, int lod)
        {
            var model = new Surface();
            int sides = lod == 0 ? 12 : lod == 1 ? 8 : 6;
            if (variant < 2)
            {
                bool lean = variant == 1;
                var top = new Vector3(lean ? .48f : -.13f, 3.35f, .12f);
                model.Rings(sides, 0, new[] {
                    new Vector4(0,-.06f,0,.70f), new Vector4(0,.22f,0,.59f),
                    new Vector4(-.04f,.72f,0,.57f), new Vector4(.02f,1.55f,.03f,.55f),
                    new Vector4(lean ? .18f : -.09f,2.35f,.08f,.49f),
                    new Vector4(top.x,top.y,top.z,.24f), new Vector4(top.x,3.62f,top.z,.06f)
                }, 1f, .07f, true);
                var branch = lean ? new Vector3(-.72f,3.18f,.25f) : new Vector3(.94f,3.22f,.12f);
                model.Rings(sides, 0, new[] {
                    new Vector4(0,1.81f,.06f,.31f),
                    new Vector4(branch.x*.42f,2.47f,.10f,.24f),
                    new Vector4(branch.x*.79f,2.91f,branch.z,.15f),
                    new Vector4(branch.x,branch.y,branch.z,.07f)
                }, .90f, .06f, true);
                var other = lean ? new Vector3(.91f,3.58f,-.28f) : new Vector3(-.96f,3.39f,-.16f);
                model.Rings(sides, 0, new[] {
                    new Vector4(top.x*.4f,2.28f,.07f,.27f),
                    new Vector4(other.x*.65f,2.89f,other.z*.6f,.18f),
                    new Vector4(other.x,other.y,other.z,.06f)
                }, .90f, .06f, true);
                Crown(top + new Vector3(0,.26f,0), lean ? 1.12f : 1.27f, 1.05f, 1);
                Crown(branch + new Vector3(0,.10f,.08f), lean ? .96f : 1.11f, .83f, 2);
                Crown(other + new Vector3(0,.14f,-.10f), 1.02f, .94f, 1);
                if (lod < 2)
                    Crown(top + new Vector3(-.16f,.68f,-.35f), .83f, .68f, 2);
            }
            else
            {
                // The main stone covers each blocking collider; smaller stones on Rock B remain low decoration.
                Rock(Vector3.zero, variant == 2 ? new Vector3(.51f, .99f, .50f) : new Vector3(.43f,.58f,.42f), .31f);
                if (variant == 3)
                {
                    Rock(new Vector3(-.34f,0,.15f), new Vector3(.30f,.30f,.26f), 1.14f);
                    Rock(new Vector3(.32f,0,-.18f), new Vector3(.28f,.24f,.26f), -.68f);
                }
            }
            return model.Finish((variant == 0 ? "TreeA" : variant == 1 ? "TreeB" : variant == 2 ? "RockA" : "RockB") + "_LOD" + lod);

            void Crown(Vector3 center, float span, float depth, int color)
            {
                // Broad scalloped tiers with a flatter underside and irregular raised shoulders.
                model.Rings(sides, color, new[] {
                    Ring(center, -.39f*depth, span*.35f), Ring(center, -.25f*depth, span*.81f),
                    Ring(center, -.02f*depth, span), Ring(center + new Vector3(.08f,0,-.09f), .25f*depth, span*.87f),
                    Ring(center + new Vector3(-.13f,0,.07f), .51f*depth, span*.52f),
                    Ring(center + new Vector3(-.19f,0,.07f), .57f*depth, span*.14f)
                }, .84f, .125f, false);
            }

            void Rock(Vector3 center, Vector3 dimensions, float rotation)
            {
                var radius = dimensions.x;
                float h = dimensions.y;
                model.Rings(lod == 0 ? 10 : lod == 1 ? 8 : 6, 0, new[] {
                    Ring(center,-.045f,radius*.57f), Ring(center,.11f*h,radius*.85f),
                    Ring(center + new Vector3(-.025f,0,.015f),.40f*h,radius),
                    Ring(center + new Vector3(.025f,0,-.02f),.70f*h,radius*.91f),
                    Ring(center + new Vector3(.075f,0,-.025f),.94f*h,radius*.52f),
                    Ring(center + new Vector3(.04f,0,.01f),h,radius*.28f)
                }, dimensions.z/radius, .12f, false, rotation);
            }
        }

        private static Vector4 Ring(Vector3 center, float y, float radius) =>
            new Vector4(center.x, center.y + y, center.z, radius);

        private sealed class Surface
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<(int, int)> seams = new List<(int, int)>();
            private readonly List<int>[] triangles = { new List<int>(), new List<int>(), new List<int>() };

            public void Rings(int sides, int color, Vector4[] rings, float depth, float irregularity,
                bool bark, float rotation = 0)
            {
                int first = vertices.Count;
                int stride = sides + 1;
                for (int row = 0; row < rings.Length; row++)
                {
                    var r = rings[row];
                    for (int i = 0; i <= sides; i++)
                    {
                        float angle = i * Mathf.PI * 2 / sides;
                        float shape = 1 + irregularity * Mathf.Cos(angle * (bark ? 5 : 3) + row * .38f);
                        if (bark && row == 0) shape += .10f * Mathf.Cos(angle * 4);
                        float x = Mathf.Cos(angle) * r.w * shape;
                        float z = Mathf.Sin(angle) * r.w * depth * shape;
                        vertices.Add(new Vector3(r.x + x*Mathf.Cos(rotation)-z*Mathf.Sin(rotation), r.y,
                            r.z + x*Mathf.Sin(rotation)+z*Mathf.Cos(rotation)));
                        uv.Add(new Vector2(i/(float)sides, row/(float)(rings.Length-1)));
                    }
                    seams.Add((first + row * stride, first + row * stride + sides));
                }
                for (int row = 0; row < rings.Length-1; row++)
                for (int i = 0; i < sides; i++)
                {
                    int a = first + row*stride + i, b = a + 1;
                    int c = a+stride, d = b+stride;
                    int tone = color;
                    triangles[tone].AddRange(new[] { a,c,b,b,c,d });
                }
                Cap(first, 0, false);
                Cap(first+(rings.Length-1)*stride, color, true);

                void Cap(int start, int tone, bool upper)
                {
                    var center = Vector3.zero;
                    for (int i = 0; i < sides; i++) center += vertices[start+i];
                    int pole = vertices.Count;
                    vertices.Add(center/sides);
                    uv.Add(new Vector2(.5f, upper ? 1f : 0f));
                    for (int i = 0; i < sides; i++)
                    {
                        int a = start+i, b = start+(i+1)%sides;
                        triangles[upper ? tone : color].AddRange(upper ? new[] {pole,b,a} : new[] {pole,a,b});
                    }
                }
            }

            public Mesh Finish(string name)
            {
                int submeshes = name.StartsWith("Rock", System.StringComparison.Ordinal) ? 1 : triangles.Length;
                var mesh = new Mesh { name = name, subMeshCount = submeshes };
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uv);
                for (int i = 0; i < submeshes; i++) mesh.SetTriangles(triangles[i], i);
                mesh.RecalculateNormals();
                var normals = mesh.normals;
                foreach (var (a,b) in seams) normals[a] = normals[b] = (normals[a]+normals[b]).normalized;
                mesh.normals = normals;
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
#endif
