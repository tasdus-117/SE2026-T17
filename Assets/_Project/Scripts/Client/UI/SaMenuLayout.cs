using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>uGUI adapter for the SA-UI Stage-Hub. Used by the saved scene builder and runtime fixtures.</summary>
    public static class SaMenuLayout
    {
        public static void Apply(MainMenuController controller)
        {
            var root = controller.transform;
            var logout = Find(root, "LogoutButton")?.GetComponent<Button>();
            if (logout == null) return;
            var canvas = logout.transform.parent.GetComponent<Image>();
            if (canvas != null) canvas.color = new Color32(12, 16, 26, 255);
            var settings = Find(root, "SettingsButton")?.GetComponent<Button>();
            if (settings == null)
            {
                settings = Object.Instantiate(logout, logout.transform.parent);
                settings.name = "SettingsButton"; settings.onClick = new Button.ButtonClickedEvent();
                settings.GetComponentInChildren<TMP_Text>(true).text = "Settings";
            }
            if (Application.isPlaying && settings.onClick.GetPersistentEventCount() == 0) settings.onClick.AddListener(controller.OnSettingsClicked);
            Place(Find(root, "SinglePlayerButton"), 120, 500, 480, 76);
            Place(Find(root, "MultiplayerButton"), 120, 592, 480, 76);
            Place(settings.transform, 120, 684, 480, 76);
            Place(logout.transform, 120, 776, 480, 76);
            var title = Find(root, "Title"); if (title != null) Rect(title, 120, 136, 620, 236);
            var subtitle = Find(root, "Subtitle"); if (subtitle != null) Rect(subtitle, 120, 392, 620, 56);
            var spotlight = Find(root, "CharacterSpotlight");
            if (spotlight != null)
            {
                Rect(spotlight, 780, 140, 1020, 760);
                var image = spotlight.GetComponent<Image>(); if (image != null) { image.color = Color.clear; image.raycastTarget = false; }
                var artwork = spotlight.Find("CharacterArtwork");
                if (artwork != null) Rect(artwork, 230, 200, 560, 448);
            }
            var oldHint = Find(root, "Hint"); if (oldHint != null) oldHint.gameObject.SetActive(false);
            var navigation = Find(root, "NavigationHint"); if (navigation != null) navigation.gameObject.SetActive(false);
            var badge = Find(root, "ArenaModeSummary");
            if (badge != null) { if (Application.isPlaying) Object.Destroy(badge.gameObject); else Object.DestroyImmediate(badge.gameObject); }
        }
        private static void Place(Transform target, float x, float y, float w, float h)
        {
            if (target == null) return;
            Rect(target, x, y, w, h); var button = target.GetComponent<Button>(); PocketArenaStyle.SaButton(button);
            var label = button?.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.fontStyle = FontStyles.Normal;
        }
        private static void Rect(Transform transform, float x, float y, float width, float height)
        {
            var rect = (RectTransform)transform; rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height);
        }
        private static Transform Find(Transform root, string name)
        {
            foreach (Transform child in root) { if (child.name == name) return child; var result = Find(child, name); if (result != null) return result; }
            return null;
        }
    }
}
