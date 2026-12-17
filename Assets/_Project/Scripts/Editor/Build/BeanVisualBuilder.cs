#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mirror;
using SmallArena.Client.Presentation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SmallArena.Tools
{
    public static class BeanVisualBuilder
    {
        private const string Folder = "Assets/_Project/Art/Bean";
        private const string Prefabs = "Assets/_Project/Prefabs/Visuals";
        private const string AnimalsFolder = "Assets/_Project/Art/Models/Animals";
        private const string TexturesFolder = AnimalsFolder + "/Textures";
        private const string PlushShaderName = "SmallArena/Characters/PlushFur";
        private const float CapsuleBottomY = -1.0f;

        private readonly struct AnimalSpec
        {
            public readonly string SlotName;
            public readonly string FbxFile;
            public readonly float TargetHeight;
            public readonly Color RimTint;

            public AnimalSpec(string slotName, string fbxFile, float targetHeight, Color rimTint)
            {
                SlotName = slotName;
                FbxFile = fbxFile;
                TargetHeight = targetHeight;
                RimTint = rimTint;
            }
        }

        private static readonly AnimalSpec[] AnimalSpecs =
        {
            new AnimalSpec("Corgi", "Animal_Slot0_Corgi.fbx", 1.82f, new Color(1.00f, 0.96f, 0.88f, 1f)),
            new AnimalSpec("Cat",   "Animal_Slot1_Cat.fbx",   1.82f, new Color(1.00f, 0.97f, 0.95f, 1f)),
            new AnimalSpec("Dino",  "Animal_Slot2_Dino.fbx",  1.80f, new Color(0.95f, 1.00f, 0.90f, 1f)),
            new AnimalSpec("Otter", "Animal_Slot3_Otter.fbx", 1.78f, new Color(1.00f, 0.94f, 0.86f, 1f)),
        };

        private static readonly List<string> MeshPaths = new();
        private static readonly List<string> GeneratedMaterialPaths = new();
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
            GeneratedMaterialPaths.Clear();
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(Prefabs);
            AssetDatabase.Refresh();

            // Preserve the 4 URP Lit slot materials (Mint, Peach, Cream, Lavender) for proxy/test contracts & SlapHands tinting.
            mint = UpsertMaterial("Mint", "#F2A85B", .14f);
            peach = UpsertMaterial("Peach", "#FF9EB8", .14f);
            cream = UpsertMaterial("Cream", "#FFF0D2", .14f);
            lavender = UpsertMaterial("Lavender", "#B99CEB", .14f);
            ink = UpsertMaterial("Ink", "#191522", .85f);
            white = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/EyeWhite.mat");
            blush = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Blush.mat");
            bellyCream = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/BellyCream.mat");

            ConfigureAnimalTexturesAndImporters();
            var plushMaterials = BuildAnimalPlushMaterials();

            // Existing props are inputs. Rebuilding a skin must not author loot or physics.
            var stick = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/GoofyStick.prefab");
            var bean = EnsureBean(stick, plushMaterials);
            Attach("Assets/_Project/Prefabs/Characters/Player.prefab", bean, 0);
            Attach("Assets/_Project/Prefabs/Characters/Bot.prefab", bean, 1);
            EnsurePreview(bean, stick, rebuild: true);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            NormalizeSavedTextAssets();
            Debug.Log("Bean plush animal visuals authored (Corgi, Cat, Dino, Otter); gameplay roots and rules preserved.");
        }

        private static void ConfigureAnimalTexturesAndImporters()
        {
            for (var i = 0; i < AnimalSpecs.Length; i++)
            {
                var spec = AnimalSpecs[i];
                var texDir = TexturesFolder + "/" + spec.SlotName;
                if (Directory.Exists(texDir))
                {
                    foreach (var file in Directory.GetFiles(texDir))
                    {
                        var ext = Path.GetExtension(file).ToLowerInvariant();
                        if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") continue;
                        var assetPath = file.Replace('\\', '/');
                        var texImporter = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                        if (texImporter == null) continue;
                        var isNormal = Path.GetFileNameWithoutExtension(assetPath).IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0;
                        var dirty = false;
                        var targetType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                        if (texImporter.textureType != targetType) { texImporter.textureType = targetType; dirty = true; }
                        if (!isNormal && !texImporter.sRGBTexture) { texImporter.sRGBTexture = true; dirty = true; }
                        if (!texImporter.mipmapEnabled) { texImporter.mipmapEnabled = true; dirty = true; }
                        if (texImporter.isReadable) { texImporter.isReadable = false; dirty = true; }
                        if (texImporter.maxTextureSize != 2048) { texImporter.maxTextureSize = 2048; dirty = true; }
                        if (texImporter.textureCompression != TextureImporterCompression.CompressedHQ)
                        {
                            texImporter.textureCompression = TextureImporterCompression.CompressedHQ;
                            dirty = true;
                        }
                        if (dirty) texImporter.SaveAndReimport();
                    }
                }

                var fbxPath = AnimalsFolder + "/" + spec.FbxFile;
                var modelImporter = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (modelImporter == null)
                    throw new InvalidOperationException("Missing animal FBX ModelImporter at " + fbxPath);

                var modelDirty = false;
                if (modelImporter.addCollider) { modelImporter.addCollider = false; modelDirty = true; }
                if (modelImporter.importCameras) { modelImporter.importCameras = false; modelDirty = true; }
                if (modelImporter.importLights) { modelImporter.importLights = false; modelDirty = true; }
                if (modelImporter.importAnimation) { modelImporter.importAnimation = false; modelDirty = true; }
                if (modelImporter.animationType != ModelImporterAnimationType.Generic)
                {
                    modelImporter.animationType = ModelImporterAnimationType.Generic;
                    modelDirty = true;
                }
                if (modelImporter.isReadable) { modelImporter.isReadable = false; modelDirty = true; }
                if (modelImporter.meshCompression != ModelImporterMeshCompression.Medium)
                {
                    modelImporter.meshCompression = ModelImporterMeshCompression.Medium;
                    modelDirty = true;
                }
                if (modelImporter.importNormals != ModelImporterNormals.Import)
                {
                    modelImporter.importNormals = ModelImporterNormals.Import;
                    modelDirty = true;
                }
                if (modelImporter.importTangents != ModelImporterTangents.CalculateMikk)
                {
                    modelImporter.importTangents = ModelImporterTangents.CalculateMikk;
                    modelDirty = true;
                }
                if (modelDirty) modelImporter.SaveAndReimport();
            }
        }

        private static Texture2D FindAnimalTexture(string slotName, string suffix)
        {
            var dir = TexturesFolder + "/" + slotName;
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
            {
                var path = dir + "/" + slotName + "_" + suffix + ext;
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (tex != null) return tex;
            }
            return null;
        }

        private static Material[] BuildAnimalPlushMaterials()
        {
            var plushShader = Shader.Find(PlushShaderName);
            if (plushShader == null)
                throw new InvalidOperationException("PlushFur shader failed to load: " + PlushShaderName);

            var result = new Material[AnimalSpecs.Length];
            for (var i = 0; i < AnimalSpecs.Length; i++)
            {
                var spec = AnimalSpecs[i];
                var matName = $"Animal_Slot{i}_{spec.SlotName}_Plush";
                var path = Folder + "/" + matName + ".mat";
                GeneratedMaterialPaths.Add(path);

                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                var create = mat == null;
                if (create) mat = new Material(plushShader) { name = matName };
                else mat.shader = plushShader;

                var baseMap = FindAnimalTexture(spec.SlotName, "BaseMap");
                var normalMap = FindAnimalTexture(spec.SlotName, "NormalMap");
                if (baseMap == null) Debug.LogWarning($"[BeanVisualBuilder] Missing BaseMap for {spec.SlotName}");
                if (normalMap == null) Debug.LogWarning($"[BeanVisualBuilder] Missing NormalMap for {spec.SlotName}");

                mat.SetTexture("_BaseMap", baseMap);
                mat.SetColor("_BaseColor", Color.white);
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", 0.85f);
                mat.SetFloat("_WrapAmount", 0.48f);
                mat.SetColor("_ShadowTint", new Color(0.76f, 0.72f, 0.82f, 1f));
                mat.SetFloat("_AmbientBoost", 1.08f);
                mat.SetColor("_FuzzyColor", spec.RimTint);
                mat.SetFloat("_FuzzyPower", 2.4f);
                mat.SetFloat("_FuzzyIntensity", 0.44f);
                mat.SetColor("_SubsurfaceTint", new Color(1.0f, 0.90f, 0.80f, 1f));
                mat.SetFloat("_SubsurfaceStrength", 0.14f);
                mat.SetFloat("_MicroFuzzScale", 38.0f);
                mat.SetFloat("_MicroFuzzStrength", 0.055f);

                if (create) AssetDatabase.CreateAsset(mat, path);
                else EditorUtility.SetDirty(mat);
                result[i] = mat;
            }
            return result;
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

        private static GameObject Part(Transform parent, string name, PrimitiveType shape, Vector3 position, Vector3 scale, Material material, bool renderEnabled = true)
        {
            var part = GameObject.CreatePrimitive(shape);
            part.name = name;
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            var r = part.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.enabled = renderEnabled;
            return part;
        }

        private static GameObject Ball(Transform parent, string name, Vector3 position, Vector3 scale, Material material, bool renderEnabled = true)
            => Part(parent, name, PrimitiveType.Sphere, position, scale, material, renderEnabled);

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

        private static GameObject MeshPart(Transform parent, string name, Mesh mesh, Vector3 position, Vector3 scale, Material material, bool renderEnabled = true)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = part.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.enabled = renderEnabled;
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

        // Smooth union of two elliptical profiles. Kept for hidden proxy contract meshes.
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
            if (foot) y = Mathf.Max(-.5f, y * (y < 0 ? 1.19f : 1.92f));
            else r *= 1.04f - .27f * y + .08f * Mathf.Cos(2 * Mathf.PI * (t - .28f));
            return new Vector3(r * Mathf.Sin(a), y, r * Mathf.Cos(a));
        });

        private static void Patch(Transform parent, string name, float x, float y, float width, float height, Material mat, bool renderEnabled = true)
        {
            var mesh = Rings(name, 12, 36, (t, a) =>
            {
                var px = x + width * t * Mathf.Sin(a);
                var py = y + height * t * Mathf.Cos(a);
                return new Vector3(px, py, Front(px, py) + .006f);
            }, false);
            MeshPart(parent, name, mesh, Vector3.zero, Vector3.one, mat, renderEnabled);
        }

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
                // Proxy face nodes keep transform/activeSelf contracts without poking through the 3D animal mesh.
                Ball(face, "Eye" + i, eye, new Vector3(.129f, .15f, .078f), ink, renderEnabled: false).transform.localRotation = tilt;
                Ball(face, "Pupil" + i, eye + tilt * new Vector3(.017f, .025f, .035f), Vector3.one * .034f, white, renderEnabled: false);
                Patch(face, "Cheek" + i, sign * .339f, .167f, .079f, .041f, blush, renderEnabled: false);
            }

            var muzzle = new Vector3(0, .184f, .468f);
            Ball(face, "Muzzle", muzzle, new Vector3(.365f, .235f, .186f), bellyCream, renderEnabled: false);
            Ball(face, "Nose", new Vector3(0, .223f, .553f), new Vector3(.098f, .074f, .066f), ink, renderEnabled: false);
            var mouth = Sweep("StitchedMouth", t =>
            {
                var x = .17f * (t - .5f);
                var y = .189f - .035f * Mathf.Sin(Mathf.Abs(x) * Mathf.PI / .085f);
                var depth = Mathf.Sqrt(1 - Mathf.Pow(x / .1825f, 2) - Mathf.Pow((y - muzzle.y) / .1175f, 2));
                return new Vector3(x, y, muzzle.z + .093f * depth);
            }, .009f);
            MeshPart(face, "Mouth", mouth, Vector3.zero, Vector3.one, ink, renderEnabled: false);
            // DeathEyes & Tongue stay visible so they appear in front of the plush animal's face on KO.
            ExpressiveCombatBuilder.BuildPlushExpression(face, ink, blush);
        }

        private static Transform FindBone(Transform[] all, params string[] suffixes)
        {
            foreach (var suffix in suffixes)
            {
                for (var i = 0; i < all.Length; i++)
                {
                    var name = all[i].name;
                    if (name.Equals(suffix, StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(":" + suffix, StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith("_" + suffix, StringComparison.OrdinalIgnoreCase))
                        return all[i];
                }
            }
            return null;
        }

        private static bool TryComputeWorldBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            var hasBounds = false;
            var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in smrs)
            {
                if (smr.sharedMesh == null) continue;
                var baked = new Mesh();
                // BakeMesh(baked, false) bakes vertices already scaled in world meters in smr's unscaled local frame.
                smr.BakeMesh(baked, false);
                var verts = baked.vertices;
                var pos = smr.transform.position;
                var rot = smr.transform.rotation;
                for (var v = 0; v < verts.Length; v++)
                {
                    var wp = pos + rot * verts[v];
                    if (!hasBounds) { bounds = new Bounds(wp, Vector3.zero); hasBounds = true; }
                    else bounds.Encapsulate(wp);
                }
                Object.DestroyImmediate(baked);
            }
            if (!hasBounds)
            {
                foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!hasBounds) { bounds = mr.bounds; hasBounds = true; }
                    else bounds.Encapsulate(mr.bounds);
                }
            }
            return hasBounds;
        }

        private static void BuildAnimalVariants(
            Transform parent,
            Material[] plushMaterials,
            out GameObject[] variants,
            out BeanVisual.AnimalRigBinding[] rigs)
        {
            variants = new GameObject[AnimalSpecs.Length];
            rigs = new BeanVisual.AnimalRigBinding[AnimalSpecs.Length];

            for (var i = 0; i < AnimalSpecs.Length; i++)
            {
                var spec = AnimalSpecs[i];
                var fbxPath = AnimalsFolder + "/" + spec.FbxFile;
                var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (fbxAsset == null)
                    throw new InvalidOperationException("Failed to load animal FBX asset at " + fbxPath);

                var variant = new GameObject(spec.SlotName);
                variant.transform.SetParent(parent, false);
                variant.transform.localPosition = Vector3.zero;
                variant.transform.localRotation = Quaternion.identity;
                variant.transform.localScale = Vector3.one;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset, variant.transform);
                instance.name = "Model";
                if (PrefabUtility.IsPartOfAnyPrefab(instance))
                    PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

                // Strip any non-visual components from the imported FBX hierarchy.
                foreach (var col in instance.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                foreach (var rb in instance.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
                foreach (var ni in instance.GetComponentsInChildren<NetworkIdentity>(true)) Object.DestroyImmediate(ni);
                foreach (var cam in instance.GetComponentsInChildren<Camera>(true)) Object.DestroyImmediate(cam);
                foreach (var light in instance.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(light);
                foreach (var anim in instance.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(anim);
                foreach (var t in variant.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;

                var allTransforms = instance.GetComponentsInChildren<Transform>(true);
                var leftArm = FindBone(allTransforms, "LeftArm", "LeftUpperArm");
                var rightArm = FindBone(allTransforms, "RightArm", "RightUpperArm");
                var leftFoot = FindBone(allTransforms, "LeftFoot");
                var leftToe = FindBone(allTransforms, "LeftToeBase");

                // Ensure face points +Z in BeanVisual local space (in Unity LH coords: LeftArm.x < RightArm.x when facing +Z).
                var facingBackwards = false;
                if (leftArm != null && rightArm != null)
                {
                    var lx = parent.InverseTransformPoint(leftArm.position).x;
                    var rx = parent.InverseTransformPoint(rightArm.position).x;
                    facingBackwards = lx > rx;
                }
                else if (leftFoot != null && leftToe != null)
                {
                    var fz = parent.InverseTransformPoint(leftFoot.position).z;
                    var tz = parent.InverseTransformPoint(leftToe.position).z;
                    facingBackwards = tz < fz;
                }

                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = facingBackwards ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
                instance.transform.localScale = Vector3.one;

                // Normalize height to TargetHeight and align foot sole flush with CapsuleBottomY (-1.0m).
                if (!TryComputeWorldBounds(instance, out var rawBounds) || rawBounds.size.y < 0.01f)
                    throw new InvalidOperationException("Could not compute valid mesh bounds for " + fbxPath);

                var scale = spec.TargetHeight / rawBounds.size.y;
                instance.transform.localScale = Vector3.one * scale;

                TryComputeWorldBounds(instance, out var scaledBounds);
                var minLocal = parent.InverseTransformPoint(scaledBounds.min);
                var maxLocal = parent.InverseTransformPoint(scaledBounds.max);
                var centerX = (minLocal.x + maxLocal.x) * 0.5f;
                var centerZ = (minLocal.z + maxLocal.z) * 0.5f;
                var hips = FindBone(allTransforms, "Hips");
                if (hips != null)
                {
                    var hipsLocal = parent.InverseTransformPoint(hips.position);
                    centerX = hipsLocal.x;
                    centerZ = hipsLocal.z;
                }
                instance.transform.localPosition = new Vector3(-centerX, CapsuleBottomY - minLocal.y, -centerZ);

                TryComputeWorldBounds(instance, out var finalBounds);
                var fMin = parent.InverseTransformPoint(finalBounds.min);
                var fMax = parent.InverseTransformPoint(finalBounds.max);

                Renderer primaryRenderer = null;
                foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                    for (var m = 0; m < mats.Length; m++) mats[m] = plushMaterials[i];
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = ShadowCastingMode.On;
                    r.receiveShadows = true;
                    if (r is SkinnedMeshRenderer smr)
                    {
                        smr.updateWhenOffscreen = false;
                        var b = smr.localBounds;
                        b.Expand(Mathf.Max(b.size.x, b.size.y, b.size.z) * 0.5f);
                        smr.localBounds = b;
                    }
                    if (primaryRenderer == null) primaryRenderer = r;
                }

                var binding = new BeanVisual.AnimalRigBinding
                {
                    Root = variant,
                    MeshRenderer = primaryRenderer,
                    Hips = hips,
                    Spine = FindBone(allTransforms, "Spine"),
                    Chest = FindBone(allTransforms, "Spine2", "Spine1", "Chest"),
                    Neck = FindBone(allTransforms, "Neck"),
                    Head = FindBone(allTransforms, "Head"),
                    LeftShoulder = FindBone(allTransforms, "LeftShoulder"),
                    LeftArm = leftArm,
                    LeftForeArm = FindBone(allTransforms, "LeftForeArm", "LeftLowerArm"),
                    LeftHand = FindBone(allTransforms, "LeftHand"),
                    RightShoulder = FindBone(allTransforms, "RightShoulder"),
                    RightArm = rightArm,
                    RightForeArm = FindBone(allTransforms, "RightForeArm", "RightLowerArm"),
                    RightHand = FindBone(allTransforms, "RightHand"),
                    LeftUpLeg = FindBone(allTransforms, "LeftUpLeg", "LeftThigh"),
                    LeftLeg = FindBone(allTransforms, "LeftLeg", "LeftShin"),
                    LeftFoot = leftFoot,
                    RightUpLeg = FindBone(allTransforms, "RightUpLeg", "RightThigh"),
                    RightLeg = FindBone(allTransforms, "RightLeg", "RightShin"),
                    RightFoot = FindBone(allTransforms, "RightFoot"),
                    Tail = FindBone(allTransforms, "Tail", "Tail1")
                };

                var headLocal = binding.Head != null ? parent.InverseTransformPoint(binding.Head.position) : Vector3.zero;
                var lhLocal = binding.LeftHand != null ? parent.InverseTransformPoint(binding.LeftHand.position) : Vector3.zero;
                var laLocal = binding.LeftArm != null ? parent.InverseTransformPoint(binding.LeftArm.position) : Vector3.zero;
                var raLocal = binding.RightArm != null ? parent.InverseTransformPoint(binding.RightArm.position) : Vector3.zero;
                var lfLocal = binding.LeftFoot != null ? parent.InverseTransformPoint(binding.LeftFoot.position) : Vector3.zero;
                var ltLocal = leftToe != null ? parent.InverseTransformPoint(leftToe.position) : Vector3.zero;
                Debug.Log($"[BeanVisualBuilder] Slot {i} ({spec.SlotName}): flipped={facingBackwards}, scale={scale:F3}, boundsMin={fMin:F3}, boundsMax={fMax:F3}, size={(fMax - fMin):F3}, head={headLocal:F3}, leftHand={lhLocal:F3}, leftArm={laLocal:F3}, rightArm={raLocal:F3}, leftFoot={lfLocal:F3}, leftToe={ltLocal:F3}");

                variant.SetActive(i == 0);
                variants[i] = variant;
                rigs[i] = binding;
            }
        }

        private static GameObject EnsureBean(GameObject stick, Material[] plushMaterials)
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

                // Hidden proxy nodes preserve exact transform/material contracts for existing gameplay & visual tests.
                var body = MeshPart(root.transform, "Body", bodyMesh, Vector3.zero, Vector3.one, mint, renderEnabled: false);
                Patch(root.transform, "BellyPatch", 0, -.385f, .296f, .305f, bellyCream, renderEnabled: false);
                Face(root.transform);

                BuildAnimalVariants(root.transform, plushMaterials, out var species, out var animalRigs);

                var limbs = new Transform[4];
                var skinProxyRenderers = new List<Renderer> { body.GetComponent<Renderer>() };
                for (var i = 0; i < 2; i++)
                {
                    var sign = i == 0 ? -1 : 1;
                    // Exact Arm0/Arm1 & Foot0/Foot1 rest positions & scales preserved for BeanVisual gait & tests.
                    var arm = MeshPart(root.transform, "Arm" + i, armMesh,
                        new Vector3(sign * 0.52f, -0.16f, 0f), new Vector3(0.31f, 0.51f, 0.33f), mint, renderEnabled: false);
                    arm.transform.localRotation = Quaternion.Euler(0f, 0f, sign * 35f);
                    limbs[i] = arm.transform;
                    skinProxyRenderers.Add(arm.GetComponent<Renderer>());

                    var foot = MeshPart(root.transform, "Foot" + i, footMesh,
                        new Vector3(sign * 0.22f, -0.87f, 0.06f), new Vector3(0.365f, 0.26f, 0.435f), mint, renderEnabled: false);
                    limbs[i + 2] = foot.transform;
                    skinProxyRenderers.Add(foot.GetComponent<Renderer>());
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
                Assign(data, "skin", skinProxyRenderers.ToArray());
                Assign(data, "slotMaterials", new[] { mint, peach, cream, lavender });
                Assign(data, "limbs", limbs);
                Assign(data, "speciesVariants", species);
                AssignAnimalRigs(data, animalRigs);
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

        private static void AssignAnimalRigs(SerializedObject data, BeanVisual.AnimalRigBinding[] rigs)
        {
            var array = data.FindProperty("animalRigs");
            array.arraySize = rigs.Length;
            for (var i = 0; i < rigs.Length; i++)
            {
                var elem = array.GetArrayElementAtIndex(i);
                var r = rigs[i];
                elem.FindPropertyRelative("Root").objectReferenceValue = r.Root;
                elem.FindPropertyRelative("MeshRenderer").objectReferenceValue = r.MeshRenderer;
                elem.FindPropertyRelative("Hips").objectReferenceValue = r.Hips;
                elem.FindPropertyRelative("Spine").objectReferenceValue = r.Spine;
                elem.FindPropertyRelative("Chest").objectReferenceValue = r.Chest;
                elem.FindPropertyRelative("Neck").objectReferenceValue = r.Neck;
                elem.FindPropertyRelative("Head").objectReferenceValue = r.Head;
                elem.FindPropertyRelative("LeftShoulder").objectReferenceValue = r.LeftShoulder;
                elem.FindPropertyRelative("LeftArm").objectReferenceValue = r.LeftArm;
                elem.FindPropertyRelative("LeftForeArm").objectReferenceValue = r.LeftForeArm;
                elem.FindPropertyRelative("LeftHand").objectReferenceValue = r.LeftHand;
                elem.FindPropertyRelative("RightShoulder").objectReferenceValue = r.RightShoulder;
                elem.FindPropertyRelative("RightArm").objectReferenceValue = r.RightArm;
                elem.FindPropertyRelative("RightForeArm").objectReferenceValue = r.RightForeArm;
                elem.FindPropertyRelative("RightHand").objectReferenceValue = r.RightHand;
                elem.FindPropertyRelative("LeftUpLeg").objectReferenceValue = r.LeftUpLeg;
                elem.FindPropertyRelative("LeftLeg").objectReferenceValue = r.LeftLeg;
                elem.FindPropertyRelative("LeftFoot").objectReferenceValue = r.LeftFoot;
                elem.FindPropertyRelative("RightUpLeg").objectReferenceValue = r.RightUpLeg;
                elem.FindPropertyRelative("RightLeg").objectReferenceValue = r.RightLeg;
                elem.FindPropertyRelative("RightFoot").objectReferenceValue = r.RightFoot;
                elem.FindPropertyRelative("Tail").objectReferenceValue = r.Tail;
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
            var names = new[] { "0 CORGI", "1 CAT", "2 DINO", "3 OTTER" };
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
            .Concat(GeneratedMaterialPaths)
            .Concat(GeneratedMaterialPaths.Select(p => p + ".meta"))
            .Concat(MeshPaths)
            .Concat(MeshPaths.Select(path => path + ".meta"));

            var utf8NoBom = new UTF8Encoding(false);
            foreach (var p in paths)
            {
                if (string.IsNullOrEmpty(p) || !File.Exists(p)) continue;
                var lines = File.ReadAllLines(p);
                File.WriteAllText(p, string.Join("\n", lines.Select(line => line.TrimEnd())) + "\n", utf8NoBom);
            }
        }
    }
}
#endif
