using System;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    /// <summary>Shared presentation for the offline/online scoreboard and final standings.</summary>
    public sealed class MatchStandingsTable : MonoBehaviour
    {
        private sealed class Row
        {
            public Image Background = null;
            public TMP_Text[] Cells = null;
        }
        private readonly Row[] rows = new Row[4];
        private IMatchHudState rendered;
        private ulong revision = ulong.MaxValue;
        private TMP_Text info = null;
        private int lastSecond = -1;
#if !UNITY_SERVER
        private bool configured;
#endif

        public static string PlayerName(IMatchHudState state, int slot)
        {
            if (state.IsOfflineMatch)
                return slot == 0 ? ClientAccountRuntime.Instance?.Store.Current?.DisplayName ?? "Player" : state.DisplayNameFor(slot);
            var manager = NetworkManager.singleton as ArenaNetworkManager;
            if (manager != null && manager.CurrentRoom.Members != null)
                foreach (var member in manager.CurrentRoom.Members)
                    if (member.SlotIndex == slot && !string.IsNullOrWhiteSpace(member.DisplayName)) return member.DisplayName;
            return state.DisplayNameFor(slot);
        }

        public static MatchStandingsTable Ensure(GameObject panel, TMP_Text heading, TMP_Text legacyRows,
            TMP_Text footer = null, Button primary = null, Button secondary = null)
        {
            var table = panel.GetComponent<MatchStandingsTable>() ?? panel.AddComponent<MatchStandingsTable>();
            table.Configure(heading, legacyRows, footer, primary, secondary);
            return table;
        }

        public void Configure(TMP_Text heading, TMP_Text legacyRows, TMP_Text footer, Button primary, Button secondary)
        {
#if UNITY_SERVER
            return;
#else
            if (configured) return;
            configured = true;
            var root = (RectTransform)transform;
            root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.offsetMin = root.offsetMax = Vector2.zero;
            var dimmer = GetComponent<Image>();
            dimmer.sprite = null; dimmer.type = Image.Type.Simple; dimmer.color = new Color(PartyUiTheme.DeepOcean.r, PartyUiTheme.DeepOcean.g, PartyUiTheme.DeepOcean.b, .48f);
            foreach (var border in GetComponents<Outline>()) border.enabled = false;
            var card = Box(transform, "StandingsCard", PartyUiTheme.WarmCream);
            var rect = (RectTransform)card.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = Vector2.zero; rect.sizeDelta = new Vector2(1020, 620);
            PartyUiTheme.StyleCard(card, PartyUiTheme.WarmCream);
            var header = Box(card.transform, "SheetHeader", PartyUiTheme.WarmNeutral);
            Place(header.transform, .001f, .001f, .999f, .22f);
            heading.transform.SetParent(header.transform, false); Place(heading.transform, .035f, .13f, .965f, .64f);
            heading.fontSize = 40; heading.alignment = TextAlignmentOptions.MidlineLeft; heading.color = PartyUiTheme.DeepOcean;
            heading.richText = false; heading.raycastTarget = false;
            info = Text(header.transform, "ModeAndTimer", heading); Place(info.transform, .035f, .64f, .965f, .93f);
            info.fontSize = 21; info.color = PartyUiTheme.OceanMuted;
            var titles = new[] { "RANK", "PLAYER", "KOs", "FALLS", "PING / STATUS", "SCORE" };
            var left = new[] { .035f, .12f, .45f, .54f, .74f, .64f };
            var right = new[] { .115f, .44f, .53f, .635f, .98f, .735f };
            for (var c = 0; c < titles.Length; c++)
            {
                var label = Text(card.transform, "Column" + c, heading); label.text = titles[c]; label.fontSize = 18;
                label.color = PartyUiTheme.OceanMuted; Place(label.transform, left[c], .25f, right[c], .32f);
            }
            for (var i = 0; i < rows.Length; i++)
            {
                var bg = Box(card.transform, "StandingRow" + i, PartyUiTheme.WarmCream);
                Place(bg.transform, .025f, .33f + i * .105f, .975f, .428f + i * .105f);
                var divider = Box(bg.transform, "Divider", PartyUiTheme.WarmNeutralBorder);
                Place(divider.transform, 0, .98f, 1, 1);
                var cells = new TMP_Text[6];
                for (var c = 0; c < cells.Length; c++)
                {
                    cells[c] = Text(bg.transform, "Cell" + c, heading);
                    cells[c].fontSize = c == 1 ? 24 : c == 4 ? 18 : 22;
                    Place(cells[c].transform, left[c], .1f, right[c] - .01f, .9f);
                }
                rows[i] = new Row { Background = bg, Cells = cells };
            }
            legacyRows.gameObject.SetActive(false);
            if (footer != null) { footer.transform.SetParent(card.transform, false); Place(footer.transform, .04f, .76f, .96f, .82f); footer.fontSize = 22; footer.color = PartyUiTheme.OceanMuted; }
            if (primary != null) { primary.transform.SetParent(card.transform, false); Place(primary.transform, .04f, .85f, .48f, .96f); PartyUiTheme.StylePrimaryButton(primary, primary.GetComponentInChildren<TMP_Text>(true).text, 23); }
            if (secondary != null) { secondary.transform.SetParent(card.transform, false); Place(secondary.transform, .52f, .85f, .96f, .96f); PartyUiTheme.StyleNeutralButton(secondary, secondary.GetComponentInChildren<TMP_Text>(true).text, 23); }
#endif
        }

        public void Render(IMatchHudState state)
        {
            var second = (int)Math.Ceiling(Math.Max(0, state.DisplayClock));
            if (!ReferenceEquals(rendered, state) || second != lastSecond)
            {
                info.text = $"{(state.IsOfflineMatch ? "SINGLEPLAYER" : "MULTIPLAYER")}  |  {state.StageIndex + 1}/{state.StageCount}  |  {second / 60:00}:{second % 60:00}";
                lastSecond = second;
            }
            if (ReferenceEquals(rendered, state) && revision == state.StateRevision) return;
            rendered = state; revision = state.StateRevision;
            for (var i = 0; i < rows.Length; i++)
            {
                var visible = i < state.Scores.Count;
                rows[i].Background.gameObject.SetActive(visible);
                if (!visible) continue;
                var score = state.Scores[i]; var local = score.ParticipantId == state.LocalParticipantId;
                rows[i].Background.color = local ? PartyUiTheme.WarmNeutral : PartyUiTheme.WarmCream;
                var cells = rows[i].Cells;
                cells[0].text = "#" + score.Rank; cells[1].text = PlayerName(state, score.SlotIndex);
                cells[1].color = local ? PartyUiTheme.DeepOcean : score.ParticipantId == state.WinnerParticipantId ? PartyUiTheme.MeadowBevel : PartyUiTheme.DeepOcean;
                cells[5].text = score.Score.ToString();
                cells[2].text = score.Kills.ToString(); cells[3].text = score.Deaths.ToString();
                cells[4].text = score.IsConnected ? score.LifeState.ToString() : "Disconnected";
                if (!state.IsOfflineMatch && local && NetworkClient.isConnected)
                    cells[4].text = $"{Math.Ceiling(NetworkTime.rtt * 1000)} ms / {cells[4].text}";
            }
        }

        private static Image Box(Transform parent, string name, Color color)
        {
            var child = parent.Find(name);
            if (child == null) { child = new GameObject(name, typeof(RectTransform), typeof(Image)).transform; child.SetParent(parent, false); }
            var image = child.GetComponent<Image>(); image.sprite = PartyUiTheme.ButtonSprite; image.type = Image.Type.Sliced;
            image.color = color; image.raycastTarget = false; return image;
        }
        private static TMP_Text Text(Transform parent, string name, TMP_Text template)
        {
            var child = parent.Find(name);
            if (child == null) { child = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform; child.SetParent(parent, false); }
            var label = child.GetComponent<TMP_Text>(); label.font = template.font; label.richText = false;
            label.color = PartyUiTheme.DeepOcean; label.alignment = TextAlignmentOptions.MidlineLeft;
            label.fontStyle = FontStyles.Bold; label.raycastTarget = false; label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Truncate; return label;
        }
        private static void Place(Transform target, float left, float top, float right, float bottom)
        { SaMenuLayout.Anchor(target, left, top, right, bottom); }
    }
}
