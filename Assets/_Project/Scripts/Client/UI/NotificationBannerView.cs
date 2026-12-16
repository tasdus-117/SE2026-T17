using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    public enum NotificationSeverity { Success, Info, Warning, Error }

    /// <summary>Unified non-blocking Party Casual toast/banner presenter with deduplication and secret sanitization.</summary>
    public sealed class NotificationBannerView : MonoBehaviour
    {
        private const int MaxVisibleToasts = 3;
        private const float FadeInDuration = 0.16f;
        private const float FadeOutDuration = 0.22f;
        private const int MaxMessageLength = 180;

        // Notifications are presentation, not a security boundary. Callers should pass safe text; this catches common accidental credential forwarding.
        private static readonly Regex StackTracePattern = new Regex(
            @"(?is)\r?\n\s*(?:at\s+[^\r\n]+|---\s*end of stack trace[^\r\n]*|in\s+[^\r\n]+\.cs:line\s*\d+).*$",
            RegexOptions.Compiled);
        private static readonly Regex SecretPattern = new Regex(
            @"(?i)([""']?(?:access[_-]?token|refresh[_-]?token|token|password|passphrase|secret|authorization|api[_-]?key)[""']?\s*[:=]\s*)(""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|[^\r\n,}\]]+)",
            RegexOptions.Compiled);
        private static readonly Regex BearerPattern = new Regex(@"(?im)\bbearer\s+[^\r\n,;]+", RegexOptions.Compiled);

        private sealed class ToastEntry
        {
            public NotificationSeverity Severity;
            public string Message;
            public float Remaining;
            public float Elapsed;
            public GameObject Root;
            public CanvasGroup Group;
            public RectTransform Rect;
        }

        public static NotificationBannerView Instance { get; private set; }

        private readonly List<ToastEntry> entries = new List<ToastEntry>(MaxVisibleToasts + 1);
        private RectTransform stackRoot;

        public int ActiveCount => entries.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatic() => Instance = null;

        public static string SanitizeMessage(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var text = raw.Trim();
            text = StackTracePattern.Replace(text, "").Trim();
            text = SecretPattern.Replace(text, "[redacted]");
            text = BearerPattern.Replace(text, "Bearer [redacted]");
            text = text.Replace("\r\n", " ").Replace('\n', ' ').Trim();
            if (text.Length > MaxMessageLength) text = text.Substring(0, MaxMessageLength).TrimEnd();
            return text;
        }

        public static bool Show(NotificationSeverity severity, string message, float durationSeconds = 4f)
        {
#if UNITY_SERVER
            return false;
#else
            var clean = SanitizeMessage(message);
            if (string.IsNullOrEmpty(clean)) return false;
            var host = EnsureInstance();
            if (host == null) return false;
            return host.Enqueue(severity, clean, Mathf.Clamp(durationSeconds, 1.5f, 12f));
#endif
        }

        public static void ClearAll()
        {
            if (Instance == null) return;
            Instance.ClearEntries();
        }

        public bool ContainsMessage(NotificationSeverity severity, string substring)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].Severity == severity && entries[i].Message.IndexOf(substring, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static NotificationBannerView EnsureInstance()
        {
            if (Instance != null) return Instance;
            var rootObj = new GameObject(
                "NotificationBannerOverlay",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler));
            DontDestroyOnLoad(rootObj);
            var canvas = rootObj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1025;
            PocketArenaStyle.Scale(rootObj.GetComponent<CanvasScaler>());

            var group = rootObj.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;

            var view = rootObj.AddComponent<NotificationBannerView>();
            view.BuildStackRoot();
            Instance = view;
            return view;
        }

        private void BuildStackRoot()
        {
            var stackObj = new GameObject("ToastStack", typeof(RectTransform));
            stackObj.transform.SetParent(transform, false);
            stackRoot = (RectTransform)stackObj.transform;
            stackRoot.anchorMin = new Vector2(0.5f, 1f);
            stackRoot.anchorMax = new Vector2(0.5f, 1f);
            stackRoot.pivot = new Vector2(0.5f, 1f);
            stackRoot.anchoredPosition = new Vector2(0f, -24f);
            stackRoot.sizeDelta = new Vector2(520f, 300f);
        }

        private bool Enqueue(NotificationSeverity severity, string cleanMessage, float duration)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].Severity == severity && string.Equals(entries[i].Message, cleanMessage, StringComparison.Ordinal))
                {
                    entries[i].Remaining = Mathf.Max(entries[i].Remaining, duration);
                    return false;
                }
            }

            if (entries.Count >= MaxVisibleToasts)
                RemoveAt(0);

            var entry = CreateToast(severity, cleanMessage, duration);
            entries.Add(entry);
            LayoutStack();
            return true;
        }

        private ToastEntry CreateToast(NotificationSeverity severity, string message, float duration)
        {
            var card = new GameObject("NotificationToast_" + severity, typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            card.transform.SetParent(stackRoot, false);
            var rect = (RectTransform)card.transform;
            rect.anchorMin = new Vector2(0.5f, 1f);
            rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(500f, 76f);

            var accent = AccentFor(severity);
            var cardImg = card.GetComponent<Image>();
            PartyUiTheme.StyleCard(cardImg, PartyUiTheme.WarmCream);
            cardImg.raycastTarget = false;
            PartyUiTheme.EnsureOutline(card, accent, new Vector2(1.5f, -1.5f));

            var bar = new GameObject("AccentBar", typeof(RectTransform), typeof(Image));
            bar.transform.SetParent(card.transform, false);
            var barRect = (RectTransform)bar.transform;
            barRect.anchorMin = new Vector2(0f, 0.14f);
            barRect.anchorMax = new Vector2(0f, 0.86f);
            barRect.pivot = new Vector2(0f, 0.5f);
            barRect.anchoredPosition = new Vector2(10f, 0f);
            barRect.sizeDelta = new Vector2(8f, 0f);
            var barImg = bar.GetComponent<Image>();
            barImg.sprite = PartyUiTheme.PillSprite;
            barImg.type = Image.Type.Sliced;
            barImg.color = accent;
            barImg.raycastTarget = false;

            var badgeObj = new GameObject("SeverityBadge", typeof(RectTransform), typeof(Image));
            badgeObj.transform.SetParent(card.transform, false);
            SaMenuLayout.Anchor(badgeObj.transform, 0.055f, 0.22f, 0.245f, 0.78f);
            var badgeImg = badgeObj.GetComponent<Image>();
            badgeImg.sprite = PartyUiTheme.PillSprite;
            badgeImg.type = Image.Type.Sliced;
            badgeImg.color = accent;
            badgeImg.raycastTarget = false;

            var badgeText = CreateLabel(badgeObj.transform, "SeverityLabel", TagFor(severity), 13f, FontStyles.Bold,
                TagTextColorFor(severity), TextAlignmentOptions.Center);
            var btRect = badgeText.rectTransform;
            btRect.anchorMin = Vector2.zero;
            btRect.anchorMax = Vector2.one;
            btRect.offsetMin = btRect.offsetMax = Vector2.zero;

            var body = CreateLabel(card.transform, "Message", message, 17f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft);
            body.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(body.transform, 0.27f, 0.10f, 0.96f, 0.90f);

            var group = card.GetComponent<CanvasGroup>();
            group.alpha = Application.isPlaying ? 0.01f : 1f;
            group.interactable = false;
            group.blocksRaycasts = false;

            return new ToastEntry
            {
                Severity = severity,
                Message = message,
                Remaining = duration,
                Elapsed = 0f,
                Root = card,
                Group = group,
                Rect = rect
            };
        }

        private void LayoutStack()
        {
            var y = 0f;
            for (var i = 0; i < entries.Count; i++)
            {
                entries[i].Rect.anchoredPosition = new Vector2(0f, -y);
                y += entries[i].Rect.sizeDelta.y + 10f;
            }
        }

        private void Update()
        {
            if (entries.Count == 0) return;
            var dt = Time.unscaledDeltaTime;
            var changed = false;
            for (var i = entries.Count - 1; i >= 0; i--)
            {
                var e = entries[i];
                e.Elapsed += dt;
                e.Remaining -= dt;
                if (e.Remaining <= 0f)
                {
                    RemoveAt(i);
                    changed = true;
                    continue;
                }
                if (e.Group != null)
                {
                    var fadeIn = Mathf.Clamp01(e.Elapsed / FadeInDuration);
                    var fadeOut = e.Remaining < FadeOutDuration ? Mathf.Clamp01(e.Remaining / FadeOutDuration) : 1f;
                    e.Group.alpha = Mathf.Min(fadeIn, fadeOut);
                }
            }
            if (changed) LayoutStack();
        }

        private void RemoveAt(int index)
        {
            var entry = entries[index];
            entries.RemoveAt(index);
            if (entry.Root != null) Destroy(entry.Root);
        }

        private void ClearEntries()
        {
            for (var i = entries.Count - 1; i >= 0; i--)
                if (entries[i].Root != null) Destroy(entries[i].Root);
            entries.Clear();
        }

        private static Color AccentFor(NotificationSeverity severity)
        {
            switch (severity)
            {
                case NotificationSeverity.Success: return PartyUiTheme.MeadowGreen;
                case NotificationSeverity.Warning: return PartyUiTheme.GoldenAmber;
                case NotificationSeverity.Error: return PartyUiTheme.SoftCoral;
                default: return PartyUiTheme.DeepOcean;
            }
        }

        private static string TagFor(NotificationSeverity severity)
        {
            switch (severity)
            {
                case NotificationSeverity.Success: return "SUCCESS";
                case NotificationSeverity.Warning: return "WARNING";
                case NotificationSeverity.Error: return "ERROR";
                default: return "INFO";
            }
        }

        private static Color TagTextColorFor(NotificationSeverity severity)
        {
            return severity == NotificationSeverity.Warning ? PartyUiTheme.DeepOcean : PartyUiTheme.SurfaceHighlight;
        }

        private static TMP_Text CreateLabel(Transform parent, string name, string text, float fontSize, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            obj.transform.SetParent(parent, false);
            var label = obj.GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = fontSize;
            label.fontStyle = style;
            label.color = color;
            label.alignment = align;
            label.raycastTarget = false;
            label.richText = false;
            label.enableAutoSizing = false;
            return label;
        }

        private void OnDestroy()
        {
            ClearEntries();
            if (ReferenceEquals(Instance, this)) Instance = null;
        }
    }
}
