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
        [SerializeField] private MonoBehaviour offlineCombat = null;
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
        private Material material;
        private GameObject canvas;
        private TMP_Text marker, weaponLabel, cooldown;
        private Image injury, remaining;
        private Sprite usageSprite;
        private GameObject usageBar;
        private NetworkHealth health;
        private NetworkCombat networkCombat;
        private ICombatPresentationSource combat, configuredCombat;
        private IHealthSource healthSource, configuredHealth;
        private InGameMenuController menu;
        private double markerUntil, injuryUntil;
        public HitOutcome? LastHit { get; private set; }
        public bool MarkerVisible => marker != null && marker.enabled;
        public string WeaponText => weaponLabel != null ? weaponLabel.text : "";
        private void OnEnable()
        {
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
            if (health != null) health.OnLifecycleChanged -= Clear;
            if (combat != null) { combat.AttackExecuted -= Attack; combat.ImpactConfirmed -= Confirmed; }
            health = nextNetworkHealth; combat = next; healthSource = nextHealth;
            networkCombat = health != null ? health.GetComponent<NetworkCombat>() : null;
            if (healthSource != null) { previousHp = healthSource.CurrentHealth; healthSource.OnHealthChanged += HpChanged; }
            if (health != null) health.OnLifecycleChanged += Clear;
            if (combat != null) { combat.AttackExecuted += Attack; combat.ImpactConfirmed += Confirmed; }
            Clear();
        }
        private void Clear()
        {
            markerUntil = injuryUntil = 0; LastHit = null; lastUses = lastMaximum = lastTenth = -1; lastMode = (WeaponMode)255;
            if (marker != null) marker.enabled = false;
            if (injury != null) injury.enabled = false;
            foreach (var effect in effects)
                if (effect != null) { effect.Until = 0; effect.Line.enabled = false; effect.Impact.SetActive(false); }
        }
        private bool Allowed => combat != null && healthSource != null && healthSource.CurrentHealth > 0 && combat.CanPresentCombat
            && (health == null ? !NetworkClient.active && !NetworkServer.active
                : health.isLocalPlayer && health.IsLifecycleBound && health.MatchPhase == MatchLifecyclePhase.InProgress
                && health.LifeState == ParticipantLifeState.Alive
                && (!(NetworkManager.singleton is ArenaNetworkManager manager) || manager.ClientBaselineReady));
        private void HpChanged(int hp, int max)
        { if (hp < previousHp && hp > 0 && Allowed) injuryUntil = Time.unscaledTimeAsDouble + .25; previousHp = hp; }
        private static Color Tint(HitOutcome outcome) => outcome == HitOutcome.Elimination ? Color.red
            : outcome == HitOutcome.Buffed ? new Color(1, .75f, .1f) : outcome == HitOutcome.BlockedByObstacle ? Color.gray : Color.white;
        private void Confirmed(AttackExecutedEvent hit)
        {
            if (!Allowed) return;
            if (health != null && (hit.SessionId != health.SessionId || hit.LifeId != health.LifeId
                || hit.BindingGeneration != health.BindingGeneration)) return;
            if (hit.IsThrow || hit.Weapon == WeaponMode.Ranged) ShowEffect(hit, true);
            LastHit = hit.Outcome;
            if (hit.Outcome == HitOutcome.Missed || hit.Outcome == HitOutcome.BlockedByObstacle) return;
            markerUntil = Time.unscaledTimeAsDouble + .3;
            if (hit.Outcome == HitOutcome.Elimination) marker.SetText("X  KO"); else marker.SetText("X  -{0}", hit.Damage);
            marker.color = Tint(hit.Outcome);
            marker.rectTransform.anchoredPosition = Vector2.zero;
        }
        private void Attack(AttackExecutedEvent hit)
        {
            if (hit.IsThrow || hit.Weapon == WeaponMode.Ranged) return;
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
            var allowed = Allowed && (menu == null || !menu.IsPaused);
            canvas.SetActive(allowed);
            if (!allowed) { Clear(); return; }
            var now = Time.unscaledTimeAsDouble;
            marker.enabled = now < markerUntil; injury.enabled = now < injuryUntil;
            if (lastMode != combat.EquippedWeapon || lastUses != combat.RemainingUses
                || lastMaximum != combat.MaximumUses || lastEquipped != combat.HasEquippedWeapon)
            {
                lastMode = combat.EquippedWeapon; lastUses = combat.RemainingUses;
                lastMaximum = combat.MaximumUses; lastEquipped = combat.HasEquippedWeapon;
                usageBar.SetActive(lastEquipped);
                remaining.fillAmount = lastMaximum > 0 ? Mathf.Clamp01((float)lastUses / lastMaximum) : 0;
                if (!lastEquipped) weaponLabel.SetText("UNARMED | E: pick up");
                else if (lastMode == WeaponMode.Ranged) weaponLabel.SetText("GUN | {0}/{1} | G: drop", (float)lastUses, lastMaximum);
                else weaponLabel.SetText("CLUB | {0}/{1} | G: throw", (float)lastUses, lastMaximum);
            }
            var tenth = Mathf.CeilToInt((float)combat.CooldownRemaining * 10);
            if (lastTenth != tenth) { lastTenth = tenth; cooldown.SetText("Cooldown: {0:1}s", tenth / 10f); }
            foreach (var effect in effects)
                if (effect.Until <= now) { effect.Line.enabled = false; effect.Impact.SetActive(false); }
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
            var root = canvas.GetComponent<Canvas>(); root.renderMode = RenderMode.ScreenSpaceOverlay; root.sortingOrder = 20;
            marker = Label("Confirmed hit", new Vector2(.5f, .5f), Vector2.zero, new Vector2(110, 50)); marker.alignment = TextAlignmentOptions.Center;
            var crosshair = Label("Crosshair", new Vector2(.5f, .5f), Vector2.zero, new Vector2(30, 30));
            crosshair.SetText("+"); crosshair.alignment = TextAlignmentOptions.Center;
            weaponLabel = Label("Weapon", Vector2.right, new Vector2(-25, 70), new Vector2(600, 40));
            cooldown = Label("Cooldown", Vector2.right, new Vector2(-25, 25), new Vector2(360, 40));
            usageBar = new GameObject("Weapon uses", typeof(RectTransform), typeof(Image)); usageBar.transform.SetParent(canvas.transform, false);
            var barRect = usageBar.GetComponent<RectTransform>(); barRect.anchorMin = barRect.anchorMax = barRect.pivot = Vector2.right;
            barRect.anchoredPosition = new Vector2(-25, 115); barRect.sizeDelta = new Vector2(360, 12);
            var background = usageBar.GetComponent<Image>(); background.color = new Color(.08f, .12f, .18f, .8f); background.raycastTarget = false;
            var fill = new GameObject("Remaining", typeof(RectTransform), typeof(Image)); fill.transform.SetParent(usageBar.transform, false);
            var fillRect = fill.GetComponent<RectTransform>(); fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
            remaining = fill.GetComponent<Image>(); remaining.type = Image.Type.Filled; remaining.fillMethod = Image.FillMethod.Horizontal;
            usageSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f));
            remaining.sprite = usageSprite;
            remaining.color = new Color(.2f, .85f, .8f); remaining.raycastTarget = false;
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
        private void OnDisable()
        {
            NetworkPlayer.OnLocalPlayerSpawned -= Spawned; NetworkPlayer.OnLocalPlayerDespawned -= Despawned;
            NetworkCombat.AttackObserved -= OtherAttack; Bind(null);
            NetworkCombat.ImpactObserved -= OtherImpact;
            foreach (var effect in effects) if (effect != null) { Destroy(effect.Line.gameObject); Destroy(effect.Impact); }
            if (usageSprite != null) Destroy(usageSprite);
            if (canvas != null) Destroy(canvas); if (material != null) Destroy(material);
        }
    }
}
