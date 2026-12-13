using Mirror;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Observer lives on the session root; visible UI exists only during one local load.</summary>
    public sealed class ArenaLoadingOverlay : MonoBehaviour
    {
        private ArenaNetworkManager manager;
        private GameObject canvas;
        public bool IsVisible => canvas != null && canvas.activeInHierarchy;

        public static void Observe(ArenaNetworkManager manager)
        {
            if (manager != null && manager.GetComponent<ArenaLoadingOverlay>() == null)
                manager.gameObject.AddComponent<ArenaLoadingOverlay>();
        }
        private void OnEnable()
        {
            manager = GetComponent<ArenaNetworkManager>();
            manager.ClientArenaLoadStarted += Show;
            manager.ClientArenaLoadFinished += Hide;
            manager.ClientArenaLoadAborted += Hide;
        }
        private void Show()
        {
            if (canvas != null) return;
            canvas = new GameObject("Arena loading overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            DontDestroyOnLoad(canvas);
            var root = canvas.GetComponent<Canvas>();
            root.renderMode = RenderMode.ScreenSpaceOverlay;
            root.sortingOrder = 1000;
            PocketArenaStyle.Scale(canvas.GetComponent<CanvasScaler>());
            var panel = new GameObject("Loading", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(canvas.transform, false);
            var rect = panel.GetComponent<RectTransform>(); rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            panel.GetComponent<Image>().color = PocketArenaStyle.Background;
            var card = new GameObject("LoadingCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(panel.transform, false);
            card.GetComponent<RectTransform>().sizeDelta = new Vector2(680, 180);
            var cardImg = card.GetComponent<Image>();
            cardImg.color = PocketArenaStyle.Surface; cardImg.sprite = PocketArenaStyle.Angular; cardImg.type = Image.Type.Sliced; cardImg.raycastTarget = false;
            PocketArenaStyle.EnsureBorder(card, PocketArenaStyle.Border);
            var bar = new GameObject("AccentBar", typeof(RectTransform), typeof(Image));
            bar.transform.SetParent(card.transform, false);
            var barRect = bar.GetComponent<RectTransform>(); barRect.anchorMin = new Vector2(0, 1); barRect.anchorMax = Vector2.one; barRect.pivot = new Vector2(.5f, 1); barRect.sizeDelta = new Vector2(0, 4);
            bar.GetComponent<Image>().color = PocketArenaStyle.Accent; bar.GetComponent<Image>().raycastTarget = false;
            var label = new GameObject("Status", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(card.transform, false);
            var text = label.GetComponent<TextMeshProUGUI>();
            text.text = "Loading arena...";
            text.fontSize = 42; text.fontStyle = FontStyles.Bold; text.color = PocketArenaStyle.Text; text.raycastTarget = false; text.alignment = TextAlignmentOptions.Center;
            var labelRect = label.GetComponent<RectTransform>(); labelRect.sizeDelta = new Vector2(620, 120);
            canvas.AddComponent<ModalFocus>();
        }
        private void Hide()
        {
            if (canvas == null) return;
            canvas.SetActive(false); Destroy(canvas); canvas = null;
        }
        private void OnDisable()
        {
            if (manager != null)
            {
                manager.ClientArenaLoadStarted -= Show;
                manager.ClientArenaLoadFinished -= Hide;
                manager.ClientArenaLoadAborted -= Hide;
            }
            Hide();
        }
    }
}
