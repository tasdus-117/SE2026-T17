using System.Linq;
using SmallArena.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SmallArena.Client.UI
{
    /// <summary>Serialized presentation only. Membership and readiness come from server snapshots.</summary>
    public sealed class LobbyRoomView : MonoBehaviour
    {
        [SerializeField] private GameObject menuCard = null;
        [SerializeField] private GameObject connectionPanel = null;
        [SerializeField] private GameObject roomPanel = null;
        [SerializeField] private TMP_InputField address = null;
        [SerializeField] private Button hostButton = null;
        [SerializeField] private Button joinButton = null;
        [SerializeField] private Button backButton = null;
        [SerializeField] private Button readyButton = null;
        [SerializeField] private Button startButton = null;
        [SerializeField] private Button leaveButton = null;
        [SerializeField] private TextMeshProUGUI statusText = null;
        [SerializeField] private TextMeshProUGUI membersText = null;
        [SerializeField] private TextMeshProUGUI readyLabel = null;
        [SerializeField] private TextMeshProUGUI[] slotNames = new TextMeshProUGUI[4];
        [SerializeField] private TextMeshProUGUI[] slotStatuses = new TextMeshProUGUI[4];
        [SerializeField] private GameObject errorPanel = null;
        [SerializeField] private TextMeshProUGUI errorText = null;
        [SerializeField] private Button dismissErrorButton = null;
        [SerializeField] private TextMeshProUGUI roomCodeText = null, copyCodeLabel = null;
        [SerializeField] private Button copyCodeButton = null;
        private string roomCode = "";
        private float copiedUntil;
        private bool onlineSession;
        [SerializeField] private TextMeshProUGUI leadershipNoticeText = null, leaveHintText = null;
        private string observedRoom, observedLeader, leadershipNotice = "";
        private bool observedOnlineRoom;
        private bool? startReady;
        [SerializeField] private TextMeshProUGUI startReasonText = null;
        public string StartReason { get; private set; } = "";
        private bool roomStyled;
        public void SetOnlineSession(bool online) => onlineSession = online;
        public string DisplayedRoomCode => roomCode;
        public Button CopyCodeButton => copyCodeButton;
        private void OnEnable() { if (copyCodeButton != null) copyCodeButton.onClick.AddListener(CopyCode); ApplyRoomTheme(); }
        private void OnDisable() { if (copyCodeButton != null) copyCodeButton.onClick.RemoveListener(CopyCode); ResetLeaderNotice(); }
        private void Update()
        {
            if (copiedUntil > 0 && Time.unscaledTime >= copiedUntil)
            { copiedUntil = 0; if (copyCodeLabel != null) copyCodeLabel.text = "Copy Code"; }
        }
        private void CopyCode()
        {
            if (!SmallArena.Domain.RoomCodeGenerator.IsValid(roomCode)) return;
            GUIUtility.systemCopyBuffer = roomCode;
            if (copyCodeLabel != null) copyCodeLabel.text = "Copied!";
            copiedUntil = Time.unscaledTime + 2;
        }
        public Button DismissErrorButton => dismissErrorButton;
        public bool ErrorVisible => errorPanel != null && errorPanel.activeSelf;
        public string ErrorMessage => errorText != null ? errorText.text : "";
        public string SlotName(int index) => slotNames[index].text;
        public string SlotStatus(int index) => slotStatuses[index].text;
        public void ShowError(string reason)
        {
            if (errorText != null) errorText.text = "Cannot join: " + reason;
            OpenError();
        }
        public void DismissError() { if (errorPanel != null) errorPanel.SetActive(false); }
        public void ShowSessionError(string message)
        {
            if (errorText != null) errorText.text = message;
            OpenError();
        }
        private void OpenError()
        {
            if (errorPanel == null) return;
            StyleErrorModal();
            if (errorPanel.GetComponent<ModalFocus>() == null) errorPanel.AddComponent<ModalFocus>();
            errorPanel.SetActive(true);
        }
        private void StyleErrorModal()
        {
            var bg = errorPanel.GetComponent<Image>();
            if (bg != null) bg.color = new Color(0.04f, 0.07f, 0.11f, 0.90f);
            var card = errorPanel.transform.Find("ErrorCard");
            if (card != null)
            {
                var cImg = card.GetComponent<Image>();
                if (cImg != null) { cImg.color = PocketArenaStyle.Surface; cImg.sprite = PocketArenaStyle.Angular; cImg.type = Image.Type.Sliced; }
                PocketArenaStyle.EnsureBorder(card.gameObject, PocketArenaStyle.Border);
            }
            if (errorText != null) { errorText.color = PocketArenaStyle.Text; errorText.richText = false; }
            if (dismissErrorButton != null)
            {
                PocketArenaStyle.SaButton(dismissErrorButton, true);
                var lbl = dismissErrorButton.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) { lbl.color = PocketArenaStyle.Ink; lbl.alignment = TextAlignmentOptions.Center; lbl.fontStyle = FontStyles.Bold; lbl.margin = Vector4.zero; }
            }
        }
        public TMP_InputField Address => address;
        public Button HostButton => hostButton;
        public Button JoinButton => joinButton;
        public Button BackButton => backButton;
        public Button ReadyButton => readyButton;
        public Button StartButton => startButton;
        public Button LeaveButton => leaveButton;
        public bool ConnectionVisible => connectionPanel.activeSelf || (GetComponent<MultiplayerHubView>()?.Visible ?? false);
        public bool RoomVisible => roomPanel.activeSelf;

        public void ShowMenu()
        {
            DismissError();
            menuCard.SetActive(true);
            connectionPanel.SetActive(false);
            roomPanel.SetActive(false);
            GetComponent<MultiplayerHubController>()?.Hide();
            GetComponent<MainMenuController>()?.SetPreviewCameraActive(true);
            var play = menuCard.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == "SinglePlayerButton");
            if (EventSystem.current != null && play != null) EventSystem.current.SetSelectedGameObject(play.gameObject);
        }
        private void ResetLeaderNotice()
        { observedOnlineRoom = false; observedRoom = observedLeader = null; leadershipNotice = ""; }
        private void RenderLeaderNotice(LobbySnapshot snapshot, LobbyMember[] members)
        {
            if (!(onlineSession || snapshot.IsDedicatedServer) || snapshot.Phase == LobbyPhase.Offline) ResetLeaderNotice();
            else
            {
                var leader = members.FirstOrDefault(member => member.IsLeader);
                var hasLeader = members.Any(member => member.IsLeader);
                var identity = hasLeader ? (!string.IsNullOrEmpty(leader.PlayerSessionId) ? leader.PlayerSessionId : "connection:" + leader.ConnectionId) : "";
                var room = snapshot.RoomInstanceId ?? snapshot.LobbySessionId ?? snapshot.RoomCode;
                if (observedOnlineRoom && room == observedRoom && identity != observedLeader)
                    leadershipNotice = !hasLeader ? "Choosing a new Leader..."
                        : leader.ConnectionId == snapshot.LocalConnectionId ? "You are now the Leader."
                        : $"Player {leader.ConnectionId + 1} is now the Leader.";
                else if (!observedOnlineRoom || room != observedRoom) leadershipNotice = "";
                observedOnlineRoom = true; observedRoom = room; observedLeader = identity;
            }
            if (leadershipNoticeText != null) leadershipNoticeText.text = leadershipNotice;
        }
        public void Render(LobbySnapshot snapshot, bool connecting, string status)
        {
            var inRoom = snapshot.Phase != LobbyPhase.Offline;
            menuCard.SetActive(false);
            GetComponent<MainMenuController>()?.SetPreviewCameraActive(false);
            connectionPanel.SetActive(!inRoom && GetComponent<MultiplayerHubView>() == null);
            var enteredRoom = inRoom && !roomPanel.activeSelf;
            roomPanel.SetActive(inRoom);
            if (inRoom) ApplyRoomTheme();
            hostButton.interactable = joinButton.interactable = !connecting;
            address.interactable = !connecting;
            statusText.text = status;
            var members = snapshot.Members ?? new LobbyMember[0];
            membersText.text = $"ROOM  {members.Length} / 4";
            var newCode = inRoom ? snapshot.RoomCode ?? "" : "";
            if (newCode != roomCode)
            {
                copiedUntil = 0;
                if (copyCodeLabel != null) copyCodeLabel.text = "Copy Code";
            }
            roomCode = newCode;
            if (roomCodeText != null) roomCodeText.text = inRoom ? "ROOM CODE: " + roomCode : "";
            if (copyCodeButton != null) copyCodeButton.interactable = SmallArena.Domain.RoomCodeGenerator.IsValid(roomCode);
            for (var index = 0; index < LobbyLimits.Capacity; index++)
            {
                var occupied = members.Any(member => member.SlotIndex == index);
                var member = members.FirstOrDefault(item => item.SlotIndex == index);
                if (index < slotNames.Length && slotNames[index] != null)
                    {
                    slotNames[index].richText = false;
                    slotNames[index].text = occupied
                        ? $"{index + 1}. {(!string.IsNullOrEmpty(member.DisplayName) ? member.DisplayName : "Guest")}{(member.IsLeader ? (onlineSession || snapshot.IsDedicatedServer ? " (Leader)" : " (Host)") : "")}{(member.ConnectionId == snapshot.LocalConnectionId ? " (You)" : "")}"
                        : $"{index + 1}. Empty slot";
                }
                if (index < slotStatuses.Length && slotStatuses[index] != null)
                {
                    slotStatuses[index].text = !occupied ? "Waiting..." : member.IsDisconnectedGrace ? "Reconnecting..." : member.IsReady ? "READY" : "Not Ready";
                    slotStatuses[index].color = !occupied ? PocketArenaStyle.Muted : member.IsReady
                        ? PocketArenaStyle.Health : PocketArenaStyle.Text;
                }
            }
            var local = members.FirstOrDefault(member => member.ConnectionId == snapshot.LocalConnectionId);
            RenderLeaderNotice(snapshot, members);
            if (leaveHintText != null) leaveHintText.text = inRoom ? SessionUiText.LeaveHint(
                onlineSession ? SmallArena.Domain.RoomSessionMode.Online : SmallArena.Domain.RoomSessionMode.Lan,
                local.IsLeader && !snapshot.IsDedicatedServer, dedicatedServer: snapshot.IsDedicatedServer) : "";
            readyLabel.text = local.IsReady ? "Not Ready" : "Ready";
            readyButton.interactable = snapshot.Phase == LobbyPhase.Waiting && members.Any(m => m.ConnectionId == snapshot.LocalConnectionId) && !local.IsDisconnectedGrace;
            startButton.gameObject.SetActive(local.IsLeader);
            var canStart = local.IsLeader && !local.IsDisconnectedGrace && snapshot.Phase == LobbyPhase.Waiting
                && members.Length >= 2 && snapshot.CanStart;
            startButton.interactable = canStart;
            if (startReady != canStart)
            {
                PocketArenaStyle.SaButton(startButton, canStart);
                var sLbl = startButton.GetComponentInChildren<TMP_Text>(true);
                if (sLbl != null) sLbl.color = canStart ? PocketArenaStyle.Ink : PocketArenaStyle.Muted;
                startReady = canStart;
            }
            leaveButton.interactable = snapshot.Phase == LobbyPhase.Waiting;
            var leaderName = onlineSession || snapshot.IsDedicatedServer ? "Leader" : "Host";
            StartReason = snapshot.Phase == LobbyPhase.Loading ? "Starting match..."
                : !local.IsLeader ? "Waiting for the " + leaderName + " to start."
                : members.Length < 2 ? "Need at least 2 players to start."
                : members.Any(m => !m.IsReady || m.IsDisconnectedGrace) ? "Waiting for all players to be Ready."
                : !snapshot.CanStart ? "Waiting for the server."
                : "All players Ready. Start the match.";
            if (startReasonText != null) startReasonText.text = StartReason;
            if (snapshot.Phase == LobbyPhase.Loading) membersText.text += "\n\nStarting match...";
            if (enteredRoom && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(readyButton.gameObject);
        }

        private void ApplyRoomTheme()
        {
            if (roomStyled || roomPanel == null) return;
            roomStyled = true;
            var root = roomPanel.transform;
            var bg = roomPanel.GetComponent<Image>();
            if (bg != null) bg.color = PocketArenaStyle.Background;
            var header = root.Find("RoomHeader");
            if (header == null)
            {
                header = new GameObject("RoomHeader", typeof(RectTransform), typeof(Image)).transform;
                header.SetParent(root, false); header.SetAsFirstSibling();
                var img = header.GetComponent<Image>(); img.color = PocketArenaStyle.Header; img.raycastTarget = false;
                SaMenuLayout.Anchor(header, 0f, 0f, 1f, 0.14f);
                var accent = new GameObject("RoomAccent", typeof(RectTransform), typeof(Image)).transform;
                accent.SetParent(header, false); accent.GetComponent<Image>().color = PocketArenaStyle.Accent;
                accent.GetComponent<Image>().raycastTarget = false;
                SaMenuLayout.Anchor(accent, 0.04f, 0.25f, 0.044f, 0.75f);
            }
            var slots = root.Find("PlayerSlots");
            if (slots != null)
            {
                for (var i = 0; i < slots.childCount; i++)
                {
                    var card = slots.GetChild(i);
                    var img = card.GetComponent<Image>();
                    if (img != null) { img.color = (i % 2 == 0) ? PocketArenaStyle.Surface : PocketArenaStyle.Raised; img.sprite = PocketArenaStyle.Angular; img.type = Image.Type.Sliced; }
                    PocketArenaStyle.EnsureBorder(card.gameObject, PocketArenaStyle.Border);
                }
            }
            if (copyCodeButton != null) { PocketArenaStyle.SaButton(copyCodeButton, false); PocketArenaStyle.EnsureBorder(copyCodeButton.gameObject, PocketArenaStyle.Border); }
            if (readyButton != null) PocketArenaStyle.SaButton(readyButton, true);
            if (leaveButton != null) PocketArenaStyle.CancelButton(leaveButton);
        }
    }
}
