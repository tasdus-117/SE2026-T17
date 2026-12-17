using System;
using System.Collections.Generic;
using System.Text;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    public sealed class KillFeedHudView : MonoBehaviour
    {
        [SerializeField] private MatchLifecycleHudView lifecycleHud = null;
        [SerializeField] private TextMeshProUGUI feedText = null;
        private readonly Dictionary<ICombatPresentationSource, Action<AttackExecutedEvent>> listeners = new Dictionary<ICombatPresentationSource, Action<AttackExecutedEvent>>();
        private readonly List<Evidence> impacts = new List<Evidence>(8);
        private readonly TMP_Text[] labels = new TMP_Text[5];
        private readonly Image[] icons = new Image[5];
        private readonly CanvasGroup[] groups = new CanvasGroup[5];
        private readonly StringBuilder aggregate = new StringBuilder(128);
        private int activeRowCount;
        private struct Evidence { public int Slot; public double Time; public WeaponKind Kind; }
        public string FeedText => feedText != null ? feedText.text : "";
        public static string HighlightName(string name)
        {
            name = name ?? "Player";
            // Disarm user markup while retaining literal names visually inside the color wrapper.
            if (name.IndexOf('<') >= 0) name = "<noparse>" + name.Replace("<", "<\u200b") + "</noparse>";
            return "<color=#FACC15><b>" + name + "</b></color>";
        }
        public static string FormatEntry(string killer, string victim)
            => string.IsNullOrEmpty(killer) ? HighlightName(victim) + " fell into the void"
                : HighlightName(killer) + " eliminated " + HighlightName(victim);
        private void OnEnable()
        {
            MatchHudRegistry.OfflineChanged += BindOffline;
            NetworkCombat.ImpactObserved += NetworkImpact;
            BindOffline();
        }
        private void BindOffline()
        {
            foreach (var pair in listeners) pair.Key.ImpactConfirmed -= pair.Value;
            listeners.Clear(); impacts.Clear();
            if (MatchHudRegistry.OfflineState == null) return;
            foreach (var component in FindObjectsByType<MonoBehaviour>())
            {
                if (!(component is ICombatPresentationSource source)) continue;
                var slotSource = component.GetComponent<IOfflineSlotSource>();
                var slot = slotSource != null ? slotSource.OfflineSlot : component.GetComponent<SmallArena.Input.PlayerInputHandler>() != null ? 0 : -1;
                if (slot < 0) continue;
                Action<AttackExecutedEvent> callback = value => Record(slot, value);
                listeners[source] = callback; source.ImpactConfirmed += callback;
            }
        }
        private void NetworkImpact(AttackExecutedEvent value)
        {
            if (NetworkClient.spawned.TryGetValue(value.ShooterNetId, out var actor) && actor.TryGetComponent<NetworkHealth>(out var health))
                Record(health.SlotIndex, value);
        }
        private void Record(int slot, AttackExecutedEvent value)
        {
            var state = lifecycleHud != null ? lifecycleHud.ActiveState : null;
            if (state == null || value.Outcome != HitOutcome.Elimination || (!state.IsOfflineMatch && state.SessionId != value.SessionId)) return;
            if (impacts.Count == 8) impacts.RemoveAt(0);
            impacts.Add(new Evidence { Slot = slot, Time = state.FeedClockNow, Kind = value.Kind });
        }
        private static readonly Color32 TextShadowColor = new Color32(11, 19, 28, 217);
        public void EnsureLayout()
        {
            if (labels[0] != null) return;
            var root = transform.Find("KillFeedRows");
            if (root == null) { root = new GameObject("KillFeedRows", typeof(RectTransform)).transform; root.SetParent(transform, false); }
            var rootImage = root.GetComponent<Image>();
            if (rootImage != null) { rootImage.sprite = null; rootImage.color = Color.clear; rootImage.raycastTarget = false; }
            foreach (var border in root.GetComponents<Outline>()) border.enabled = false;
            var rect = (RectTransform)root; rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
            rect.anchoredPosition = new Vector2(-32, -148); rect.sizeDelta = new Vector2(620, 240);
            for (var i = 0; i < labels.Length; i++)
            {
                var row = root.Find("FeedRow" + i);
                if (row == null) { row = new GameObject("FeedRow" + i, typeof(RectTransform), typeof(Image), typeof(CanvasGroup)).transform; row.SetParent(root, false); }
                var r = (RectTransform)row; r.anchorMin = new Vector2(0, 1); r.anchorMax = Vector2.one; r.pivot = new Vector2(.5f, 1);
                r.anchoredPosition = new Vector2(0, -i * 46); r.sizeDelta = new Vector2(0, 42);
                var rowImage = row.GetComponent<Image>();
                if (rowImage != null) { rowImage.type = Image.Type.Simple; rowImage.sprite = null; rowImage.color = Color.clear; rowImage.raycastTarget = false; }
                foreach (var border in row.GetComponents<Outline>()) border.enabled = false;
                groups[i] = row.GetComponent<CanvasGroup>(); groups[i].blocksRaycasts = false;
                var icon = row.Find("WeaponIcon");
                if (icon == null) { icon = new GameObject("WeaponIcon", typeof(RectTransform), typeof(Image)).transform; icon.SetParent(row, false); }
                SaMenuLayout.Anchor(icon, .015f, .12f, .072f, .88f); icons[i] = icon.GetComponent<Image>(); icons[i].color = Color.white; icons[i].sprite = null; icons[i].type = Image.Type.Simple; icons[i].preserveAspect = true; icons[i].raycastTarget = false;
                var text = row.Find("Entry");
                if (text == null) { text = new GameObject("Entry", typeof(RectTransform), typeof(TextMeshProUGUI)).transform; text.SetParent(row, false); }
                SaMenuLayout.Anchor(text, .09f, .06f, .985f, .94f);
                labels[i] = text.GetComponent<TMP_Text>(); labels[i].font = feedText.font; labels[i].fontSize = 22;
                labels[i].richText = true; labels[i].color = PocketArenaStyle.Text; labels[i].raycastTarget = false;
                labels[i].alignment = TextAlignmentOptions.MidlineRight;
                if (Application.isPlaying)
                {
                    var shadow = text.GetComponent<Shadow>() ?? text.gameObject.AddComponent<Shadow>();
                    shadow.effectColor = TextShadowColor; shadow.effectDistance = new Vector2(1.5f, -1.5f);
                }
                else
                {
                    var existingShadow = text.GetComponent<Shadow>();
                    if (existingShadow != null) DestroyImmediate(existingShadow);
                }
                row.gameObject.SetActive(false);
            }
            feedText.gameObject.SetActive(false);
        }
        private void Update()
        {
            EnsureLayout();
            var state = lifecycleHud != null ? lifecycleHud.ActiveState : null;
            if (state == null || state.Feed.Count == 0)
            {
                if (activeRowCount > 0 || (feedText != null && feedText.text.Length > 0))
                {
                    for (var i = 0; i < labels.Length; i++) groups[i].gameObject.SetActive(false);
                    activeRowCount = 0;
                    if (feedText != null) feedText.text = "";
                }
                return;
            }
            aggregate.Clear(); var count = 0;
            for (var n = state.Feed.Count - 1; n >= 0 && count < labels.Length; n--)
            {
                var entry = state.Feed[n]; var remaining = 4 - (state.FeedClockNow - entry.ServerTime);
                if (remaining <= 0) continue;
                var text = FormatEntry(string.IsNullOrEmpty(entry.AttackerId) ? null : MatchStandingsTable.PlayerName(state, entry.AttackerSlot), MatchStandingsTable.PlayerName(state, entry.VictimSlot));
                aggregate.AppendLine(text); labels[count].text = text;
                groups[count].alpha = (float)Math.Min(1, remaining); groups[count].gameObject.SetActive(true);
                if (labels[count].isActiveAndEnabled && labels[count].fontMaterial != null && labels[count].outlineWidth <= 0f)
                { labels[count].outlineWidth = 0.18f; labels[count].outlineColor = TextShadowColor; }
                icons[count].enabled = false;
                for (var e = impacts.Count - 1; e >= 0; e--)
                    if (impacts[e].Slot == entry.AttackerSlot && Math.Abs(impacts[e].Time - entry.ServerTime) < .5 && !string.IsNullOrEmpty(entry.AttackerId))
                    {
                        var kind = impacts[e].Kind;
                        icons[count].sprite = WeaponIconCatalog.For(kind != WeaponKind.Unarmed, kind == WeaponKind.FishGun ? WeaponMode.Ranged : WeaponMode.Melee, kind);
                        icons[count].enabled = icons[count].sprite != null; break;
                    }
                // Late join/history entries have no weapon field on the existing wire contract: show KO, never guess a weapon.
                if (!icons[count].enabled) { icons[count].sprite = null; labels[count].text = "KO | " + text; }
                count++;
            }
            for (var i = count; i < labels.Length; i++) groups[i].gameObject.SetActive(false);
            activeRowCount = count;
            if (feedText != null) feedText.text = count == 0 ? "" : aggregate.ToString();
        }
        private void OnDisable()
        {
            MatchHudRegistry.OfflineChanged -= BindOffline; NetworkCombat.ImpactObserved -= NetworkImpact;
            foreach (var pair in listeners) pair.Key.ImpactConfirmed -= pair.Value;
            listeners.Clear(); impacts.Clear();
        }
    }
}
