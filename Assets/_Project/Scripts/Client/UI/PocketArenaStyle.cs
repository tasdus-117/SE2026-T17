using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Shared presentation values for saved and transient uGUI views.</summary>
    public static class PocketArenaStyle
    {
        public static readonly Color Background = new Color32(16, 27, 37, 255);
        public static readonly Color Surface = new Color32(29, 45, 60, 255);
        public static readonly Color Raised = new Color32(44, 64, 82, 255);
        public static readonly Color Text = new Color32(247, 243, 232, 255);
        public static readonly Color Muted = new Color32(184, 201, 213, 255);
        public static readonly Color Accent = new Color32(244, 196, 73, 255);
        public static readonly Color Ink = new Color32(23, 36, 49, 255);
        public static readonly Color Health = new Color32(168, 220, 188, 255);
        private static Sprite rounded;
        public static Sprite Rounded
        {
            get
            {
                if (rounded == null)
                    foreach (var sprite in Resources.LoadAll<Sprite>("UI/PocketArenaRounded")) { rounded = sprite; break; }
                return rounded;
            }
        }
        public static void Button(Button button, bool primary = false)
        {
            if (button == null) return;
            var baseColor = primary ? Accent : Raised;
            var colors = button.colors;
            colors.normalColor = baseColor;
            colors.highlightedColor = Color.Lerp(baseColor, Color.white, .16f);
            colors.selectedColor = Color.Lerp(baseColor, Color.white, .2f);
            colors.pressedColor = Color.Lerp(baseColor, Background, .25f);
            colors.disabledColor = new Color32(46, 57, 67, 255);
            colors.colorMultiplier = 1; colors.fadeDuration = .1f;
            button.colors = colors;
            if (button.targetGraphic != null) button.targetGraphic.color = Color.white;
            var image = button.targetGraphic as Image;
            if (image != null && Rounded != null)
            { image.sprite = Rounded; image.type = Image.Type.Sliced; image.pixelsPerUnitMultiplier = 1; }
            foreach (var label in button.GetComponentsInChildren<TMP_Text>(true))
            { label.color = primary ? Ink : Text; label.raycastTarget = false; }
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
            var colors = button.colors;
            colors.normalColor = selected ? new Color32(56, 189, 248, 255) : new Color32(30, 37, 54, 255);
            colors.highlightedColor = selected ? new Color32(125, 211, 252, 255) : new Color32(40, 49, 71, 255);
            colors.selectedColor = colors.highlightedColor; colors.pressedColor = new Color32(21, 26, 38, 255);
            button.colors = colors;
        }
    }
}
