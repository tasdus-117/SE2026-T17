using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Party Casual FPS and Ping pills aligned immediately left of MATCH MENU. Excluded on UNITY_SERVER.</summary>
    [DisallowMultipleComponent]
    public sealed class PerformanceHudView : MonoBehaviour
    {
        private const float FpsUpdateInterval = 0.5f;
        private const float PingUpdateInterval = 0.75f;
        private const float PillHeight = 48f;
        private const float FpsWidth = 122f;
        private const float PingWidth = 122f;
        private const float PillGap = 10f;
        private const float RightAnchorOffset = -252f; // MatchMenuButton is at -32 with width 210 -> left edge -242, minus 10px gap.
        private const float TopAnchorOffset = -28f;

        private ClientSettingsService settings = null;
        private GameObject container;
        private RectTransform fpsRect;
        private RectTransform pingRect;
        private TMP_Text fpsLabel;
        private TMP_Text pingLabel;
        private Image pingDot;
        private Outline pingOutline;

        private float fpsAccumulatedTime;
        private int fpsAccumulatedFrames;
        private float smoothedFps;
        private int displayedFps = -1;

        private float pingElapsed;
        private int displayedPingMs = int.MinValue;
        private bool displayedPingAvailable;

        public bool FpsVisible => fpsRect != null && fpsRect.gameObject.activeSelf;
        public bool PingVisible => pingRect != null && pingRect.gameObject.activeSelf;
        public string FpsText => fpsLabel != null ? fpsLabel.text : "";
        public string PingText => pingLabel != null ? pingLabel.text : "";
        public RectTransform FpsPillRect => fpsRect;
        public RectTransform PingPillRect => pingRect;

        public static Color PingAccentFor(int pingMs, bool available)
        {
            if (!available || pingMs < 0) return PartyUiTheme.OceanMuted;
            if (pingMs <= 60) return PartyUiTheme.MeadowGreen;
            if (pingMs <= 120) return PartyUiTheme.GoldenAmber;
            return PartyUiTheme.SoftCoral;
        }

        private void OnEnable()
        {
#if UNITY_SERVER
            enabled = false;
            return;
#else
            EnsureWidgets();
            settings = ClientSettingsService.Shared;
            settings.Changed -= RefreshVisibilityAndLayout;
            settings.Changed += RefreshVisibilityAndLayout;
            fpsAccumulatedTime = 0f;
            fpsAccumulatedFrames = 0;
            smoothedFps = 0f;
            displayedFps = -1;
            pingElapsed = PingUpdateInterval;
            displayedPingMs = int.MinValue;
            displayedPingAvailable = false;
            RefreshVisibilityAndLayout();
            UpdateFps(force: true);
            UpdatePing(force: true);
#endif
        }

        private void OnDisable()
        {
            if (settings != null) settings.Changed -= RefreshVisibilityAndLayout;
        }

        private void Update()
        {
#if UNITY_SERVER
            return;
#else
            if (container == null || settings == null) return;
            var wantFps = settings.ShowFps;
            var wantPing = ShouldShowPing();
            if ((fpsRect != null && fpsRect.gameObject.activeSelf != wantFps)
                || (pingRect != null && pingRect.gameObject.activeSelf != wantPing))
                RefreshVisibilityAndLayout();

            if (wantFps) UpdateFps(force: false);
            if (wantPing) UpdatePing(force: false);
#endif
        }

        private bool ShouldShowPing()
            => settings != null && settings.ShowPing && NetworkClient.active;

        public void RefreshVisibilityAndLayout()
        {
#if UNITY_SERVER
            return;
#else
            if (container == null) EnsureWidgets();
            var showFps = settings != null && settings.ShowFps;
            var showPing = ShouldShowPing();
            container.SetActive(showFps || showPing);
            if (fpsRect != null) fpsRect.gameObject.SetActive(showFps);
            if (pingRect != null) pingRect.gameObject.SetActive(showPing);

            // Right-aligned directly left of MATCH MENU: [FPS] [Ping] [MATCH MENU] with zero gap when one is hidden.
            var rightEdge = 0f;
            if (showPing && pingRect != null)
            {
                pingRect.anchoredPosition = new Vector2(rightEdge, 0f);
                rightEdge -= PingWidth + PillGap;
            }
            if (showFps && fpsRect != null)
                fpsRect.anchoredPosition = new Vector2(rightEdge, 0f);
#endif
        }

        private void UpdateFps(bool force)
        {
            var dt = Time.unscaledDeltaTime;
            if (dt > 0f)
            {
                fpsAccumulatedTime += Mathf.Min(dt, 1f);
                fpsAccumulatedFrames++;
            }
            if (!force && fpsAccumulatedTime < FpsUpdateInterval) return;

            var instant = fpsAccumulatedTime > 0.0001f
                ? fpsAccumulatedFrames / fpsAccumulatedTime
                : (dt > 0.0001f ? 1f / dt : 60f);
            smoothedFps = smoothedFps <= 0f ? instant : Mathf.Lerp(smoothedFps, instant, 0.35f);
            fpsAccumulatedTime = 0f;
            fpsAccumulatedFrames = 0;

            var rounded = Mathf.Clamp(Mathf.RoundToInt(smoothedFps), 0, 9999);
            if (rounded == displayedFps) return;
            displayedFps = rounded;
            if (fpsLabel != null) fpsLabel.SetText("{0} FPS", rounded);
        }

        private void UpdatePing(bool force)
        {
            pingElapsed += Time.unscaledDeltaTime;
            if (!force && pingElapsed < PingUpdateInterval) return;
            pingElapsed = 0f;

            var manager = NetworkManager.singleton as ArenaNetworkManager;
            var reconnecting = manager != null && (manager.IsReconnecting || manager.ReconnectFailed);
            var rttSeconds = NetworkTime.rtt;
            var available = NetworkClient.isConnected && !reconnecting && Ballistics.Finite(rttSeconds) && rttSeconds > 0.0001;
            var ms = available ? Mathf.Clamp(Mathf.RoundToInt((float)(rttSeconds * 1000.0)), 1, 9999) : -1;

            if (!force && available == displayedPingAvailable && ms == displayedPingMs) return;
            displayedPingAvailable = available;
            displayedPingMs = ms;

            var accent = PingAccentFor(ms, available);
            if (pingDot != null) pingDot.color = accent;
            if (pingOutline != null) pingOutline.effectColor = available ? accent : PartyUiTheme.WarmNeutralBorder;
            if (pingLabel != null)
            {
                if (available) pingLabel.SetText("{0} ms", ms);
                else pingLabel.SetText("-- ms");
            }
        }

        private void EnsureWidgets()
        {
            if (container != null) return;
            var existing = transform.Find("PerformanceHudContainer");
            if (existing != null) Destroy(existing.gameObject);

            var font = GetComponentInChildren<TMP_Text>(true)?.font;
            container = new GameObject("PerformanceHudContainer", typeof(RectTransform), typeof(CanvasGroup));
            container.transform.SetParent(transform, false);
            var cRect = (RectTransform)container.transform;
            cRect.anchorMin = cRect.anchorMax = cRect.pivot = Vector2.one;
            cRect.anchoredPosition = new Vector2(RightAnchorOffset, TopAnchorOffset);
            cRect.sizeDelta = new Vector2(FpsWidth + PingWidth + PillGap, PillHeight);
            var group = container.GetComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;

            fpsRect = CreatePill(container.transform, "FpsPill", FpsWidth, font, out fpsLabel, out _, out _);
            pingRect = CreatePill(container.transform, "PingPill", PingWidth, font, out pingLabel, out pingDot, out pingOutline, withStatusDot: true);
        }

        private static RectTransform CreatePill(
            Transform parent,
            string name,
            float width,
            TMP_FontAsset font,
            out TMP_Text label,
            out Image dot,
            out Outline outline,
            bool withStatusDot = false)
        {
            var pill = new GameObject(name, typeof(RectTransform), typeof(Image));
            pill.transform.SetParent(parent, false);
            var rect = (RectTransform)pill.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
            rect.sizeDelta = new Vector2(width, PillHeight);

            var img = pill.GetComponent<Image>();
            PartyUiTheme.StylePillSurface(img, PartyUiTheme.WarmCreamPanel);
            img.raycastTarget = false;
            outline = pill.GetComponent<Outline>();

            dot = null;
            if (withStatusDot)
            {
                var dotObj = new GameObject("PingStatusDot", typeof(RectTransform), typeof(Image));
                dotObj.transform.SetParent(pill.transform, false);
                var dRect = (RectTransform)dotObj.transform;
                dRect.anchorMin = dRect.anchorMax = dRect.pivot = new Vector2(0f, 0.5f);
                dRect.anchoredPosition = new Vector2(14f, 0f);
                dRect.sizeDelta = new Vector2(10f, 10f);
                dot = dotObj.GetComponent<Image>();
                dot.sprite = PartyUiTheme.PillSprite;
                dot.type = Image.Type.Sliced;
                dot.color = PartyUiTheme.OceanMuted;
                dot.raycastTarget = false;
            }

            var textObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            textObj.transform.SetParent(pill.transform, false);
            var tRect = (RectTransform)textObj.transform;
            tRect.anchorMin = Vector2.zero;
            tRect.anchorMax = Vector2.one;
            tRect.offsetMin = new Vector2(withStatusDot ? 26f : 8f, 0f);
            tRect.offsetMax = new Vector2(-8f, 0f);
            label = textObj.GetComponent<TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.fontSize = 18f;
            label.fontStyle = FontStyles.Bold;
            label.color = PartyUiTheme.DeepOcean;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Truncate;
            label.raycastTarget = false;
            label.richText = false;
            label.enableAutoSizing = false;
            return rect;
        }
    }
}
