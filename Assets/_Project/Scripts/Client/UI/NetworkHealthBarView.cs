using System;
using SmallArena.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    public sealed class NetworkHealthBarView : MonoBehaviour
    {
        [SerializeField] private Slider healthBar = null;
        [SerializeField] private TextMeshProUGUI healthText = null;
        private IHealthSource source;
        private Action<int, int> listener;
        private uint generation;
        private Image fillImage;
        private bool styled;
        public Slider HealthBar => healthBar;
        public string HealthText => healthText.text;
        private void EnsureStyle()
        {
            if (styled) return;
            styled = true;
            var panelImg = GetComponent<Image>();
            if (panelImg != null)
            {
                panelImg.color = PocketArenaStyle.Surface;
                panelImg.sprite = PocketArenaStyle.Angular;
                panelImg.type = Image.Type.Sliced;
                PocketArenaStyle.EnsureBorder(gameObject, PocketArenaStyle.Border);
            }
            if (healthBar != null && healthBar.fillRect != null)
                fillImage = healthBar.fillRect.GetComponent<Image>();
            if (healthText != null) healthText.color = PocketArenaStyle.Text;
        }
        public void Bind(IHealthSource health)
        {
            Unsubscribe();
            source = health;
            if (source == null)
            {
                healthText.text = "";
                healthBar.SetValueWithoutNotify(0);
                return;
            }
            if (!isActiveAndEnabled) return;
            var current = generation;
            listener = (hp, max) => { if (current == generation && isActiveAndEnabled) Changed(hp, max); };
            source.OnHealthChanged += listener;
            Changed(source.CurrentHealth, source.MaxHealth);
        }
        private void Unsubscribe()
        {
            generation++;
            if (source != null && listener != null) source.OnHealthChanged -= listener;
            listener = null;
        }
        private void OnEnable() => Bind(source);
        private void OnDisable() => Unsubscribe();
        private void Changed(int current, int max)
        {
            EnsureStyle();
            healthBar.maxValue = max;
            healthBar.SetValueWithoutNotify(current);
            healthText.text = $"HP: {current}/{max}";
            if (fillImage != null)
                fillImage.color = (max > 0 && current > 0 && current <= max * 0.3f) ? PocketArenaStyle.Error : PocketArenaStyle.Health;
        }
        private void OnDestroy() => Unsubscribe();
    }
}
