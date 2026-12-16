using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Shared Party Casual design tokens and cached uGUI surfaces (additive; preserves legacy PocketArenaStyle tokens).</summary>
    public static class PartyUiTheme
    {
        public static readonly Color WarmCream = new Color32(255, 243, 222, 255);          // #FFF3DE
        public static readonly Color WarmCreamPanel = new Color32(255, 243, 222, 245);     // rgba(255,243,222,0.96)
        public static readonly Color SurfaceHighlight = new Color32(255, 253, 248, 255);   // #FFFDF8
        public static readonly Color DeepOcean = new Color32(37, 61, 96, 255);             // #253D60
        public static readonly Color OceanMuted = new Color32(86, 109, 138, 255);          // #566D8A
        public static readonly Color GoldenAmber = new Color32(246, 196, 83, 255);         // #F6C453
        public static readonly Color AmberHover = new Color32(249, 209, 111, 255);         // #F9D16F
        public static readonly Color AmberPressed = new Color32(232, 178, 59, 255);        // #E8B23B
        public static readonly Color AmberBevel = new Color32(201, 142, 32, 255);          // #C98E20
        public static readonly Color MeadowGreen = new Color32(128, 169, 103, 255);        // #80A967
        public static readonly Color MeadowHover = new Color32(143, 183, 119, 255);        // #8FB777
        public static readonly Color MeadowPressed = new Color32(110, 150, 86, 255);       // #6E9656
        public static readonly Color MeadowBevel = new Color32(86, 122, 64, 255);          // #567A40
        public static readonly Color WarmNeutral = new Color32(240, 223, 194, 255);        // #F0DFC2
        public static readonly Color WarmNeutralHover = new Color32(247, 234, 211, 255);   // #F7EAD3
        public static readonly Color WarmNeutralPressed = new Color32(226, 206, 172, 255); // #E2CEAC
        public static readonly Color WarmNeutralBorder = new Color32(222, 200, 162, 255);  // #DEC8A2
        public static readonly Color WarmNeutralBevel = new Color32(199, 176, 138, 255);   // #C7B08A
        public static readonly Color SoftCoral = new Color32(223, 112, 97, 255);           // #DF7061
        public static readonly Color SoftCoralHover = new Color32(233, 128, 113, 255);     // #E98071
        public static readonly Color SoftCoralPressed = new Color32(198, 92, 78, 255);     // #C65C4E
        public static readonly Color SoftCoralBevel = new Color32(170, 74, 62, 255);       // #AA4A3E
        public static readonly Color SoftCoralText = new Color32(201, 74, 59, 255);        // #C94A3B
        public static readonly Color DisabledSurface = new Color32(236, 223, 201, 235);    // Muted warm neutral
        public static readonly Color DisabledText = new Color32(108, 125, 148, 255);       // Readable AA contrast on cream/neutral
        public static readonly Color DisabledBadgeBg = new Color32(226, 211, 185, 255);
        public static readonly Color DisabledBadgeText = new Color32(86, 109, 138, 255);

        private static Sprite cardSprite;
        private static Sprite buttonSprite;
        private static Sprite pillSprite;
        private static Sprite eyeOpenSprite;
        private static Sprite eyeOffSprite;

        public static Sprite CardSprite => cardSprite != null ? cardSprite : (cardSprite = CreateRoundedSprite("PartyCardSprite", 64, 22));
        public static Sprite ButtonSprite => buttonSprite != null ? buttonSprite : (buttonSprite = CreateRoundedSprite("PartyButtonSprite", 48, 14));
        public static Sprite PillSprite => pillSprite != null ? pillSprite : (pillSprite = CreateRoundedSprite("PartyPillSprite", 48, 20));
        public static Sprite EyeOpenSprite => eyeOpenSprite != null ? eyeOpenSprite : (eyeOpenSprite = CreateEyeSprite("PartyEyeOpenSprite", false));
        public static Sprite EyeOffSprite => eyeOffSprite != null ? eyeOffSprite : (eyeOffSprite = CreateEyeSprite("PartyEyeOffSprite", true));

        private static Sprite CreateRoundedSprite(string name, int size, int radius)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = Mathf.Max(radius - 1 - x, x - (size - radius), 0);
                    var dy = Mathf.Max(radius - 1 - y, y - (size - radius), 0);
                    var a = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            var border = radius + 2;
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            sprite.name = name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static Sprite CreateEyeSprite(string name, bool slashed)
        {
            const int size = 48;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color[size * size];
            for (var py = 0; py < size; py++)
            {
                var y = (py + 0.5f) / size * 2f - 1f;
                for (var px = 0; px < size; px++)
                {
                    var x = (px + 0.5f) / size * 2f - 1f;
                    var alpha = 0f;
                    // Almond outline: upper & lower parabolic arcs from x in [-0.76, 0.76]
                    var ax = Mathf.Abs(x);
                    if (ax <= 0.80f)
                    {
                        var arc = 0.44f * Mathf.Max(0f, 1f - (x / 0.76f) * (x / 0.76f));
                        var dOutline = Mathf.Abs(Mathf.Abs(y) - arc);
                        var outlineA = Mathf.Clamp01((0.095f - dOutline) * 20f) * Mathf.Clamp01((0.80f - ax) * 20f);
                        alpha = Mathf.Max(alpha, outlineA);
                    }
                    // Iris ring + pupil
                    var r = Mathf.Sqrt(x * x + y * y);
                    var irisA = Mathf.Clamp01((0.26f - r) * 20f) - Mathf.Clamp01((0.12f - r) * 20f);
                    var pupilA = Mathf.Clamp01((0.13f - r) * 20f);
                    alpha = Mathf.Max(alpha, Mathf.Max(irisA, pupilA));
                    if (slashed)
                    {
                        // Diagonal slash from bottom-left (-0.68,-0.68) to top-right (0.68,0.68) with small gap cutout
                        var diagDist = Mathf.Abs(y - x) * 0.70710678f;
                        var along = Mathf.Abs(x + y) * 0.5f;
                        if (along <= 0.74f)
                        {
                            if (diagDist < 0.145f && diagDist >= 0.085f) alpha *= 0.15f;
                            var slashA = Mathf.Clamp01((0.085f - diagDist) * 22f) * Mathf.Clamp01((0.74f - along) * 22f);
                            alpha = Mathf.Max(alpha, slashA);
                        }
                    }
                    pixels[py * size + px] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        public static void StyleCard(Image image, Color? fill = null)
        {
            if (image == null) return;
            image.sprite = CardSprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f;
            image.color = fill ?? WarmCreamPanel;
            EnsureOutline(image.gameObject, WarmNeutralBorder, new Vector2(2f, -2f));
            EnsureBevel(image.transform, WarmNeutralBevel, 7f, CardSprite);
        }

        public static void StylePillSurface(Image image, Color? fill = null)
        {
            if (image == null) return;
            image.sprite = PillSprite;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f;
            image.color = fill ?? WarmCreamPanel;
            EnsureOutline(image.gameObject, WarmNeutralBorder, new Vector2(1.5f, -1.5f));
        }

        public static void StylePrimaryButton(Button button, string text, float fontSize)
        {
            ApplyButtonBlock(button, GoldenAmber, AmberHover, AmberPressed, DisabledSurface, AmberBevel, DeepOcean, text, fontSize, 2f, 34f);
            EnsureBevel(button.transform, AmberBevel, 5f, ButtonSprite);
        }

        public static void StyleSecondaryButton(Button button, string text, float fontSize)
        {
            ApplyButtonBlock(button, MeadowGreen, MeadowHover, MeadowPressed, DisabledSurface, MeadowBevel, SurfaceHighlight, text, fontSize, 1.5f, 34f);
            EnsureBevel(button.transform, MeadowBevel, 5f, ButtonSprite);
        }

        public static void StyleNeutralButton(Button button, string text, float fontSize)
        {
            ApplyButtonBlock(button, WarmNeutral, WarmNeutralHover, WarmNeutralPressed, DisabledSurface, WarmNeutralBorder, DeepOcean, text, fontSize, 1f, 34f);
            EnsureBevel(button.transform, WarmNeutralBevel, 4f, ButtonSprite);
        }

        public static void StyleDangerButton(Button button, string text, float fontSize)
        {
            ApplyButtonBlock(button, SoftCoral, SoftCoralHover, SoftCoralPressed, DisabledSurface, SoftCoralBevel, SurfaceHighlight, text, fontSize, 1.5f, 34f);
            EnsureBevel(button.transform, SoftCoralBevel, 5f, ButtonSprite);
        }

        public static void StylePillButton(Button button, string text, float fontSize)
        {
            if (button == null) return;
            var colors = button.colors;
            colors.normalColor = WarmCreamPanel;
            colors.highlightedColor = SurfaceHighlight;
            colors.selectedColor = SurfaceHighlight;
            colors.pressedColor = WarmNeutral;
            colors.disabledColor = DisabledSurface;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            if (button.targetGraphic is Image img)
            {
                img.sprite = PillSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
                img.color = Color.white;
            }
            EnsureOutline(button.gameObject, WarmNeutralBorder, new Vector2(1.5f, -1.5f));
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = text;
                label.fontSize = fontSize;
                label.fontStyle = FontStyles.Bold;
                label.color = DeepOcean;
                label.alignment = TextAlignmentOptions.Center;
                label.margin = Vector4.zero;
                label.raycastTarget = false;
            }
        }

        public static void StyleDisabledComingSoonButton(Button button, string titleText, string badgeText, string subtitleText, TMP_FontAsset font)
        {
            if (button == null) return;
            button.interactable = false;
            button.navigation = new Navigation { mode = Navigation.Mode.None };

            var colors = button.colors;
            colors.normalColor = DisabledSurface;
            colors.highlightedColor = DisabledSurface;
            colors.selectedColor = DisabledSurface;
            colors.pressedColor = DisabledSurface;
            colors.disabledColor = DisabledSurface;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            if (button.targetGraphic is Image img)
            {
                img.sprite = ButtonSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
                img.color = Color.white;
            }
            EnsureOutline(button.gameObject, WarmNeutralBorder, new Vector2(1.5f, -1.5f));
            EnsureBevel(button.transform, WarmNeutralBevel, 3f, ButtonSprite);

            var mainLabel = button.GetComponentInChildren<TMP_Text>(true);
            if (mainLabel != null)
            {
                var lRect = mainLabel.rectTransform;
                lRect.anchorMin = new Vector2(0f, 0.42f);
                lRect.anchorMax = new Vector2(0.58f, 0.94f);
                lRect.offsetMin = new Vector2(30f, 0f);
                lRect.offsetMax = Vector2.zero;
                if (font != null) mainLabel.font = font;
                mainLabel.text = titleText;
                mainLabel.fontSize = 24f;
                mainLabel.fontStyle = FontStyles.Bold;
                mainLabel.characterSpacing = 1.2f;
                mainLabel.alignment = TextAlignmentOptions.MidlineLeft;
                mainLabel.margin = Vector4.zero;
                mainLabel.color = DisabledText;
                mainLabel.raycastTarget = false;
                mainLabel.enableAutoSizing = false;
            }

            var sub = EnsureChildLabel(button.transform, "TutorialSubtitle", subtitleText, font, 14f, FontStyles.Normal, OceanMuted, TextAlignmentOptions.MidlineLeft);
            var subRect = sub.rectTransform;
            subRect.anchorMin = new Vector2(0f, 0.08f);
            subRect.anchorMax = new Vector2(0.62f, 0.46f);
            subRect.offsetMin = new Vector2(30f, 0f);
            subRect.offsetMax = Vector2.zero;

            var badgeObj = button.transform.Find("ComingSoonBadge");
            if (badgeObj == null)
            {
                badgeObj = new GameObject("ComingSoonBadge", typeof(RectTransform), typeof(Image)).transform;
                badgeObj.SetParent(button.transform, false);
            }
            var badgeRect = (RectTransform)badgeObj;
            badgeRect.anchorMin = new Vector2(0.60f, 0.22f);
            badgeRect.anchorMax = new Vector2(0.95f, 0.78f);
            badgeRect.offsetMin = Vector2.zero;
            badgeRect.offsetMax = Vector2.zero;
            var badgeImg = badgeObj.GetComponent<Image>();
            badgeImg.sprite = PillSprite;
            badgeImg.type = Image.Type.Sliced;
            badgeImg.color = DisabledBadgeBg;
            badgeImg.raycastTarget = false;

            var badgeLabel = EnsureChildLabel(badgeObj, "ComingSoonLabel", badgeText, font, 13f, FontStyles.Bold, DisabledBadgeText, TextAlignmentOptions.Center);
            var blRect = badgeLabel.rectTransform;
            blRect.anchorMin = Vector2.zero;
            blRect.anchorMax = Vector2.one;
            blRect.offsetMin = Vector2.zero;
            blRect.offsetMax = Vector2.zero;
        }

        private static void ApplyButtonBlock(Button button, Color normal, Color hover, Color pressed, Color disabled,
            Color border, Color textColor, string text, float fontSize, float charSpacing, float leftMargin)
        {
            if (button == null) return;
            var colors = button.colors;
            colors.normalColor = normal;
            colors.highlightedColor = hover;
            colors.selectedColor = hover;
            colors.pressedColor = pressed;
            colors.disabledColor = disabled;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.08f;
            button.colors = colors;

            if (button.targetGraphic is Image img)
            {
                img.sprite = ButtonSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
                img.color = Color.white;
            }
            EnsureOutline(button.gameObject, border, new Vector2(1.5f, -1.5f));
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                var lRect = label.rectTransform;
                lRect.anchorMin = Vector2.zero;
                lRect.anchorMax = Vector2.one;
                lRect.offsetMin = Vector2.zero;
                lRect.offsetMax = Vector2.zero;
                label.text = text;
                label.fontSize = fontSize;
                label.fontStyle = FontStyles.Bold;
                label.characterSpacing = charSpacing;
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.margin = new Vector4(leftMargin, 0f, 20f, 3f);
                label.color = textColor;
                label.raycastTarget = false;
                label.enableAutoSizing = false;
            }
        }

        public static Outline EnsureOutline(GameObject target, Color color, Vector2 distance)
        {
            var outline = target.GetComponent<Outline>();
            if (outline == null) outline = target.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = distance;
            outline.useGraphicAlpha = true;
            return outline;
        }

        private static void EnsureBevel(Transform parent, Color color, float heightPx, Sprite sprite)
        {
            var bevel = parent.Find("BevelShadow");
            if (bevel == null)
            {
                bevel = new GameObject("BevelShadow", typeof(RectTransform), typeof(Image)).transform;
                bevel.SetParent(parent, false);
            }
            bevel.SetAsFirstSibling();
            var rect = (RectTransform)bevel;
            rect.anchorMin = new Vector2(0.01f, 0f);
            rect.anchorMax = new Vector2(0.99f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, heightPx);
            var img = bevel.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.color = color;
            img.raycastTarget = false;
        }

        private static TMP_Text EnsureChildLabel(Transform parent, string name, string text, TMP_FontAsset font,
            float size, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var node = parent.Find(name);
            if (node == null)
            {
                node = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform;
                node.SetParent(parent, false);
            }
            var label = node.GetComponent<TMP_Text>();
            if (font != null) label.font = font;
            label.text = text;
            label.fontSize = size;
            label.fontStyle = style;
            label.color = color;
            label.alignment = align;
            label.raycastTarget = false;
            label.richText = false;
            label.enableAutoSizing = false;
            return label;
        }
    }
}
