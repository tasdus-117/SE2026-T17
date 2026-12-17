#if UNITY_EDITOR
using System.IO;
using System.Linq;
using System.Text;
using SmallArena.Client.Presentation;
using SmallArena.Domain;
using SmallArena.Server.Combat;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SmallArena.Tools
{
    public static class ExpressiveCombatBuilder
    {
        [MenuItem("Small Arena/Build Expressive Combat Assets")]
        public static void Build()
        {
            SaveProp("GoofyStick", CombatPickupKind.DamageBuff);
            SaveProp("Broom", CombatPickupKind.Broom);
            SaveProp("FishWaterToy", CombatPickupKind.RangedWeapon);
            const string botPath = "Assets/_Project/Prefabs/Characters/Bot.prefab";
            var bot = PrefabUtility.LoadPrefabContents(botPath);
            try { ConfigureBot(bot); PrefabUtility.SaveAsPrefabAsset(bot, botPath); }
            finally { PrefabUtility.UnloadPrefabContents(bot); }
            AssetDatabase.SaveAssets();
            foreach (var path in new[] { botPath,
                "Assets/_Project/Prefabs/Visuals/GoofyStick.prefab", "Assets/_Project/Prefabs/Visuals/Broom.prefab",
                "Assets/_Project/Prefabs/Visuals/FishWaterToy.prefab" }.Concat(Directory.GetFiles("Assets/_Project/Art/Bean", "Prop_*.mat")))
                File.WriteAllLines(path, File.ReadAllLines(path).Select(line => line.TrimEnd()), new UTF8Encoding(false));
            Debug.Log("Expressive combat assets saved; existing prefab GUIDs and UI retained.");
        }
        internal static void BuildPlushExpression(Transform face, Material ink, Material blush)
        {
            var crosses = new GameObject("DeathEyes");
            crosses.transform.SetParent(face, false);
            for (var i = 0; i < 2; i++)
            {
                var eye = face.Find("Eye" + i);
                for (var sign = -1; sign <= 1; sign += 2)
                {
                    var stroke = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Object.DestroyImmediate(stroke.GetComponent<Collider>());
                    stroke.name = "Cross" + i + (sign < 0 ? "A" : "B");
                    stroke.transform.SetParent(crosses.transform, false);
                    stroke.transform.localPosition = eye.localPosition + eye.localRotation * Vector3.forward * .11f + Vector3.up * .05f;
                    stroke.transform.localRotation = eye.localRotation * Quaternion.Euler(0, 0, 45 * sign);
                    stroke.transform.localScale = new Vector3(.048f, .23f, .042f);
                    stroke.GetComponent<Renderer>().sharedMaterial = ink;
                }
            }
            crosses.SetActive(false);
            var tongue = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(tongue.GetComponent<Collider>());
            tongue.name = "Tongue";
            tongue.transform.SetParent(face, false);
            tongue.transform.localPosition = new Vector3(.044f, .14f, .64f);
            tongue.transform.localRotation = Quaternion.Euler(8, 0, 14);
            tongue.transform.localScale = new Vector3(.079f, .125f, .042f);
            tongue.GetComponent<Renderer>().sharedMaterial = blush;
            tongue.SetActive(false);
        }

        private static void ConfigureBot(GameObject bot)
        {
            var capsule = bot.GetComponent<CapsuleCollider>();
            var controller = bot.GetComponent<CharacterController>();
            if (controller == null) controller = bot.AddComponent<CharacterController>();
            if (capsule != null)
            {
                controller.height = capsule.height; controller.radius = capsule.radius; controller.center = capsule.center;
                Object.DestroyImmediate(capsule);
            }
            controller.skinWidth = .02f; controller.enabled = true;
            if (bot.GetComponent<OfflineHitMovement>() == null) bot.AddComponent<OfflineHitMovement>();
        }
        private static void SaveProp(string name, CombatPickupKind kind)
        {
            var temporary = CombatModels.Material();
            var root = CombatModels.Build(null, temporary, kind); root.name = name;
            var block = new MaterialPropertyBlock();
            try
            {
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                {
                    renderer.GetPropertyBlock(block); var color = block.GetColor("_BaseColor");
                    var path = "Assets/_Project/Art/Bean/Prop_" + ColorUtility.ToHtmlStringRGB(color) + ".mat";
                    var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (material == null)
                    {
                        material = new Material(temporary) { name = Path.GetFileNameWithoutExtension(path) };
                        material.SetColor("_BaseColor", color); material.SetColor("_Color", color);
                        AssetDatabase.CreateAsset(material, path);
                    }
                    renderer.sharedMaterial = material; renderer.SetPropertyBlock(null);
                }
                PrefabUtility.SaveAsPrefabAsset(root, "Assets/_Project/Prefabs/Visuals/" + name + ".prefab");
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(temporary); }
        }
    }
}
#endif
