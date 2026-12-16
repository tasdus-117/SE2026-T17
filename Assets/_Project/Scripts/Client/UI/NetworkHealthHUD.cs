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
        private TMP_Text playerName = null;
        private ArenaNetworkManager observedManager;
        public string PlayerName => playerName != null ? playerName.text : "";
        private NetworkHealth source;
        private IDamageSource combat;
        private int displayedDamage = -1;
        public string DamageText => damageText != null ? damageText.text : "";
        public NetworkHealthBarView HealthView => healthView;
        public bool IsVisible => panel.activeSelf;
        private void Awake()
        {
#if !UNITY_SERVER
            EnsurePartyLayout();
            if (matchMenu == null) matchMenu = FindAnyObjectByType<InGameMenuController>();
            if (GetComponent<CombatFeedbackPresenter>() == null) gameObject.AddComponent<CombatFeedbackPresenter>();

#endif
        }
        private void OnEnable()
        {
#if UNITY_SERVER
            enabled = false; return;
#else
            observedManager = NetworkManager.singleton as ArenaNetworkManager;
            if (observedManager != null) observedManager.RoomChanged += RefreshName;
            MatchHudRegistry.OfflineChanged += RefreshOffline;
            presentation.Changed += PresentationChanged;
            NetworkPlayer.OnLocalPlayerSpawned += Spawned;
            NetworkPlayer.OnLocalPlayerDespawned += Despawned;
            Bind(NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<NetworkHealth>() : null);

#endif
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
            healthView.Bind(observedHealth); RefreshName();
            weaponSource = source != null ? source.GetComponent<ICombatPresentationSource>() : offline ? offlineSource as ICombatPresentationSource : null;
            weaponKey = null;
            if (combat != null) { combat.OnDamageChanged += DamageChanged; DamageChanged(combat.CurrentDamage); }
            if (source == null) return;
            source.OnResultChanged += ResultChanged;
            ResultChanged(source.Result);
        }
        private void RefreshName()
        {
            if (playerName == null) return;
            var name = ClientAccountRuntime.Instance?.Store.Current?.DisplayName ?? "Guest";
            if (source != null && observedManager != null && observedManager.CurrentRoom.Members != null)
                foreach (var member in observedManager.CurrentRoom.Members)
                    if (member.ConnectionId == observedManager.CurrentRoom.LocalConnectionId && !string.IsNullOrWhiteSpace(member.DisplayName))
                    { name = member.DisplayName; break; }
            if (playerName.text != name) playerName.text = name;
        }
        public void EnsurePartyLayout()
        {
#if !UNITY_SERVER
            if (panel == null || healthView == null) return;
            var rect = (RectTransform)panel.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(32, -32); rect.sizeDelta = new Vector2(344, 128);
            var background = panel.GetComponent<Image>();
            PartyUiTheme.StyleCard(background, PartyUiTheme.WarmCreamPanel);
            if (background != null) background.raycastTarget = true;
            healthView.EnsureStyle();
            var name = panel.transform.Find("LocalPlayerName");
            if (name == null) { name = new GameObject("LocalPlayerName", typeof(RectTransform), typeof(TextMeshProUGUI)).transform; name.SetParent(panel.transform, false); }
            playerName = name.GetComponent<TMP_Text>(); playerName.font = healthView.HealthLabel.font;
            playerName.fontSize = 22; playerName.fontStyle = FontStyles.Bold; playerName.color = PartyUiTheme.DeepOcean;
            playerName.richText = false; playerName.raycastTarget = false; playerName.textWrappingMode = TextWrappingModes.NoWrap;
            playerName.overflowMode = TextOverflowModes.Truncate; playerName.text = "Guest";
            SaMenuLayout.Anchor(name, .05f, .06f, .95f, .28f);
            var hp = healthView.HealthLabel; hp.fontSize = 26; hp.fontStyle = FontStyles.Bold;
            SaMenuLayout.Anchor(hp.transform, .05f, .30f, .95f, .58f);
            SaMenuLayout.Anchor(healthView.HealthBar.transform, .05f, .62f, .95f, .75f);
            if (damageText != null) { SaMenuLayout.Anchor(damageText.transform, .05f, .79f, .95f, .96f); damageText.fontSize = 18; damageText.color = PartyUiTheme.OceanMuted; }
            if (presentationText != null) presentationText.gameObject.SetActive(false); // Existing hit marker is the primary confirmation.
            if (weaponIcon != null) weaponIcon.transform.parent.gameObject.SetActive(false); // Primary loadout lives bottom-left; retain serialized compatibility.
#endif
        }
        private void RefreshOffline() { if (!NetworkClient.active) Bind(null); }
        private void LateUpdate()
        {
            if (combat != null && combat.CurrentDamage != displayedDamage) DamageChanged(combat.CurrentDamage);
            if (weaponIcon == null || weaponSource == null) return;
            var key = WeaponIconCatalog.KeyFor(weaponSource.HasEquippedWeapon, weaponSource.EquippedWeapon, weaponSource.EquippedKind);
            if (key == weaponKey) return;
            weaponKey = key; weaponIcon.sprite = WeaponIconCatalog.Load(key); weaponIcon.enabled = weaponIcon.sprite != null;
        }
        private void DamageChanged(int damage)
        {
            displayedDamage = damage;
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
            if (observedManager != null) observedManager.RoomChanged -= RefreshName;
            observedManager = null;
            MatchHudRegistry.OfflineChanged -= RefreshOffline;
            NetworkPlayer.OnLocalPlayerSpawned -= Spawned;
            NetworkPlayer.OnLocalPlayerDespawned -= Despawned;
            Bind(null, false);
            presentation.Changed -= PresentationChanged;
        }
    }
}
