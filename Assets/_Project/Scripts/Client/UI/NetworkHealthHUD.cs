using Mirror;
using SmallArena.Input;
using SmallArena.Networking;
using UnityEngine;
using TMPro;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    public sealed class NetworkHealthHUD : MonoBehaviour
    {
        [SerializeField] private GameObject panel = null;
        [SerializeField] private NetworkHealthBarView healthView = null;
        [SerializeField] private InGameMenuController matchMenu = null;
        [SerializeField] private GameObject controls = null;
        [SerializeField] private TextMeshProUGUI damageText = null;
        [SerializeField] private TextMeshProUGUI presentationText = null;
        [SerializeField] private MonoBehaviour offlineSource = null;
        private readonly PlayerPresentationBinding presentation = new PlayerPresentationBinding();
        public PlayerPresentationSnapshot Presentation => presentation.State;
        public string PresentationText => presentationText != null ? presentationText.text : "";
        [SerializeField] private Image weaponIcon = null;
        private ICombatPresentationSource weaponSource;
        private string weaponKey;
        public Image WeaponIcon => weaponIcon;
        private NetworkHealth source;
        private IDamageSource combat;
        public string DamageText => damageText != null ? damageText.text : "";
        public NetworkHealthBarView HealthView => healthView;
        public bool IsVisible => panel.activeSelf;
        private void Awake()
        {
            if (matchMenu == null) matchMenu = FindAnyObjectByType<InGameMenuController>();
            if (GetComponent<CombatFeedbackPresenter>() == null) gameObject.AddComponent<CombatFeedbackPresenter>();
        }
        private void OnEnable()
        {
            MatchHudRegistry.OfflineChanged += RefreshOffline;
            presentation.Changed += PresentationChanged;
            NetworkPlayer.OnLocalPlayerSpawned += Spawned;
            NetworkPlayer.OnLocalPlayerDespawned += Despawned;
            Bind(NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<NetworkHealth>() : null);
        }
        private void Spawned(NetworkPlayer player) { if (player.isLocalPlayer) Bind(player.GetComponent<NetworkHealth>()); }
        private void Despawned(NetworkPlayer player) { if (source != null && source.gameObject == player.gameObject) Bind(null, false); }
        private void Bind(NetworkHealth health, bool allowOffline = true)
        {
            if (source != null) source.OnResultChanged -= ResultChanged;
            if (combat != null) combat.OnDamageChanged -= DamageChanged;
            source = health;
            presentation.Bind(source != null ? source.GetComponent<IPlayerPresentationSource>() : null);
            var offline = allowOffline && source == null && !NetworkClient.active && !NetworkServer.active
                && offlineSource != null && offlineSource.isActiveAndEnabled;
            var observedHealth = source != null ? (IHealthSource)source : offline ? offlineSource.GetComponent<IHealthSource>() : null;
            combat = source != null ? source.GetComponent<NetworkCombat>() : offline ? offlineSource as IDamageSource : null;
            panel.SetActive(observedHealth != null);
            if (controls != null) controls.SetActive(false);
            healthView.Bind(observedHealth);
            weaponSource = source != null ? source.GetComponent<ICombatPresentationSource>() : offline ? offlineSource as ICombatPresentationSource : null;
            weaponKey = null;
            if (combat != null) { combat.OnDamageChanged += DamageChanged; DamageChanged(combat.CurrentDamage); }
            if (source == null) return;
            source.OnResultChanged += ResultChanged;
            ResultChanged(source.Result);
        }
        private void RefreshOffline() { if (!NetworkClient.active) Bind(null); }
        private void LateUpdate()
        {
            if (weaponIcon == null || weaponSource == null) return;
            var key = WeaponIconCatalog.KeyFor(weaponSource.HasEquippedWeapon, weaponSource.EquippedWeapon, weaponSource.EquippedKind);
            if (key == weaponKey) return;
            weaponKey = key; weaponIcon.sprite = WeaponIconCatalog.Load(key); weaponIcon.enabled = weaponIcon.sprite != null;
        }
        private void DamageChanged(int damage)
        {
            if (damageText != null) damageText.text = $"Damage: {damage} HP";
        }
        private void PresentationChanged(PlayerPresentationSnapshot value)
        {
            if (presentationText == null) return;
            presentationText.text = value == null || value.Phase != MatchLifecyclePhase.InProgress ? ""
                : value.Rejection != "" ? $"Shot rejected: {value.Rejection}"
                : value.ShotOutcome == ShotOutcome.Blocked ? "Shot blocked by cover"
                : value.ShotOutcome == ShotOutcome.Hit ? "Hit"
                : value.ShotOutcome == ShotOutcome.Missed ? "Missed" : "";
        }
        private void ResultChanged(PlayerMatchResult result)
        {
            if (result == PlayerMatchResult.Playing || source == null) return;
            var input = source.GetComponent<PlayerInputHandler>();
            if (input != null) input.SetMenuInputBlocked(true);
            if (source.IsLifecycleBound) return; // Competitive result UI observes the authoritative standings.
            if (matchMenu != null)
            {
                if (result == PlayerMatchResult.Draw) matchMenu.ShowMatchEnded();
                else matchMenu.ShowMatchResult(result == PlayerMatchResult.Victory);
            }
        }
        private void OnDisable()
        {
            MatchHudRegistry.OfflineChanged -= RefreshOffline;
            NetworkPlayer.OnLocalPlayerSpawned -= Spawned;
            NetworkPlayer.OnLocalPlayerDespawned -= Despawned;
            Bind(null, false);
            presentation.Changed -= PresentationChanged;
        }
    }
}
