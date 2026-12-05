// Final regeneration step after the existing scene/prefab builders. Copy into
// Assets/_Project/Scripts/Editor/Build and execute SmallArena.Tools.SingleWeaponOrbitBuilder.Build.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mirror;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Pickups;
using SmallArena.Player;
using SmallArena.Server.Combat;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SmallArena.Tools
{
    public static class SingleWeaponOrbitBuilder
    {
        private const string ScenePath = "Assets/_Project/Scenes/Arena_MVP.unity";
        private const string Controls = "Mouse Look   WASD Move   SPACE Jump\nLMB/J Attack   E Pick up   G Throw   ESC Menu";

        public static void Build()
        {
            EditPrefab("Assets/_Project/Prefabs/Combat/WeaponPickup.prefab", root => Ensure<NetworkLootPresentation>(root));
            EditPrefab("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab", root => Ensure<NetworkLootPresentation>(root));
            EditPrefab("Assets/_Project/Prefabs/Characters/Player.prefab", root => ConfigureFire(root, true));
            EditPrefab("Assets/_Project/Prefabs/UI/NetworkHUD.prefab", UpdateControls);

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var combat = Components<CombatController>(scene).Single(item => item.GetComponent<PlayerInputHandler>() != null
                && item.GetComponent<NetworkIdentity>() == null);
            Ensure<Health>(combat.gameObject);
            ConfigureFire(combat.gameObject, false);
            var pickup = Components<WeaponPickup>(scene).Single();
            Ensure<NetworkLootPresentation>(pickup.gameObject);
            var arena = Components<ArenaObstacles>(scene).FirstOrDefault();
            Collider floor = arena != null ? arena.FloorCollider : null;
            if (floor == null) floor = Components<Collider>(scene).FirstOrDefault(item => item.name == "Floor" && item.gameObject.layer == 6);
            if (floor == null) throw new InvalidOperationException("Arena floor collider is missing.");
            var respawn = Ensure<OfflineLootRespawnController>(combat.gameObject);
            Bind(respawn, "arenaFloor", floor); Bind(respawn, "initialPickup", pickup);
            respawn.Configure(floor, pickup);
            var hud = Components<NetworkHealthHUD>(scene).Single();
            Bind(hud, "offlineSource", combat);
            var feedback = Ensure<CombatFeedbackPresenter>(hud.gameObject);
            Bind(feedback, "offlineCombat", combat);
            var botHp = Components<TMP_Text>(scene).Single(text => text.name == "BotHpText");
            botHp.transform.parent.GetComponent<RectTransform>().anchoredPosition = new Vector2(32, -180);
            foreach (var root in scene.GetRootGameObjects()) UpdateControls(root);
            PrefabUtility.RecordPrefabInstancePropertyModifications(combat.GetComponent<HeldFireInput>());
            PrefabUtility.RecordPrefabInstancePropertyModifications(feedback);
            PrefabUtility.RecordPrefabInstancePropertyModifications(hud);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Arena scene save failed.");
            AssetDatabase.SaveAssets();
            PocketArenaUIBuilder.Build();
            ExpressiveCombatBuilder.Build();
            foreach (var path in new[] { ScenePath, "Assets/_Project/Prefabs/Combat/WeaponPickup.prefab",
                "Assets/_Project/Prefabs/Network/NetworkLootItem.prefab", "Assets/_Project/Prefabs/Characters/Player.prefab",
                "Assets/_Project/Prefabs/UI/NetworkHUD.prefab" })
                File.WriteAllLines(path, File.ReadAllLines(path).Select(line => line.TrimEnd()), new UTF8Encoding(false));
            Debug.Log("Saved single-weapon offline fire, loot, HUD and orbit controls; network fire sink retained.");
        }

        private static void ConfigureFire(GameObject actor, bool networked)
        {
            var input = actor.GetComponent<PlayerInputHandler>();
            var combat = actor.GetComponent<CombatController>();
            var sink = networked ? (MonoBehaviour)actor.GetComponent<NetworkShotIntentAdapter>() : combat;
            if (input == null || sink == null) throw new InvalidOperationException("Player input or combat sink is missing: " + actor.name);
            var muzzle = actor.transform.Find("ShotMuzzle");
            if (muzzle == null) { muzzle = new GameObject("ShotMuzzle").transform; muzzle.SetParent(actor.transform, false); }
            muzzle.localPosition = new Vector3(0, .25f, 0);
            var fire = Ensure<HeldFireInput>(actor);
            Bind(fire, "input", input); Bind(fire, "muzzle", muzzle); Bind(fire, "sinkProvider", sink);
        }

        private static IEnumerable<T> Components<T>(Scene scene) where T : Component
            => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));

        private static T Ensure<T>(GameObject root) where T : Component
            => root.GetComponent<T>() ?? root.AddComponent<T>();

        private static void UpdateControls(GameObject root)
        {
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
                if (text.name == "ControlsText" || text.name == "NetworkControls")
                { text.text = Controls; text.rectTransform.sizeDelta = new Vector2(680, 90); EditorUtility.SetDirty(text); }
        }

        private static void EditPrefab(string path, Action<GameObject> edit)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                edit(root); var asset = PrefabUtility.SaveAsPrefabAsset(root, path);
                var identity = asset.GetComponent<NetworkIdentity>();
                if (identity != null)
                {
                    var data = new SerializedObject(identity);
                    data.FindProperty("_assetId").longValue = NetworkIdentity.AssetGuidToUint(new Guid(AssetDatabase.AssetPathToGUID(path)));
                    data.FindProperty("sceneId").longValue = 0;
                    data.ApplyModifiedPropertiesWithoutUndo(); PrefabUtility.SavePrefabAsset(asset);
                }
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static void Bind(Object owner, string field, Object value)
        {
            var serialized = new SerializedObject(owner); var property = serialized.FindProperty(field);
            if (property == null) throw new InvalidOperationException(owner.GetType().Name + "." + field + " is missing.");
            property.objectReferenceValue = value; serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(owner);
        }
    }
}
#endif
