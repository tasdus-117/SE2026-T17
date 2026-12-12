using SmallArena.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Event-driven view of the match. Serialized components implement read-only Domain contracts.</summary>
    [DisallowMultipleComponent]
    public sealed class MatchUI : MonoBehaviour, IMatchHudReadiness
    {
        [SerializeField] private MonoBehaviour gameManager = null;
        [SerializeField] private MonoBehaviour botHealth = null;
        [SerializeField] private MonoBehaviour playerCombat = null;
        [SerializeField] private TextMeshProUGUI botHpText = null;
        [SerializeField] private TextMeshProUGUI damageText = null;
        [SerializeField] private GameObject victoryBanner = null;
        [SerializeField] private TextMeshProUGUI victoryText = null;
        [SerializeField] private Button playAgainButton = null;
        [SerializeField] private Button exitToMenuButton = null;
        [SerializeField] private Slider botHpBar = null;

        private IMatchStateSource matchSource;
        private IHealthSource healthSource;
        private IDamageSource damageSource;

        public bool IsReady => isActiveAndEnabled && gameManager != null && botHealth != null && playerCombat != null
            && gameManager is IMatchStateSource
            && botHealth is IHealthSource && playerCombat is IDamageSource
            && botHpText != null && damageText != null && victoryBanner != null && victoryText != null
            && playAgainButton != null && exitToMenuButton != null;

        public bool IsBoundTo(IMatchStateSource manager, IHealthSource health, IDamageSource combat) =>
            ReferenceEquals(gameManager as IMatchStateSource, manager)
            && ReferenceEquals(botHealth as IHealthSource, health)
            && ReferenceEquals(playerCombat as IDamageSource, combat);

        private void OnEnable()
        {
            ApplyDesignSystem();
            if (playAgainButton != null) playAgainButton.onClick.AddListener(OnPlayAgainClicked);
            if (exitToMenuButton != null) exitToMenuButton.onClick.AddListener(OnExitToMenuClicked);
            matchSource = gameManager as IMatchStateSource;
            healthSource = botHealth as IHealthSource;
            damageSource = playerCombat as IDamageSource;
            if (matchSource != null) matchSource.OnMatchStateChanged += HandleStateChanged;
            if (healthSource != null) healthSource.OnHealthChanged += HandleHealthChanged;
            if (damageSource != null) damageSource.OnDamageChanged += HandleDamageChanged;
            if (healthSource != null) HandleHealthChanged(healthSource.CurrentHealth, healthSource.MaxHealth);
            if (damageSource != null) HandleDamageChanged(damageSource.CurrentDamage);
            HandleStateChanged(matchSource?.CurrentState ?? MatchState.Initializing);
        }

        private void OnDisable() => Unsubscribe();

        private void OnDestroy() => Unsubscribe();

        private void Unsubscribe()
        {
            if (playAgainButton != null) playAgainButton.onClick.RemoveListener(OnPlayAgainClicked);
            if (exitToMenuButton != null) exitToMenuButton.onClick.RemoveListener(OnExitToMenuClicked);
            if (matchSource != null) matchSource.OnMatchStateChanged -= HandleStateChanged;
            if (healthSource != null) healthSource.OnHealthChanged -= HandleHealthChanged;
            if (damageSource != null) damageSource.OnDamageChanged -= HandleDamageChanged;
            matchSource = null;
            healthSource = null;
            damageSource = null;
        }

        private void HandleHealthChanged(int current, int maximum)
        {
            if (botHpText != null) botHpText.text = $"Bot HP: {current} / {maximum}";
            if (botHpBar != null) { botHpBar.maxValue = maximum; botHpBar.SetValueWithoutNotify(current); }
        }

        private void HandleDamageChanged(int damage)
        {
            if (damageText != null) damageText.text = $"Damage: {damage} HP";
        }

        private void HandleStateChanged(MatchState state)
        {
            var terminal = state == MatchState.Victory || state == MatchState.Defeat;
            if (terminal) SceneNavigation.ShowMenuCursor();
            if (victoryText != null) victoryText.text = state == MatchState.Defeat ? "DEFEAT!" : "VICTORY!";
            if (victoryBanner != null) victoryBanner.SetActive(terminal);
        }

        public void OnPlayAgainClicked() => SceneNavigation.ReloadActiveScene();

        public void OnExitToMenuClicked() => SceneNavigation.LoadMainMenu();

        private void ApplyDesignSystem()
        {
            var hud = transform.Find("HUD");
            if (hud != null)
            {
                var img = hud.GetComponent<Image>();
                if (img != null) { img.color = PocketArenaStyle.Header; img.sprite = PocketArenaStyle.Angular; img.type = Image.Type.Sliced; }
                PocketArenaStyle.EnsureBorder(hud.gameObject, PocketArenaStyle.Border);
            }
            if (victoryBanner != null)
            {
                var vImg = victoryBanner.GetComponent<Image>();
                if (vImg != null) vImg.color = new Color(0.04f, 0.07f, 0.11f, 0.90f);
            }
            if (playAgainButton != null)
            {
                PocketArenaStyle.SaButton(playAgainButton, true);
                var pLbl = playAgainButton.GetComponentInChildren<TMP_Text>(true);
                if (pLbl != null) { pLbl.color = PocketArenaStyle.Ink; pLbl.alignment = TextAlignmentOptions.Center; pLbl.fontStyle = FontStyles.Bold; pLbl.margin = Vector4.zero; }
            }
            if (exitToMenuButton != null)
            {
                PocketArenaStyle.CancelButton(exitToMenuButton);
                var eLbl = exitToMenuButton.GetComponentInChildren<TMP_Text>(true);
                if (eLbl != null) { eLbl.color = PocketArenaStyle.Text; eLbl.alignment = TextAlignmentOptions.Center; eLbl.fontStyle = FontStyles.Bold; eLbl.margin = Vector4.zero; }
            }
        }
    }
}
