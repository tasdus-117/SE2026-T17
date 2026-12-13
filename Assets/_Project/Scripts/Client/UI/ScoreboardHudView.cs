using System;
using System.Collections.Generic;
using System.Text;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    public sealed class ScoreboardHudView : MonoBehaviour
    {
        [SerializeField] private MatchLifecycleHudView lifecycleHud = null;
        [SerializeField] private GameObject panel = null;
        [SerializeField] private TextMeshProUGUI rowsText = null;
        private InGameMenuController menu;
        private MatchStandingsTable table;
        private GameObject kdPanel;
        private TextMeshProUGUI kdText;
        private IMatchHudState lastState;
        private ulong lastRowsRevision;
        private int lastKdKills = int.MinValue;
        private int lastKdDeaths = int.MinValue;
        public bool IsVisible => panel.activeSelf;
        public string RowsText => rowsText.text;
        public bool LocalKdVisible => kdPanel != null && kdPanel.activeSelf;
        public string LocalKdText => kdText != null ? kdText.text : "";
        private void Awake()
        {
            menu = FindAnyObjectByType<InGameMenuController>();
            var heading = panel.transform.Find("Heading")?.GetComponent<TMP_Text>();
            if (heading == null) foreach (var label in panel.GetComponentsInChildren<TMP_Text>(true)) if (label.name == "Heading") { heading = label; break; }
            if (heading != null) { heading.text = "MATCH SCOREBOARD"; table = MatchStandingsTable.Ensure(panel, heading, rowsText); }
        }
        private void OnEnable() => EnsureKdHud();
        private void OnDestroy()
        {
            if (kdPanel != null) { Destroy(kdPanel); kdPanel = null; }
        }
        private void EnsureKdHud()
        {
            if (kdPanel != null) return;
            kdPanel = new GameObject("TopRightKdHud", typeof(RectTransform), typeof(Image));
            kdPanel.transform.SetParent(transform, false);
            var rect = kdPanel.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-28f, -24f);
            rect.sizeDelta = new Vector2(360f, 64f);
            var bg = kdPanel.GetComponent<Image>();
            bg.color = new Color(PocketArenaStyle.Surface.r, PocketArenaStyle.Surface.g, PocketArenaStyle.Surface.b, 0.92f);
            bg.sprite = null;
            PocketArenaStyle.EnsureBorder(kdPanel, PocketArenaStyle.Border);
            bg.type = Image.Type.Sliced;
            bg.raycastTarget = false;

            var labelGo = new GameObject("KdLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(kdPanel.transform, false);
            var labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(16f, 4f);
            labelRect.offsetMax = new Vector2(-16f, -4f);
            kdText = labelGo.GetComponent<TextMeshProUGUI>();
            kdText.fontSize = 26f;
            kdText.alignment = TextAlignmentOptions.Center;
            kdText.raycastTarget = false;
            PocketArenaStyle.ApplyPlayfulStyle(kdText);
            kdPanel.SetActive(false);
        }
        private void Update()
        {
            var state = lifecycleHud != null ? lifecycleHud.ActiveState : null;
            if (!ReferenceEquals(lastState, state))
            {
                lastState = state;
                lastRowsRevision = 0;
                lastKdKills = int.MinValue;
                lastKdDeaths = int.MinValue;
            }
            var paused = menu != null && menu.IsPaused;
            var activeMatch = state != null && state.IsLocalBound && state.Phase != MatchLifecyclePhase.Ended && !paused;
            var show = activeMatch && Keyboard.current != null && Keyboard.current.tabKey.isPressed;
            panel.SetActive(show);
            if (show && (lastRowsRevision != state.StateRevision || string.IsNullOrEmpty(rowsText.text)))
            {
                lastRowsRevision = state.StateRevision;
                rowsText.text = FormatRows(state.Scores, state.DisplayNameFor);
            }

            if (show && table != null) table.Render(state);
            EnsureKdHud();
            kdPanel.SetActive(activeMatch);
            if (!activeMatch) return;
            var localId = state.LocalParticipantId;
            if (string.IsNullOrEmpty(localId)) return;
            var scores = state.Scores;
            for (var i = 0; i < scores.Count; i++)
            {
                var row = scores[i];
                if (row.ParticipantId != localId) continue;
                if (row.Kills != lastKdKills || row.Deaths != lastKdDeaths)
                {
                    lastKdKills = row.Kills;
                    lastKdDeaths = row.Deaths;
                    var scoreText = row.Score > 0 ? "+" + row.Score : row.Score.ToString();
                    kdText.text = $"K {row.Kills}  •  D {row.Deaths}  •  {scoreText}";
                }
                break;
            }
        }
        public static string FormatRows(IReadOnlyList<MatchScoreEntry> rows) => FormatRows(rows, null);
        public static string FormatRows(IReadOnlyList<MatchScoreEntry> rows, Func<int, string> nameResolver)
        {
            var text = new StringBuilder("<mspace=15>RK  PLAYER    K   D   SCORE  STATUS\n");
            foreach (var row in rows)
            {
                var name = nameResolver != null ? nameResolver(row.SlotIndex) : $"Player {row.SlotIndex + 1}";
                var scoreText = row.Score > 0 ? "+" + row.Score : row.Score.ToString();
                text.AppendFormat("{0,-4}{1,-10}{2,-4}{3,-4}{4,-7}{5}\n", row.Rank, name,
                    row.Kills, row.Deaths, scoreText, row.IsConnected ? row.LifeState.ToString() : row.ConnectionState == SessionConnectionState.DisconnectedGrace
                        || row.ConnectionState == SessionConnectionState.AwaitingBaselineAck ? "Reconnecting" : "Disconnected");
            }
            return text.Append("</mspace>").ToString();
        }
    }
}
