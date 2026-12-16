#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using Mirror;
using SmallArena.Client.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SmallArena.Tools
{
    public static class BeanVisualBuilder
    {
        private const string Folder = "Assets/_Project/Art/Bean";
        private const string Prefabs = "Assets/_Project/Prefabs/Visuals";
        private static Material mint, peach, cream, lavender, white, ink, blush, mouth, gold, orange;
        private static Material bellyCream, packShell, packTrim;

        [MenuItem("Small Arena/Open Bean Preview")]
        public static void OpenPreview()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/_Project/Scenes/BeanPreview.unity");
        }

        [MenuItem("Small Arena/Rebuild Bean Preview")]
        public static void RebuildPreview() => EnsurePreview(
            AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/Bean.prefab"),
            AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/GoofyStick.prefab"), true);

        [MenuItem("Small Arena/Build Bean Visuals")]
        public static void Build()
        {
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(Prefabs);
            AssetDatabase.Refresh();

            // Vibrant stylized party-brawler slot skins (high contrast against all 5 island biomes).
            mint = UpsertMaterial("Mint", "#6CE3A6", smoothness: 0.34f);
            peach = UpsertMaterial("Peach", "#FF8F7B", smoothness: 0.34f);
            cream = UpsertMaterial("Cream", "#FFE072", smoothness: 0.34f);
            lavender = UpsertMaterial("Lavender", "#B593FF", smoothness: 0.34f);

            // Crisp glossy facial & accent materials.
            white = UpsertMaterial("EyeWhite", "#FFFDF8", smoothness: 0.58f);
            ink = UpsertMaterial("Ink", "#231B29", smoothness: 0.72f);
            blush = UpsertMaterial("Blush", "#FF7D92", smoothness: 0.24f);
            mouth = UpsertMaterial("Smile", "#7A2E3F", smoothness: 0.28f);
            gold = UpsertMaterial("FishGold", "#FFD24A", smoothness: 0.42f);
            orange = UpsertMaterial("FishOrange", "#FF8E3C", smoothness: 0.38f);
            bellyCream = UpsertMaterial("BellyCream", "#FFF6E5", smoothness: 0.26f);
            packShell = UpsertMaterial("PackShell", "#F8F4EC", smoothness: 0.36f);
            packTrim = UpsertMaterial("PackTrim", "#464D6B", smoothness: 0.32f);

            var stick = EnsureStick();
            EnsureFish();
            var bean = EnsureBean(stick);
            Attach("Assets/_Project/Prefabs/Characters/Player.prefab", bean, 0);
            Attach("Assets/_Project/Prefabs/Characters/Bot.prefab", bean, 1);
            AttachPickup("Assets/_Project/Prefabs/Combat/WeaponPickup.prefab", stick);
            AttachPickup("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab", stick);
            EnsurePreview(bean, stick, rebuild: true);
            ExpressiveCombatBuilder.Build();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            NormalizeSavedTextAssets();
            Debug.Log("Bean visuals authored; gameplay roots and rules preserved.");
        }

        private static Material UpsertMaterial(string name, string html, float smoothness)
        {
            var path = Folder + "/" + name + ".mat";
            ColorUtility.TryParseHtmlString(html, out var color);
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.SetColor("_BaseColor", color);
                if (existing.HasProperty("_Color")) existing.SetColor("_Color", color);
                if (existing.HasProperty("_Smoothness")) existing.SetFloat("_Smoothness", smoothness);
                if (existing.HasProperty("_Metallic")) existing.SetFloat("_Metallic", 0f);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            var value = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            value.SetColor("_BaseColor", color);
            if (value.HasProperty("_Color")) value.SetColor("_Color", color);
            value.SetFloat("_Smoothness", smoothness);
            value.SetFloat("_Metallic", 0f);
            AssetDatabase.CreateAsset(value, path);
            return value;
        }

        private static GameObject Part(Transform parent, string name, PrimitiveType shape, Vector3 position, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(shape);
            part.name = name;
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            part.GetComponent<Renderer>().sharedMaterial = material;
            return part;
        }

        private static GameObject Ball(Transform parent, string name, Vector3 position, Vector3 scale, Material material)
            => Part(parent, name, PrimitiveType.Sphere, position, scale, material);

        private static Mesh UpsertMeshAsset(string name, Vector3[] vertices, int[] triangles, Vector2[] uvs = null)
        {
            var path = Folder + "/" + name + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = new Mesh { name = name };
                mesh.vertices = vertices;
                mesh.triangles = triangles;
                if (uvs != null) mesh.uv = uvs;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }

            mesh.Clear();
            mesh.name = name;
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            if (uvs != null) mesh.uv = uvs;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static GameObject MeshPart(Transform parent, string name, Mesh mesh, Vector3 position, Vector3 scale, Material material)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<Renderer>().sharedMaterial = material;
            return part;
        }

        private static void MeshPart(Transform parent, string name, Vector3[] vertices, int[] triangles, Material material)
        {
            var mesh = UpsertMeshAsset(name, vertices, triangles);
            MeshPart(parent, name, mesh, Vector3.zero, Vector3.one, material);
        }

        /// <summary>Builds a smooth, plush, slightly pear-shaped stylized Bean torso (unit diameter ~1.0).</summary>
        private static Mesh BuildSculptedBodyMesh()
        {
            const int rings = 24;
            const int segs = 32;
            var verts = new Vector3[(rings + 1) * (segs + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[rings * segs * 6];

            for (var r = 0; r <= rings; r++)
            {
                var v = r / (float)rings; // 0 = bottom, 1 = top
                var phi = (v - 0.5f) * Mathf.PI; // -pi/2 .. +pi/2
                var sinP = Mathf.Sin(phi);
                var cosP = Mathf.Cos(phi);

                // Adorable party-brawler pear silhouette: fuller plush tummy below, gently rounded dome head above.
                var tummyBoost = 1f + 0.085f * Mathf.Exp(-Mathf.Pow((v - 0.34f) / 0.24f, 2f));
                var crownTaper = 1f - 0.055f * Mathf.SmoothStep(0.62f, 0.96f, v);
                var radXZ = 0.5f * cosP * tummyBoost * crownTaper;
                var y = 0.5f * sinP;
                // Soften bottom base slightly so hips feel grounded and plush.
                if (y < -0.34f) y = Mathf.Lerp(y, -0.485f, 0.14f);

                for (var s = 0; s <= segs; s++)
                {
                    var u = s / (float)segs;
                    var theta = u * Mathf.PI * 2f;
                    var sinT = Mathf.Sin(theta);
                    var cosT = Mathf.Cos(theta);

                    // Subtle plush depth contour: gentle belly prominence in front (+Z), rounded cute back (-Z).
                    var zDir = cosT;
                    var xDir = sinT;
                    var bellyOut = zDir > 0f ? 0.038f * zDir * Mathf.Exp(-Mathf.Pow((v - 0.33f) / 0.22f, 2f)) : 0f;
                    // Keep upper face zone around z ~ 0.495 so eyes/smile hug flush without clipping.
                    var faceFlatten = zDir > 0.35f ? -0.015f * (zDir - 0.35f) * Mathf.Exp(-Mathf.Pow((v - 0.64f) / 0.18f, 2f)) : 0f;
                    var backTuck = zDir < 0f ? 0.022f * (-zDir) * Mathf.Exp(-Mathf.Pow((v - 0.28f) / 0.22f, 2f)) : 0f;

                    var idx = r * (segs + 1) + s;
                    verts[idx] = new Vector3(
                        xDir * radXZ,
                        y,
                        zDir * radXZ + bellyOut + faceFlatten - backTuck);
                    uvs[idx] = new Vector2(u, v);
                }
            }

            var ti = 0;
            for (var r = 0; r < rings; r++)
            {
                for (var s = 0; s < segs; s++)
                {
                    var a = r * (segs + 1) + s;
                    var b = a + 1;
                    var c = a + (segs + 1);
                    var d = c + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                    tris[ti++] = b; tris[ti++] = d; tris[ti++] = c;
                }
            }

            return UpsertMeshAsset("BeanBodyMesh", verts, tris, uvs);
        }

        /// <summary>Builds a smooth plush arm/mitten mesh spanning y in [-0.5, +0.5] so shoulder pivot math stays exact.</summary>
        private static Mesh BuildSculptedArmMesh()
        {
            const int rings = 16;
            const int segs = 20;
            var verts = new Vector3[(rings + 1) * (segs + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[rings * segs * 6];

            for (var r = 0; r <= rings; r++)
            {
                var v = r / (float)rings; // 0 = hand/mitten tip (-0.5), 1 = shoulder (+0.5)
                var phi = (v - 0.5f) * Mathf.PI;
                var y = 0.5f * Mathf.Sin(phi);
                var baseRad = 0.5f * Mathf.Cos(phi);
                // Slightly fuller rounded mitten paw near bottom (v ~ 0.22), sleeker taper at shoulder.
                var mittenFlare = 1f + 0.14f * Mathf.Exp(-Mathf.Pow((v - 0.22f) / 0.20f, 2f))
                    - 0.08f * Mathf.SmoothStep(0.65f, 1.0f, v);
                var rad = baseRad * mittenFlare;

                for (var s = 0; s <= segs; s++)
                {
                    var u = s / (float)segs;
                    var theta = u * Mathf.PI * 2f;
                    var idx = r * (segs + 1) + s;
                    verts[idx] = new Vector3(Mathf.Sin(theta) * rad, y, Mathf.Cos(theta) * rad);
                    uvs[idx] = new Vector2(u, v);
                }
            }

            var ti = 0;
            for (var r = 0; r < rings; r++)
            {
                for (var s = 0; s < segs; s++)
                {
                    var a = r * (segs + 1) + s;
                    var b = a + 1;
                    var c = a + (segs + 1);
                    var d = c + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                    tris[ti++] = b; tris[ti++] = d; tris[ti++] = c;
                }
            }

            return UpsertMeshAsset("BeanArmMesh", verts, tris, uvs);
        }

        /// <summary>Builds a cute rounded sneaker/plush-foot mesh within unit bounds [-0.5, +0.5] so floor anchor stays exact.</summary>
        private static Mesh BuildSculptedFootMesh()
        {
            const int rings = 14;
            const int segs = 20;
            var verts = new Vector3[(rings + 1) * (segs + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[rings * segs * 6];

            for (var r = 0; r <= rings; r++)
            {
                var v = r / (float)rings; // 0 = sole (-0.5), 1 = instep (+0.5)
                var phi = (v - 0.5f) * Mathf.PI;
                var sinP = Mathf.Sin(phi);
                var cosP = Mathf.Cos(phi);
                // Gently flattened sole so feet feel planted on island terrain while keeping exact minY = -0.5.
                var y = sinP < 0f ? -0.5f * Mathf.Pow(-sinP, 0.72f) : 0.5f * sinP;
                var rad = 0.5f * cosP;

                for (var s = 0; s <= segs; s++)
                {
                    var u = s / (float)segs;
                    var theta = u * Mathf.PI * 2f;
                    var sinT = Mathf.Sin(theta);
                    var cosT = Mathf.Cos(theta);
                    // Slightly fuller rounded toe toward +Z.
                    var toeWidth = cosT > 0f ? 1f + 0.08f * cosT : 1f - 0.06f * (-cosT);
                    var idx = r * (segs + 1) + s;
                    verts[idx] = new Vector3(sinT * rad * toeWidth, y, cosT * rad);
                    uvs[idx] = new Vector2(u, v);
                }
            }

            var ti = 0;
            for (var r = 0; r < rings; r++)
            {
                for (var s = 0; s < segs; s++)
                {
                    var a = r * (segs + 1) + s;
                    var b = a + 1;
                    var c = a + (segs + 1);
                    var d = c + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = c;
                    tris[ti++] = b; tris[ti++] = d; tris[ti++] = c;
                }
            }

            return UpsertMeshAsset("BeanFootMesh", verts, tris, uvs);
        }

        private static void Curl(Transform parent)
        {
            const int segments = 18, sides = 12;
            var points = new Vector3[(segments + 1) * sides];
            var triangles = new int[segments * sides * 6];
            for (var i = 0; i <= segments; i++)
            {
                var t = i / (float)segments;
                var p = new Vector3(0.30f * t * t, 0.66f + 0.62f * t - 0.34f * t * t, 0.02f * Mathf.Sin(t * Mathf.PI));
                var tangent = new Vector3(0.60f * t, 0.62f - 0.68f * t, 0.02f * Mathf.PI * Mathf.Cos(t * Mathf.PI)).normalized;
                var normal = Vector3.Cross(tangent, Vector3.forward).normalized;
                var binormal = Vector3.Cross(normal, tangent).normalized;
                var radius = Mathf.Lerp(0.088f, 0.046f, t);
                for (var j = 0; j < sides; j++)
                {
                    var a = j * Mathf.PI * 2f / sides;
                    points[i * sides + j] = p + (normal * Mathf.Cos(a) + binormal * Mathf.Sin(a)) * radius;
                    if (i == segments) continue;
                    var k = (i * sides + j) * 6;
                    var next = i * sides + (j + 1) % sides;
                    triangles[k] = i * sides + j;
                    triangles[k + 1] = next;
                    triangles[k + 2] = next + sides;
                    triangles[k + 3] = i * sides + j;
                    triangles[k + 4] = next + sides;
                    triangles[k + 5] = (i + 1) * sides + j;
                }
            }
            MeshPart(parent, "Curl", points, triangles, mint);
            Ball(parent, "CurlTip", new Vector3(0.30f, 0.94f, 0f), Vector3.one * 0.095f, mint);
        }

        private static void Ears(Transform parent)
        {
            for (var i = 0; i < 2; i++)
            {
                var sign = i == 0 ? -1f : 1f;
                var ear = Ball(parent, "Ear" + i, new Vector3(sign * 0.34f, 0.59f, -0.02f), new Vector3(0.24f, 0.23f, 0.18f), mint);
                ear.transform.localRotation = Quaternion.Euler(4f, sign * 12f, -sign * 22f);
                var inner = Ball(ear.transform, "InnerEar", new Vector3(0f, -0.02f, 0.30f), new Vector3(0.56f, 0.56f, 0.42f), bellyCream);
                inner.transform.localRotation = Quaternion.identity;
            }
        }

        private static void MiniBackpack(Transform parent)
        {
            var pack = new GameObject("MiniPack").transform;
            pack.SetParent(parent, false);
            pack.localPosition = new Vector3(0f, -0.08f, -0.40f);
            pack.localRotation = Quaternion.Euler(4f, 0f, 0f);

            // Compact plush rounded adventure pack: high TPS back readability without obscuring aim.
            Ball(pack, "PackBody", Vector3.zero, new Vector3(0.54f, 0.56f, 0.25f), packShell);
            var flap = Ball(pack, "PackTopFlap", new Vector3(0f, 0.14f, -0.03f), new Vector3(0.50f, 0.26f, 0.22f), packTrim);
            flap.transform.localRotation = Quaternion.Euler(-10f, 0f, 0f);
            Ball(pack, "PackPocket", new Vector3(0f, -0.11f, -0.08f), new Vector3(0.36f, 0.21f, 0.14f), packTrim);
            Ball(pack, "PackBuckle", new Vector3(0f, 0.03f, -0.145f), new Vector3(0.11f, 0.08f, 0.05f), gold);

            // Slot-colored center badge on back so player color reads instantly from TPS behind-view.
            Ball(pack, "PackEmblemRing", new Vector3(0f, -0.11f, -0.14f), new Vector3(0.18f, 0.18f, 0.04f), ink);
            Ball(pack, "PackEmblem", new Vector3(0f, -0.11f, -0.152f), new Vector3(0.135f, 0.135f, 0.04f), mint);

            // Subtle shoulder straps hugging the bean's torso.
            for (var sign = -1; sign <= 1; sign += 2)
            {
                var strap = Part(pack, sign < 0 ? "PackStrapL" : "PackStrapR", PrimitiveType.Capsule,
                    new Vector3(sign * 0.26f, 0.06f, 0.16f), new Vector3(0.065f, 0.26f, 0.065f), packTrim);
                strap.transform.localRotation = Quaternion.Euler(22f, 0f, sign * 12f);
            }
        }

        /// <summary>Evaluates the exact front (+Z) world-local surface Z of the sculpted Body mesh at (x, y).</summary>
        private static float BodyFrontZ(float x, float y)
        {
            // Body transform: localPosition = (0, -0.05, 0), localScale = (1.05, 1.50, 0.83)
            var ly = Mathf.Clamp((y + 0.05f) / 1.50f, -0.499f, 0.499f);
            var phi = Mathf.Asin(Mathf.Clamp(ly * 2f, -1f, 1f));
            var v = phi / Mathf.PI + 0.5f;
            var cosP = Mathf.Cos(phi);
            var tummyBoost = 1f + 0.085f * Mathf.Exp(-Mathf.Pow((v - 0.34f) / 0.24f, 2f));
            var crownTaper = 1f - 0.055f * Mathf.SmoothStep(0.62f, 0.96f, v);
            var radXZ = Mathf.Max(0.001f, 0.5f * cosP * tummyBoost * crownTaper);
            var lx = x / 1.05f;
            var sinT = Mathf.Clamp(lx / radXZ, -0.99f, 0.99f);
            var cosT = Mathf.Sqrt(Mathf.Max(0f, 1f - sinT * sinT));
            var bellyOut = 0.038f * cosT * Mathf.Exp(-Mathf.Pow((v - 0.33f) / 0.22f, 2f));
            var faceFlatten = cosT > 0.35f ? -0.015f * (cosT - 0.35f) * Mathf.Exp(-Mathf.Pow((v - 0.64f) / 0.18f, 2f)) : 0f;
            return (cosT * radXZ + bellyOut + faceFlatten) * 0.83f;
        }

        private static void Face(Transform parent, float scale = 1f)
        {
            var face = new GameObject("Face").transform;
            face.SetParent(parent, false);
            face.localScale = Vector3.one * scale;

            for (var i = 0; i < 2; i++)
            {
                var sign = i == 0 ? -1f : 1f;
                var x = sign * 0.215f;

                // Expressive glossy eye + dark rim (child of Eye so blink & death hide them together).
                var eye = Ball(face, "Eye" + i, new Vector3(x, 0.30f, 0.395f), new Vector3(0.36f, 0.41f, 0.25f), white);
                Ball(eye.transform, "EyeRim", new Vector3(0f, 0f, -0.07f), new Vector3(1.13f, 1.11f, 0.88f), ink);

                // Glossy pupil + double catchlight sparkles (children of Pupil so blink & death hide them together).
                var pupilPos = new Vector3(x + (i == 0 ? 0.032f : -0.022f), i == 0 ? 0.312f : 0.345f, 0.515f);
                var pupil = Ball(face, "Pupil" + i, pupilPos, new Vector3(0.145f, 0.175f, 0.078f), ink);
                Ball(pupil.transform, "CatchlightMain", new Vector3(0.24f, 0.24f, 0.42f), new Vector3(0.36f, 0.34f, 0.35f), white);
                Ball(pupil.transform, "CatchlightSub", new Vector3(-0.22f, -0.22f, 0.40f), new Vector3(0.19f, 0.19f, 0.28f), white);

                // Playful tilted little eyebrows.
                var brow = Ball(face, "Brow" + i, new Vector3(x * 1.04f, 0.535f, 0.39f), new Vector3(0.16f, 0.052f, 0.055f), ink);
                brow.transform.localRotation = Quaternion.Euler(-12f, sign * 14f, sign * (i == 0 ? 11f : -7f));

                // Soft rosy plush blush cheeks conformed cleanly outside the sculpted torso.
                var cheekX = sign * 0.365f;
                const float cheekY = 0.035f;
                var cheekZ = BodyFrontZ(cheekX, cheekY) + 0.012f;
                var cheek = Ball(face, "Cheek" + i, new Vector3(cheekX, cheekY, cheekZ), new Vector3(0.22f, 0.125f, 0.065f), blush);
                cheek.transform.localRotation = Quaternion.Euler(0f, sign * 24f, -sign * 6f);
            }

            // Smooth curved happy open smile conformed cleanly outside the sculpted Body front surface.
            const int smileSteps = 20;
            var vertices = new Vector3[smileSteps + 2];
            vertices[0] = new Vector3(0f, -0.058f, BodyFrontZ(0f, -0.058f) + 0.016f);
            for (var i = 0; i <= smileSteps; i++)
            {
                var t = i / (float)smileSteps;
                var angle = Mathf.PI + t * Mathf.PI;
                var sx = Mathf.Cos(angle) * 0.23f;
                var sy = -0.042f + Mathf.Sin(angle) * 0.215f;
                vertices[i + 1] = new Vector3(sx, sy, BodyFrontZ(sx, sy) + 0.016f);
            }
            var triangles = new int[smileSteps * 3];
            for (var i = 0; i < smileSteps; i++)
            {
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = i + 2;
            }
            MeshPart(face, "SmileMesh", vertices, triangles, mouth);
            Ball(face, "InnerTongue", new Vector3(-0.025f, -0.175f, BodyFrontZ(-0.025f, -0.175f) + 0.020f), new Vector3(0.16f, 0.095f, 0.042f), blush);
            Ball(face, "OneTooth", new Vector3(0.038f, -0.088f, BodyFrontZ(0.038f, -0.088f) + 0.028f), new Vector3(0.115f, 0.135f, 0.048f), white);
        }

        private static GameObject EnsureBean(GameObject stick)
        {
            var path = Prefabs + "/Bean.prefab";
            var bodyMesh = BuildSculptedBodyMesh();
            var armMesh = BuildSculptedArmMesh();
            var footMesh = BuildSculptedFootMesh();

            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var isUpdatingExisting = existing != null;
            var root = isUpdatingExisting ? PrefabUtility.LoadPrefabContents(path) : new GameObject("Bean");

            try
            {
                // Preserve root GameObject, root Transform, and existing BeanVisual component (and their FileIDs!).
                for (var i = root.transform.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(root.transform.GetChild(i).gameObject);

                MeshPart(root.transform, "Body", bodyMesh, new Vector3(0f, -0.05f, 0f), new Vector3(1.05f, 1.50f, 0.83f), mint);

                // Soft plush cream front belly accent (non-skin so it contrasts cleanly across all 4 slots).
                var belly = Ball(root.transform, "BellyPatch", new Vector3(0f, -0.35f, 0.285f), new Vector3(0.60f, 0.56f, 0.30f), bellyCream);
                belly.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);

                Ears(root.transform);
                Curl(root.transform);
                MiniBackpack(root.transform);
                Face(root.transform);

                var limbs = new Transform[4];
                for (var i = 0; i < 2; i++)
                {
                    var sign = i == 0 ? -1 : 1;
                    // Exact Arm0/Arm1 & Foot0/Foot1 rest positions & scales preserved for BeanVisual gait & tests.
                    var arm = MeshPart(root.transform, "Arm" + i, armMesh,
                        new Vector3(sign * 0.52f, -0.16f, 0f), new Vector3(0.27f, 0.49f, 0.30f), mint);
                    arm.transform.localRotation = Quaternion.Euler(0f, 0f, sign * 35f);
                    Ball(arm.transform, "WristBand", new Vector3(0f, -0.22f, 0f), new Vector3(0.96f, 0.18f, 0.96f), packShell);
                    limbs[i] = arm.transform;

                    var foot = MeshPart(root.transform, "Foot" + i, footMesh,
                        new Vector3(sign * 0.22f, -0.87f, 0.06f), new Vector3(0.32f, 0.25f, 0.40f), mint);
                    // Cozy stubby sneaker toe cap + sole rim kept strictly inside unit ellipsoid bounds.
                    Ball(foot.transform, "ShoeToeCap", new Vector3(0f, -0.04f, 0.30f), new Vector3(0.76f, 0.62f, 0.44f), packShell);
                    Ball(foot.transform, "ShoeSoleTrim", new Vector3(0f, -0.35f, 0.02f), new Vector3(0.94f, 0.24f, 0.94f), packTrim);
                    limbs[i + 2] = foot.transform;
                }

                var socket = new GameObject("WeaponSocket").transform;
                socket.SetParent(root.transform, false);
                socket.localPosition = new Vector3(-0.62f, -0.18f, 0.20f);
                var weapon = (GameObject)PrefabUtility.InstantiatePrefab(stick, socket);
                weapon.name = "BuffStick";
                weapon.transform.localScale = Vector3.one * 0.65f;
                weapon.SetActive(false);

                var visual = root.GetComponent<BeanVisual>();
                if (visual == null) visual = root.AddComponent<BeanVisual>();
                var data = new SerializedObject(visual);
                var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r => r.sharedMaterial == mint).ToArray();
                Assign(data, "skin", renderers);
                Assign(data, "slotMaterials", new[] { mint, peach, cream, lavender });
                Assign(data, "limbs", limbs);
                data.FindProperty("stick").objectReferenceValue = weapon;
                data.ApplyModifiedPropertiesWithoutUndo();

                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                if (isUpdatingExisting) PrefabUtility.UnloadPrefabContents(root);
                else Object.DestroyImmediate(root);
            }
        }

        private static void Assign(SerializedObject data, string field, Object[] values)
        {
            var array = data.FindProperty(field);
            array.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static GameObject EnsureStick()
        {
            var path = Prefabs + "/GoofyStick.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;
            var root = new GameObject("GoofyStick");
            Part(root.transform, "Grip", PrimitiveType.Capsule, new Vector3(0, 0.22f, 0), new Vector3(0.13f, 0.28f, 0.13f), orange);
            Ball(root.transform, "GoofyHead", new Vector3(0, 0.65f, 0), Vector3.one * 0.55f, cream);
            var face = new GameObject("HeadFace").transform;
            face.SetParent(root.transform, false);
            face.localPosition = new Vector3(0, 0.61f, 0.02f);
            Face(face, 0.49f);
            var result = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return result;
        }

        private static GameObject EnsureFish()
        {
            var path = Prefabs + "/FishWaterToy.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;
            var root = new GameObject("FishWaterToy");
            Ball(root.transform, "FishBody", new Vector3(0, 0.3f, 0.15f), new Vector3(0.46f, 0.48f, 0.8f), gold);
            Part(root.transform, "Grip", PrimitiveType.Capsule, new Vector3(0, -0.04f, 0.04f), new Vector3(0.17f, 0.22f, 0.17f), orange);
            Ball(root.transform, "Tail", new Vector3(0, 0.31f, -0.34f), new Vector3(0.56f, 0.4f, 0.12f), orange);
            Ball(root.transform, "DorsalFin", new Vector3(0, 0.56f, 0.12f), new Vector3(0.1f, 0.23f, 0.44f), orange);
            for (var sign = -1; sign <= 1; sign += 2)
            {
                Ball(root.transform, "FishEye" + sign, new Vector3(sign * 0.21f, 0.39f, 0.31f), new Vector3(0.09f, 0.17f, 0.17f), white);
                Ball(root.transform, "FishPupil" + sign, new Vector3(sign * 0.253f, 0.41f, 0.34f), Vector3.one * 0.07f, ink);
                Ball(root.transform, "SideFin" + sign, new Vector3(sign * 0.24f, 0.23f, 0.06f), new Vector3(0.14f, 0.25f, 0.3f), orange);
            }
            var points = new Vector3[24 * 8];
            var triangles = new int[24 * 8 * 6];
            for (var i = 0; i < 24; i++)
                for (var j = 0; j < 8; j++)
                {
                    var a = i * Mathf.PI * 2 / 24;
                    var b = j * Mathf.PI * 2 / 8;
                    var radius = 0.18f + 0.045f * Mathf.Cos(b);
                    points[i * 8 + j] = new Vector3(radius * Mathf.Cos(a), 0.3f + radius * Mathf.Sin(a), 0.58f + 0.045f * Mathf.Sin(b));
                    var k = (i * 8 + j) * 6;
                    var next = (i + 1) % 24 * 8 + j;
                    var up = i * 8 + (j + 1) % 8;
                    triangles[k] = i * 8 + j;
                    triangles[k + 1] = next;
                    triangles[k + 2] = (i + 1) % 24 * 8 + (j + 1) % 8;
                    triangles[k + 3] = i * 8 + j;
                    triangles[k + 4] = triangles[k + 2];
                    triangles[k + 5] = up;
                }
            MeshPart(root.transform, "FishNozzle", points, triangles, orange);
            Ball(root.transform, "NozzleOpening", new Vector3(0, 0.3f, 0.55f), new Vector3(0.29f, 0.29f, 0.02f), mouth);
            var result = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return result;
        }

        private static void Attach(string path, GameObject bean, int slot)
        {
            var actor = PrefabUtility.LoadPrefabContents(path);
            var existingVisual = actor.transform.Find("VisualRoot");
            var changed = false;
            if (existingVisual == null)
            {
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(bean, actor.transform);
                visual.name = "VisualRoot";
                visual.transform.localRotation = Quaternion.Euler(0, 180, 0);
                var data = new SerializedObject(visual.GetComponent<BeanVisual>());
                data.FindProperty("offlineSlot").intValue = slot;
                data.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }
            else
            {
                var bv = existingVisual.GetComponent<BeanVisual>();
                if (bv != null)
                {
                    var data = new SerializedObject(bv);
                    var prop = data.FindProperty("offlineSlot");
                    if (prop.intValue != slot)
                    {
                        prop.intValue = slot;
                        data.ApplyModifiedPropertiesWithoutUndo();
                        changed = true;
                    }
                }
            }
            var renderer = actor.GetComponent<Renderer>();
            if (renderer != null && renderer.enabled)
            {
                renderer.enabled = false;
                changed = true;
            }
            if (changed) SaveActor(actor, path);
            else PrefabUtility.UnloadPrefabContents(actor);
        }

        private static void AttachPickup(string path, GameObject stick)
        {
            var actor = PrefabUtility.LoadPrefabContents(path);
            if (actor.transform.Find("VisualRoot") == null)
            {
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(stick, actor.transform);
                visual.name = "VisualRoot";
                visual.transform.localPosition = new Vector3(0, -0.4f, 0);
                visual.transform.localScale = Vector3.one * 0.85f;
                SaveActor(actor, path);
                return;
            }
            PrefabUtility.UnloadPrefabContents(actor);
        }

        private static void SaveActor(GameObject actor, string path)
        {
            // Mirror treats LoadPrefabContents as a temporary scene and clears its asset ID.
            // Reassign the unchanged prefab GUID on the persistent asset after saving.
            var saved = PrefabUtility.SaveAsPrefabAsset(actor, path);
            PrefabUtility.UnloadPrefabContents(actor);
            var identity = saved.GetComponent<NetworkIdentity>();
            if (identity == null) return;
            var data = new SerializedObject(identity);
            data.FindProperty("_assetId").longValue = NetworkIdentity.AssetGuidToUint(new Guid(AssetDatabase.AssetPathToGUID(path)));
            data.FindProperty("sceneId").longValue = 0;
            data.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(identity);
            PrefabUtility.SavePrefabAsset(saved);
        }

        private static void EnsurePreview(GameObject bean, GameObject stick, bool rebuild = false)
        {
            const string path = "Assets/_Project/Scenes/BeanPreview.unity";
            if (!rebuild && AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null) return;
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
                UnityEditor.SceneManagement.NewSceneMode.Single);
            var camera = new GameObject("Preview Camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.position = new Vector3(0, 7, 12);
            camera.transform.LookAt(new Vector3(0, 0.6f, 0));
            camera.orthographic = true;
            camera.orthographicSize = 4.8f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.92f, 0.96f, 1.0f);
            var light = new GameObject("Soft key", typeof(Light)).GetComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 2.0f;
            light.color = new Color(1.0f, 0.97f, 0.91f);
            light.transform.rotation = Quaternion.Euler(45, -30, 0);
            light.shadows = LightShadows.Soft;
            RenderSettings.ambientLight = new Color(0.70f, 0.74f, 0.82f);
            var floor = Part(null, "Preview stage", PrimitiveType.Cube, new Vector3(0, -0.15f, 0), new Vector3(16, 0.2f, 12),
                AssetDatabase.LoadAssetAtPath<Material>(Folder + "/EyeWhite.mat"));
            floor.layer = 0;
            var names = new[] { "0 MINT", "1 PEACH", "2 CREAM", "3 LAVENDER" };
            for (var i = 0; i < 4; i++)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(bean);
                model.name = names[i];
                model.transform.position = new Vector3(3.15f - i * 2.1f, 1, 0);
                SetPreviewSlot(model, i);
                Label(names[i], model.transform.position + new Vector3(0, -0.95f, 0.55f), 0.055f);
            }
            for (var i = 0; i < 3; i++)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(bean);
                model.name = new[] { "FRONT", "SIDE", "BACK" }[i];
                model.transform.position = new Vector3(2.5f - i * 2.5f, 0.7f, -3.5f);
                model.transform.localScale = Vector3.one * 0.7f;
                model.transform.rotation = Quaternion.Euler(0, i * 90, 0);
                Label(model.name, model.transform.position + new Vector3(0, -0.65f, 0.5f), 0.075f);
            }
            var fish = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/FishWaterToy.prefab"));
            fish.transform.position = new Vector3(1.8f, 0.4f, 3);
            fish.transform.localScale = Vector3.one * 1.5f;
            fish.transform.rotation = Quaternion.Euler(0, 55, 0);
            Label("FISH (PREVIEW)", new Vector3(1.8f, 0, 4.2f), 0.055f);
            var wand = (GameObject)PrefabUtility.InstantiatePrefab(stick);
            wand.transform.position = new Vector3(-1.8f, 0.1f, 3);
            Label("STICK (BUFF)", new Vector3(-1.8f, 0, 4.2f), 0.055f);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, path);
        }

        private static void SetPreviewSlot(GameObject model, int slot)
        {
            var data = new SerializedObject(model.GetComponent<BeanVisual>());
            data.FindProperty("offlineSlot").intValue = slot;
            var skin = data.FindProperty("skin");
            var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + new[] { "Mint", "Peach", "Cream", "Lavender" }[slot] + ".mat");
            for (var i = 0; i < skin.arraySize; i++)
                ((Renderer)skin.GetArrayElementAtIndex(i).objectReferenceValue).sharedMaterial = material;
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Label(string text, Vector3 position, float size)
        {
            var label = new GameObject(text, typeof(TextMesh));
            label.transform.position = position;
            label.transform.rotation = Quaternion.Euler(28, 180, 0);
            var mesh = label.GetComponent<TextMesh>();
            mesh.text = text;
            mesh.characterSize = size;
            mesh.fontSize = 48;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.color = new Color(0.2f, 0.18f, 0.23f);
        }

        private static void NormalizeSavedTextAssets()
        {
            var paths = new[]
            {
                Prefabs + "/Bean.prefab",
                "Assets/_Project/Prefabs/Characters/Player.prefab",
                "Assets/_Project/Prefabs/Characters/Bot.prefab",
                "Assets/_Project/Scenes/BeanPreview.unity"
            }
            .Concat(Directory.GetFiles(Folder, "*.mat"))
            .Concat(Directory.GetFiles(Folder, "*.asset"))
            .Concat(Directory.GetFiles(Folder, "*.meta"));

            var utf8NoBom = new UTF8Encoding(false);
            foreach (var p in paths)
            {
                if (!File.Exists(p)) continue;
                var lines = File.ReadAllLines(p);
                File.WriteAllText(p, string.Join("\n", lines.Select(line => line.TrimEnd())) + "\n", utf8NoBom);
            }
        }
    }
}
#endif
