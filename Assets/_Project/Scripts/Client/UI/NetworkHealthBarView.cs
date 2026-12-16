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
        private Color baseFillColor = PartyUiTheme.MeadowGreen;
        private bool hasBaseFillColor;
        private double flashUntil;
#if !UNITY_SERVER
        private bool styled;
#endif
        public Slider HealthBar => healthBar;
        public string HealthText => healthText.text;
        public TMP_Text HealthLabel => healthText;
        public void EnsureStyle()
        {
#if !UNITY_SERVER
            if (styled) return;
            styled = true;
            var panelImg = GetComponent<Image>();
            if (panelImg != null)
            {
                PartyUiTheme.StyleCard(panelImg, PartyUiTheme.WarmCreamPanel);
            }
            if (healthBar != null)
            {
                var backing = healthBar.GetComponent<Image>();
                if (backing != null)
                {
                    backing.color = PartyUiTheme.WarmNeutral; backing.sprite = PartyUiTheme.ButtonSprite; backing.type = Image.Type.Sliced;
                    PartyUiTheme.EnsureOutline(backing.gameObject, PartyUiTheme.WarmNeutralBorder, new Vector2(1, -1));
                }
                if (healthBar.fillRect != null) fillImage = healthBar.fillRect.GetComponent<Image>();
            }
            if (fillImage != null) { fillImage.sprite = PartyUiTheme.ButtonSprite; fillImage.type = Image.Type.Sliced; fillImage.color = PartyUiTheme.MeadowGreen; }
            if (healthText != null) healthText.color = PartyUiTheme.DeepOcean;

#endif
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
            baseFillColor = isLowHealth ? PartyUiTheme.SoftCoral : PartyUiTheme.MeadowGreen;
            hasBaseFillColor = true;
            if (fillImage != null)
            {
                if (lastHealth > current && !isLowHealth)
                {
                    fillImage.color = PartyUiTheme.GoldenAmber;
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
