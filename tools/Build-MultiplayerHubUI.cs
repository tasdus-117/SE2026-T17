#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using SmallArena.Client.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SmallArena.Tools
{
    /// <summary>Additive, repeatable upgrade; does not rebuild the network root or existing lobby governance.</summary>
    public static class MultiplayerHubSceneBuilder
    {
        public static void Build()
        {
            var scene = EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainMenu.unity");
            var lobby = Object.FindAnyObjectByType<LobbyRoomView>();
            var canvas = lobby.gameObject; canvas.SetActive(false);
            var serialized = new SerializedObject(lobby);
            var legacy = (GameObject)serialized.FindProperty("connectionPanel").objectReferenceValue;
            var room = ((GameObject)serialized.FindProperty("roomPanel").objectReferenceValue).transform;
            var host = (Button)serialized.FindProperty("hostButton").objectReferenceValue;
            var back = (Button)serialized.FindProperty("backButton").objectReferenceValue;
            // Preserve only the hidden direct-address seam used by legacy automation/debug.
            host.transform.SetParent(legacy.transform, false); back.transform.SetParent(legacy.transform, false);
            foreach (var type in new[] { typeof(MultiplayerHubController), typeof(MultiplayerHubView) })
                foreach (var old in canvas.GetComponents(type)) Object.DestroyImmediate(old);
            var oldPanel = canvas.transform.Find("MultiplayerHub"); if (oldPanel != null) Object.DestroyImmediate(oldPanel.gameObject);
            foreach (var name in new[] { "RoomCodeLabel", "CopyCodeButton" })
            { var old = room.Find(name); if (old != null) Object.DestroyImmediate(old.gameObject); }
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");
            var center = new Vector2(.5f, .5f);
            var hub = OfflineMatchSceneBuilder.Panel("MultiplayerHub", canvas.transform, center, center, Vector2.zero, new Vector2(1520, 910), new Color(.055f,.08f,.12f,.98f));
            Label("HubTitle", hub, font, "MULTIPLAYER HUB", new Vector2(0,390), new Vector2(1400,70), 42);
            var preview = OfflineMatchSceneBuilder.Panel("CharacterPreviewSlot", hub, center, center, new Vector2(-530,30), new Vector2(340,590), new Color(.1f,.14f,.2f));
            Label("PreviewPlaceholder", preview, font, "CHARACTER PREVIEW\nComing soon", Vector2.zero, new Vector2(310,150), 25);
            Label("PublicRoomTitle", hub, font, "PUBLIC LAN ROOMS", new Vector2(100,305), new Vector2(760,55), 25);
            var refresh = Button("RefreshRoomsButton",hub,font,"Refresh",new Vector2(620,305),new Vector2(170,55));
            var viewport = OfflineMatchSceneBuilder.Panel("RoomListViewport",hub,center,center,new Vector2(180,35),new Vector2(1040,470),new Color(.07f,.10f,.15f));
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = OfflineMatchSceneBuilder.Rect("RoomList",viewport,new Vector2(0,1),new Vector2(1,1),Vector2.zero,new Vector2(0,1));
            content.anchorMin = new Vector2(0,1); content.anchorMax = new Vector2(1,1);
            content.pivot = new Vector2(.5f,1);
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing=6; layout.childControlHeight=true; layout.childForceExpandHeight=false;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>(); scroll.viewport=(RectTransform)viewport; scroll.content=content; scroll.horizontal=false; scroll.movementType=ScrollRect.MovementType.Clamped;
            var row = OfflineMatchSceneBuilder.Panel("RoomRowTemplate",content,center,center,Vector2.zero,new Vector2(1020,90),new Color(.12f,.17f,.24f));
            row.gameObject.AddComponent<LayoutElement>().preferredHeight=90;
            var details = Label("Details",row,font,"",new Vector2(-100,0),new Vector2(770,85),23); details.alignment=TextAlignmentOptions.MidlineLeft;
            Button("JoinRoomRowButton",row,font,"Join",new Vector2(430,0),new Vector2(130,60)); row.gameObject.SetActive(false);
            var empty = Label("NoRoomsLabel",viewport,font,"No public rooms found. Host a room or refresh.",Vector2.zero,new Vector2(970,100),25);
            Label("RoomCodePrompt",hub,font,"JOIN BY 6-CHAR ROOM CODE",new Vector2(0,-255),new Vector2(620,45),24);
            var inputRoot = OfflineMatchSceneBuilder.Panel("RoomCodeInput",hub,center,center,new Vector2(-80,-315),new Vector2(360,65),new Color(.12f,.17f,.24f));
            var input=inputRoot.gameObject.AddComponent<TMP_InputField>();
            var inputViewport=OfflineMatchSceneBuilder.Rect("Viewport",inputRoot,center,center,Vector2.zero,new Vector2(330,60)); inputViewport.gameObject.AddComponent<RectMask2D>();
            var text=Label("InputText",inputViewport,font,"",Vector2.zero,new Vector2(320,60),30);
            input.textViewport=inputViewport; input.textComponent=text; input.characterLimit=6; input.richText=false; input.lineType=TMP_InputField.LineType.SingleLine;
            var placeholder=Label("Placeholder",inputViewport,font,"ABC234",Vector2.zero,new Vector2(320,60),30); placeholder.color=Color.gray; input.placeholder=placeholder;
            var join=Button("JoinCodeButton",hub,font,"Join Code",new Vector2(250,-315),new Vector2(240,65));
            host.transform.SetParent(hub,false); ((RectTransform)host.transform).anchoredPosition=new Vector2(-530,-315); ((RectTransform)host.transform).sizeDelta=new Vector2(340,65);
            back.transform.SetParent(hub,false); ((RectTransform)back.transform).anchoredPosition=new Vector2(570,-315); ((RectTransform)back.transform).sizeDelta=new Vector2(250,65);
            var status=Label("HubStatus",hub,font,"",new Vector2(0,-400),new Vector2(1400,70),24);
            var code=Label("RoomCodeLabel",room,font,"",new Vector2(-95,195),new Vector2(410,50),27);
            var copy=Button("CopyCodeButton",room,font,"Copy Code",new Vector2(220,195),new Vector2(180,48));
            var slots = room.Find("PlayerSlots") as RectTransform;
            if (slots != null)
            {
                slots.anchoredPosition = new Vector2(0,25); slots.sizeDelta = new Vector2(600,240);
                for (var i=0;i<slots.childCount;i++)
                {
                    var rowRect=(RectTransform)slots.GetChild(i); rowRect.anchoredPosition=new Vector2(0,90-i*60); rowRect.sizeDelta=new Vector2(590,52);
                    foreach(var label in rowRect.GetComponentsInChildren<TextMeshProUGUI>()) label.rectTransform.sizeDelta=new Vector2(label.rectTransform.sizeDelta.x,52);
                }
            }
            Bind(lobby,"roomCodeText",code); Bind(lobby,"copyCodeButton",copy); Bind(lobby,"copyCodeLabel",copy.GetComponentInChildren<TextMeshProUGUI>());
            var view=canvas.AddComponent<MultiplayerHubView>();
            Bind(view,"panel",hub.gameObject); Bind(view,"roomCodeInput",input); Bind(view,"hostButton",host); Bind(view,"joinCodeButton",join); Bind(view,"refreshButton",refresh);
            Bind(view,"statusText",status); Bind(view,"emptyText",empty); Bind(view,"roomList",content); Bind(view,"characterPreviewSlot",preview); Bind(view,"rowTemplate",row.gameObject);
            PocketArenaUIBuilder.ConfigureRoomList(view);
            canvas.AddComponent<MultiplayerHubController>();
            var errorPanel = serialized.FindProperty("errorPanel").objectReferenceValue as GameObject;
            if (errorPanel != null) errorPanel.transform.SetAsLastSibling();
            legacy.name="LegacyDirectConnectionPanel"; legacy.SetActive(false); hub.gameObject.SetActive(false);
            room.gameObject.SetActive(false);
            ((GameObject)serialized.FindProperty("menuCard").objectReferenceValue).SetActive(true);
            canvas.SetActive(true);
            if(!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Cannot save Multiplayer Hub scene.");
            AssetDatabase.SaveAssets();
            PocketArenaUIBuilder.Build();
            // Unity writes trailing spaces for empty YAML values; keep regenerated assets diff-clean.
            var lines = Array.ConvertAll(File.ReadAllLines(scene.path), line => line.TrimEnd(' ', '\t'));
            File.WriteAllText(scene.path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        }
        private static TextMeshProUGUI Label(string name,Transform parent,TMP_FontAsset font,string value,Vector2 position,Vector2 size,float fontSize)
        {
            var text=OfflineMatchSceneBuilder.Text(name,parent,font,value,fontSize,Color.white,new Vector2(.5f,.5f),new Vector2(.5f,.5f),position,size);
            text.alignment=TextAlignmentOptions.Center; text.raycastTarget=false; text.richText=false; return text;
        }
        private static Button Button(string name,Transform parent,TMP_FontAsset font,string value,Vector2 position,Vector2 size)
            => OfflineMatchSceneBuilder.CreateButton(name,parent,font,value,position,size,new Color(.18f,.3f,.42f));
        private static void Bind(Object owner,string field,Object value)
        {
            var serialized=new SerializedObject(owner); serialized.FindProperty(field).objectReferenceValue=value; serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
#endif
