#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using SmallArena.Client.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SmallArena.Tools
{
    /// <summary>UI-only final upgrade. Existing gameplay objects, serialized events and identities are retained.</summary>
    public static class PocketArenaUIBuilder
    {
        private static TMP_FontAsset Font => AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
        private static Sprite rounded;
        private static Sprite Rounded
        {
            get
            {
                if (rounded != null) return rounded;
                const string folder = "Assets/_Project/Resources/UI";
                const string path = folder + "/PocketArenaRounded.asset";
                if (File.Exists(path)) rounded = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
                if (rounded != null) return rounded;
                if (!AssetDatabase.IsValidFolder("Assets/_Project/Resources")) AssetDatabase.CreateFolder("Assets/_Project", "Resources");
                if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/_Project/Resources", "UI");
                var texture = new Texture2D(96, 96, TextureFormat.RGBA32, false) { name = "Round panel", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                for (var y = 0; y < 96; y++) for (var x = 0; x < 96; x++)
                {
                    var corner = new Vector2(Mathf.Max(Mathf.Abs(x + .5f - 48) - 24, 0), Mathf.Max(Mathf.Abs(y + .5f - 48) - 24, 0));
                    texture.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(24.5f - corner.magnitude)));
                }
                texture.Apply(); AssetDatabase.CreateAsset(texture, path);
                rounded = Sprite.Create(texture, new Rect(0, 0, 96, 96), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect, new Vector4(24, 24, 24, 24));
                rounded.name = "Pocket Arena rounded surface"; AssetDatabase.AddObjectToAsset(rounded, texture);
                AssetDatabase.SaveAssets(); AssetDatabase.ImportAsset(path);
                return rounded;
            }
        }
        public static void Build()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop play mode before updating UI.");
            if (Rounded == null) throw new InvalidOperationException("Rounded UI surface is unavailable.");
            Menu(); HudPrefab(); MenuPrefab(); OverheadPrefab(); Arena();
            AssetDatabase.SaveAssets();
            foreach (var path in new[] { "Assets/_Project/Scenes/MainMenu.unity", "Assets/_Project/Scenes/Arena_MVP.unity", "Assets/_Project/Prefabs/UI/NetworkHUD.prefab", "Assets/_Project/Prefabs/UI/InGameMenu.prefab", "Assets/_Project/Prefabs/UI/OpponentHealthBar.prefab" })
                File.WriteAllText(path, string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
            Debug.Log("Pocket Arena UI upgrade saved; gameplay objects and network bindings retained.");
        }
        public static void UpgradeRoomHud()
        {
            HudPrefab(); OverheadPrefab();
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/Arena_MVP.unity");
            var hud = Object.FindAnyObjectByType<NetworkHealthHUD>();
            if (hud != null) Hud(hud.transform);
            EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
            foreach (var path in new[] { "Assets/_Project/Scenes/Arena_MVP.unity", "Assets/_Project/Prefabs/UI/NetworkHUD.prefab", "Assets/_Project/Prefabs/UI/OpponentHealthBar.prefab" })
                File.WriteAllText(path, string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
        }
        public static void UpgradeMatchHud()
        {
            HudPrefab(); MenuPrefab(); OverheadPrefab();
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/Arena_MVP.unity");
            foreach (var view in Object.FindObjectsByType<NetworkHealthHUD>(FindObjectsInactive.Include)) Hud(view.transform);
            foreach (var view in Object.FindObjectsByType<InGameMenuView>(FindObjectsInactive.Include)) view.EnsureDesignSystem();
            PersistPartySprites(scene.GetRootGameObjects());
            EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
            foreach (var path in new[] { "Assets/_Project/Scenes/Arena_MVP.unity", "Assets/_Project/Prefabs/UI/NetworkHUD.prefab", "Assets/_Project/Prefabs/UI/InGameMenu.prefab", "Assets/_Project/Prefabs/UI/OpponentHealthBar.prefab" })
                File.WriteAllText(path, string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
        }
        private static void PersistPartySprites(params GameObject[] roots)
        {
            // Cached runtime sprites are HideAndDontSave; saved assets use the existing persistent rounded surface.
            foreach (var root in roots)
                foreach (var image in root.GetComponentsInChildren<Image>(true))
                    if (image.sprite != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(image.sprite)) && image.sprite.name.StartsWith("Party", StringComparison.Ordinal))
                        image.sprite = Rounded;
        }
        public static void UpgradeUiParity()
        {
            UpgradeRoomHud(); MenuPrefab();
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/Arena_MVP.unity");
            foreach (var view in Object.FindObjectsByType<InGameMenuView>(FindObjectsInactive.Include)) view.EnsureDesignSystem();
            EditorSceneManager.SaveScene(scene);
            const string serverPath = "Assets/_Project/Prefabs/Network/ArenaNetworkRoot.prefab";
            var server = PrefabUtility.LoadPrefabContents(serverPath);
            foreach (var component in server.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null || component.GetType().Name != "ServerMatchLifecycleController") continue;
                var serialized = new SerializedObject(component);
                serialized.FindProperty("matchDurationSeconds").doubleValue = 60;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            PrefabUtility.SaveAsPrefabAsset(server, serverPath); PrefabUtility.UnloadPrefabContents(server);
            AssetDatabase.SaveAssets();
            foreach (var path in new[] { serverPath, "Assets/_Project/Scenes/Arena_MVP.unity", "Assets/_Project/Prefabs/UI/NetworkHUD.prefab", "Assets/_Project/Prefabs/UI/InGameMenu.prefab", "Assets/_Project/Prefabs/UI/OpponentHealthBar.prefab" })
                File.WriteAllText(path, string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
        }
        public static void UpgradeSaMenu()
        {
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainMenu.unity");
            ApplySaMenu(); EditorSceneManager.SaveScene(scene);
            const string path = "Assets/_Project/Scenes/MainMenu.unity";
            File.WriteAllText(path, string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
        }
        public static void UpgradeMultiplayerHub()
        {
            const string path = "Assets/_Project/Scenes/MainMenu.unity";
            var scene = EditorSceneManager.OpenScene(path);
            Object.FindAnyObjectByType<MultiplayerHubView>().ApplyPartyLayout();
            EditorSceneManager.SaveScene(scene);
            File.WriteAllText(path, string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
        }
        public static void UpgradeLobbyRoom()
        {
            const string path = "Assets/_Project/Scenes/MainMenu.unity";
            var scene = EditorSceneManager.OpenScene(path);
            Object.FindAnyObjectByType<LobbyRoomView>().ApplyRoomTheme();
            EditorSceneManager.SaveScene(scene);
            File.WriteAllText(path, string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
        }
        private static void ApplySaMenu()
        {
            var controller = Object.FindAnyObjectByType<MainMenuController>();
            SaMenuLayout.Apply(controller);
            var settings = Find(controller.transform, "SettingsButton").GetComponent<Button>();
            if (settings.onClick.GetPersistentEventCount() == 0)
                UnityEditor.Events.UnityEventTools.AddPersistentListener(settings.onClick, controller.OnSettingsClicked);
            var logout = Find(controller.transform, "LogoutButton").GetComponent<Button>();
            if (logout.onClick.GetPersistentEventCount() == 0)
                UnityEditor.Events.UnityEventTools.AddPersistentListener(logout.onClick, controller.OnLogoutClicked);
            var tutorial = Find(controller.transform, "TutorialButton")?.GetComponent<Button>();
            if (tutorial != null)
            {
                tutorial.interactable = false;
                while (tutorial.onClick.GetPersistentEventCount() > 0)
                    UnityEditor.Events.UnityEventTools.RemovePersistentListener(tutorial.onClick, 0);
            }
            var legacyStage = GameObject.Find("MenuCharacterStage");
            if (legacyStage != null) legacyStage.SetActive(false);
        }
        private static void UpgradeCharacterStage()
        {
            var stage = GameObject.Find("MenuCharacterStage");
            if (stage == null) return;
            var player = stage.transform.Find("PreviewPlayer");
            if (player != null) { player.localPosition = new Vector3(-.35f, 0.24f, 0.2f); player.localRotation = Quaternion.Euler(0, -16, 0); player.localScale = Vector3.one * 1.42f; }
            var bot = stage.transform.Find("PreviewBot");
            if (bot != null) { bot.localPosition = new Vector3(1.15f, -0.14f, -.55f); bot.localRotation = Quaternion.Euler(0, 22, 0); bot.localScale = Vector3.one * 0.82f; }
            var island = stage.transform.Find("PreviewIsland");
            if (island == null)
            {
                var obj = GameObject.CreatePrimitive(PrimitiveType.Cylinder); obj.name = "PreviewIsland";
                obj.transform.SetParent(stage.transform, false);
                Object.DestroyImmediate(obj.GetComponent<Collider>());
                var floorMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/FloorSlate.mat");
                if (floorMat != null) obj.GetComponent<Renderer>().sharedMaterial = floorMat;
                obj.layer = 5; island = obj.transform;
            }
            island.localPosition = new Vector3(0.25f, -1.32f, -0.1f);
            island.localScale = new Vector3(3.8f, 0.22f, 3.2f);
            var key = stage.transform.Find("Preview key")?.GetComponent<Light>();
            if (key != null) { key.intensity = 1.5f; key.color = new Color(1f, .96f, .86f); key.transform.rotation = Quaternion.Euler(35, -25, 0); }
            var fill = (stage.transform.Find("Preview fill") ?? stage.transform.Find("Preview rim"))?.GetComponent<Light>();
            if (fill != null) { fill.name = "Preview fill"; fill.intensity = 0.7f; fill.color = new Color(.76f, .88f, 1f); fill.transform.rotation = Quaternion.Euler(20, 150, 0); }
            var camera = stage.GetComponentInChildren<Camera>();
            if (camera != null)
            {
                var renderers = stage.GetComponentsInChildren<Renderer>();
                if (renderers.Length > 0)
                {
                    var bounds = renderers[0].bounds;
                    foreach (var r in renderers.Skip(1)) bounds.Encapsulate(r.bounds);
                    camera.transform.position = bounds.center + new Vector3(0, .15f, 7);
                    camera.transform.LookAt(bounds.center);
                    camera.orthographic = true;
                    camera.orthographicSize = Mathf.Max(bounds.extents.y, bounds.extents.x / 1.25f) * 1.12f;
                }
            }
        }
        // Narrow, repeatable update for the Online Hub/lobby follow-up; do not rebuild unrelated arena art.
        public static void UpgradeOnlineLobby()
        {
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainMenu.unity");
            OnlineLobby(Object.FindAnyObjectByType<LobbyRoomView>());
            EditorSceneManager.SaveScene(scene);
            const string path = "Assets/_Project/Prefabs/UI/InGameMenu.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            OnlineMenu(root.GetComponent<InGameMenuView>());
            PrefabUtility.SaveAsPrefabAsset(root, path); PrefabUtility.UnloadPrefabContents(root);
            foreach (var asset in new[] { "Assets/_Project/Scenes/MainMenu.unity", path })
                File.WriteAllText(asset, string.Join("\n", File.ReadAllLines(asset).Select(line => line.TrimEnd())) + "\n", new UTF8Encoding(false));
        }
        private static void OnlineLobby(LobbyRoomView view)
        {
            var panel = Field<GameObject>(view, "roomPanel").transform;
            Bind(view, "leadershipNoticeText", Label(panel, "LeadershipNotice", "", 84, 238, 1752, 52, 28));
            Bind(view, "leaveHintText", Label(panel, "LeaveHint", "", 84, 980, 1752, 64, 26));
        }
        private static void OnlineMenu(InGameMenuView view)
        {
            var pause = Field<GameObject>(view, "pausePanel").transform;
            var hint = Field<TMP_Text>(view, "pauseHint");
            if (hint == null) { hint = Label(pause, "PauseHint", "", 510, 380, 900, 150, 22); Bind(view, "pauseHint", hint); }
            foreach (var text in pause.GetComponentsInChildren<TMP_Text>(true))
                if (text.name == "PauseHint" && text != hint) Object.DestroyImmediate(text.gameObject);
            hint.text = ""; hint.gameObject.SetActive(false);
        }
        private static Transform Find(Transform root, string name) => root == null ? null : root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
        private static T Field<T>(Object owner, string name) where T : Object => new SerializedObject(owner).FindProperty(name).objectReferenceValue as T;
        private static void Bind(Object owner, string name, Object value)
        { var data = new SerializedObject(owner); data.FindProperty(name).objectReferenceValue = value; data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void Rect(Transform target, float x, float y, float width, float height)
        {
            if (target == null) return;
            var rect = target as RectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
        }
        private static void Stretch(Transform target)
        {
            var rect = (RectTransform)target; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero; rect.localScale = Vector3.one;
        }
        private static Transform Panel(Transform root, string name, float x, float y, float w, float h, Color color)
        {
            var panel = root.Find(name);
            if (panel == null) { var go = new GameObject(name, typeof(RectTransform), typeof(Image)); panel = go.transform; panel.SetParent(root, false); }
            Rect(panel, x, y, w, h); var image = panel.GetComponent<Image>();
            image.sprite = Rounded; image.type = Image.Type.Sliced; image.pixelsPerUnitMultiplier = 1; image.color = color; image.raycastTarget = false;
            return panel;
        }
        private static TMP_Text Label(Transform root, string name, string text, float x, float y, float w, float h, float size)
        {
            var target = root.Find(name);
            if (target == null) { target = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform; target.SetParent(root, false); }
            Rect(target, x, y, w, h); var label = target.GetComponent<TextMeshProUGUI>();
            label.font = Font; label.text = text; label.fontSize = size; label.color = PocketArenaStyle.Text;
            label.alignment = TextAlignmentOptions.MidlineLeft; label.raycastTarget = false;
            label.richText = false; label.enableAutoSizing = false; return label;
        }
        private static void TextAt(Transform root, string name, float x, float y, float w, float h, float size, string value = null)
        {
            var target = Find(root, name); if (target == null) return;
            Rect(target, x, y, w, h); var text = target.GetComponent<TMP_Text>();
            if (text == null) return; text.fontSize = size; text.enableAutoSizing = false; text.alignment = TextAlignmentOptions.MidlineLeft;
            if (value != null) text.text = value;
        }
        private static void ButtonAt(Button button, float x, float y, float w, float h, bool primary = false)
        {
            Rect(button.transform, x, y, w, h); PocketArenaStyle.Button(button, primary);
            var image = button.GetComponent<Image>(); if (image != null) { image.sprite = Rounded; image.type = Image.Type.Sliced; image.pixelsPerUnitMultiplier = 1; }
            var label = button.GetComponentInChildren<TMP_Text>(true); Stretch(label.transform);
            label.margin = new Vector4(24, 0, 16, 0); label.fontSize = 32; label.enableAutoSizing = false;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.fontStyle = primary ? FontStyles.Bold : FontStyles.Normal;
        }
        private static Button NewButton(Transform parent, string name, string title, float x, float y, float w)
        {
            var root = parent.Find(name);
            if (root == null) { root = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button)).transform; root.SetParent(parent, false); }
            var button = root.GetComponent<Button>(); button.targetGraphic = root.GetComponent<Image>();
            Label(root, "Label", title, 0, 0, w, 78, 32); ButtonAt(button, x, y, w, 78); return button;
        }
        private static void Style(Transform root)
        {
            foreach (var scaler in root.GetComponentsInChildren<CanvasScaler>(true)) PocketArenaStyle.Scale(scaler);
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true)) { text.color = PocketArenaStyle.Text; text.raycastTarget = false; }
            foreach (var image in root.GetComponentsInChildren<Image>(true))
            {
                if (image.name == "Fill") image.color = PocketArenaStyle.Health;
                else if (image.GetComponent<Button>() == null)
                { image.color = PocketArenaStyle.Surface; image.sprite = Rounded; image.type = Image.Type.Sliced; image.pixelsPerUnitMultiplier = 1; }
            }
            foreach (var button in root.GetComponentsInChildren<Button>(true)) PocketArenaStyle.Button(button);
        }
        private static void Modal(GameObject root)
        {
            if (root.GetComponent<ModalFocus>() == null) root.AddComponent<ModalFocus>();
            var image = root.GetComponent<Image>(); if (image != null) image.raycastTarget = true;
        }
        private static void Menu()
        {
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainMenu.unity");
            var view = Object.FindAnyObjectByType<LobbyRoomView>(); var root = view.transform;
            Style(root); foreach (var camera in scene.GetRootGameObjects().SelectMany(o => o.GetComponentsInChildren<Camera>())) camera.backgroundColor = PocketArenaStyle.Background;
            var menu = Field<GameObject>(view, "menuCard").transform; Stretch(menu);
            menu.GetComponent<Image>().color = PocketArenaStyle.Background;
            TextAt(menu, "Title", 115, 145, 770, 300, 112, "SMALL\nARENA");
            TextAt(menu, "Subtitle", 116, 435, 780, 64, 34, "A quick round. A little chaos.");
            Find(menu, "Subtitle").GetComponent<TMP_Text>().color = PocketArenaStyle.Muted;
            TextAt(menu, "Hint", 116, 870, 770, 72, 28, "Solo vs bot  /  Up to 4 players");
            var accent = Find(menu, "Accent"); if (accent != null) accent.gameObject.SetActive(false);
            ButtonAt(Find(menu, "SinglePlayerButton").GetComponent<Button>(), 120, 500, 480, 76);
            ButtonAt(Find(menu, "MultiplayerButton").GetComponent<Button>(), 120, 592, 480, 76);
            ButtonAt(Find(menu, "LogoutButton").GetComponent<Button>(), 120, 776, 480, 76);
            var spotlight = Panel(menu, "CharacterSpotlight", 997, 168, 850, 798, PocketArenaStyle.Surface);
            Label(spotlight, "Caption", "SMALL CAST. BIG SCUFFLES.", 72, 40, 700, 60, 28).color = PocketArenaStyle.Muted;
            MenuCharacters(spotlight);
            Label(menu, "NavigationHint", "Arrow keys / Tab  Navigate     Enter  Select", 116, 990, 900, 40, 24).color = PocketArenaStyle.Muted;
            var first = Find(menu, "SinglePlayerButton").GetComponent<Button>();
            var events = Object.FindAnyObjectByType<EventSystem>(); events.firstSelectedGameObject = first.gameObject;
            Hub(view); Lobby(view);
            var error = Field<GameObject>(view, "errorPanel"); Stretch(error.transform);
            error.GetComponent<Image>().color = new Color(0.03f, .05f, .08f, .96f);
            var card = Panel(error.transform, "ErrorCard", 420, 290, 1080, 500, PocketArenaStyle.Surface); card.SetAsFirstSibling();
            Label(error.transform, "ErrorHeading", "Unable to continue", 480, 330, 960, 80, 48);
            Rect(Field<TMP_Text>(view, "errorText").transform, 480, 430, 960, 150);
            Field<TMP_Text>(view, "errorText").fontSize = 32;
            ButtonAt(view.DismissErrorButton, 690, 650, 540, 78, true); Modal(error);
            ApplySaMenu();
            EditorSceneManager.SaveScene(scene);
        }
        private static void MenuCharacters(Transform spotlight)
        {
            foreach (var name in new[] { "Bean", "Bot" })
            { var placeholder = spotlight.Find(name); if (placeholder != null) Object.DestroyImmediate(placeholder.gameObject); }
            const string texturePath = "Assets/_Project/Art/Textures/MenuCharacters.renderTexture";
            var texture = AssetDatabase.LoadAssetAtPath<RenderTexture>(texturePath);
            if (texture == null)
            {
                texture = new RenderTexture(1280, 1024, 24, RenderTextureFormat.ARGB32) { name = "MenuCharacters", antiAliasing = 4 };
                AssetDatabase.CreateAsset(texture, texturePath);
            }
            var stage = GameObject.Find("MenuCharacterStage");
            if (stage == null) stage = new GameObject("MenuCharacterStage");
            stage.transform.position = new Vector3(0, -1000, 0);
            // Pure model copies: preview must never spawn actors, collect input or start Mirror.
            if (stage.transform.childCount == 0)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
                for (var slot = 0; slot < 2; slot++)
                {
                    var model = Object.Instantiate(prefab, stage.transform); model.name = slot == 0 ? "PreviewPlayer" : "PreviewBot";
                    model.transform.localPosition = slot == 0 ? new Vector3(-.35f, 0.05f, 0.2f) : new Vector3(1.15f, -.28f, -.55f);
                    model.transform.localRotation = Quaternion.Euler(0, slot == 0 ? -16 : 22, 0);
                    model.transform.localScale = Vector3.one * (slot == 0 ? 1.42f : .82f);
                    var visual = model.GetComponent<SmallArena.Client.Presentation.BeanVisual>();
                    var data = new SerializedObject(visual);
                    var material = data.FindProperty("slotMaterials").GetArrayElementAtIndex(slot).objectReferenceValue as Material;
                    var skin = data.FindProperty("skin");
                    for (var i = 0; i < skin.arraySize; i++)
                        ((Renderer)skin.GetArrayElementAtIndex(i).objectReferenceValue).sharedMaterial = material;
                    foreach (var component in model.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(component);
                    foreach (var collider in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
                    foreach (var node in model.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 5;
                }
                // Stylized floating island plinth + ground contact shadow (pure decorative meshes, no colliders).
                var floorMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/FloorSlate.mat");
                var island = GameObject.CreatePrimitive(PrimitiveType.Cylinder); island.name = "PreviewIsland";
                island.transform.SetParent(stage.transform, false);
                island.transform.localPosition = new Vector3(0.25f, -1.18f, -0.1f);
                island.transform.localScale = new Vector3(3.8f, 0.22f, 3.2f);
                Object.DestroyImmediate(island.GetComponent<Collider>());
                if (floorMat != null) island.GetComponent<Renderer>().sharedMaterial = floorMat;
                island.layer = 5;
                var key = new GameObject("Preview key").AddComponent<Light>(); key.transform.SetParent(stage.transform, false);
                key.type = LightType.Directional; key.intensity = 1.5f; key.color = new Color(1f, .96f, .86f);
                key.cullingMask = 1 << 5; key.transform.rotation = Quaternion.Euler(35, -25, 0);
                var fill = new GameObject("Preview fill").AddComponent<Light>(); fill.transform.SetParent(stage.transform, false);
                fill.type = LightType.Directional; fill.intensity = 0.7f; fill.color = new Color(.76f, .88f, 1f);
                fill.cullingMask = 1 << 5; fill.transform.rotation = Quaternion.Euler(20, 150, 0);
            }
            var camera = stage.GetComponentInChildren<Camera>();
            if (camera == null) { camera = new GameObject("Menu preview camera").AddComponent<Camera>(); camera.transform.SetParent(stage.transform, false); }
            var renderers = stage.GetComponentsInChildren<Renderer>(); var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            camera.transform.position = bounds.center + new Vector3(0, .2f, 7);
            camera.transform.LookAt(bounds.center); camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(bounds.extents.y, bounds.extents.x / 1.25f) * 1.15f;
            camera.nearClipPlane = .1f; camera.farClipPlane = 20; camera.cullingMask = 1 << 5;
            camera.clearFlags = CameraClearFlags.SolidColor;
            var background = PocketArenaStyle.Surface; background.a = 0; camera.backgroundColor = background;
            camera.targetTexture = texture; camera.allowHDR = false; camera.allowMSAA = true;
            camera.enabled = false;
            Bind(spotlight.GetComponentInParent<MainMenuController>(), "characterPreviewCamera", camera);
            var artwork = spotlight.Find("CharacterArtwork");
            if (artwork == null) { artwork = new GameObject("CharacterArtwork", typeof(RectTransform), typeof(RawImage)).transform; artwork.SetParent(spotlight, false); }
            Rect(artwork, 230, 200, 560, 448); artwork.GetComponent<RawImage>().texture = texture; artwork.GetComponent<RawImage>().raycastTarget = false;
        }
        private static void Hub(LobbyRoomView lobby)
        {
            var view = lobby.GetComponent<MultiplayerHubView>(); var panel = Find(lobby.transform, "MultiplayerHub"); Stretch(panel);
            panel.GetComponent<Image>().color = PocketArenaStyle.Background;
            TextAt(panel, "HubTitle", 84, 75, 1500, 90, 66, "Multiplayer");
            Label(panel, "HubDescription", "Choose a connection. Find your next round.", 87, 170, 1650, 65, 32).color = PocketArenaStyle.Muted;
            var preview = view.CharacterPreviewSlot; preview.gameObject.SetActive(false);
            Panel(panel, "ModeBackground", 84, 255, 1752, 96, PocketArenaStyle.Surface).SetAsFirstSibling();
            var lan = NewButton(panel, "LanModeButton", "LAN", 96, 264, 285);
            var online = NewButton(panel, "OnlineModeButton", "Online", 396, 264, 345);
            Bind(view, "lanButton", lan); Bind(view, "onlineButton", online);
            Bind(view, "modeText", Label(panel, "ModeDescription", "Play on the same local network.", 790, 270, 980, 70, 28));
            Panel(panel, "ActionsBackground", 84, 384, 525, 534, PocketArenaStyle.Surface).SetAsFirstSibling();
            Label(panel, "ActionsTitle", "Play together", 120, 417, 450, 62, 40);
            var hint = Label(panel, "ActionsHint", "On the same local network.", 120, 480, 450, 60, 28);
            hint.color = PocketArenaStyle.Muted; Bind(view, "actionHint", hint);
            ButtonAt(view.HostButton, 120, 554, 450, 78, true);
            TextAt(panel, "RoomCodePrompt", 120, 675, 450, 55, 28, "Room code");
            Rect(view.RoomCodeInput.transform, 120, 736, 450, 78);
            foreach (var rect in view.RoomCodeInput.GetComponentsInChildren<RectTransform>(true)) if (rect != view.RoomCodeInput.transform) Stretch(rect);
            foreach (var text in view.RoomCodeInput.GetComponentsInChildren<TMP_Text>(true)) { text.fontSize = 34; text.margin = new Vector4(22, 0, 12, 0); text.color = PocketArenaStyle.Muted; }
            view.RoomCodeInput.GetComponent<Image>().color = PocketArenaStyle.Background;
            ButtonAt(view.JoinCodeButton, 120, 824, 450, 78);
            TextAt(panel, "PublicRoomTitle", 684, 408, 800, 80, 40);
            Bind(view, "listTitle", Find(panel, "PublicRoomTitle").GetComponent<TextMeshProUGUI>());
            ButtonAt(view.RefreshButton, 1560, 411, 237, 78);
            PocketArenaStyle.CancelButton(view.RefreshButton);
            var viewport = Find(panel, "RoomListViewport"); Rect(viewport, 645, 510, 1191, 408);
            var empty = Find(panel, "NoRoomsLabel"); Rect(empty, 42, 275, 1107, 100); empty.GetComponent<TMP_Text>().fontSize = 30;
            empty.GetComponent<TMP_Text>().alignment = TextAlignmentOptions.Center;
            var emptyArt = empty.Find("EmptyRoomArtwork");
            if (emptyArt != null) { emptyArt.gameObject.SetActive(false); emptyArt.GetComponent<RawImage>().texture = null; }
            var row = Find(panel, "RoomRowTemplate"); row.GetComponent<LayoutElement>().preferredHeight = 132;
            Rect(row, 0, 0, 1160, 132); TextAt(row, "Details", 24, 8, 870, 116, 30);
            ButtonAt(row.GetComponentInChildren<Button>(true), 930, 26, 200, 78);
            ConfigureRoomList(view);
            ButtonAt(lobby.BackButton, 84, 957, 240, 78);
            TextAt(panel, "HubStatus", 645, 945, 1191, 100, 28);
            view.ApplyPartyLayout();
        }
        public static void ConfigureRoomList(MultiplayerHubView view)
        {
            var content = Field<RectTransform>(view, "roomList");
            var scroll = content.GetComponentInParent<ScrollRect>(true);
            var root = scroll.transform;
            root.GetComponent<Image>().raycastTarget = true;
            var oldMask = root.GetComponent<RectMask2D>(); if (oldMask != null) Object.DestroyImmediate(oldMask);
            var viewport = Panel(root, "Viewport", 0, 0, 1, 1, Color.clear);
            ((RectTransform)viewport).pivot = new Vector2(.5f, .5f);
            Stretch(viewport); ((RectTransform)viewport).offsetMax = new Vector2(-32, 0);
            viewport.GetComponent<Image>().raycastTarget = true;
            if (viewport.GetComponent<RectMask2D>() == null) viewport.gameObject.AddComponent<RectMask2D>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one; content.pivot = new Vector2(.5f, 1);
            content.anchoredPosition = Vector2.zero; content.sizeDelta = Vector2.zero;
            var layout = content.GetComponent<VerticalLayoutGroup>();
            layout.childControlHeight = layout.childControlWidth = layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.GetComponent<ContentSizeFitter>() ?? content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained; fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var row = Field<GameObject>(view, "rowTemplate").GetComponent<LayoutElement>();
            row.minHeight = row.preferredHeight; row.flexibleHeight = 0;
            Field<TextMeshProUGUI>(view, "emptyText").transform.SetParent(viewport, false);
            var track = Panel(root, "RoomListScrollbar", 0, 0, 24, 1, PocketArenaStyle.Raised);
            var trackRect = (RectTransform)track; trackRect.anchorMin = new Vector2(1, 0); trackRect.anchorMax = Vector2.one;
            trackRect.pivot = new Vector2(.5f, .5f); trackRect.anchoredPosition = new Vector2(-12, 0); trackRect.sizeDelta = new Vector2(24, -8);
            track.GetComponent<Image>().raycastTarget = true;
            var area = track.Find("SlidingArea");
            if (area == null) { area = new GameObject("SlidingArea", typeof(RectTransform)).transform; area.SetParent(track, false); }
            Stretch(area); ((RectTransform)area).offsetMin = new Vector2(2, 2); ((RectTransform)area).offsetMax = new Vector2(-2, -2);
            var handle = Panel(area, "Handle", 0, 0, 1, 1, PocketArenaStyle.Accent);
            ((RectTransform)handle).pivot = new Vector2(.5f, .5f); Stretch(handle);
            handle.GetComponent<Image>().raycastTarget = true;
            var bar = track.GetComponent<Scrollbar>() ?? track.gameObject.AddComponent<Scrollbar>();
            bar.handleRect = (RectTransform)handle; bar.targetGraphic = handle.GetComponent<Image>(); bar.direction = Scrollbar.Direction.BottomToTop;
            scroll.viewport = (RectTransform)viewport; scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            scroll.horizontal = false; scroll.vertical = true; scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 40;
        }
        private static void Lobby(LobbyRoomView view)
        {
            var panel = Field<GameObject>(view, "roomPanel").transform; Stretch(panel);
            panel.GetComponent<Image>().color = PocketArenaStyle.Background;
            TextAt(panel, "RoomTitle", 84, 72, 1000, 90, 66, "Lobby");
            TextAt(panel, "RoomMembers", 84, 180, 950, 72, 34);
            TextAt(panel, "RoomCodeLabel", 1150, 90, 680, 64, 34);
            ButtonAt(view.CopyCodeButton, 1420, 176, 400, 72);
            var slots = Find(panel, "PlayerSlots"); Rect(slots, 84, 300, 1752, 448);
            for (var i = 0; i < slots.childCount; i++)
            {
                var row = slots.GetChild(i); Rect(row, 0, i * 112, 1752, 96);
                row.GetComponent<Image>().color = PocketArenaStyle.Surface;
                TextAt(row, "PlayerName", 24, 8, 1200, 80, 32);
                TextAt(row, "ReadyStatus", 1320, 8, 390, 80, 30);
            }
            Bind(view, "startReasonText", Label(panel, "StartReason", "", 84, 770, 1752, 64, 32));
            ButtonAt(view.ReadyButton, 84, 880, 390, 84, true);
            ButtonAt(view.StartButton, 510, 880, 390, 84);
            ButtonAt(view.LeaveButton, 1446, 880, 390, 84);
            OnlineLobby(view);
            view.ApplyRoomTheme();
        }
        private static void HudPrefab()
        {
            const string path = "Assets/_Project/Prefabs/UI/NetworkHUD.prefab";
            var root = PrefabUtility.LoadPrefabContents(path); Style(root.transform); Hud(root.transform);
            PersistPartySprites(root); PrefabUtility.SaveAsPrefabAsset(root, path); PrefabUtility.UnloadPrefabContents(root);
        }
        private static void OverheadPrefab()
        {
            const string path = "Assets/_Project/Prefabs/UI/OpponentHealthBar.prefab";
            var root = PrefabUtility.LoadPrefabContents(path); Style(root.transform);
            foreach (var health in root.GetComponentsInChildren<NetworkHealthBarView>(true)) health.EnsureStyle();
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            PersistPartySprites(root); PrefabUtility.SaveAsPrefabAsset(root, path); PrefabUtility.UnloadPrefabContents(root);
        }
        private static void Hud(Transform root)
        {
            foreach (var health in root.GetComponentsInChildren<NetworkHealthBarView>(true)) health.EnsureStyle();
            var local = Find(root, "LocalHealthPanel");
            if (local != null)
            {
                Rect(local, 48, 870, 480, 162);
                var backing = local.GetComponent<Image>() ?? local.gameObject.AddComponent<Image>();
                backing.sprite = null; backing.color = PocketArenaStyle.Header;
                PocketArenaStyle.EnsureBorder(local.gameObject, PocketArenaStyle.Border);
                TextAt(local, "HealthText", 24, 12, 330, 54, 36);
                Rect(Find(local, "HealthBar"), 24, 78, 330, 20);
                var badge = Panel(local, "EquippedWeaponBadge", 374, 32, 82, 82, PocketArenaStyle.Surface);
                badge.GetComponent<Image>().sprite = null; PocketArenaStyle.EnsureBorder(badge.gameObject, PocketArenaStyle.Border);
                var icon = Find(badge, "WeaponIcon");
                if (icon == null) { icon = new GameObject("WeaponIcon", typeof(RectTransform), typeof(Image)).transform; icon.SetParent(badge, false); }
                Rect(icon, 9, 9, 64, 64); var graphic = icon.GetComponent<Image>(); graphic.preserveAspect = true; graphic.raycastTarget = false;
                graphic.color = Color.white; graphic.type = Image.Type.Simple; graphic.sprite = WeaponIconCatalog.Load(WeaponIconCatalog.FistKey);
                var healthHud = root.GetComponent<NetworkHealthHUD>();
                if (healthHud != null) Bind(healthHud, "weaponIcon", graphic);
                TextAt(local, "NetworkDamageText", 24, 112, 432, 34, 26);
            }
            var lifecycle = root.GetComponent<MatchLifecycleHudView>();
            var boundClock = lifecycle != null ? Field<TMP_Text>(lifecycle, "clockText") : null;
            var boundPhase = lifecycle != null ? Field<TMP_Text>(lifecycle, "phaseText") : null;
            var clock = boundClock != null ? boundClock.transform : Find(root, "MatchClock");
            var phase = boundPhase != null ? boundPhase.transform : Find(root, "MatchPhase");
            if (clock != null && phase != null)
            {
                // Legacy builders recreate direct children; authoritative view references win over stale nested labels.
                foreach (var label in root.GetComponentsInChildren<TMP_Text>(true))
                    if (label.name == "MatchClock" && label.transform != clock || label.name == "MatchPhase" && label.transform != phase)
                        Object.DestroyImmediate(label.gameObject);
                var plate = Find(root, "ClockPlate");
                if (plate == null) { plate = new GameObject("ClockPlate", typeof(RectTransform)).transform; plate.SetParent(root, false); }
                Rect(plate, 780, 42, 360, 144);
                foreach (var outline in plate.GetComponents<Outline>()) Object.DestroyImmediate(outline);
                Object.DestroyImmediate(plate.GetComponent<Image>());
                clock.SetParent(plate, false); phase.SetParent(plate, false);
                TextAt(plate, "MatchClock", 30, 8, 300, 70, 54); clock.GetComponent<TMP_Text>().alignment = TextAlignmentOptions.Center;
                TextAt(plate, "MatchPhase", 12, 80, 336, 55, 24); phase.GetComponent<TMP_Text>().alignment = TextAlignmentOptions.Center;
                if (lifecycle != null) Bind(lifecycle, "clockPanel", plate.gameObject);
            }
            TextAt(root, "RespawnCountdown", 480, 400, 960, 140, 44);
            var respawn = Find(root, "RespawnCountdown"); if (respawn != null) respawn.GetComponent<TMP_Text>().alignment = TextAlignmentOptions.Center;
            TextAt(root, "KillFeed", 1290, 60, 580, 220, 28);
            var feed = Find(root, "KillFeed"); if (feed != null) feed.GetComponent<TMP_Text>().alignment = TextAlignmentOptions.TopRight;
            var controls = Find(root, "NetworkControls");
            if (controls != null)
            {
                var controlsPlate = Panel(root, "ControlsPlate", 48, 48, 650, 130, PocketArenaStyle.Surface);
                controls.SetParent(controlsPlate, false); Rect(controls, 18, 10, 614, 110);
                controlsPlate.gameObject.SetActive(false);
                var healthHud = root.GetComponent<NetworkHealthHUD>();
                if (healthHud != null) Bind(healthHud, "controls", controlsPlate.gameObject);
            }
            TextAt(root, "PlayerPresentation", 650, 740, 620, 60, 28);
            var feedback = Find(root, "PlayerPresentation") as RectTransform;
            if (feedback != null)
            { feedback.anchorMin = feedback.anchorMax = feedback.pivot = Vector2.zero; feedback.anchoredPosition = new Vector2(650, 280); }
            var board = Find(root, "ScoreboardPanel"); Rect(board, 210, 270, 1500, 510);
            if (board != null)
            {
                var bImg = board.GetComponent<Image>();
                if (bImg != null) { bImg.color = PocketArenaStyle.Background; bImg.sprite = PocketArenaStyle.Angular; bImg.type = Image.Type.Sliced; }
                PocketArenaStyle.EnsureBorder(board.gameObject, PocketArenaStyle.Border);
            }
            TextAt(board, "Heading", 48, 28, 1400, 70, 42);
            TextAt(board, "Rows", 48, 120, 1400, 340, 32);
            var result = Find(root, "MatchResultPanel"); Rect(result, 210, 180, 1500, 720);
            TextAt(result, "ResultHeader", 60, 40, 1380, 90, 62);
            TextAt(result, "Standings", 60, 170, 1380, 250, 32);
            TextAt(result, "LobbyCountdown", 60, 450, 1380, 70, 30);
            if (result != null)
            {
                var rImg = result.GetComponent<Image>();
                if (rImg != null) { rImg.color = PocketArenaStyle.Background; rImg.sprite = PocketArenaStyle.Angular; rImg.type = Image.Type.Sliced; }
                PocketArenaStyle.EnsureBorder(result.gameObject, PocketArenaStyle.Border);
                var retBtn = Find(result, "ReturnToLobby").GetComponent<Button>();
                var leaveBtn = Find(result, "LeaveMatch").GetComponent<Button>();
                ButtonAt(retBtn, 60, 580, 620, 84, true); PocketArenaStyle.SaButton(retBtn, true);
                ButtonAt(leaveBtn, 820, 580, 620, 84); PocketArenaStyle.CancelButton(leaveBtn); Modal(result.gameObject);
            }
            if (board != null)
            {
                var heading = Find(board, "Heading")?.GetComponent<TMP_Text>();
                var rows = Find(board, "Rows")?.GetComponent<TMP_Text>();
                if (heading != null && rows != null) MatchStandingsTable.Ensure(board.gameObject, heading, rows);
            }
            if (result != null)
            {
                var header = Find(result, "ResultHeader")?.GetComponent<TMP_Text>();
                var standings = Find(result, "Standings")?.GetComponent<TMP_Text>();
                if (header != null && standings != null)
                    MatchStandingsTable.Ensure(result.gameObject, header, standings, Find(result, "LobbyCountdown")?.GetComponent<TMP_Text>(),
                        Find(result, "ReturnToLobby")?.GetComponent<Button>(), Find(result, "LeaveMatch")?.GetComponent<Button>());
            }
            root.GetComponent<NetworkHealthHUD>()?.EnsurePartyLayout();
            root.GetComponent<MatchLifecycleHudView>()?.EnsurePartyLayout();
            root.GetComponent<KillFeedHudView>()?.EnsureLayout();
        }

        private static void MenuPrefab()
        {
            const string path = "Assets/_Project/Prefabs/UI/InGameMenu.prefab";
            var root = PrefabUtility.LoadPrefabContents(path); Style(root.transform);
            var view = root.GetComponent<InGameMenuView>();
            foreach (var name in new[] { "pausePanel", "resultPanel" })
            {
                var panel = Field<GameObject>(view, name); Stretch(panel.transform);
                panel.GetComponent<Image>().color = new Color(.04f, .07f, .10f, .97f); Modal(panel);
            }
            var pause = Field<GameObject>(view, "pausePanel").transform;
            foreach (var text in pause.GetComponentsInChildren<TMP_Text>(true))
                if (text.text.Contains("keeps running")) { Rect(text.transform, 510, 390, 900, 100); text.fontSize = 30; }
            OnlineMenu(view);
            ButtonAt(view.ResumeButton, 510, 550, 900, 84, true);
            ButtonAt(view.LeaveButton, 510, 665, 900, 84);
            var result = Field<GameObject>(view, "resultPanel").transform;
            TextAt(result, "MatchResultHeader", 510, 320, 900, 100, 64);
            ButtonAt(view.ResultReturnButton, 510, 540, 900, 84, true);
            view.EnsureDesignSystem();
            PersistPartySprites(root); PrefabUtility.SaveAsPrefabAsset(root, path); PrefabUtility.UnloadPrefabContents(root);
        }
        private static void Arena()
        {
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/Arena_MVP.unity");
            var match = Object.FindAnyObjectByType<MatchUI>(); Style(match.transform);
            var root = match.transform; var hud = Find(root, "HUD"); Rect(hud, 48, 48, 400, 110);
            TextAt(hud, "BotHpText", 20, 12, 360, 50, 32);
            Rect(Find(hud, "HealthBar"), 20, 70, 360, 18);
            Find(hud, "DamageText").gameObject.SetActive(false);
            var controls = Find(root, "ControlsText");
            if (controls != null)
            {
                var plate = Panel(root, "ControlsPlate", 1372, 48, 500, 110, PocketArenaStyle.Surface);
                controls.SetParent(plate, false); Rect(controls, 18, 10, 464, 90);
                plate.gameObject.SetActive(false);
            }
            var banner = Field<GameObject>(match, "victoryBanner"); Stretch(banner.transform);
            banner.GetComponent<Image>().color = new Color(.04f, .07f, .10f, .97f); Modal(banner);
            TextAt(banner.transform, "VictoryText", 510, 270, 900, 120, 68);
            ButtonAt(Field<Button>(match, "playAgainButton"), 510, 510, 900, 84, true);
            ButtonAt(Field<Button>(match, "exitToMenuButton"), 510, 630, 900, 84);
            var networkHud = Object.FindAnyObjectByType<NetworkHealthHUD>();
            if (networkHud != null) { Style(networkHud.transform); Hud(networkHud.transform); }
            EditorSceneManager.SaveScene(scene);
        }

        public static void GenerateWeaponIcons()
        {
            const string folder = "Assets/_Project/Resources/UI/Icons";
            Directory.CreateDirectory(folder);
            var stage = new GameObject("WeaponIconRenderStage");
            stage.transform.position = new Vector3(0f, -2000f, 0f);
            try
            {
                const int layer = 31;
                var cam = new GameObject("IconCam").AddComponent<Camera>();
                cam.transform.SetParent(stage.transform, false);
                cam.orthographic = true; cam.nearClipPlane = 0.05f; cam.farClipPlane = 20f;
                cam.cullingMask = 1 << layer; cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f); cam.allowHDR = false; cam.allowMSAA = true;

                var key = new GameObject("Key").AddComponent<Light>();
                key.transform.SetParent(stage.transform, false);
                key.type = LightType.Directional; key.intensity = 1.45f; key.color = new Color(1f, 0.97f, 0.92f);
                key.cullingMask = 1 << layer; key.transform.rotation = Quaternion.Euler(35f, -35f, 0f);

                var fill = new GameObject("Fill").AddComponent<Light>();
                fill.transform.SetParent(stage.transform, false);
                fill.type = LightType.Directional; fill.intensity = 0.75f; fill.color = new Color(0.82f, 0.90f, 1f);
                fill.cullingMask = 1 << layer; fill.transform.rotation = Quaternion.Euler(20f, 145f, 0f);

                var items = new (string key, string prefabPath, Vector3 rot)[]
                {
                    (WeaponIconCatalog.SlipperKey, "Assets/_Project/Prefabs/Visuals/GoofyStick.prefab", new Vector3(18f, -35f, -32f)),
                    (WeaponIconCatalog.BroomKey, "Assets/_Project/Prefabs/Visuals/Broom.prefab", new Vector3(14f, -30f, -38f)),
                    (WeaponIconCatalog.FishGunKey, "Assets/_Project/Prefabs/Visuals/FishWaterToy.prefab", new Vector3(12f, -40f, 8f)),
                };
                foreach (var item in items)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(item.prefabPath);
                    if (prefab == null) continue;
                    var inst = Object.Instantiate(prefab, stage.transform);
                    inst.transform.localPosition = Vector3.zero;
                    inst.transform.localRotation = Quaternion.Euler(item.rot);
                    foreach (var mb in inst.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);
                    foreach (var col in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
                    foreach (var t in inst.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                    var renderers = inst.GetComponentsInChildren<Renderer>(true);
                    if (renderers.Length > 0)
                    {
                        var bounds = renderers[0].bounds;
                        foreach (var r in renderers.Skip(1)) bounds.Encapsulate(r.bounds);
                        cam.transform.position = bounds.center + new Vector3(0f, 0f, 5f);
                        cam.transform.LookAt(bounds.center);
                        cam.orthographicSize = Mathf.Max(bounds.extents.x, bounds.extents.y, 0.1f) * 1.28f;
                        RenderIconPng(cam, Path.Combine(folder, item.key + ".png"), 128);
                    }
                    Object.DestroyImmediate(inst);
                }
                GenerateFistIconPng(Path.Combine(folder, WeaponIconCatalog.FistKey + ".png"), 128);
            }
            finally { Object.DestroyImmediate(stage); }
            AssetDatabase.Refresh();
            foreach (var key in new[] { WeaponIconCatalog.FistKey, WeaponIconCatalog.SlipperKey, WeaponIconCatalog.BroomKey, WeaponIconCatalog.FishGunKey })
            {
                var p = folder + "/" + key + ".png";
                var importer = AssetImporter.GetAtPath(p) as TextureImporter;
                if (importer != null)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.alphaIsTransparency = true;
                    importer.mipmapEnabled = false;
                    importer.SaveAndReimport();
                }
            }
        }

        private static void RenderIconPng(Camera cam, string path, int size)
        {
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var prev = RenderTexture.active;
            cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0); tex.Apply();
            RenderTexture.active = prev; cam.targetTexture = null;
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
            Object.DestroyImmediate(tex); rt.Release(); Object.DestroyImmediate(rt);
        }

        private static void GenerateFistIconPng(string path, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var clear = new Color32(0, 0, 0, 0);
            var fill = new Color32(241, 244, 247, 255);
            var shade = new Color32(145, 163, 179, 255);
            var pixels = new Color32[size * size];
            for (var i = 0; i < pixels.Length; i++) pixels[i] = clear;

            void FillRoundedRect(float cx, float cy, float hw, float hh, float r, Color32 col)
            {
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var dx = Mathf.Max(Mathf.Abs(x - cx) - (hw - r), 0f);
                    var dy = Mathf.Max(Mathf.Abs(y - cy) - (hh - r), 0f);
                    if (dx * dx + dy * dy <= r * r) pixels[y * size + x] = col;
                }
            }

            // Stylized geometric closed fist (palm + 4 knuckles + wrapped thumb + wrist cuff)
            FillRoundedRect(64, 52, 34, 24, 12, fill);
            for (var k = 0; k < 4; k++) FillRoundedRect(38 + k * 17, 79, 7.5f, 14, 6, fill);
            FillRoundedRect(32, 54, 11, 18, 7, shade);
            FillRoundedRect(64, 24, 22, 10, 5, shade);
            tex.SetPixels32(pixels); tex.Apply();
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
            Object.DestroyImmediate(tex);
        }
    }
}
#endif
