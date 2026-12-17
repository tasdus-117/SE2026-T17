using System;
using System.Linq;
using Mirror;
using SmallArena.Domain;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    public sealed class MatchResultHudView : MonoBehaviour
    {
        [SerializeField] private MatchLifecycleHudView lifecycleHud = null;
        [SerializeField] private GameObject panel = null;
        [SerializeField] private TextMeshProUGUI headerText = null;
        [SerializeField] private TextMeshProUGUI standingsText = null;
        [SerializeField] private TextMeshProUGUI countdownText = null;
        [SerializeField] private Button returnButton = null;
        [SerializeField] private Button leaveButton = null;
        private InGameMenuController menu = null;
        private MatchStandingsTable table = null;
        public bool IsVisible => panel.activeSelf;
        public string HeaderText => headerText.text;
        public string StandingsText => standingsText.text;
        public string CountdownText => countdownText.text;
        public Button ReturnButton => returnButton;
        public Button LeaveButton => leaveButton;
        private void Awake()
        {
#if UNITY_SERVER
            enabled = false;
#else
            menu = FindAnyObjectByType<InGameMenuController>();
            table = MatchStandingsTable.Ensure(panel, headerText, standingsText, countdownText, returnButton, leaveButton);
            if (returnButton != null)
            {
                PartyUiTheme.StylePrimaryButton(returnButton, "Play Again", 23);
                var rLbl = returnButton.GetComponentInChildren<TMP_Text>(true);
                if (rLbl != null) { rLbl.color = PartyUiTheme.DeepOcean; rLbl.alignment = TextAlignmentOptions.Center; rLbl.fontStyle = FontStyles.Bold; rLbl.margin = Vector4.zero; }
            }
            if (leaveButton != null)
            {
                PartyUiTheme.StyleNeutralButton(leaveButton, "Leave Match", 23);
                var lLbl = leaveButton.GetComponentInChildren<TMP_Text>(true);
                if (lLbl != null) { lLbl.color = PartyUiTheme.DeepOcean; lLbl.alignment = TextAlignmentOptions.Center; lLbl.fontStyle = FontStyles.Bold; lLbl.margin = Vector4.zero; }
            }
#endif
        }
        private void OnEnable() { returnButton.onClick.AddListener(ReturnToLobby); leaveButton.onClick.AddListener(Leave); }
        private void OnDisable()
        {
            returnButton.onClick.RemoveListener(ReturnToLobby); leaveButton.onClick.RemoveListener(Leave);
            if (menu != null) menu.SetCompetitiveResultVisible(false);
        }
        private void ReturnToLobby()
        {
            var state = lifecycleHud != null ? lifecycleHud.ActiveState : null;
            if (state != null && state.IsOfflineMatch)
            {
                if (FindAnyObjectByType<TutorialView>() != null) SceneNavigation.LoadTutorial();
                else state.RequestReplay();
                return;
            }
            if (NetworkManager.singleton is ArenaNetworkManager manager) manager.RequestReturnToLobby();
        }
        private static void Leave() => SceneNavigation.LoadMainMenu();
        private void Update()
        {
            var state = lifecycleHud != null ? lifecycleHud.ActiveState : null;
            var visible = false;
            var localId = "";
            if (state != null && state.Phase == MatchLifecyclePhase.Ended)
            {
                if (state.IsOfflineMatch)
                {
                    visible = state.IsLocalBound;
                    localId = state.LocalParticipantId;
                }
                else
                {
                    var local = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<NetworkHealth>() : null;
                    visible = local != null && local.SessionId == state.SessionId;
                    localId = local != null ? local.ParticipantId : "";
                }
            }
            if (panel.activeSelf != visible)
                panel.SetActive(visible);
            if (menu != null && menu.CompetitiveResultVisible != visible) menu.SetCompetitiveResultVisible(visible);
            if (!visible) return;
            var row = state.Scores.FirstOrDefault(s => s.ParticipantId == localId);
            headerText.text = state.WinnerParticipantId == localId ? "VICTORY" : $"DEFEAT — Rank #{row.Rank}";
            standingsText.text = ScoreboardHudView.FormatRows(state.Scores, state.DisplayNameFor);
            headerText.color = string.IsNullOrEmpty(state.WinnerParticipantId) ? PartyUiTheme.DeepOcean
                : state.WinnerParticipantId == localId ? PartyUiTheme.MeadowBevel : PartyUiTheme.SoftCoral;
            if (string.IsNullOrEmpty(state.WinnerParticipantId)) headerText.text = "DRAW";
            table.Render(state);
            var returnLabel = returnButton != null ? returnButton.GetComponentInChildren<TextMeshProUGUI>() : null;
            if (state.IsOfflineMatch)
            {
                countdownText.text = "5-Island Match Complete";
                if (returnLabel != null) returnLabel.text = "Play Again";
                returnButton.gameObject.SetActive(true);
            }
            else
            {
                countdownText.text = $"Returning to lobby in {Math.Ceiling(state.PostMatchRemaining)}s...";
                if (returnLabel != null) returnLabel.text = "Return to Lobby";
                var manager = NetworkManager.singleton as ArenaNetworkManager;
                returnButton.gameObject.SetActive(manager != null && (manager.CurrentRoom.Members ?? Array.Empty<LobbyMember>())
                    .Any(m => m.ConnectionId == manager.CurrentRoom.LocalConnectionId && m.IsLeader && !m.IsDisconnectedGrace));
            }
        }
    }
}
