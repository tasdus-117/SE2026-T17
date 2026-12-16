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
        private RectTransform progressIndicator;
        private float progressPhase;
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
            card.GetComponent<RectTransform>().sizeDelta = new Vector2(680, 220);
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
            text.fontSize = 36; text.fontStyle = FontStyles.Bold; text.color = PartyUiTheme.DeepOcean; text.raycastTarget = false; text.alignment = TextAlignmentOptions.Center;
            SaMenuLayout.Anchor(label.transform, 0.06f, 0.14f, 0.94f, 0.44f);
            var subObj = new GameObject("Subtitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            subObj.transform.SetParent(card.transform, false);
            var sub = subObj.GetComponent<TextMeshProUGUI>();
            sub.text = "Syncing arena and players...";
            sub.fontSize = 18; sub.fontStyle = FontStyles.Normal; sub.color = PartyUiTheme.OceanMuted; sub.raycastTarget = false; sub.alignment = TextAlignmentOptions.Center;
            SaMenuLayout.Anchor(subObj.transform, 0.08f, 0.45f, 0.92f, 0.65f);
            var track = new GameObject("ProgressTrack", typeof(RectTransform), typeof(Image));
            track.transform.SetParent(card.transform, false);
            SaMenuLayout.Anchor(track.transform, 0.12f, 0.72f, 0.88f, 0.82f);
            var trackImg = track.GetComponent<Image>();
            trackImg.sprite = PartyUiTheme.PillSprite; trackImg.type = Image.Type.Sliced; trackImg.color = PartyUiTheme.WarmNeutral; trackImg.raycastTarget = false;
            var indicator = new GameObject("ProgressIndicator", typeof(RectTransform), typeof(Image));
            indicator.transform.SetParent(track.transform, false);
            progressIndicator = (RectTransform)indicator.transform;
            progressIndicator.anchorMin = new Vector2(0f, 0.12f); progressIndicator.anchorMax = new Vector2(0.32f, 0.88f);
            progressIndicator.offsetMin = progressIndicator.offsetMax = Vector2.zero;
            var indImg = indicator.GetComponent<Image>();
            indImg.sprite = PartyUiTheme.PillSprite; indImg.type = Image.Type.Sliced; indImg.color = PartyUiTheme.MeadowGreen; indImg.raycastTarget = false;
            progressPhase = 0f;
            canvas.AddComponent<ModalFocus>();
        }
        private void Update()
        {
            if (progressIndicator == null || !IsVisible) return;
            progressPhase = (progressPhase + Time.unscaledDeltaTime * 0.85f) % 1f;
            var t = Mathf.PingPong(progressPhase * 2f, 1f);
            var start = t * 0.68f;
            progressIndicator.anchorMin = new Vector2(start, 0.12f);
            progressIndicator.anchorMax = new Vector2(start + 0.32f, 0.88f);
        }
        private void Hide()
        {
            progressIndicator = null;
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
