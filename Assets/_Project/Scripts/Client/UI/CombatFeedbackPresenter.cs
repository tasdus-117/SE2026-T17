using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Cosmetic only. Pooled melee/impact feedback; flight bodies are replicated loot identities.</summary>
    public sealed class CombatFeedbackPresenter : MonoBehaviour
    {
        #if !UNITY_SERVER
        [SerializeField] private MonoBehaviour offlineCombat = null;
#endif
        private sealed class Effect
        {
            public LineRenderer Line;
            public GameObject Impact;
            public Renderer Renderer;
            public readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
            public double Until;
        }
        private readonly Effect[] effects = new Effect[8];
        private int nextEffect, lastUses = -1, lastMaximum = -1, lastTenth = -1, previousHp;
        private bool lastEquipped;
        private WeaponMode lastMode = (WeaponMode)255;
        private WeaponKind lastKind = (WeaponKind)255;
        private Material material;
        private GameObject canvas;
        private TMP_Text marker, weaponLabel, cooldown, damagePopup, chargeLabel;
        private TMP_Text pickupPrompt;
        private GameObject pickupPlate;
        private Transform observedActor;
        private readonly Collider[] nearbyLoot = new Collider[32];
        private double nextPickupQuery;
        public string PickupText => pickupPrompt != null ? pickupPrompt.text : "";
        private Image injury, remaining, weaponIcon, chargeFill;
        private Sprite usageSprite;
        private GameObject usageBar, chargeBar, crosshairRoot;
        private Image reticleDot;
        private Image[] reticleTicks;
        private bool lastReticleEquipped, lastReticleCharging;
        private WeaponKind lastReticleKind = (WeaponKind)255;
        private int lastReticleChargeStep = -1;
        public string ActiveWeaponIconKey { get; private set; } = WeaponIconCatalog.FistKey;
        public bool CrosshairVisible => crosshairRoot != null && crosshairRoot.activeInHierarchy;
        public bool CrosshairTicksVisible => reticleTicks != null && reticleTicks.Length > 0 && reticleTicks[0] != null && reticleTicks[0].gameObject.activeSelf;
        public float CrosshairTickGap { get; private set; }
        public Color CrosshairColor => reticleDot != null ? reticleDot.color : Color.clear;
        private NetworkHealth health;
        private NetworkCombat networkCombat;
        private ISlipperChargePresentationSource chargeSource;
        private ICombatPresentationSource combat, configuredCombat;
        private IHealthSource healthSource, configuredHealth;
        private InGameMenuController menu = null;
        private double markerUntil, injuryUntil, damagePopupUntil, damagePopupStarted;
        public HitOutcome? LastHit { get; private set; }
        public HitZone LastHitZone { get; private set; }
        public bool MarkerVisible => marker != null && marker.enabled;
        public string MarkerText => marker != null ? marker.text : "";
        public string WeaponText => weaponLabel != null ? weaponLabel.text : "";
        public bool DamagePopupVisible => damagePopup != null && damagePopup.enabled;
        public string DamagePopupText => damagePopup != null ? damagePopup.text : "";
        public bool ChargeBarVisible => chargeBar != null && chargeBar.activeSelf;
        public float ChargeFillAmount => chargeFill != null ? chargeFill.fillAmount : 0f;
        private void OnEnable()
        {
#if UNITY_SERVER
            enabled = false; return;
#else
            Create(); menu = FindAnyObjectByType<InGameMenuController>();
            NetworkPlayer.OnLocalPlayerSpawned += Spawned; NetworkPlayer.OnLocalPlayerDespawned += Despawned;
            NetworkCombat.AttackObserved += OtherAttack;
            NetworkCombat.ImpactObserved += OtherImpact;
            if (NetworkClient.localPlayer != null) Bind(NetworkClient.localPlayer.GetComponent<NetworkHealth>());
            else if (!NetworkClient.active && !NetworkServer.active)
            {
                if (offlineCombat != null)
                    ConfigureOffline(offlineCombat as ICombatPresentationSource, offlineCombat.GetComponent<IHealthSource>());
                else BindSource(configuredCombat, configuredHealth, null);
            }
            else Bind(null);
#endif
        }
        public void ConfigureOffline(ICombatPresentationSource source, IHealthSource sourceHealth)
        {
            configuredCombat = source; configuredHealth = sourceHealth;
            if (isActiveAndEnabled && !NetworkClient.active && !NetworkServer.active) BindSource(source, sourceHealth, null);
        }
        private void Spawned(NetworkPlayer player) { if (player.isLocalPlayer) Bind(player.GetComponent<NetworkHealth>()); }
        private void Despawned(NetworkPlayer player) { if (health != null && player.gameObject == health.gameObject) Bind(null); }
        private void Bind(NetworkHealth next)
            => BindSource(next != null ? next.GetComponent<NetworkCombat>() : null, next, next);
        private void BindSource(ICombatPresentationSource next, IHealthSource nextHealth, NetworkHealth nextNetworkHealth)
        {
            if (healthSource != null) healthSource.OnHealthChanged -= HpChanged;
            if (health != null) health.OnLifecycleChanged -= LifecycleChanged;
            if (combat != null) { combat.AttackExecuted -= Attack; combat.ImpactConfirmed -= Confirmed; }
            health = nextNetworkHealth; combat = next; healthSource = nextHealth;
            observedActor = next is Component component ? component.transform : null;
            networkCombat = health != null ? health.GetComponent<NetworkCombat>() : null;
            chargeSource = next as ISlipperChargePresentationSource
                ?? (health != null ? health.GetComponent<ISlipperChargePresentationSource>()
                    : next is Component comp ? comp.GetComponent<ISlipperChargePresentationSource>() : null);
            if (healthSource != null) { previousHp = healthSource.CurrentHealth; healthSource.OnHealthChanged += HpChanged; }
            if (health != null) health.OnLifecycleChanged += LifecycleChanged;
            if (combat != null) { combat.AttackExecuted += Attack; combat.ImpactConfirmed += Confirmed; }
            Clear();
        }
        private void LifecycleChanged()
        {
            var keepDamage = health != null && health.IsDead && health.IsBindingReady;
            var until = damagePopupUntil; var started = damagePopupStarted;
            Clear();
            if (keepDamage) { damagePopupUntil = until; damagePopupStarted = started; }
        }
        private bool DamageFeedbackAllowed => combat != null && healthSource != null
            && (health != null ? health.isLocalPlayer && health.IsBindingReady && !health.IsRetainedBody
                && (!(NetworkManager.singleton is ArenaNetworkManager manager) || manager.ClientBaselineReady)
                : !NetworkClient.active && !NetworkServer.active);
        private void Clear()
        {
            markerUntil = injuryUntil = damagePopupUntil = damagePopupStarted = 0; LastHit = null; LastHitZone = HitZone.Body;
            lastUses = lastMaximum = lastTenth = -1; lastMode = (WeaponMode)255; lastKind = (WeaponKind)255;
            lastReticleKind = (WeaponKind)255; lastReticleChargeStep = -1; lastReticleEquipped = lastReticleCharging = false;
            if (marker != null) marker.enabled = false;
            if (injury != null) injury.enabled = false;
            if (damagePopup != null) damagePopup.enabled = false;
            if (chargeBar != null) chargeBar.SetActive(false);
            if (pickupPrompt != null) pickupPrompt.text = "";
            if (pickupPlate != null) pickupPlate.SetActive(false);
            nextPickupQuery = 0;
            foreach (var effect in effects)
                if (effect != null) { effect.Until = 0; effect.Line.enabled = false; effect.Impact.SetActive(false); }
        }
        private bool Allowed
        {
            get
            {
                if (combat == null || healthSource == null || healthSource.CurrentHealth <= 0 || !combat.CanPresentCombat)
                    return false;
                if (health != null)
                    return health.isLocalPlayer && health.IsLifecycleBound && health.MatchPhase == MatchLifecyclePhase.InProgress
                        && health.LifeState == ParticipantLifeState.Alive
                        && (!(NetworkManager.singleton is ArenaNetworkManager manager) || manager.ClientBaselineReady);
                if (NetworkClient.active || NetworkServer.active) return false;
                var offline = MatchHudRegistry.OfflineState;
                return offline == null || (offline.Phase == MatchLifecyclePhase.InProgress && offline.LocalLifeState == ParticipantLifeState.Alive);
            }
        }
        private void HpChanged(int hp, int max)
        {
            if (hp < previousHp && DamageFeedbackAllowed)
            {
                var delta = previousHp - hp;
                var now = Time.unscaledTimeAsDouble;
                if (hp > 0) injuryUntil = now + .25;
                if (damagePopup != null)
                {
                    damagePopupStarted = now;
                    damagePopupUntil = now + .85;
                    damagePopup.SetText("-{0} HP", delta);
                    damagePopup.color = PartyUiTheme.SoftCoral;
                    damagePopup.rectTransform.anchoredPosition = new Vector2(0f, -80f);
                    damagePopup.enabled = true;
                }
            }
            previousHp = hp;
        }
        private static Color Tint(HitOutcome outcome) => outcome == HitOutcome.Elimination ? PartyUiTheme.SoftCoral
            : outcome == HitOutcome.Buffed ? PartyUiTheme.GoldenAmber : outcome == HitOutcome.BlockedByObstacle ? PartyUiTheme.OceanMuted : PartyUiTheme.SurfaceHighlight;
        private void Confirmed(AttackExecutedEvent hit)
        {
            if (!Allowed) return;
            if (health != null && (hit.SessionId != health.SessionId || hit.LifeId != health.LifeId
                || hit.BindingGeneration != health.BindingGeneration)) return;
            if (hit.IsThrow || hit.Weapon == WeaponMode.Ranged || hit.ContactAt > 0) ShowEffect(hit, true);
            LastHit = hit.Outcome;
            LastHitZone = hit.HitZone;
            if (hit.Outcome == HitOutcome.Missed || hit.Outcome == HitOutcome.BlockedByObstacle) return;
            markerUntil = Time.unscaledTimeAsDouble + (hit.HitZone != HitZone.Body ? .45 : .3);
            var ko = hit.Outcome == HitOutcome.Elimination;
            if (hit.HitZone == HitZone.Face)
                marker.SetText(ko ? "FACE!  KO" : "FACE!  -{0}", hit.Damage);
            else if (hit.HitZone == HitZone.Head)
                marker.SetText(hit.Kind == WeaponKind.FishGun ? (ko ? "HEADSHOT!  KO" : "HEADSHOT!  -{0}") : (ko ? "HEAD!  KO" : "HEAD!  -{0}"), hit.Damage);
            else if (hit.HitZone == HitZone.Butt)
                marker.SetText(ko ? "BUTT HIT!  KO" : "BUTT HIT!  -{0}", hit.Damage);
            else if (ko) marker.SetText("X  KO");
            else marker.SetText("X  -{0}", hit.Damage);
            marker.color = Tint(hit.Outcome);
            marker.rectTransform.anchoredPosition = Vector2.zero;
        }
        private void Attack(AttackExecutedEvent hit)
        {
            if (hit.IsThrow || hit.Weapon == WeaponMode.Ranged || hit.ContactAt > 0) return;
            ShowEffect(hit, false);
        }
        private void OtherAttack(AttackExecutedEvent hit)
        { if (networkCombat != null && hit.ShooterNetId != networkCombat.netId) Attack(hit); }
        private void OtherImpact(AttackExecutedEvent hit)
        { if (networkCombat != null && hit.ShooterNetId != networkCombat.netId) ShowEffect(hit, true); }
        private void ShowEffect(AttackExecutedEvent hit, bool impactOnly)
        {
            if (!Allowed || health != null && hit.SessionId != health.SessionId) return;
            var effect = effects[nextEffect]; nextEffect = (nextEffect + 1) % effects.Length;
            effect.Until = Time.unscaledTimeAsDouble + .12;
            var impact = new Vector3(hit.ImpactX, hit.ImpactY, hit.ImpactZ);
            effect.Line.SetPosition(0, impactOnly ? impact + Vector3.up * .05f : new Vector3(hit.OriginX, hit.OriginY, hit.OriginZ));
            effect.Line.SetPosition(1, impact); effect.Line.startColor = effect.Line.endColor = Tint(hit.Outcome);
            effect.Line.enabled = true;
            effect.Impact.transform.position = impact; effect.Impact.SetActive(hit.Outcome != HitOutcome.Missed);
            effect.Properties.SetColor("_BaseColor", Tint(hit.Outcome)); effect.Properties.SetColor("_Color", Tint(hit.Outcome));
            effect.Renderer.SetPropertyBlock(effect.Properties);
        }
        private void Update()
        {
            if (canvas == null) return;
            var allowed = Allowed && (menu == null || !menu.IsPaused);
            var now = Time.unscaledTimeAsDouble;
            var damageVisible = DamageFeedbackAllowed && now < damagePopupUntil && (menu == null || !menu.IsPaused);
            canvas.SetActive(allowed || damageVisible);
            if (damagePopup != null)
            {
                var showDamage = now < damagePopupUntil;
                damagePopup.enabled = showDamage;
                if (showDamage)
                {
                    var progress = Mathf.Clamp01((float)((now - damagePopupStarted) / System.Math.Max(0.01, damagePopupUntil - damagePopupStarted)));
                    damagePopup.rectTransform.anchoredPosition = new Vector2(0f, -80f + progress * 52f);
                    var color = PartyUiTheme.SoftCoral;
                    color.a = 1f - progress;
                    damagePopup.color = color;
                }
            }
            weaponLabel.enabled = cooldown.enabled = allowed;
            if (crosshairRoot != null) crosshairRoot.SetActive(allowed);
            if (!allowed)
            {
                marker.enabled = injury.enabled = false;
                usageBar.SetActive(false); chargeBar.SetActive(false); pickupPlate.SetActive(false);
                if (!damageVisible) Clear();
                return;
            }
            if (now >= nextPickupQuery)
            {
                nextPickupQuery = now + .1;
                UpdatePickupPrompt();
            }
            marker.enabled = now < markerUntil; injury.enabled = now < injuryUntil;
            var charging = chargeSource != null && chargeSource.IsChargingSlipper;
            var chargeProgress = charging ? chargeSource.ChargeProgress : 0f;
            if (chargeBar != null)
            {
                chargeBar.SetActive(charging);
                if (charging)
                {
                    chargeFill.fillAmount = chargeProgress;
                    chargeFill.color = Color.Lerp(PartyUiTheme.GoldenAmber, PartyUiTheme.SoftCoral, chargeProgress);
                    chargeLabel.SetText(chargeProgress >= 0.95f ? "MAX CHARGE!" : "CHARGING...");
                }
            }
            UpdateReticle(combat.HasEquippedWeapon, combat.EquippedKind, charging, chargeProgress);
            if (lastMode != combat.EquippedWeapon || lastKind != combat.EquippedKind || lastUses != combat.RemainingUses
                || lastMaximum != combat.MaximumUses || lastEquipped != combat.HasEquippedWeapon)
            {
                lastMode = combat.EquippedWeapon; lastUses = combat.RemainingUses;
                lastKind = combat.EquippedKind;
                lastMaximum = combat.MaximumUses; lastEquipped = combat.HasEquippedWeapon;
                usageBar.SetActive(lastEquipped);
                remaining.fillAmount = lastMaximum > 0 ? Mathf.Clamp01((float)lastUses / lastMaximum) : 0;
                ActiveWeaponIconKey = WeaponIconCatalog.KeyFor(lastEquipped, lastMode, lastKind);
                if (weaponIcon != null)
                {
                    var sprite = WeaponIconCatalog.Load(ActiveWeaponIconKey);
                    weaponIcon.sprite = sprite;
                    weaponIcon.enabled = sprite != null;
                }
                if (!lastEquipped) weaponLabel.SetText("UNARMED");
                else if (lastMode == WeaponMode.Ranged) weaponLabel.SetText("FISH GUN | {0}/{1}", (float)lastUses, lastMaximum);
                else if (lastKind == WeaponKind.Broom) weaponLabel.SetText("BROOM | {0}/{1}", (float)lastUses, lastMaximum);
                else weaponLabel.SetText("SLIPPER | {0}/{1}", (float)lastUses, lastMaximum);
            }
            var tenth = Mathf.CeilToInt((float)combat.CooldownRemaining * 10);
            cooldown.enabled = tenth > 0;
            if (lastTenth != tenth) { lastTenth = tenth; cooldown.SetText("Cooldown: {0:1}s", tenth / 10f); }
            foreach (var effect in effects)
                if (effect.Until <= now) { effect.Line.enabled = false; effect.Impact.SetActive(false); }
        }
        private void UpdatePickupPrompt()
        {
            pickupPrompt.text = "";
            pickupPlate.SetActive(false);
            if (observedActor == null || !combat.HasEquippedWeapon) return;
            var radius = NetworkLootItem.InteractionRadius;
            var count = Physics.OverlapSphereNonAlloc(observedActor.position, radius, nearbyLoot, 1 << 9, QueryTriggerInteraction.Collide);
            var found = false; var best = radius * radius;
            for (var i = 0; i < count; i++)
            {
                var collider = nearbyLoot[i]; nearbyLoot[i] = null;
                var item = collider.GetComponentInParent<ICombatLootPresentationSource>();
                if (item == null || item.IsBullet || item.IsFlying || item.IsCollected || item is NetworkLootItem replica && !replica.isClient) continue;
                var component = item as Component; if (component == null) continue;
                if ((component.transform.position - observedActor.position).sqrMagnitude <= best) { found = true; break; }
            }
            if (!found) return;
            pickupPlate.SetActive(true);
            pickupPrompt.text = "Hands full  |  G: throw first";
        }
        private TMP_Text Label(string name, Vector2 anchor, Vector2 offset, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)); go.transform.SetParent(canvas.transform, false);
            var rect = go.GetComponent<RectTransform>(); rect.anchorMin = rect.anchorMax = anchor; rect.pivot = anchor; rect.anchoredPosition = offset; rect.sizeDelta = size;
            var text = go.GetComponent<TextMeshProUGUI>(); text.fontSize = 22; text.raycastTarget = false; return text;
        }
        private void Create()
        {
            canvas = new GameObject("Combat feedback", typeof(RectTransform), typeof(Canvas)); canvas.transform.SetParent(transform, false);
            var canvasRect = canvas.GetComponent<RectTransform>();
            canvasRect.anchorMin = Vector2.zero; canvasRect.anchorMax = Vector2.one;
            canvasRect.offsetMin = canvasRect.offsetMax = Vector2.zero;
            var scaler = canvas.AddComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = .5f;
            var root = canvas.GetComponent<Canvas>(); root.renderMode = RenderMode.ScreenSpaceOverlay; root.sortingOrder = 20;
            pickupPlate = new GameObject("Pickup prompt panel", typeof(RectTransform), typeof(Image)); pickupPlate.transform.SetParent(canvas.transform, false);
            var pickupRect = pickupPlate.GetComponent<RectTransform>(); pickupRect.anchorMin = pickupRect.anchorMax = pickupRect.pivot = new Vector2(.5f, 0);
            pickupRect.anchoredPosition = new Vector2(0, 56); pickupRect.sizeDelta = new Vector2(700, 58);
            PartyUiTheme.StyleCard(pickupPlate.GetComponent<Image>(), PartyUiTheme.WarmCreamPanel); pickupPlate.GetComponent<Image>().raycastTarget = false;
            pickupPrompt = Label("Nearby pickup", new Vector2(.5f, 0), new Vector2(0, 56), new Vector2(700, 58));
            pickupPrompt.fontSize = 28; pickupPrompt.alignment = TextAlignmentOptions.Center; pickupPrompt.color = PartyUiTheme.DeepOcean;
            var loadout = new GameObject("Loadout panel", typeof(RectTransform), typeof(Image)); loadout.transform.SetParent(canvas.transform, false);
            var loadoutRect = loadout.GetComponent<RectTransform>(); loadoutRect.anchorMin = loadoutRect.anchorMax = loadoutRect.pivot = Vector2.zero;
            loadoutRect.anchoredPosition = new Vector2(32, 32); loadoutRect.sizeDelta = new Vector2(384, 152);
            var loadoutImg = loadout.GetComponent<Image>();
            PartyUiTheme.StyleCard(loadoutImg, PartyUiTheme.WarmCreamPanel); loadoutImg.raycastTarget = false;

            var iconSlot = new GameObject("WeaponIconSlot", typeof(RectTransform), typeof(Image)); iconSlot.transform.SetParent(loadout.transform, false);
            var slotRect = iconSlot.GetComponent<RectTransform>(); slotRect.anchorMin = slotRect.anchorMax = slotRect.pivot = new Vector2(0, 0.5f);
            slotRect.anchoredPosition = new Vector2(18, 0); slotRect.sizeDelta = new Vector2(88, 88);
            var slotImg = iconSlot.GetComponent<Image>();
            slotImg.color = PartyUiTheme.SurfaceHighlight; slotImg.sprite = PartyUiTheme.ButtonSprite; slotImg.type = Image.Type.Sliced; slotImg.raycastTarget = false;
            PartyUiTheme.EnsureOutline(iconSlot, PartyUiTheme.WarmNeutralBorder, new Vector2(1, -1));

            var iconGo = new GameObject("WeaponIcon", typeof(RectTransform), typeof(Image)); iconGo.transform.SetParent(iconSlot.transform, false);
            var iconRect = iconGo.GetComponent<RectTransform>(); iconRect.anchorMin = Vector2.zero; iconRect.anchorMax = Vector2.one;
            iconRect.offsetMin = new Vector2(6, 6); iconRect.offsetMax = new Vector2(-6, -6);
            weaponIcon = iconGo.GetComponent<Image>(); weaponIcon.preserveAspect = true; weaponIcon.raycastTarget = false;
            var initialSprite = WeaponIconCatalog.Load(WeaponIconCatalog.FistKey);
            weaponIcon.sprite = initialSprite; weaponIcon.enabled = initialSprite != null;

            usageSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f));
            marker = Label("Confirmed hit", new Vector2(.5f, .5f), Vector2.zero, new Vector2(280, 56)); marker.alignment = TextAlignmentOptions.Center;
            marker.fontStyle = FontStyles.Bold;
            var markerShadow = marker.gameObject.AddComponent<Shadow>(); markerShadow.effectColor = PartyUiTheme.DeepOcean; markerShadow.effectDistance = new Vector2(1, -1);
            marker.outlineColor = PartyUiTheme.DeepOcean; marker.outlineWidth = .14f; marker.fontMaterial.EnableKeyword("OUTLINE_ON");
            CreateReticle();
            damagePopup = Label("Damage popup", new Vector2(.5f, .5f), new Vector2(0, -80), new Vector2(220, 48));
            damagePopup.alignment = TextAlignmentOptions.Center; damagePopup.fontSize = 30;
            PocketArenaStyle.ApplyPlayfulStyle(damagePopup); damagePopup.color = PartyUiTheme.SoftCoral; damagePopup.enabled = false;
            chargeBar = new GameObject("Slipper charge", typeof(RectTransform), typeof(Image)); chargeBar.transform.SetParent(loadout.transform, false);
            var chargeRect = chargeBar.GetComponent<RectTransform>(); chargeRect.anchorMin = chargeRect.anchorMax = chargeRect.pivot = Vector2.zero;
            chargeRect.anchoredPosition = new Vector2(116, 42); chargeRect.sizeDelta = new Vector2(246, 9);
            var chargeBg = chargeBar.GetComponent<Image>(); chargeBg.color = PartyUiTheme.WarmNeutral; chargeBg.raycastTarget = false;
            var chargeFillGo = new GameObject("ChargeFill", typeof(RectTransform), typeof(Image)); chargeFillGo.transform.SetParent(chargeBar.transform, false);
            var chargeFillRect = chargeFillGo.GetComponent<RectTransform>(); chargeFillRect.anchorMin = Vector2.zero; chargeFillRect.anchorMax = Vector2.one;
            chargeFillRect.offsetMin = new Vector2(2, 2); chargeFillRect.offsetMax = new Vector2(-2, -2);
            chargeFill = chargeFillGo.GetComponent<Image>(); chargeFill.type = Image.Type.Filled; chargeFill.fillMethod = Image.FillMethod.Horizontal;
            chargeFill.raycastTarget = false;
            chargeLabel = new GameObject("ChargeLabel", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            chargeLabel.transform.SetParent(chargeBar.transform, false);
            var chargeLabelRect = chargeLabel.rectTransform; chargeLabelRect.anchorMin = chargeLabelRect.anchorMax = chargeLabelRect.pivot = new Vector2(.5f, 0);
            chargeLabelRect.anchoredPosition = new Vector2(0, -24); chargeLabelRect.sizeDelta = new Vector2(200, 24);
            chargeLabel.fontSize = 18; chargeLabel.fontStyle = FontStyles.Bold; chargeLabel.alignment = TextAlignmentOptions.Center;
            chargeLabel.color = PartyUiTheme.DeepOcean; chargeLabel.raycastTarget = false;
            chargeBar.SetActive(false);
            weaponLabel = Label("Weapon", Vector2.zero, new Vector2(148, 138), new Vector2(246, 32));
            weaponLabel.fontSize = 22; weaponLabel.fontStyle = FontStyles.Bold; weaponLabel.alignment = TextAlignmentOptions.MidlineLeft; weaponLabel.color = PartyUiTheme.DeepOcean;
            cooldown = Label("Cooldown", Vector2.zero, new Vector2(148, 110), new Vector2(246, 24));
            cooldown.fontSize = 18; cooldown.alignment = TextAlignmentOptions.MidlineLeft; cooldown.color = PartyUiTheme.OceanMuted;
            usageBar = new GameObject("Weapon uses", typeof(RectTransform), typeof(Image)); usageBar.transform.SetParent(canvas.transform, false);
            var barRect = usageBar.GetComponent<RectTransform>(); barRect.anchorMin = barRect.anchorMax = barRect.pivot = Vector2.zero;
            barRect.anchoredPosition = new Vector2(148, 100); barRect.sizeDelta = new Vector2(246, 6);
            var background = usageBar.GetComponent<Image>(); background.color = PartyUiTheme.WarmNeutral; background.raycastTarget = false;
            var fill = new GameObject("Remaining", typeof(RectTransform), typeof(Image)); fill.transform.SetParent(usageBar.transform, false);
            var fillRect = fill.GetComponent<RectTransform>(); fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
            remaining = fill.GetComponent<Image>(); remaining.type = Image.Type.Filled; remaining.fillMethod = Image.FillMethod.Horizontal;
            remaining.sprite = usageSprite;
            if (chargeFill != null) chargeFill.sprite = usageSprite;
            remaining.color = PartyUiTheme.MeadowGreen; remaining.raycastTarget = false;
            var flash = new GameObject("Damage taken", typeof(RectTransform), typeof(Image)); flash.transform.SetParent(canvas.transform, false);
            var rect = flash.GetComponent<RectTransform>(); rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
            injury = flash.GetComponent<Image>(); injury.color = new Color(1, 0, 0, .15f); injury.raycastTarget = false;
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            material = shader != null ? new Material(shader) : new Material(Graphic.defaultGraphicMaterial);
            for (var i = 0; i < effects.Length; i++)
            {
                var line = new GameObject("Shot tracer").AddComponent<LineRenderer>(); line.transform.SetParent(transform, false);
                line.gameObject.layer = 2; line.sharedMaterial = material; line.positionCount = 2; line.startWidth = line.endWidth = .025f;
                var impact = GameObject.CreatePrimitive(PrimitiveType.Sphere); impact.name = "Shot impact"; impact.layer = 2;
                impact.transform.SetParent(transform, false); impact.transform.localScale = Vector3.one * .1f; impact.GetComponent<Collider>().enabled = false;
                var renderer = impact.GetComponent<Renderer>(); renderer.sharedMaterial = material;
                effects[i] = new Effect { Line = line, Impact = impact, Renderer = renderer };
            }
        }
        private void CreateReticle()
        {
            crosshairRoot = new GameObject("Crosshair", typeof(RectTransform));
            crosshairRoot.transform.SetParent(canvas.transform, false);
            var rootRect = crosshairRoot.GetComponent<RectTransform>();
            rootRect.anchorMin = rootRect.anchorMax = rootRect.pivot = new Vector2(.5f, .5f);
            rootRect.anchoredPosition = Vector2.zero;
            rootRect.sizeDelta = new Vector2(48f, 48f);

            reticleDot = CreateReticlePiece("CenterDot", rootRect);
            reticleTicks = new[]
            {
                CreateReticlePiece("TickTop", rootRect),
                CreateReticlePiece("TickBottom", rootRect),
                CreateReticlePiece("TickLeft", rootRect),
                CreateReticlePiece("TickRight", rootRect)
            };
            UpdateReticle(false, WeaponKind.Unarmed, false, 0f);
        }

        private Image CreateReticlePiece(string pieceName, RectTransform parent)
        {
            var go = new GameObject(pieceName, typeof(RectTransform), typeof(Image), typeof(Outline));
            go.transform.SetParent(parent, false);
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            var img = go.GetComponent<Image>();
            img.sprite = usageSprite;
            img.raycastTarget = false;
            var outline = go.GetComponent<Outline>();
            outline.effectColor = new Color(0.05f, 0.08f, 0.14f, 0.95f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);
            outline.useGraphicAlpha = true;
            return img;
        }

        private void UpdateReticle(bool equipped, WeaponKind kind, bool charging, float chargeProgress)
        {
            if (crosshairRoot == null || reticleDot == null || reticleTicks == null) return;
            var chargeStep = charging ? Mathf.RoundToInt(Mathf.Clamp01(chargeProgress) * 100f) : 0;
            if (lastReticleEquipped == equipped && lastReticleKind == kind
                && lastReticleCharging == charging && lastReticleChargeStep == chargeStep) return;
            lastReticleEquipped = equipped;
            lastReticleKind = kind;
            lastReticleCharging = charging;
            lastReticleChargeStep = chargeStep;

            bool showTicks;
            float gap, length, thickness, dotSize;
            Color color;
            if (!equipped)
            {
                showTicks = false;
                gap = 0f; length = 0f; thickness = 2f; dotSize = 5f;
                color = new Color(PartyUiTheme.SurfaceHighlight.r, PartyUiTheme.SurfaceHighlight.g, PartyUiTheme.SurfaceHighlight.b, 0.85f);
            }
            else if (kind == WeaponKind.FishGun)
            {
                showTicks = true;
                gap = 6f; length = 9f; thickness = 2.5f; dotSize = 4f;
                color = PartyUiTheme.SurfaceHighlight;
            }
            else if (kind == WeaponKind.Slipper)
            {
                var c = charging ? Mathf.Clamp01(chargeProgress) : 0f;
                showTicks = true;
                gap = Mathf.Lerp(13f, 5f, c);
                length = Mathf.Lerp(9f, 11f, c);
                thickness = 3f;
                dotSize = Mathf.Lerp(4.5f, 5.5f, c);
                color = charging ? Color.Lerp(PartyUiTheme.GoldenAmber, PartyUiTheme.SoftCoral, c) : PartyUiTheme.GoldenAmber;
            }
            else
            {
                showTicks = true;
                gap = 11f; length = 10f; thickness = 3f; dotSize = 4.5f;
                color = PartyUiTheme.WarmCream;
            }

            CrosshairTickGap = gap;
            reticleDot.color = color;
            reticleDot.rectTransform.anchoredPosition = Vector2.zero;
            reticleDot.rectTransform.sizeDelta = new Vector2(dotSize, dotSize);

            var offset = gap + length * 0.5f;
            for (var i = 0; i < reticleTicks.Length; i++)
            {
                var tick = reticleTicks[i];
                tick.gameObject.SetActive(showTicks);
                if (!showTicks) continue;
                tick.color = color;
                var horizontal = i >= 2;
                tick.rectTransform.sizeDelta = horizontal ? new Vector2(length, thickness) : new Vector2(thickness, length);
                tick.rectTransform.anchoredPosition = i == 0 ? new Vector2(0f, offset)
                    : i == 1 ? new Vector2(0f, -offset)
                    : i == 2 ? new Vector2(-offset, 0f)
                    : new Vector2(offset, 0f);
            }
        }

        private void OnDisable()
        {
            NetworkPlayer.OnLocalPlayerSpawned -= Spawned; NetworkPlayer.OnLocalPlayerDespawned -= Despawned;
            NetworkCombat.AttackObserved -= OtherAttack; Bind(null);
            NetworkCombat.ImpactObserved -= OtherImpact;
            foreach (var effect in effects) if (effect != null) { Destroy(effect.Line.gameObject); Destroy(effect.Impact); }
            if (usageSprite != null) Destroy(usageSprite);
            if (canvas != null) Destroy(canvas); if (material != null) Destroy(material);
            crosshairRoot = null; reticleDot = null; reticleTicks = null;
        }
    }
}
