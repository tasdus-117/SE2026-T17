using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Shared presentation tokens and cached geometric surfaces for uGUI views.</summary>
    public static class PocketArenaStyle
    {
        public static readonly Color Background = new Color32(16, 25, 35, 255);      // #101923
        public static readonly Color Header = new Color32(11, 19, 28, 255);          // #0B131C
        public static readonly Color Surface = new Color32(30, 44, 58, 255);         // #1E2C3A
        public static readonly Color Raised = new Color32(37, 54, 69, 255);          // #253645
        public static readonly Color Border = new Color32(52, 72, 89, 255);          // #344859
        public static readonly Color Text = new Color32(241, 244, 247, 255);         // #F1F4F7
        public static readonly Color Muted = new Color32(145, 163, 179, 255);        // #91A3B3
        public static readonly Color Accent = new Color32(237, 118, 87, 255);        // #ED7657
        public static readonly Color AccentHover = new Color32(244, 140, 113, 255);  // #F48C71
        public static readonly Color AccentPressed = new Color32(214, 94, 63, 255);  // #D65E3F
        public static readonly Color Ink = new Color32(11, 19, 28, 255);             // #0B131C
        public static readonly Color Health = new Color32(107, 169, 154, 255);       // #6BA99A
        public static readonly Color Error = new Color32(239, 100, 100, 255);        // #EF6464
        public static readonly Color Cancel = new Color32(32, 37, 43, 255);          // #20252B
        public static readonly Color CancelHover = new Color32(43, 49, 57, 255);     // #2B3139
        public static readonly Color CancelPressed = new Color32(23, 27, 32, 255);   // #171B20
        public static readonly Color DamageFlash = new Color32(236, 74, 74, 255);
        public static readonly Color PlayfulGold = new Color32(255, 214, 70, 255);
        private static Sprite rounded;
        private static Sprite angular;
        private static Texture2D leftGradient;

        public static Sprite Rounded
        {
            get
            {
                if (rounded == null)
                    foreach (var sprite in Resources.LoadAll<Sprite>("UI/PocketArenaRounded")) { rounded = sprite; break; }
                return rounded;
            }
        }

        /// <summary>Clean 4px geometric corner 9-slice sprite, allocated once and cached.</summary>
        public static Sprite Angular
        {
            get
            {
                if (angular != null) return angular;
                const int size = 24, r = 4;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { name = "SaAngularSprite", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var dx = Mathf.Max(r - 1 - x, x - (size - r), 0);
                    var dy = Mathf.Max(r - 1 - y, y - (size - r), 0);
                    var a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    tex.SetPixel(x, y, new Color(1, 1, 1, a));
                }
                tex.Apply(false, true);
                angular = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect, new Vector4(r + 1, r + 1, r + 1, r + 1));
                angular.name = "SaAngularSprite";
                angular.hideFlags = HideFlags.HideAndDontSave;
                return angular;
            }
        }

        /// <summary>Horizontal dark-navy-to-transparent readability gradient, allocated once and cached.</summary>
        public static Texture2D LeftGradient
        {
            get
            {
                if (leftGradient != null) return leftGradient;
                const int w = 64;
                var tex = new Texture2D(w, 1, TextureFormat.RGBA32, false)
                { name = "SaLeftGradient", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                for (var x = 0; x < w; x++)
                {
                    var t = x / (float)(w - 1);
                    var alpha = t < 0.45f ? 0.94f : Mathf.SmoothStep(0.94f, 0f, (t - 0.45f) / 0.55f);
                    tex.SetPixel(x, 0, new Color(Background.r, Background.g, Background.b, alpha));
                }
                tex.Apply(false, true);
                leftGradient = tex;
                return leftGradient;
            }
        }

        public static void Button(Button button, bool primary = false)
        {
            if (button == null) return;
            var baseColor = primary ? Accent : Surface;
            var colors = button.colors;
            colors.normalColor = baseColor;
            colors.highlightedColor = primary ? AccentHover : Raised;
            colors.selectedColor = primary ? AccentHover : Raised;
            colors.pressedColor = primary ? AccentPressed : Header;
            colors.disabledColor = new Color32(24, 35, 46, 255);
            colors.colorMultiplier = 1; colors.fadeDuration = .08f;
            button.colors = colors;
            if (button.targetGraphic != null) button.targetGraphic.color = Color.white;
            var image = button.targetGraphic as Image;
            if (image != null)
            {
                image.sprite = Angular != null ? Angular : Rounded;
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 1;
            }
            foreach (var label in button.GetComponentsInChildren<TMP_Text>(true))
            { label.color = primary ? Ink : Text; label.raycastTarget = false; }
        }
        public static void ApplyPlayfulStyle(TMP_Text text)
        {
            if (text == null) return;
            text.fontStyle = FontStyles.Bold | FontStyles.UpperCase;
            text.characterSpacing = 4f;
            text.extraPadding = true;
            text.color = PlayfulGold;
            text.outlineWidth = 0.24f;
            text.outlineColor = new Color32(16, 27, 37, 255);
        }
        public static void Scale(CanvasScaler scaler)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = .5f;
        }

        public static void SaButton(Button button, bool selected = false)
        {
            Button(button, selected);
            if (button == null) return;
            var outline = button.GetComponent<Outline>();
            if (outline != null) outline.effectColor = selected ? AccentHover : Border;
        }

        public static void CancelButton(Button button)
        {
            if (button == null) return;
            Button(button, false);
            var colors = button.colors;
            colors.normalColor = Cancel;
            colors.highlightedColor = CancelHover;
            colors.selectedColor = CancelHover;
            colors.pressedColor = CancelPressed;
            button.colors = colors;
            EnsureBorder(button.gameObject, Border);
            foreach (var label in button.GetComponentsInChildren<TMP_Text>(true))
                label.color = Text;
        }

        public static Outline EnsureBorder(GameObject target, Color? color = null)
        {
            var outline = target.GetComponent<Outline>();
            if (outline == null) outline = target.AddComponent<Outline>();
            outline.effectColor = color ?? Border;
            outline.effectDistance = new Vector2(1f, -1f);
            outline.useGraphicAlpha = true;
            return outline;
        }
    }
}
