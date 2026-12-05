using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Session-root observer: composed by the normal lobby UI, also survives arena scene changes.</summary>
    [DisallowMultipleComponent]
    public sealed class ReconnectOverlay : MonoBehaviour
    {
        private ArenaNetworkManager manager;
        private GameObject canvas;
        private TMP_Text status;
        private Button retry;
        public bool IsVisible => canvas != null && canvas.activeSelf;
        public static void Observe(ArenaNetworkManager manager)
        {
            if (manager != null && manager.GetComponent<ReconnectOverlay>() == null)
                manager.gameObject.AddComponent<ReconnectOverlay>();
        }
        private void OnEnable()
        {
            manager = GetComponent<ArenaNetworkManager>();
            manager.ClientReconnectChanged += Refresh;
            Refresh();
        }
        private void Refresh()
        {
            var visible = manager.IsReconnecting || manager.ReconnectFailed;
            if (visible && canvas == null) Create();
            if (canvas != null) canvas.SetActive(visible);
            if (visible) SceneNavigation.ShowMenuCursor();
            // Existing menu/aim cursor policy owns restoration when the overlay hides.
        }
        private void Update()
        {
            if (!IsVisible) return;
            SceneNavigation.ShowMenuCursor();
            status.text = manager.ReconnectStatus + (manager.IsReconnecting ? $"\n{manager.ReconnectRemaining:F1}s remaining" : "");
            retry.interactable = manager.IsReconnecting && !Mirror.NetworkClient.active;
        }
        private void Create()
        {
            canvas = new GameObject("Reconnect overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.transform.SetParent(transform, false);
            var root = canvas.GetComponent<Canvas>(); root.renderMode = RenderMode.ScreenSpaceOverlay; root.sortingOrder = 1100;
            PocketArenaStyle.Scale(canvas.GetComponent<CanvasScaler>());
            var dimmer = new GameObject("Input blocker", typeof(RectTransform), typeof(Image)); dimmer.transform.SetParent(canvas.transform, false);
            var dimmerRect = dimmer.GetComponent<RectTransform>(); dimmerRect.anchorMin = Vector2.zero; dimmerRect.anchorMax = Vector2.one; dimmerRect.offsetMin = dimmerRect.offsetMax = Vector2.zero;
            dimmer.GetComponent<Image>().color = new Color(.04f, .07f, .10f, .97f);
            var panel = new GameObject("Reconnect", typeof(RectTransform), typeof(Image)); panel.transform.SetParent(canvas.transform, false);
            panel.GetComponent<RectTransform>().sizeDelta = new Vector2(1000, 440);
            panel.GetComponent<Image>().color = PocketArenaStyle.Surface;
            panel.GetComponent<Image>().sprite = PocketArenaStyle.Rounded; panel.GetComponent<Image>().type = Image.Type.Sliced;
            status = Label(panel.transform, "Status", new Vector2(0, 70), new Vector2(900, 210));
            retry = Action(panel.transform, "Retry Now", new Vector2(-210, -120));
            PocketArenaStyle.Button(retry, true);
            retry.onClick.AddListener(manager.RetryReconnectNow);
            Action(panel.transform, "Leave Match", new Vector2(210, -120)).onClick.AddListener(manager.CancelReconnect);
            canvas.AddComponent<ModalFocus>();
        }
        private static TMP_Text Label(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)); obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>(); rect.anchoredPosition = position; rect.sizeDelta = size;
            var text = obj.GetComponent<TextMeshProUGUI>(); text.fontSize = 32; text.color = PocketArenaStyle.Text; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
            return text;
        }
        private static Button Action(Transform parent, string title, Vector2 position)
        {
            var obj = new GameObject(title, typeof(RectTransform), typeof(Image), typeof(Button)); obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>(); rect.anchoredPosition = position; rect.sizeDelta = new Vector2(360, 84);
            Label(obj.transform, title, Vector2.zero, rect.sizeDelta).text = title;
            var button = obj.GetComponent<Button>(); PocketArenaStyle.Button(button); return button;
        }
        private void OnDisable()
        {
            if (manager != null) manager.ClientReconnectChanged -= Refresh;
            if (canvas != null) Destroy(canvas);
            canvas = null;
        }
    }
}
