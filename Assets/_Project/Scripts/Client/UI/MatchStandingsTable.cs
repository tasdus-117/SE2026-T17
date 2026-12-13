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
            public Image Background;
            public TMP_Text[] Cells;
        }
        private readonly Row[] rows = new Row[4];
        private IMatchHudState rendered;
        private ulong revision = ulong.MaxValue;
        private TMP_Text info;
        private int lastSecond = -1;
        private bool configured;

        public static string PlayerName(IMatchHudState state, int slot)
        {
            if (state.IsOfflineMatch)
                return slot == 0 ? ClientAccountRuntime.Instance?.Store.Current?.DisplayName ?? "Guest" : state.DisplayNameFor(slot);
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
            if (configured) return;
            configured = true;
            var root = (RectTransform)transform;
            root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.offsetMin = root.offsetMax = Vector2.zero;
            var dimmer = GetComponent<Image>();
            dimmer.sprite = null; dimmer.type = Image.Type.Simple; dimmer.color = new Color(0, 0, 0, .72f);
            foreach (var border in GetComponents<Outline>()) border.enabled = false;
            var card = Box(transform, "StandingsCard", PocketArenaStyle.Surface);
            var rect = (RectTransform)card.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = Vector2.zero; rect.sizeDelta = new Vector2(1260, 650);
            PocketArenaStyle.EnsureBorder(card.gameObject, PocketArenaStyle.Border);
            var header = Box(card.transform, "SheetHeader", PocketArenaStyle.Header);
            Place(header.transform, .001f, .001f, .999f, .22f);
            heading.transform.SetParent(header.transform, false); Place(heading.transform, .035f, .13f, .965f, .64f);
            heading.fontSize = 40; heading.alignment = TextAlignmentOptions.MidlineLeft; heading.color = PocketArenaStyle.Text;
            heading.richText = false; heading.raycastTarget = false;
            info = Text(header.transform, "ModeAndTimer", heading); Place(info.transform, .035f, .64f, .965f, .93f);
            info.fontSize = 21; info.color = PocketArenaStyle.Muted;
            var titles = new[] { "RANK", "PLAYER", "KOs", "FALLS", "PING / STATUS" };
            var edges = new[] { .035f, .11f, .53f, .64f, .75f, .97f };
            for (var c = 0; c < titles.Length; c++)
            {
                var label = Text(card.transform, "Column" + c, heading); label.text = titles[c]; label.fontSize = 20;
                label.color = PocketArenaStyle.Muted; Place(label.transform, edges[c], .25f, edges[c + 1], .32f);
            }
            for (var i = 0; i < rows.Length; i++)
            {
                var bg = Box(card.transform, "StandingRow" + i, PocketArenaStyle.Surface);
                Place(bg.transform, .025f, .33f + i * .105f, .975f, .428f + i * .105f);
                var divider = Box(bg.transform, "Divider", PocketArenaStyle.Border);
                Place(divider.transform, 0, .98f, 1, 1);
                var cells = new TMP_Text[5];
                for (var c = 0; c < cells.Length; c++)
                {
                    cells[c] = Text(bg.transform, "Cell" + c, heading);
                    cells[c].fontSize = c == 1 ? 26 : 24;
                    Place(cells[c].transform, edges[c], .1f, edges[c + 1] - .01f, .9f);
                }
                rows[i] = new Row { Background = bg, Cells = cells };
            }
            legacyRows.gameObject.SetActive(false);
            if (footer != null) { footer.transform.SetParent(card.transform, false); Place(footer.transform, .04f, .76f, .96f, .82f); footer.fontSize = 22; footer.color = PocketArenaStyle.Muted; }
            if (primary != null) { primary.transform.SetParent(card.transform, false); Place(primary.transform, .04f, .85f, .48f, .96f); PocketArenaStyle.SaButton(primary, true); }
            if (secondary != null) { secondary.transform.SetParent(card.transform, false); Place(secondary.transform, .52f, .85f, .96f, .96f); PocketArenaStyle.CancelButton(secondary); }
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
                rows[i].Background.color = local ? PocketArenaStyle.Raised : PocketArenaStyle.Surface;
                var cells = rows[i].Cells;
                cells[0].text = "#" + score.Rank; cells[1].text = PlayerName(state, score.SlotIndex);
                cells[1].color = local ? PocketArenaStyle.Accent : score.ParticipantId == state.WinnerParticipantId ? PocketArenaStyle.Health : PocketArenaStyle.Text;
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
            var image = child.GetComponent<Image>(); image.sprite = null; image.type = Image.Type.Simple;
            image.color = color; image.raycastTarget = false; return image;
        }
        private static TMP_Text Text(Transform parent, string name, TMP_Text template)
        {
            var child = parent.Find(name);
            if (child == null) { child = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform; child.SetParent(parent, false); }
            var label = child.GetComponent<TMP_Text>(); label.font = template.font; label.richText = false;
            label.color = PocketArenaStyle.Text; label.alignment = TextAlignmentOptions.MidlineLeft;
            label.fontStyle = FontStyles.Bold; label.raycastTarget = false; label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Truncate; return label;
        }
        private static void Place(Transform target, float left, float top, float right, float bottom)
        { SaMenuLayout.Anchor(target, left, top, right, bottom); }
    }
}
