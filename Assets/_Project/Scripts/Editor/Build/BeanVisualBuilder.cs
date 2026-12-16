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
        private static readonly System.Collections.Generic.List<string> MeshPaths = new();
        private static Material mint, peach, cream, lavender, white, ink, blush, bellyCream;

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
            MeshPaths.Clear();
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(Prefabs);
            AssetDatabase.Refresh();

            mint = UpsertMaterial("Mint", "#F2A85B", .14f);
            peach = UpsertMaterial("Peach", "#FF9EB8", .14f);
            cream = UpsertMaterial("Cream", "#FFF0D2", .14f);
            lavender = UpsertMaterial("Lavender", "#B99CEB", .14f);
            ink = UpsertMaterial("Ink", "#191522", .85f);
            white = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/EyeWhite.mat");
            blush = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Blush.mat");
            bellyCream = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/BellyCream.mat");

            // Existing props are inputs. Rebuilding a skin must not author loot or physics.
            var stick = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/GoofyStick.prefab");
            var bean = EnsureBean(stick);
            Attach("Assets/_Project/Prefabs/Characters/Player.prefab", bean, 0);
            Attach("Assets/_Project/Prefabs/Characters/Bot.prefab", bean, 1);
            EnsurePreview(bean, stick, rebuild: true);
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
                existing.shader = Shader.Find("Universal Render Pipeline/Lit");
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

        private static Mesh UpsertMeshAsset(string name, Vector3[] vertices, int[] triangles)
        {
            var path = Folder + "/" + name + ".asset";
            MeshPaths.Add(path);
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            var create = mesh == null;
            if (create) mesh = new Mesh();
            else mesh.Clear(false);
            mesh.name = name;
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (create) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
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

        // Weld longitude seams and collapse closed ends to single poles for smooth normals.
        private static Mesh Rings(string name, int rings, int sides, Func<float, float, Vector3> point,
            bool closeTop = true)
        {
            var vertices = new Vector3[1 + (rings - (closeTop ? 1 : 0)) * sides + (closeTop ? 1 : 0)];
            var indices = new int[(vertices.Length - (closeTop ? 2 : 1)) * 6 - (closeTop ? 0 : sides * 3)];
            int Index(int r, int s) => r == 0 ? 0 : r == rings && closeTop ? vertices.Length - 1
                : 1 + (r - 1) * sides + s % sides;

            var k = 0;
            for (var r = 0; r <= rings; r++)
            for (var s = 0; s < sides; s++)
            {
                var a = Index(r, s);
                vertices[a] = point(r / (float)rings, s * Mathf.PI * 2 / sides);
                if (r == rings) continue;
                var b = Index(r, s + 1);
                var c = Index(r + 1, s);
                var d = Index(r + 1, s + 1);
                if (a != b) { indices[k++] = a; indices[k++] = b; indices[k++] = c; }
                if (c != d) { indices[k++] = b; indices[k++] = d; indices[k++] = c; }
            }
            return UpsertMeshAsset(name, vertices, indices);
        }

        // Smooth union of two elliptical profiles. The same function fits all facial appliques.
        private static float Radius(float y)
        {
            var head = .60f * .60f * (1 - Mathf.Pow((y - .31f) / .50f, 2));
            var torso = .46f * .46f * (1 - Mathf.Pow((y + .32f) / .49f, 2));
            const float blend = .105f;
            var h = Mathf.Max(0, blend - Mathf.Abs(head - torso));
            return Mathf.Sqrt(Mathf.Max(0, Mathf.Max(head, torso) + h * h / (4 * blend)));
        }

        private static float Front(float x, float y)
        {
            var r = Radius(y);
            return .84f * Mathf.Sqrt(Mathf.Max(0, r * r - x * x));
        }

        private static Mesh BuildSculptedBodyMesh() => Rings("BeanBodyMesh", 56, 48, (t, a) =>
        {
            var y = -.81f * Mathf.Cos(t * Mathf.PI);
            var r = Radius(y);
            return new Vector3(r * Mathf.Sin(a), y, .84f * r * Mathf.Cos(a));
        });

        private static Mesh Paw(bool foot) => Rings(foot ? "BeanFootMesh" : "BeanArmMesh", 24, 28, (t, a) =>
        {
            var y = -.5f * Mathf.Cos(t * Mathf.PI);
            var r = .5f * Mathf.Sin(t * Mathf.PI);
            // Extend the soft instep into the hip while keeping the sole exactly at -0.5.
            if (foot) y = Mathf.Max(-.5f, y * (y < 0 ? 1.19f : 1.92f));
            else r *= 1.04f - .27f * y + .08f * Mathf.Cos(2 * Mathf.PI * (t - .28f));
            return new Vector3(r * Mathf.Sin(a), y, r * Mathf.Cos(a));
        });

        private static void Patch(Transform parent, string name, float x, float y, float width, float height, Material mat)
        {
            var mesh = Rings(name, 12, 36, (t, a) =>
            {
                var px = x + width * t * Mathf.Sin(a);
                var py = y + height * t * Mathf.Cos(a);
                return new Vector3(px, py, Front(px, py) + .006f);
            }, false);
            MeshPart(parent, name, mesh, Vector3.zero, Vector3.one, mat);
        }

        // A rounded sweep in the XY plane with optional depth along the spine.
        private static Mesh Sweep(string name, Func<float, Vector3> spine, float thickness)
        {
            return Rings(name, 48, 16, (t, a) =>
            {
                var tangent = (spine(t + .001f) - spine(t - .001f)).normalized;
                var side = Vector3.Cross(tangent, Vector3.forward).normalized;
                var normal = Vector3.Cross(side, tangent);
                var cap = Mathf.Clamp01(Mathf.Min(t, 1 - t) * 8);
                var radius = thickness * Mathf.Sqrt(cap * (2 - cap));
                return spine(t) + radius * (side * Mathf.Sin(a) + normal * Mathf.Cos(a));
            });
        }

        private static void Face(Transform parent)
        {
            var face = new GameObject("Face").transform;
            face.SetParent(parent, false);
            for (var i = 0; i < 2; i++)
            {
                var sign = i == 0 ? -1 : 1;
                var x = sign * .235f;
                var eye = new Vector3(x, .265f, Front(x, .265f));
                var tilt = Quaternion.Euler(5, sign * 21, 0);
                Ball(face, "Eye" + i, eye, new Vector3(.129f, .15f, .078f), ink).transform.localRotation = tilt;
                Ball(face, "Pupil" + i, eye + tilt * new Vector3(.017f, .025f, .035f), Vector3.one * .034f, white);
                Patch(face, "Cheek" + i, sign * .339f, .167f, .079f, .041f, blush);
            }

            var muzzle = new Vector3(0, .184f, .468f);
            Ball(face, "Muzzle", muzzle, new Vector3(.365f, .235f, .186f), bellyCream);
            Ball(face, "Nose", new Vector3(0, .223f, .553f), new Vector3(.098f, .074f, .066f), ink);
            var mouth = Sweep("StitchedMouth", t =>
            {
                var x = .17f * (t - .5f);
                var y = .189f - .035f * Mathf.Sin(Mathf.Abs(x) * Mathf.PI / .085f);
                var depth = Mathf.Sqrt(1 - Mathf.Pow(x / .1825f, 2) - Mathf.Pow((y - muzzle.y) / .1175f, 2));
                return new Vector3(x, y, muzzle.z + .093f * depth);
            }, .009f);
            MeshPart(face, "Mouth", mouth, Vector3.zero, Vector3.one, ink);
            ExpressiveCombatBuilder.BuildPlushExpression(face, ink, blush);
        }

        private static Mesh Ear(string name, float height, float width, float depth, float taper, float fold)
        {
            return Rings(name, 28, 24, (t, a) =>
            {
                var v = .5f - .5f * Mathf.Cos(t * Mathf.PI);
                var r = Mathf.Sin(t * Mathf.PI) * (1 + taper * (.5f - v));
                return new Vector3(width * r * Mathf.Sin(a), height * v,
                    depth * r * Mathf.Cos(a) + fold * v * v * v);
            });
        }

        private static GameObject Species(Transform parent, string name, Material fur, Mesh ear, Mesh tail,
            float spacing, float height, float splay, Material lining)
        {
            var variant = new GameObject(name);
            variant.transform.SetParent(parent, false);
            for (var i = 0; i < 2; i++)
            {
                var sign = i == 0 ? -1 : 1;
                var floppy = name == "Bunny" && i == 1;
                var pivot = MeshPart(variant.transform, "Ear" + i, ear, new Vector3(sign * spacing, height, -.025f),
                    Vector3.one, fur).transform;
                pivot.localRotation = Quaternion.Euler(floppy ? 38 : -5, sign * 9, -sign * (floppy ? 48 : splay));
                MeshPart(pivot, "InnerEar", ear, new Vector3(0, ear.bounds.size.y * .15f, .077f),
                    new Vector3(.65f, .68f, .6f), lining);
            }
            MeshPart(variant.transform, "Tail", tail, new Vector3(0, -.458f, -.32f), Vector3.one, fur);
            variant.SetActive(fur == mint);
            return variant;
        }

        private static GameObject[] BuildSpecies(Transform parent)
        {
            var coil = Sweep("CorgiTail", t =>
            {
                var angle = t * 5.9f;
                var r = .25f - .12f * t;
                return new Vector3(r * Mathf.Sin(angle), .25f - r * Mathf.Cos(angle), -.45f * Mathf.Sin(t * 2.05f));
            }, .112f);
            var curve = Sweep("CatTail", t => new Vector3(.57f * (1 - Mathf.Pow(1 - t, 3))
                - .24f * Mathf.Pow(t, 7), .83f * Mathf.SmoothStep(0, 1, t) - .06f * Mathf.Sin(t * Mathf.PI),
                -.37f * Mathf.Sin(t * 1.92f)), .078f);
            var pom = Ear("PomTail", .33f, .169f, .169f, 0, 0);
            var nub = Ear("BearTail", .23f, .12f, .12f, 0, 0);
            var variants = new[]
            {
                Species(parent, "Corgi", mint, Ear("CorgiEar", .49f, .18f, .117f, 1.12f, .134f),
                    coil, .32f, .54f, 24, bellyCream),
                Species(parent, "Bunny", peach, Ear("BunnyEar", .72f, .138f, .107f, -.20f, .055f),
                    pom, .224f, .65f, 12, bellyCream),
                Species(parent, "Cat", cream, Ear("CatEar", .395f, .174f, .115f, 1.45f, .025f),
                    curve, .357f, .562f, 17, blush),
                Species(parent, "Bear", lavender, Ear("BearEar", .37f, .19f, .123f, 0, 0),
                    nub, .366f, .538f, 38, bellyCream)
            };
            foreach (var i in new[] { 1, 3 })
                variants[i].transform.Find("Tail").localRotation = Quaternion.Euler(-77, 0, 0);
            return variants;
        }

        private static GameObject EnsureBean(GameObject stick)
        {
            var path = Prefabs + "/Bean.prefab";
            var bodyMesh = BuildSculptedBodyMesh();
            var armMesh = Paw(false);
            var footMesh = Paw(true);

            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var isUpdatingExisting = existing != null;
            var root = isUpdatingExisting ? PrefabUtility.LoadPrefabContents(path) : new GameObject("Bean");

            try
            {
                // Preserve root GameObject, root Transform, and existing BeanVisual component (and their FileIDs!).
                for (var i = root.transform.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(root.transform.GetChild(i).gameObject);

                MeshPart(root.transform, "Body", bodyMesh, Vector3.zero, Vector3.one, mint);
                Patch(root.transform, "BellyPatch", 0, -.385f, .296f, .305f, bellyCream);
                Face(root.transform);
                var species = BuildSpecies(root.transform);

                var limbs = new Transform[4];
                for (var i = 0; i < 2; i++)
                {
                    var sign = i == 0 ? -1 : 1;
                    // Exact Arm0/Arm1 & Foot0/Foot1 rest positions & scales preserved for BeanVisual gait & tests.
                    var arm = MeshPart(root.transform, "Arm" + i, armMesh,
                        new Vector3(sign * 0.52f, -0.16f, 0f), new Vector3(0.31f, 0.51f, 0.33f), mint);
                    arm.transform.localRotation = Quaternion.Euler(0f, 0f, sign * 35f);
                    limbs[i] = arm.transform;

                    var foot = MeshPart(root.transform, "Foot" + i, footMesh,
                        new Vector3(sign * 0.22f, -0.87f, 0.06f), new Vector3(0.365f, 0.26f, 0.435f), mint);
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
                var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r => r.transform.parent == root.transform && r.sharedMaterial == mint).ToArray();
                Assign(data, "skin", renderers);
                Assign(data, "slotMaterials", new[] { mint, peach, cream, lavender });
                Assign(data, "limbs", limbs);
                Assign(data, "speciesVariants", species);
                data.FindProperty("armSwing").floatValue = 65;
                data.FindProperty("walkBounce").floatValue = .078f;
                data.FindProperty("landingSeconds").floatValue = .25f;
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
            light.intensity = 1.35f;
            light.color = new Color(1.0f, 0.97f, 0.91f);
            light.transform.rotation = Quaternion.Euler(40, 150, 0);
            light.shadows = LightShadows.Soft;
            RenderSettings.ambientLight = new Color(0.70f, 0.74f, 0.82f);
            var floor = Part(null, "Preview stage", PrimitiveType.Cube, new Vector3(0, -0.15f, 0), new Vector3(16, 0.2f, 12),
                AssetDatabase.LoadAssetAtPath<Material>(Folder + "/EyeWhite.mat"));
            floor.layer = 0;
            var names = new[] { "0 CORGI", "1 BUNNY", "2 CAT", "3 BEAR" };
            for (var i = 0; i < 4; i++)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(bean);
                model.name = names[i];
                model.transform.position = new Vector3(3.15f - i * 2.1f, 1, 0);
                SetPreviewSlot(model, i);
                Label(names[i], model.transform.position + new Vector3(0, -0.95f, 0.55f), 0.055f);
            }
            for (var i = 0; i < 4; i++)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(bean);
                model.name = names[i] + " BACK";
                model.transform.position = new Vector3(3.15f - i * 2.1f, .80f, -4.6f);
                model.transform.localScale = Vector3.one * .80f;
                model.transform.rotation = Quaternion.Euler(0, 165, 0);
                SetPreviewSlot(model, i);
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
            var variants = data.FindProperty("speciesVariants");
            for (var i = 0; i < variants.arraySize; i++)
            {
                var variant = (GameObject)variants.GetArrayElementAtIndex(i).objectReferenceValue;
                variant.SetActive(i == slot);
                PrefabUtility.RecordPrefabInstancePropertyModifications(variant);
            }
            var skin = data.FindProperty("skin");
            var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + new[] { "Mint", "Peach", "Cream", "Lavender" }[slot] + ".mat");
            for (var i = 0; i < skin.arraySize; i++)
            {
                var renderer = (Renderer)skin.GetArrayElementAtIndex(i).objectReferenceValue;
                renderer.sharedMaterial = material;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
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
            .Concat(new[] { mint, peach, cream, lavender, ink }.Select(m => AssetDatabase.GetAssetPath(m)))
            .Concat(MeshPaths)
            .Concat(MeshPaths.Select(path => path + ".meta"));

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
