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
        private int lastHealth = -1;
        private Image fillImage;
        private Color baseFillColor = PocketArenaStyle.Health;
        private bool hasBaseFillColor;
        private double flashUntil;
        public Slider HealthBar => healthBar;
        public string HealthText => healthText.text;
        public void Bind(IHealthSource health)
        {
            Unsubscribe();
            source = health;
            lastHealth = -1;
            flashUntil = 0;
            RestoreFillColor();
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
        private void OnDisable() { Unsubscribe(); flashUntil = 0; RestoreFillColor(); }
        private void Update()
        {
            if (flashUntil > 0 && Time.unscaledTimeAsDouble >= flashUntil)
            {
                flashUntil = 0;
                RestoreFillColor();
            }
        }
        private void Changed(int current, int max)
        {
            healthBar.maxValue = max;
            healthBar.SetValueWithoutNotify(current);
            healthText.text = $"HP: {current}/{max}";
            if (lastHealth > current && healthBar != null && healthBar.fillRect != null)
            {
                if (fillImage == null) fillImage = healthBar.fillRect.GetComponent<Image>();
                if (fillImage != null)
                {
                    if (!hasBaseFillColor) { baseFillColor = fillImage.color; hasBaseFillColor = true; }
                    fillImage.color = PocketArenaStyle.DamageFlash;
                    flashUntil = Time.unscaledTimeAsDouble + 0.25;
                }
            }
            lastHealth = current;
        }
        private void RestoreFillColor()
        {
            if (fillImage != null && hasBaseFillColor) fillImage.color = baseFillColor;
        }
        private void OnDestroy() => Unsubscribe();
    }
}
