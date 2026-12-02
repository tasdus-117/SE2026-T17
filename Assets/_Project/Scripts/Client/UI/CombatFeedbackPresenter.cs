using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Cosmetic only. Pooled melee/impact feedback; flight bodies are replicated loot identities.</summary>
    public sealed class CombatFeedbackPresenter : MonoBehaviour
    {
        private sealed class Effect
        {
            public LineRenderer Line;
            public GameObject Impact;
            public Renderer Renderer;
            public readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
            public double Until;
        }
        private readonly Effect[] effects = new Effect[8];
        private int nextEffect, lastAmmo = -1, lastTenth = -1, previousHp;
        private WeaponMode lastMode = (WeaponMode)255;
        private Material material;
        private GameObject canvas;
        private TMP_Text marker, weaponLabel, cooldown;
        private Image injury;
        private NetworkHealth health;
        private NetworkCombat combat;
        private InGameMenuController menu;
        private double markerUntil, injuryUntil;
        public HitOutcome? LastHit { get; private set; }
        public bool MarkerVisible => marker != null && marker.enabled;
        public string WeaponText => weaponLabel != null ? weaponLabel.text : "";
        private void OnEnable()
        {
            Create(); menu = FindAnyObjectByType<InGameMenuController>();
            NetworkPlayer.OnLocalPlayerSpawned += Spawned; NetworkPlayer.OnLocalPlayerDespawned += Despawned;
            NetworkCombat.AttackObserved += Attack;
            NetworkCombat.ImpactObserved += Impact;
            Bind(NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<NetworkHealth>() : null);
        }
        private void Spawned(NetworkPlayer player) { if (player.isLocalPlayer) Bind(player.GetComponent<NetworkHealth>()); }
        private void Despawned(NetworkPlayer player) { if (health != null && player.gameObject == health.gameObject) Bind(null); }
        private void Bind(NetworkHealth next)
        {
            if (health != null) { health.OnHealthChanged -= HpChanged; health.OnLifecycleChanged -= Clear; }
            if (combat != null) combat.HitConfirmed -= Confirmed;
            health = next; combat = next != null ? next.GetComponent<NetworkCombat>() : null;
            if (health != null) { previousHp = health.CurrentHealth; health.OnHealthChanged += HpChanged; health.OnLifecycleChanged += Clear; }
            if (combat != null) combat.HitConfirmed += Confirmed;
            Clear();
        }
        private void Clear()
        {
            markerUntil = injuryUntil = 0; LastHit = null; lastAmmo = lastTenth = -1; lastMode = (WeaponMode)255;
            if (marker != null) marker.enabled = false;
            if (injury != null) injury.enabled = false;
            foreach (var effect in effects)
                if (effect != null) { effect.Until = 0; effect.Line.enabled = false; effect.Impact.SetActive(false); }
        }
        private bool Allowed => health != null && health.isLocalPlayer && health.IsLifecycleBound
            && health.MatchPhase == MatchLifecyclePhase.InProgress && health.LifeState == ParticipantLifeState.Alive
            && (!(NetworkManager.singleton is ArenaNetworkManager manager) || manager.ClientBaselineReady);
        private void HpChanged(int hp, int max)
        { if (hp < previousHp && hp > 0 && Allowed) injuryUntil = Time.unscaledTimeAsDouble + .25; previousHp = hp; }
        private static Color Tint(HitOutcome outcome) => outcome == HitOutcome.Elimination ? Color.red
            : outcome == HitOutcome.Buffed ? new Color(1, .75f, .1f) : outcome == HitOutcome.BlockedByObstacle ? Color.gray : Color.white;
        private void Confirmed(HitConfirmedMessage message)
        {
            if (!Allowed) return;
            var hit = message.Attack;
            LastHit = hit.Outcome;
            if (hit.Outcome == HitOutcome.Missed || hit.Outcome == HitOutcome.BlockedByObstacle) return;
            markerUntil = Time.unscaledTimeAsDouble + .3;
            if (hit.Outcome == HitOutcome.Elimination) marker.SetText("X  KO"); else marker.SetText("X  -{0}", hit.Damage);
            marker.color = Tint(hit.Outcome);
            marker.rectTransform.position = Mouse.current != null ? (Vector3)Mouse.current.position.ReadValue() : new Vector3(Screen.width / 2f, Screen.height / 2f);
        }
        private void Attack(AttackExecutedEvent hit)
        {
            if (hit.IsThrow || hit.Weapon == WeaponMode.Ranged) return;
            ShowEffect(hit, false);
        }
        private void Impact(AttackExecutedEvent hit) => ShowEffect(hit, true);
        private void ShowEffect(AttackExecutedEvent hit, bool impactOnly)
        {
            if (!Allowed || hit.SessionId != health.SessionId) return;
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
            if (lastMode != health.WeaponMode || lastAmmo != health.Ammunition)
            {
                lastMode = health.WeaponMode; lastAmmo = health.Ammunition;
                if (lastMode == WeaponMode.Melee) weaponLabel.SetText("MELEE | E: pick up | Q: switch | G: throw");
                else weaponLabel.SetText("RANGED | Ammo: {0} | E: pick up | Q: melee | G: throw", lastAmmo);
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
            weaponLabel = Label("Weapon", Vector2.right, new Vector2(-25, 70), new Vector2(600, 40));
            cooldown = Label("Cooldown", Vector2.right, new Vector2(-25, 25), new Vector2(360, 40));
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
            NetworkCombat.AttackObserved -= Attack; Bind(null);
            NetworkCombat.ImpactObserved -= Impact;
            foreach (var effect in effects) if (effect != null) { Destroy(effect.Line.gameObject); Destroy(effect.Impact); }
            if (canvas != null) Destroy(canvas); if (material != null) Destroy(material);
        }
    }
}
