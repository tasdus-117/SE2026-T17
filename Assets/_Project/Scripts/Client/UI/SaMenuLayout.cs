using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Authoritative uGUI layout for the Cinematic Character MainMenu. Used by scene builder and runtime fixtures.</summary>
    public static class SaMenuLayout
    {
        public static void Apply(MainMenuController controller)
        {
            var root = controller.transform;
            var logout = Find(root, "LogoutButton")?.GetComponent<Button>();
            if (logout == null) return;
            var menu = logout.transform.parent;
            var canvas = menu.GetComponent<Image>();
            if (canvas != null) canvas.color = PocketArenaStyle.Background;

            var font = logout.GetComponentInChildren<TMP_Text>(true)?.font;

            // 1. Character presentation stage (right half, behind left gradient for seamless blending)
            var spotlight = Find(root, "CharacterSpotlight");
            if (spotlight != null)
            {
                Anchor(spotlight, 0.44f, 0.12f, 0.98f, 0.92f);
                spotlight.SetAsFirstSibling();
                var image = spotlight.GetComponent<Image>();
                if (image != null) { image.color = Color.clear; image.raycastTarget = false; }
                var caption = spotlight.Find("Caption");
                if (caption != null) caption.gameObject.SetActive(false);
                var artwork = spotlight.Find("CharacterArtwork");
                if (artwork != null) Anchor(artwork, 0.02f, 0.02f, 0.98f, 0.84f);
            }

            // 2. Left-side dark readability gradient over stage
            var gradient = Find(menu, "LeftGradientOverlay");
            if (gradient == null)
            {
                gradient = new GameObject("LeftGradientOverlay", typeof(RectTransform), typeof(RawImage)).transform;
                gradient.SetParent(menu, false);
            }
            Anchor(gradient, 0f, 0.12f, 0.58f, 1f);
            var gradImage = gradient.GetComponent<RawImage>();
            gradImage.texture = PocketArenaStyle.LeftGradient;
            gradImage.color = Color.white;
            gradImage.raycastTarget = false;
            if (spotlight != null) gradient.SetSiblingIndex(spotlight.GetSiblingIndex() + 1);

            // 3. Full-width dark header (Y: 0-12%)
            var header = EnsurePanel(menu, "MenuHeader", PocketArenaStyle.Header);
            Anchor(header, 0f, 0f, 1f, 0.12f);
            var headerBorder = EnsurePanel(header, "HeaderBorder", PocketArenaStyle.Border);
            AnchorPxBottom(headerBorder, 1f);

            var logoMark = EnsurePanel(header, "LogoAccent", PocketArenaStyle.Accent);
            Anchor(logoMark, 0.04f, 0.30f, 0.044f, 0.70f);
            var wordmark = EnsureLabel(header, "HeaderWordmark", "SMALL ARENA", font, 32f, FontStyles.Bold, PocketArenaStyle.Text, TextAlignmentOptions.MidlineLeft);
            wordmark.characterSpacing = 3f;
            Anchor(wordmark.transform, 0.052f, 0.18f, 0.30f, 0.82f);

            var identity = EnsureLabel(header, "HeaderIdentity", "Guest", font, 22f, FontStyles.Bold, PocketArenaStyle.Muted, TextAlignmentOptions.MidlineRight);
            Anchor(identity.transform, 0.65f, 0.22f, 0.85f, 0.78f);

            var settings = Find(root, "SettingsButton")?.GetComponent<Button>();
            if (settings == null)
            {
                settings = Object.Instantiate(logout, menu);
                settings.name = "SettingsButton"; settings.onClick = new Button.ButtonClickedEvent();
            }
            if (Application.isPlaying && settings.onClick.GetPersistentEventCount() == 0) settings.onClick.AddListener(controller.OnSettingsClicked);
            StyleHeaderButton(settings, "Settings", 0.865f, 0.96f);

            // 4. Left cinematic action panel (X: 4-42%, Y: 20-90%)
            var kicker = EnsureLabel(menu, "Kicker", "ENTER THE ARENA", font, 20f, FontStyles.Bold, PocketArenaStyle.Accent, TextAlignmentOptions.MidlineLeft);
            kicker.characterSpacing = 4f;
            Anchor(kicker.transform, 0.04f, 0.20f, 0.40f, 0.245f);

            var title = Find(root, "Title");
            if (title != null)
            {
                Anchor(title, 0.04f, 0.245f, 0.42f, 0.47f);
                var t = title.GetComponent<TMP_Text>();
                if (t != null)
                {
                    t.text = "FIGHT.\nSURVIVE.";
                    t.fontSize = 108f; t.fontStyle = FontStyles.Bold; t.lineSpacing = -16f;
                    t.color = PocketArenaStyle.Text; t.alignment = TextAlignmentOptions.MidlineLeft;
                }
            }

            var subtitle = Find(root, "Subtitle");
            if (subtitle != null)
            {
                Anchor(subtitle, 0.04f, 0.475f, 0.42f, 0.525f);
                var s = subtitle.GetComponent<TMP_Text>();
                if (s != null)
                {
                    s.text = "Five islands. Four players. One arena.";
                    s.fontSize = 25f; s.fontStyle = FontStyles.Normal;
                    s.color = PocketArenaStyle.Muted; s.alignment = TextAlignmentOptions.MidlineLeft;
                }
            }

            // Primary: MULTIPLAYER (Coral-Orange, dominant)
            var multi = Find(root, "MultiplayerButton")?.GetComponent<Button>();
            if (multi != null)
            {
                StyleActionButton(multi, "MULTIPLAYER", 0.04f, 0.555f, 0.385f, 0.665f, true, 36f);
                var strip = EnsurePanel(multi.transform, "AccentStrip", new Color32(255, 224, 212, 220));
                Anchor(strip, 0f, 0f, 0.012f, 1f);
            }

            // Secondary: SINGLE PLAYER (Dark surface)
            var single = Find(root, "SinglePlayerButton")?.GetComponent<Button>();
            if (single != null)
                StyleActionButton(single, "SINGLE PLAYER", 0.04f, 0.69f, 0.385f, 0.78f, false, 30f);

            // Remove legacy Tutorial button if still present in an older scene instance
            var tutorial = Find(root, "TutorialButton");
            if (tutorial != null)
            {
                tutorial.gameObject.SetActive(false);
                if (Application.isPlaying) Object.Destroy(tutorial.gameObject);
                else Object.DestroyImmediate(tutorial.gameObject);
            }

            // Tertiary: Log out (replaces legacy Tutorial slot in the left navigation stack)
            logout.gameObject.SetActive(true);
            logout.interactable = true;
            if (Application.isPlaying && logout.onClick.GetPersistentEventCount() == 0) logout.onClick.AddListener(controller.OnLogoutClicked);
            StyleActionButton(logout, "Log out", 0.04f, 0.805f, 0.385f, 0.878f, false, 26f);

            // 5. Minimal footer (Y: 95-98%)
            var footerLeft = EnsureLabel(menu, "FooterLeft", "SMALL ARENA  ·  FIVE ISLANDS", font, 16f, FontStyles.Normal, PocketArenaStyle.Muted, TextAlignmentOptions.MidlineLeft);
            Anchor(footerLeft.transform, 0.04f, 0.945f, 0.45f, 0.985f);
            var footerRight = EnsureLabel(menu, "FooterRight", "TAB / ARROWS  NAVIGATE   ·   ENTER  SELECT", font, 16f, FontStyles.Normal, PocketArenaStyle.Muted, TextAlignmentOptions.MidlineRight);
            Anchor(footerRight.transform, 0.50f, 0.945f, 0.96f, 0.985f);

            // Clean up legacy hints/badges
            var oldHint = Find(root, "Hint"); if (oldHint != null) oldHint.gameObject.SetActive(false);
            var navigation = Find(root, "NavigationHint"); if (navigation != null) navigation.gameObject.SetActive(false);
            var badge = Find(root, "ArenaModeSummary");
            if (badge != null) { if (Application.isPlaying) Object.Destroy(badge.gameObject); else Object.DestroyImmediate(badge.gameObject); }

            // Ensure header button stays above header background
            settings.transform.SetAsLastSibling();
        }

        private static void StyleActionButton(Button button, string text, float x0, float y0, float x1, float y1, bool primary, float fontSize)
        {
            Anchor(button.transform, x0, y0, x1, y1);
            PocketArenaStyle.SaButton(button, primary);
            PocketArenaStyle.EnsureBorder(button.gameObject, primary ? PocketArenaStyle.AccentHover : PocketArenaStyle.Border);
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                var lRect = label.rectTransform;
                lRect.anchorMin = Vector2.zero; lRect.anchorMax = Vector2.one;
                lRect.offsetMin = Vector2.zero; lRect.offsetMax = Vector2.zero;
                label.text = text;
                label.fontSize = fontSize;
                label.fontStyle = FontStyles.Bold;
                label.characterSpacing = primary ? 2f : 1f;
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.margin = new Vector4(32, 0, 20, 0);
                label.color = primary ? PocketArenaStyle.Ink : PocketArenaStyle.Text;
            }
        }

        private static void StyleHeaderButton(Button button, string text, float x0, float x1)
        {
            Anchor(button.transform, x0, 0.025f, x1, 0.095f);
            PocketArenaStyle.SaButton(button, false);
            PocketArenaStyle.EnsureBorder(button.gameObject, PocketArenaStyle.Border);
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = text;
                label.fontSize = 20f;
                label.fontStyle = FontStyles.Bold;
                label.alignment = TextAlignmentOptions.Center;
                label.margin = Vector4.zero;
                label.color = PocketArenaStyle.Text;
            }
        }

        private static Transform EnsurePanel(Transform parent, string name, Color color)
        {
            var node = parent.Find(name);
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(Image)).transform; node.SetParent(parent, false); }
            var img = node.GetComponent<Image>(); img.sprite = null; img.color = color; img.raycastTarget = false;
            return node;
        }

        private static TMP_Text EnsureLabel(Transform parent, string name, string text, TMP_FontAsset font, float size, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var node = parent.Find(name);
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform; node.SetParent(parent, false); }
            var label = node.GetComponent<TMP_Text>();
            if (font != null) label.font = font;
            label.text = text; label.fontSize = size; label.fontStyle = style; label.color = color;
            label.alignment = align; label.raycastTarget = false; label.richText = false; label.enableAutoSizing = false;
            return label;
        }

        /// <summary>Normalized top-left coordinates (0..1) mapped to Unity bottom-left anchors for resolution-independent scaling.</summary>
        public static void Anchor(Transform target, float left, float top, float right, float bottom)
        {
            var rect = (RectTransform)target;
            rect.anchorMin = new Vector2(left, 1f - bottom);
            rect.anchorMax = new Vector2(right, 1f - top);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private static void AnchorPxBottom(Transform target, float height)
        {
            var rect = (RectTransform)target;
            rect.anchorMin = new Vector2(0f, 0f); rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f); rect.anchoredPosition = Vector2.zero; rect.sizeDelta = new Vector2(0f, height);
        }

        private static Transform Find(Transform root, string name)
        {
            foreach (Transform child in root) { if (child.name == name) return child; var result = Find(child, name); if (result != null) return result; }
            return null;
        }
    }
}
