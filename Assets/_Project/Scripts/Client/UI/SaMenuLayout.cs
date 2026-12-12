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
            Place(Find(root, "SinglePlayerButton"), 1310, 900, 480, 78, true);
            Place(Find(root, "MultiplayerButton"), 116, 720, 480, 78);
            Place(settings.transform, 116, 810, 480, 78);
            Place(logout.transform, 116, 900, 480, 78);
            var title = Find(root, "Title"); if (title != null) Rect(title, 115, 164, 600, 250);
            var subtitle = Find(root, "Subtitle"); if (subtitle != null) Rect(subtitle, 116, 430, 650, 64);
            var spotlight = Find(root, "CharacterSpotlight");
            if (spotlight != null)
            {
                Rect(spotlight, 720, 168, 1070, 700);
                var image = spotlight.GetComponent<Image>(); if (image != null) { image.color = Color.clear; image.raycastTarget = false; }
            }
            var oldHint = Find(root, "Hint"); if (oldHint != null) oldHint.gameObject.SetActive(false);
            var navigation = Find(root, "NavigationHint"); if (navigation != null) navigation.gameObject.SetActive(false);
            var badge = Find(root, "ArenaModeSummary");
            if (badge == null)
            {
                badge = new GameObject("ArenaModeSummary", typeof(RectTransform), typeof(Image)).transform;
                badge.SetParent(logout.transform.parent, false);
                var image = badge.GetComponent<Image>(); image.sprite = PocketArenaStyle.Rounded; image.type = Image.Type.Sliced;
                image.color = PocketArenaStyle.Surface; image.raycastTarget = false;
                var label = Object.Instantiate(logout.GetComponentInChildren<TMP_Text>(true), badge);
                label.name = "Label"; label.text = "5-Island Arena  /  Solo + Multiplayer";
                label.fontSize = 24; label.alignment = TextAlignmentOptions.Center; label.color = new Color32(127, 209, 174, 255);
                var rect = label.rectTransform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(16, 4); rect.offsetMax = new Vector2(-16, -4);
            }
            Rect(badge, 116, 64, 650, 56);
        }
        private static void Place(Transform target, float x, float y, float w, float h, bool play = false)
        {
            if (target == null) return;
            Rect(target, x, y, w, h); var button = target.GetComponent<Button>(); PocketArenaStyle.SaButton(button, play);
            if (play)
            {
                var colors = button.colors; colors.normalColor = new Color32(34, 197, 94, 255);
                colors.highlightedColor = new Color32(74, 222, 128, 255); colors.selectedColor = colors.highlightedColor;
                colors.pressedColor = new Color32(22, 163, 74, 255); button.colors = colors;
            }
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
