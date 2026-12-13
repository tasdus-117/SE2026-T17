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
        private bool styled;
        public Slider HealthBar => healthBar;
        public string HealthText => healthText.text;
        public void EnsureStyle()
        {
            if (styled) return;
            styled = true;
            var panelImg = GetComponent<Image>();
            if (panelImg != null)
            {
                panelImg.color = PocketArenaStyle.Surface;
                panelImg.sprite = null;
                panelImg.type = Image.Type.Simple;
                PocketArenaStyle.EnsureBorder(gameObject, PocketArenaStyle.Border);
            }
            if (healthBar != null)
            {
                var backing = healthBar.GetComponent<Image>();
                if (backing != null)
                {
                    backing.color = PocketArenaStyle.Header; backing.sprite = null; backing.type = Image.Type.Simple;
                    PocketArenaStyle.EnsureBorder(backing.gameObject, PocketArenaStyle.Border);
                }
                if (healthBar.fillRect != null) fillImage = healthBar.fillRect.GetComponent<Image>();
            }
            if (fillImage != null) { fillImage.sprite = null; fillImage.type = Image.Type.Simple; fillImage.color = PocketArenaStyle.Health; }
            if (healthText != null) healthText.color = PocketArenaStyle.Text;
        }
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
            EnsureStyle();
            healthBar.maxValue = max;
            healthBar.SetValueWithoutNotify(current);
            healthText.text = $"HP: {current}/{max}";
            if (fillImage == null && healthBar != null && healthBar.fillRect != null)
                fillImage = healthBar.fillRect.GetComponent<Image>();
            var isLowHealth = max > 0 && current <= max * 0.3f;
            baseFillColor = isLowHealth ? PocketArenaStyle.Error : PocketArenaStyle.Health;
            hasBaseFillColor = true;
            if (fillImage != null)
            {
                if (lastHealth > current && !isLowHealth)
                {
                    fillImage.color = PocketArenaStyle.DamageFlash;
                    flashUntil = Time.unscaledTimeAsDouble + 0.25;
                }
                else
                {
                    flashUntil = 0;
                    fillImage.color = baseFillColor;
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
