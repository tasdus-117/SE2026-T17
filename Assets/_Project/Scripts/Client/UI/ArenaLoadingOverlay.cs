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
            panel.GetComponent<Image>().color = new Color(37f / 255f, 61f / 255f, 96f / 255f, 0.72f);
            var card = new GameObject("LoadingCard", typeof(RectTransform), typeof(Image));
            card.transform.SetParent(panel.transform, false);
            card.GetComponent<RectTransform>().sizeDelta = new Vector2(680, 190);
            var cardImg = card.GetComponent<Image>();
            PartyUiTheme.StyleCard(cardImg, PartyUiTheme.WarmCream);
            cardImg.raycastTarget = false;
            var bar = new GameObject("AccentBar", typeof(RectTransform), typeof(Image));
            bar.transform.SetParent(card.transform, false);
            var barRect = bar.GetComponent<RectTransform>(); barRect.anchorMin = new Vector2(0.04f, 1); barRect.anchorMax = new Vector2(0.96f, 1); barRect.pivot = new Vector2(.5f, 1); barRect.sizeDelta = new Vector2(0, 6);
            bar.GetComponent<Image>().color = PartyUiTheme.MeadowGreen; bar.GetComponent<Image>().raycastTarget = false;
            var label = new GameObject("Status", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(card.transform, false);
            var text = label.GetComponent<TextMeshProUGUI>();
            text.text = "Loading arena...";
            text.fontSize = 40; text.fontStyle = FontStyles.Bold; text.color = PartyUiTheme.DeepOcean; text.raycastTarget = false; text.alignment = TextAlignmentOptions.Center;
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
