using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Authoritative uGUI layout for Concept A (Cinematic Character Showcase) MainMenu using PartyUiTheme.</summary>
    public static class SaMenuLayout
    {
        public static Button Apply(MainMenuController controller)
        {
            var root = controller.transform;
            var logout = Find(root, "LogoutButton")?.GetComponent<Button>();
            if (logout == null) return null;
            var menu = logout.transform.parent;
            var canvas = menu.GetComponent<Image>();
            if (canvas != null) { canvas.color = Color.clear; canvas.raycastTarget = false; }

            var font = logout.GetComponentInChildren<TMP_Text>(true)?.font;

            // 1. Right-side 3D character showcase region (transparent; legacy RawImage hidden in favour of direct 3D stage).
            var spotlight = Find(root, "CharacterSpotlight");
            if (spotlight != null)
            {
                Anchor(spotlight, 0.44f, 0.12f, 0.96f, 0.92f);
                spotlight.SetAsFirstSibling();
                var image = spotlight.GetComponent<Image>();
                if (image != null) { image.color = Color.clear; image.raycastTarget = false; }
                var caption = spotlight.Find("Caption");
                if (caption != null) caption.gameObject.SetActive(false);
                var artwork = spotlight.Find("CharacterArtwork");
                if (artwork != null) artwork.gameObject.SetActive(false);
            }

            // Stable responsive UI anchor below the primary Mint Bean character for MainMenuProfileView nameplate.
            var nameplateAnchor = EnsureTransparentRect(menu, "NameplateAnchor");
            Anchor(nameplateAnchor, 0.56f, 0.81f, 0.86f, 0.94f);

            // Hide legacy dark gradient overlay so the live 3D 5-island backdrop renders cleanly.
            var gradient = Find(menu, "LeftGradientOverlay");
            if (gradient != null) gradient.gameObject.SetActive(false);

            // 2. Transparent top header bar with Warm Cream brand pill (left) and identity + Settings pill (upper-right).
            var header = EnsurePanel(menu, "MenuHeader", Color.clear);
            Anchor(header, 0f, 0f, 1f, 0.12f);
            var headerBorder = EnsurePanel(header, "HeaderBorder", Color.clear);
            AnchorPxBottom(headerBorder, 1f);
            var logoMark = EnsurePanel(header, "LogoAccent", Color.clear);
            Anchor(logoMark, 0f, 0f, 0f, 0f);

            var brandPill = EnsurePanel(header, "BrandPill", PartyUiTheme.WarmCreamPanel);
            Anchor(brandPill, 0.04f, 0.24f, 0.30f, 0.78f);
            PartyUiTheme.StylePillSurface(brandPill.GetComponent<Image>());
            var wordmark = EnsureLabel(header, "HeaderWordmark", "SMALL ARENA  •  5 ISLANDS", font, 20f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
            wordmark.characterSpacing = 1.5f;
            Anchor(wordmark.transform, 0.045f, 0.24f, 0.295f, 0.78f);
            wordmark.transform.SetAsLastSibling();

            var identityPill = EnsurePanel(header, "IdentityPill", PartyUiTheme.WarmCreamPanel);
            Anchor(identityPill, 0.67f, 0.24f, 0.85f, 0.78f);
            PartyUiTheme.StylePillSurface(identityPill.GetComponent<Image>());
            var identity = EnsureLabel(header, "HeaderIdentity", "SIGN IN", font, 19f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
            Anchor(identity.transform, 0.675f, 0.24f, 0.845f, 0.78f);
            identity.transform.SetAsLastSibling();

            // Settings exclusively in upper-right corner (never duplicated inside navigation card).
            var settings = Find(root, "SettingsButton")?.GetComponent<Button>();
            if (settings == null)
            {
                settings = Object.Instantiate(logout, menu);
                settings.name = "SettingsButton";
                settings.onClick = new Button.ButtonClickedEvent();
            }
            if (Application.isPlaying && settings.onClick.GetPersistentEventCount() == 0) settings.onClick.AddListener(controller.OnSettingsClicked);
            Anchor(settings.transform, 0.86f, 0.029f, 0.96f, 0.094f);
            PartyUiTheme.StylePillButton(settings, "Settings", 19f);

            // 3. Left Warm Cream navigation card (Concept A: X 4%..38%, Y 14%..88%).
            var navCard = EnsurePanel(menu, "NavigationCard", PartyUiTheme.WarmCreamPanel);
            Anchor(navCard, 0.04f, 0.145f, 0.38f, 0.885f);
            PartyUiTheme.StyleCard(navCard.GetComponent<Image>());
            if (spotlight != null) navCard.SetSiblingIndex(spotlight.GetSiblingIndex() + 1);

            var kicker = EnsureLabel(menu, "Kicker", "FIVE ISLANDS  •  FOUR PLAYERS", font, 15f, FontStyles.Bold, PartyUiTheme.OceanMuted, TextAlignmentOptions.MidlineLeft);
            kicker.characterSpacing = 2.2f;
            Anchor(kicker.transform, 0.068f, 0.175f, 0.352f, 0.21f);

            var title = Find(root, "Title");
            if (title != null)
            {
                Anchor(title, 0.068f, 0.21f, 0.352f, 0.295f);
                var t = title.GetComponent<TMP_Text>();
                if (t != null)
                {
                    t.text = "SMALL ARENA";
                    t.fontSize = 52f; t.fontStyle = FontStyles.Bold; t.lineSpacing = -6f;
                    t.color = PartyUiTheme.DeepOcean; t.alignment = TextAlignmentOptions.MidlineLeft;
                    t.enableAutoSizing = true; t.fontSizeMin = 30f; t.fontSizeMax = 52f;
                }
            }

            var subtitle = Find(root, "Subtitle");
            if (subtitle != null)
            {
                Anchor(subtitle, 0.068f, 0.295f, 0.352f, 0.34f);
                var s = subtitle.GetComponent<TMP_Text>();
                if (s != null)
                {
                    s.text = "Quick rounds. Real rivals. Your arena.";
                    s.fontSize = 18f; s.fontStyle = FontStyles.Normal;
                    s.color = PartyUiTheme.OceanMuted; s.alignment = TextAlignmentOptions.MidlineLeft;
                    s.enableAutoSizing = true; s.fontSizeMin = 13f; s.fontSizeMax = 18f;
                }
            }

            // 4. Five-button navigation stack: MULTIPLAYER -> SINGLE PLAYER -> TUTORIAL -> LOG OUT (+ Settings top-right).
            var multi = Find(root, "MultiplayerButton")?.GetComponent<Button>();
            if (multi != null)
            {
                Anchor(multi.transform, 0.068f, 0.365f, 0.352f, 0.48f);
                PartyUiTheme.StylePrimaryButton(multi, "MULTIPLAYER", 30f);
                RemoveLegacyChild(multi.transform, "AccentStrip");
                multi.interactable = true;
            }

            var single = Find(root, "SinglePlayerButton")?.GetComponent<Button>();
            if (single != null)
            {
                Anchor(single.transform, 0.068f, 0.502f, 0.352f, 0.602f);
                PartyUiTheme.StyleSecondaryButton(single, "SINGLE PLAYER", 25f);
                single.interactable = true;
            }

            var tutorial = Find(root, "TutorialButton")?.GetComponent<Button>();
            if (tutorial == null)
            {
                tutorial = Object.Instantiate(logout, menu);
                tutorial.name = "TutorialButton";
                tutorial.onClick = new Button.ButtonClickedEvent();
            }
            tutorial.gameObject.SetActive(true);
            Anchor(tutorial.transform, 0.068f, 0.624f, 0.352f, 0.722f);
            tutorial.interactable = true;
            if (Application.isPlaying && tutorial.onClick.GetPersistentEventCount() == 0)
                tutorial.onClick.AddListener(controller.OnTutorialClicked);
            RemoveLegacyChild(tutorial.transform, "ComingSoonBadge");
            RemoveLegacyChild(tutorial.transform, "TutorialSubtitle");
            PartyUiTheme.StyleNeutralButton(tutorial, "TUTORIAL", 25f);

            logout.gameObject.SetActive(true);
            logout.interactable = true;
            if (Application.isPlaying && logout.onClick.GetPersistentEventCount() == 0) logout.onClick.AddListener(controller.OnLogoutClicked);
            Anchor(logout.transform, 0.068f, 0.744f, 0.352f, 0.832f);
            PartyUiTheme.StyleNeutralButton(logout, "Log out", 22f);

            // Keep keyboard/controller navigation in the same order as the menu.
            WireNavigation(multi, up: settings, down: single, right: settings);
            WireNavigation(single, up: multi, down: tutorial, right: settings);
            WireNavigation(tutorial, up: single, down: logout, right: settings);
            WireNavigation(logout, up: tutorial, down: settings, right: settings);
            WireNavigation(settings, up: logout, down: multi, left: multi);

            // Ensure card content draws above NavigationCard surface.
            kicker.transform.SetAsLastSibling();
            if (title != null) title.SetAsLastSibling();
            if (subtitle != null) subtitle.SetAsLastSibling();
            if (multi != null) multi.transform.SetAsLastSibling();
            if (single != null) single.transform.SetAsLastSibling();
            tutorial.transform.SetAsLastSibling();
            logout.transform.SetAsLastSibling();

            // 5. Minimal Warm Cream footer pill.
            var footerLeft = EnsureLabel(menu, "FooterLeft", "v" + Application.version + "  •  SMALL ARENA", font, 14f, FontStyles.Bold, PartyUiTheme.OceanMuted, TextAlignmentOptions.MidlineLeft);
            Anchor(footerLeft.transform, 0.068f, 0.842f, 0.352f, 0.875f);
            footerLeft.transform.SetAsLastSibling();

            var footerRight = EnsureLabel(menu, "FooterRight", "", font, 14f, FontStyles.Normal, PartyUiTheme.OceanMuted, TextAlignmentOptions.MidlineRight);
            footerRight.gameObject.SetActive(false);

            // Clean up legacy hints/badges.
            var oldHint = Find(root, "Hint"); if (oldHint != null) oldHint.gameObject.SetActive(false);
            var navigation = Find(root, "NavigationHint"); if (navigation != null) navigation.gameObject.SetActive(false);
            var badge = Find(root, "ArenaModeSummary");
            if (badge != null) { if (Application.isPlaying) Object.Destroy(badge.gameObject); else Object.DestroyImmediate(badge.gameObject); }

            // Ensure top-right Settings button stays above header surface.
            settings.transform.SetAsLastSibling();
            return tutorial;
        }

        private static void WireNavigation(Button button, Selectable up = null, Selectable down = null, Selectable left = null, Selectable right = null)
        {
            if (button == null) return;
            var nav = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = up,
                selectOnDown = down,
                selectOnLeft = left,
                selectOnRight = right
            };
            button.navigation = nav;
        }

        private static void RemoveLegacyChild(Transform parent, string name)
        {
            var child = parent.Find(name);
            if (child == null) return;
            if (Application.isPlaying) Object.Destroy(child.gameObject);
            else Object.DestroyImmediate(child.gameObject);
        }

        private static Transform EnsureTransparentRect(Transform parent, string name)
        {
            var node = parent.Find(name);
            if (node == null)
            {
                node = new GameObject(name, typeof(RectTransform)).transform;
                node.SetParent(parent, false);
            }
            return node;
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
