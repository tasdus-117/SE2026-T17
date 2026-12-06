#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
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
            Directory.CreateDirectory(Folder); Directory.CreateDirectory(Prefabs); AssetDatabase.Refresh();
            mint = Material("Mint", "#ACE0B0"); peach = Material("Peach", "#FFAFA2");
            cream = Material("Cream", "#FFE4A0"); lavender = Material("Lavender", "#C7B2ED");
            white = Material("EyeWhite", "#FFF6E8"); ink = Material("Ink", "#352A32");
            blush = Material("Blush", "#FF8B93"); mouth = Material("Smile", "#853F49");
            gold = Material("FishGold", "#FFD34E"); orange = Material("FishOrange", "#FF923F");
            var stick = EnsureStick(); EnsureFish(); var bean = EnsureBean(stick);
            Attach("Assets/_Project/Prefabs/Characters/Player.prefab", bean, 0);
            Attach("Assets/_Project/Prefabs/Characters/Bot.prefab", bean, 1);
            AttachPickup("Assets/_Project/Prefabs/Combat/WeaponPickup.prefab", stick);
            AttachPickup("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab", stick);
            EnsurePreview(bean, stick);
            ExpressiveCombatBuilder.Build();
            AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log("Bean visuals authored; gameplay roots and rules preserved.");
        }
        private static Material Material(string name, string html)
        {
            var path = Folder + "/" + name + ".mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path); if (existing != null) return existing;
            ColorUtility.TryParseHtmlString(html, out var color);
            var value = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            value.SetColor("_BaseColor", color); value.SetFloat("_Smoothness", .18f);
            value.SetFloat("_Metallic", 0); AssetDatabase.CreateAsset(value, path); return value;
        }
        private static GameObject Part(Transform parent, string name, PrimitiveType shape, Vector3 position, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(shape); part.name = name;
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false); part.transform.localPosition = position; part.transform.localScale = scale;
            part.GetComponent<Renderer>().sharedMaterial = material; return part;
        }
        private static GameObject Ball(Transform parent, string name, Vector3 position, Vector3 scale, Material material)
            => Part(parent, name, PrimitiveType.Sphere, position, scale, material);
        private static void MeshPart(Transform parent, string name, Vector3[] vertices, int[] triangles, Material material)
        {
            var path = Folder + "/" + name + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (mesh == null)
            {
                mesh = new Mesh { name = name, vertices = vertices, triangles = triangles };
                mesh.RecalculateNormals(); mesh.RecalculateBounds(); AssetDatabase.CreateAsset(mesh, path);
            }
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)); part.transform.SetParent(parent, false);
            part.GetComponent<MeshFilter>().sharedMesh = mesh; part.GetComponent<Renderer>().sharedMaterial = material;
        }
        private static void Curl(Transform parent)
        {
            const int segments = 14, sides = 8;
            var points = new Vector3[(segments + 1) * sides]; var triangles = new int[segments * sides * 6];
            for (var i = 0; i <= segments; i++)
            {
                var t = i / (float)segments;
                var p = new Vector3(.32f * t * t, .65f + .65f * t - .35f * t * t, 0);
                var tangent = new Vector3(.64f * t, .65f - .7f * t, 0).normalized;
                var normal = new Vector3(-tangent.y, tangent.x, 0);
                for (var j = 0; j < sides; j++)
                {
                    var a = j * Mathf.PI * 2 / sides;
                    points[i * sides + j] = p + (normal * Mathf.Cos(a) + Vector3.forward * Mathf.Sin(a)) * (.075f - .035f * t);
                    if (i == segments) continue;
                    var k = (i * sides + j) * 6; var next = i * sides + (j + 1) % sides;
                    triangles[k] = i * sides + j; triangles[k + 1] = next; triangles[k + 2] = next + sides;
                    triangles[k + 3] = i * sides + j; triangles[k + 4] = next + sides; triangles[k + 5] = (i + 1) * sides + j;
                }
            }
            MeshPart(parent, "Curl", points, triangles, mint);
            Ball(parent, "CurlTip", new Vector3(.32f, .95f, 0), Vector3.one * .08f, mint);
        }
        private static void Face(Transform parent, float scale = 1)
        {
            var face = new GameObject("Face").transform; face.SetParent(parent, false); face.localScale = Vector3.one * scale;
            for (var i = 0; i < 2; i++)
            {
                var x = i == 0 ? -.22f : .22f;
                Ball(face, "Eye" + i, new Vector3(x, .3f, .395f), new Vector3(.38f, .42f, .27f), white);
                Ball(face, "Pupil" + i, new Vector3(x + (i == 0 ? .045f : -.018f), i == 0 ? .315f : .405f, .523f), new Vector3(.12f, .14f, .075f), ink);
                Ball(face, "Cheek" + i, new Vector3(i == 0 ? -.37f : .37f, .015f, .375f), new Vector3(.21f, .12f, .06f), blush);
            }
            var vertices = new Vector3[18]; vertices[0] = new Vector3(0, -.07f, .405f);
            for (var i = 0; i <= 16; i++)
            {
                var angle = Mathf.PI + i * Mathf.PI / 16;
                vertices[i + 1] = new Vector3(Mathf.Cos(angle) * .24f, -.045f + Mathf.Sin(angle) * .24f, .417f);
            }
            var triangles = new int[16 * 3];
            for (var i = 0; i < 16; i++) { triangles[i * 3] = 0; triangles[i * 3 + 1] = i + 1; triangles[i * 3 + 2] = i + 2; }
            MeshPart(face, "SmileMesh", vertices, triangles, mouth);
            Ball(face, "OneTooth", new Vector3(.035f, -.09f, .435f), new Vector3(.12f, .15f, .05f), white);
        }
        private static GameObject EnsureBean(GameObject stick)
        {
            var path = Prefabs + "/Bean.prefab"; var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path); if (existing != null) return existing;
            var root = new GameObject("Bean");
            Ball(root.transform, "Body", new Vector3(0, -.05f, 0), new Vector3(1.05f, 1.5f, .83f), mint);
            Curl(root.transform); Face(root.transform);
            var limbs = new Transform[4];
            for (var i = 0; i < 2; i++)
            {
                var sign = i == 0 ? -1 : 1;
                limbs[i] = Ball(root.transform, "Arm" + i, new Vector3(sign * .52f, -.16f, 0), new Vector3(.27f, .49f, .3f), mint).transform;
                limbs[i].localRotation = Quaternion.Euler(0, 0, sign * 35);
                limbs[i + 2] = Ball(root.transform, "Foot" + i, new Vector3(sign * .22f, -.87f, .06f), new Vector3(.32f, .25f, .4f), mint).transform;
            }
            var socket = new GameObject("WeaponSocket").transform; socket.SetParent(root.transform, false);
            socket.localPosition = new Vector3(-.62f, -.18f, .2f);
            var weapon = (GameObject)PrefabUtility.InstantiatePrefab(stick, socket); weapon.name = "BuffStick";
            weapon.transform.localScale = Vector3.one * .65f; weapon.SetActive(false);
            var data = new SerializedObject(root.AddComponent<BeanVisual>());
            var renderers = root.GetComponentsInChildren<Renderer>().Where(r => r.sharedMaterial == mint).ToArray();
            Assign(data, "skin", renderers); Assign(data, "slotMaterials", new[] { mint, peach, cream, lavender }); Assign(data, "limbs", limbs);
            data.FindProperty("stick").objectReferenceValue = weapon; data.ApplyModifiedPropertiesWithoutUndo();
            var result = PrefabUtility.SaveAsPrefabAsset(root, path); Object.DestroyImmediate(root); return result;
        }
        private static void Assign(SerializedObject data, string field, Object[] values)
        {
            var array = data.FindProperty(field); array.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private static GameObject EnsureStick()
        {
            var path = Prefabs + "/GoofyStick.prefab"; var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path); if (existing != null) return existing;
            var root = new GameObject("GoofyStick");
            Part(root.transform, "Grip", PrimitiveType.Capsule, new Vector3(0, .22f, 0), new Vector3(.13f, .28f, .13f), orange);
            Ball(root.transform, "GoofyHead", new Vector3(0, .65f, 0), Vector3.one * .55f, cream);
            var face = new GameObject("HeadFace").transform; face.SetParent(root.transform, false); face.localPosition = new Vector3(0, .61f, .02f);
            Face(face, .49f);
            var result = PrefabUtility.SaveAsPrefabAsset(root, path); Object.DestroyImmediate(root); return result;
        }
        private static GameObject EnsureFish()
        {
            var path = Prefabs + "/FishWaterToy.prefab"; var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path); if (existing != null) return existing;
            var root = new GameObject("FishWaterToy");
            Ball(root.transform, "FishBody", new Vector3(0, .3f, .15f), new Vector3(.46f, .48f, .8f), gold);
            Part(root.transform, "Grip", PrimitiveType.Capsule, new Vector3(0, -.04f, .04f), new Vector3(.17f, .22f, .17f), orange);
            Ball(root.transform, "Tail", new Vector3(0, .31f, -.34f), new Vector3(.56f, .4f, .12f), orange);
            Ball(root.transform, "DorsalFin", new Vector3(0, .56f, .12f), new Vector3(.1f, .23f, .44f), orange);
            for (var sign = -1; sign <= 1; sign += 2)
            {
                Ball(root.transform, "FishEye" + sign, new Vector3(sign * .21f, .39f, .31f), new Vector3(.09f, .17f, .17f), white);
                Ball(root.transform, "FishPupil" + sign, new Vector3(sign * .253f, .41f, .34f), Vector3.one * .07f, ink);
                Ball(root.transform, "SideFin" + sign, new Vector3(sign * .24f, .23f, .06f), new Vector3(.14f, .25f, .3f), orange);
            }
            var points = new Vector3[24 * 8]; var triangles = new int[24 * 8 * 6];
            for (var i = 0; i < 24; i++) for (var j = 0; j < 8; j++)
            {
                var a = i * Mathf.PI * 2 / 24; var b = j * Mathf.PI * 2 / 8;
                var radius = .18f + .045f * Mathf.Cos(b);
                points[i * 8 + j] = new Vector3(radius * Mathf.Cos(a), .3f + radius * Mathf.Sin(a), .58f + .045f * Mathf.Sin(b));
                var k = (i * 8 + j) * 6; var next = (i + 1) % 24 * 8 + j; var up = i * 8 + (j + 1) % 8;
                triangles[k] = i * 8 + j; triangles[k + 1] = next; triangles[k + 2] = (i + 1) % 24 * 8 + (j + 1) % 8;
                triangles[k + 3] = i * 8 + j; triangles[k + 4] = triangles[k + 2]; triangles[k + 5] = up;
            }
            MeshPart(root.transform, "FishNozzle", points, triangles, orange);
            Ball(root.transform, "NozzleOpening", new Vector3(0, .3f, .55f), new Vector3(.29f, .29f, .02f), mouth);
            var result = PrefabUtility.SaveAsPrefabAsset(root, path); Object.DestroyImmediate(root); return result;
        }
        private static void Attach(string path, GameObject bean, int slot)
        {
            var actor = PrefabUtility.LoadPrefabContents(path);
            if (actor.transform.Find("VisualRoot") == null)
            {
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(bean, actor.transform); visual.name = "VisualRoot";
                visual.transform.localRotation = Quaternion.Euler(0, 180, 0);
                var data = new SerializedObject(visual.GetComponent<BeanVisual>()); data.FindProperty("offlineSlot").intValue = slot; data.ApplyModifiedPropertiesWithoutUndo();
            }
            actor.GetComponent<Renderer>().enabled = false;
            SaveActor(actor, path);
        }
        private static void AttachPickup(string path, GameObject stick)
        {
            var actor = PrefabUtility.LoadPrefabContents(path);
            if (actor.transform.Find("VisualRoot") == null)
            {
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(stick, actor.transform); visual.name = "VisualRoot";
                visual.transform.localPosition = new Vector3(0, -.4f, 0); visual.transform.localScale = Vector3.one * .85f;
            }
            SaveActor(actor, path);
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
        }
        private static void EnsurePreview(GameObject bean, GameObject stick, bool rebuild = false)
        {
            const string path = "Assets/_Project/Scenes/BeanPreview.unity";
            if (!rebuild && AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null) return;
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
                UnityEditor.SceneManagement.NewSceneMode.Single);
            var camera = new GameObject("Preview Camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.position = new Vector3(0, 7, 12); camera.transform.LookAt(new Vector3(0, .6f, 0));
            camera.orthographic = true; camera.orthographicSize = 4.8f;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.98f, .91f, .82f);
            var light = new GameObject("Soft key", typeof(Light)).GetComponent<Light>(); light.type = LightType.Directional;
            light.intensity = 2; light.transform.rotation = Quaternion.Euler(45, -30, 0); light.shadows = LightShadows.Soft;
            RenderSettings.ambientLight = new Color(.65f, .65f, .7f);
            var floor = Part(null, "Preview stage", PrimitiveType.Cube, new Vector3(0, -.15f, 0), new Vector3(16, .2f, 12), AssetDatabase.LoadAssetAtPath<Material>(Folder + "/EyeWhite.mat"));
            floor.layer = 0;
            var names = new[] { "0 MINT", "1 PEACH", "2 CREAM", "3 LAVENDER" };
            for (var i = 0; i < 4; i++)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(bean); model.name = names[i];
                model.transform.position = new Vector3(3.15f - i * 2.1f, 1, 0);
                SetPreviewSlot(model, i); Label(names[i], model.transform.position + new Vector3(0, -.95f, .55f), .055f);
            }
            for (var i = 0; i < 3; i++)
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(bean); model.name = new[] { "FRONT", "SIDE", "BACK" }[i];
                model.transform.position = new Vector3(2.5f - i * 2.5f, .7f, -3.5f);
                model.transform.localScale = Vector3.one * .7f; model.transform.rotation = Quaternion.Euler(0, i * 90, 0);
                Label(model.name, model.transform.position + new Vector3(0, -.65f, .5f), .075f);
            }
            var fish = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + "/FishWaterToy.prefab"));
            fish.transform.position = new Vector3(1.8f, .4f, 3); fish.transform.localScale = Vector3.one * 1.5f;
            fish.transform.rotation = Quaternion.Euler(0, 55, 0); Label("FISH (PREVIEW)", new Vector3(1.8f, 0, 4.2f), .055f);
            var wand = (GameObject)PrefabUtility.InstantiatePrefab(stick); wand.transform.position = new Vector3(-1.8f, .1f, 3);
            Label("STICK (BUFF)", new Vector3(-1.8f, 0, 4.2f), .055f);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, path);
        }
        private static void SetPreviewSlot(GameObject model, int slot)
        {
            var data = new SerializedObject(model.GetComponent<BeanVisual>()); data.FindProperty("offlineSlot").intValue = slot;
            var skin = data.FindProperty("skin"); var material = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/" + new[] { "Mint", "Peach", "Cream", "Lavender" }[slot] + ".mat");
            for (var i = 0; i < skin.arraySize; i++) ((Renderer)skin.GetArrayElementAtIndex(i).objectReferenceValue).sharedMaterial = material;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void Label(string text, Vector3 position, float size)
        {
            var label = new GameObject(text, typeof(TextMesh)); label.transform.position = position;
            label.transform.rotation = Quaternion.Euler(28, 180, 0);
            var mesh = label.GetComponent<TextMesh>(); mesh.text = text; mesh.characterSize = size; mesh.fontSize = 48;
            mesh.anchor = TextAnchor.MiddleCenter; mesh.color = new Color(.2f, .18f, .23f);
        }
    }
}
#endif
