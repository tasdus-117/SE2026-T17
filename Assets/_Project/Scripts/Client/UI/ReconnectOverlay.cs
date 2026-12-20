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
        private const float ReconnectWindowSeconds = 15f;
        private ArenaNetworkManager manager;
        private GameObject canvas;
        private TMP_Text title;
        private TMP_Text status;
        private Image accentBar;
        private GameObject progressTrack;
        private RectTransform progressFill;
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
            var reconnecting = manager.IsReconnecting;
            if (title != null) title.text = reconnecting ? "RECONNECTING..." : "CONNECTION LOST";
            if (accentBar != null) accentBar.color = reconnecting ? PartyUiTheme.GoldenAmber : PartyUiTheme.SoftCoral;
            var statusMsg = string.IsNullOrWhiteSpace(manager.ReconnectStatus)
                ? (reconnecting ? "Reconnecting to match..." : "Connection to the match was lost. Leave match to return to Main Menu.")
                : manager.ReconnectStatus;
            status.text = statusMsg + (reconnecting ? $"\n{manager.ReconnectRemaining:F1}s remaining" : "");
            if (progressTrack != null) progressTrack.SetActive(reconnecting);
            if (reconnecting && progressFill != null)
            {
                var ratio = Mathf.Clamp01((float)manager.ReconnectRemaining / ReconnectWindowSeconds);
                progressFill.anchorMax = new Vector2(ratio, 0.88f);
            }
            retry.interactable = reconnecting && !Mirror.NetworkClient.active;
        }
        private void Create()
        {
            canvas = new GameObject("Reconnect overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.transform.SetParent(transform, false);
            var root = canvas.GetComponent<Canvas>(); root.renderMode = RenderMode.ScreenSpaceOverlay; root.sortingOrder = 1100;
            PocketArenaStyle.Scale(canvas.GetComponent<CanvasScaler>());
            var dimmer = new GameObject("Input blocker", typeof(RectTransform), typeof(Image)); dimmer.transform.SetParent(canvas.transform, false);
            var dimmerRect = dimmer.GetComponent<RectTransform>(); dimmerRect.anchorMin = Vector2.zero; dimmerRect.anchorMax = Vector2.one; dimmerRect.offsetMin = dimmerRect.offsetMax = Vector2.zero;
            dimmer.GetComponent<Image>().color = new Color(37f / 255f, 61f / 255f, 96f / 255f, 0.72f);
            var panel = new GameObject("Reconnect", typeof(RectTransform), typeof(Image)); panel.transform.SetParent(canvas.transform, false);
            panel.GetComponent<RectTransform>().sizeDelta = new Vector2(860, 420);
            PartyUiTheme.StyleCard(panel.GetComponent<Image>(), PartyUiTheme.WarmCream);
            var bar = new GameObject("AccentBar", typeof(RectTransform), typeof(Image)); bar.transform.SetParent(panel.transform, false);
            var barRect = bar.GetComponent<RectTransform>(); barRect.anchorMin = new Vector2(0.04f, 1); barRect.anchorMax = new Vector2(0.96f, 1); barRect.pivot = new Vector2(.5f, 1); barRect.sizeDelta = new Vector2(0, 6);
            accentBar = bar.GetComponent<Image>(); accentBar.color = PartyUiTheme.GoldenAmber; accentBar.raycastTarget = false;
            title = Label(panel.transform, "Title", new Vector2(0, 142), new Vector2(780, 52));
            title.text = "RECONNECTING..."; title.fontSize = 32;
            status = Label(panel.transform, "Status", new Vector2(0, 44), new Vector2(780, 128));
            status.fontSize = 23; status.fontStyle = FontStyles.Normal; status.color = PartyUiTheme.OceanMuted;
            status.textWrappingMode = TextWrappingModes.Normal;
            progressTrack = new GameObject("ProgressTrack", typeof(RectTransform), typeof(Image));
            progressTrack.transform.SetParent(panel.transform, false);
            var ptRect = (RectTransform)progressTrack.transform;
            ptRect.anchoredPosition = new Vector2(0, -34); ptRect.sizeDelta = new Vector2(680, 18);
            var ptImg = progressTrack.GetComponent<Image>();
            ptImg.sprite = PartyUiTheme.PillSprite; ptImg.type = Image.Type.Sliced; ptImg.color = PartyUiTheme.WarmNeutral; ptImg.raycastTarget = false;
            var fillObj = new GameObject("ProgressFill", typeof(RectTransform), typeof(Image));
            fillObj.transform.SetParent(progressTrack.transform, false);
            progressFill = (RectTransform)fillObj.transform;
            progressFill.anchorMin = new Vector2(0f, 0.12f); progressFill.anchorMax = new Vector2(1f, 0.88f);
            progressFill.offsetMin = progressFill.offsetMax = Vector2.zero;
            var fillImg = fillObj.GetComponent<Image>();
            fillImg.sprite = PartyUiTheme.PillSprite; fillImg.type = Image.Type.Sliced; fillImg.color = PartyUiTheme.GoldenAmber; fillImg.raycastTarget = false;
            retry = Action(panel.transform, "Retry Now", new Vector2(-190, -125));
            PartyUiTheme.StylePrimaryButton(retry, "RETRY NOW", 23f);
            CenterLabel(retry, PartyUiTheme.DeepOcean);
            retry.onClick.AddListener(manager.RetryReconnectNow);
            var leave = Action(panel.transform, "Leave Match", new Vector2(190, -125));
            PartyUiTheme.StyleDangerButton(leave, "LEAVE MATCH", 23f);
            CenterLabel(leave, PartyUiTheme.SurfaceHighlight);
            leave.onClick.AddListener(manager.CancelReconnect);
            canvas.AddComponent<ModalFocus>();
        }
        private static TMP_Text Label(Transform parent, string name, Vector2 position, Vector2 size)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)); obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>(); rect.anchoredPosition = position; rect.sizeDelta = size;
            var text = obj.GetComponent<TextMeshProUGUI>(); text.fontSize = 28; text.fontStyle = FontStyles.Bold; text.color = PartyUiTheme.DeepOcean; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
            return text;
        }
        private static Button Action(Transform parent, string title, Vector2 position)
        {
            var obj = new GameObject(title, typeof(RectTransform), typeof(Image), typeof(Button)); obj.transform.SetParent(parent, false);
            var rect = obj.GetComponent<RectTransform>(); rect.anchoredPosition = position; rect.sizeDelta = new Vector2(340, 76);
            Label(obj.transform, title, Vector2.zero, rect.sizeDelta).text = title;
            var button = obj.GetComponent<Button>();
            (button.GetComponent<SaRoomCard>() ?? button.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
            ClientAudioController.RegisterButton(button);
            return button;
        }
        private static void CenterLabel(Button button, Color color)
        {
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;
            label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; label.color = color;
        }
        private void OnDisable()
        {
            if (manager != null) manager.ClientReconnectChanged -= Refresh;
            if (canvas != null) Destroy(canvas);
            canvas = null;
        }
    }
}
