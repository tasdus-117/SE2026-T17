using SmallArena.Networking;
using TMPro;
using UnityEngine;

namespace SmallArena.Client.UI
{
    /// <summary>Presentation-only roster name, independent of the health bar and network authority.</summary>
    public sealed class PlayerNameplateView : MonoBehaviour
    {
        private TMP_Text label;
        private NetworkHealth health;
        private ArenaNetworkManager manager;
        private ClientSettingsService settings;
        public void Bind(NetworkHealth owner, TMP_Text template)
        {
            health = owner;
            label = Instantiate(template, template.transform.parent); label.name = "PlayerNameplate";
            label.richText = false; label.fontSize = 16; label.raycastTarget = false;
            var rect = label.rectTransform; rect.anchoredPosition += new Vector2(0, 24);
            settings = ClientSettingsService.Shared; manager = Mirror.NetworkManager.singleton as ArenaNetworkManager;
            if (isActiveAndEnabled) Subscribe();
        }
        private void Subscribe()
        {
            if (settings == null) return;
            settings.Changed -= Refresh; settings.Changed += Refresh;
            if (manager != null) { manager.RoomChanged -= Refresh; manager.RoomChanged += Refresh; }
            Refresh();
        }
        private void Refresh()
        {
            if (label == null) return;
            label.gameObject.SetActive(settings.Nameplates);
            label.text = health != null ? "Player " + (health.SlotIndex + 1) : "Player";
            if (manager != null && health != null && manager.CurrentRoom.Members != null)
                foreach (var member in manager.CurrentRoom.Members)
                    if (member.SlotIndex == health.SlotIndex && !string.IsNullOrWhiteSpace(member.DisplayName)) { label.text = member.DisplayName; break; }
        }
        private void OnEnable() => Subscribe();
        private void OnDisable()
        {
            if (settings != null) settings.Changed -= Refresh;
            if (manager != null) manager.RoomChanged -= Refresh;
        }
    }
}
