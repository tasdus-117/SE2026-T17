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
        public const string PortraitResourcePrefix = "UI/Portraits/BeanPortrait_Slot";
        public const string EmptyPortraitResourcePath = "UI/Portraits/BeanPortrait_Empty";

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
        private string roomName = "ROOM LOBBY";
        private float copiedUntil;
        private bool onlineSession;
        private bool lastRenderedOnline;
        private bool roomIsPublic = true;
        private bool privateCodeRevealed;
        private string observedVisibilityRoom;
        [SerializeField] private TextMeshProUGUI leadershipNoticeText = null, leaveHintText = null;
        private string observedRoom, observedLeader, leadershipNotice = "";
        private bool observedOnlineRoom;
        private bool? startReady;
        [SerializeField] private TextMeshProUGUI startReasonText = null;
        public string StartReason { get; private set; } = "";
        private bool roomStyled;
        private bool grid2x2;
        private RawImage roomBackground;
        private TMP_Text roomTitleText, modeBadgeText, visibilityBadgeText;
        private GameObject modeBadgeObject, visibilityBadgeObject, roomCodePillObject;
        private Image visibilityBadgeImage;
        private Button toggleCodeVisibilityButton;
        private Image toggleCodeVisibilityIcon;
        private readonly RawImage[] slotPortraits = new RawImage[4];
        private readonly GameObject[] hostBadges = new GameObject[4];
        private readonly TMP_Text[] hostBadgeLabels = new TMP_Text[4];
        private readonly GameObject[] youBadges = new GameObject[4];
        private readonly Image[] slotCardImages = new Image[4];
        private RectTransform slotsContainer;

        public RawImage RoomBackground => roomBackground;
        public void SetOnlineSession(bool online) => onlineSession = online;
        public void SetRoomVisibility(bool isPublic) => roomIsPublic = isPublic;
        public void SetRoomName(string name) => roomName = string.IsNullOrWhiteSpace(name) ? "ROOM LOBBY" : name.Trim();
        public string DisplayedRoomCode => roomCode;
        public string VisibleRoomCodeText => roomCodeText != null ? roomCodeText.text : "";
        public bool IsPrivateCodeRevealed => privateCodeRevealed;
        public Button CopyCodeButton => copyCodeButton;
        public Button ToggleCodeVisibilityButton => toggleCodeVisibilityButton;
        public Image ToggleCodeVisibilityIcon => toggleCodeVisibilityIcon;
        public bool VisibilityBadgeVisible => visibilityBadgeObject != null && visibilityBadgeObject.activeSelf;
        public bool RoomCodeControlsVisible => roomCodePillObject != null && roomCodePillObject.activeSelf;
        public string CodeVisibilityActionLabel => privateCodeRevealed ? "Hide room code" : "Show room code";
        private void OnEnable()
        {
            if (copyCodeButton != null) copyCodeButton.onClick.AddListener(CopyCode);
            ApplyRoomTheme();
            if (toggleCodeVisibilityButton != null) toggleCodeVisibilityButton.onClick.AddListener(TogglePrivateCodeVisibility);
        }
        private void OnDisable()
        {
            if (copyCodeButton != null) copyCodeButton.onClick.RemoveListener(CopyCode);
            if (toggleCodeVisibilityButton != null) toggleCodeVisibilityButton.onClick.RemoveListener(TogglePrivateCodeVisibility);
            privateCodeRevealed = false; observedVisibilityRoom = null;
            ResetLeaderNotice();
        }
        private void OnDestroy()
        {
            if (roomBackground != null) roomBackground.texture = null;
            for (var i = 0; i < slotPortraits.Length; i++) if (slotPortraits[i] != null) slotPortraits[i].texture = null;
        }
        private void Update()
        {
            if (copiedUntil > 0 && Time.unscaledTime >= copiedUntil)
            { copiedUntil = 0; if (copyCodeLabel != null) copyCodeLabel.text = "Copy Code"; }
        }
        private void LateUpdate()
        {
            if (RoomVisible) ApplyResponsiveSlotGrid();
        }
        private void CopyCode()
        {
            if (!SmallArena.Domain.RoomCodeGenerator.IsValid(roomCode)) return;
            GUIUtility.systemCopyBuffer = roomCode;
            if (copyCodeLabel != null) copyCodeLabel.text = "Copied!";
            copiedUntil = Time.unscaledTime + 2;
            NotificationBannerView.Show(NotificationSeverity.Success, "Room code copied to clipboard.");
        }
        private void TogglePrivateCodeVisibility()
        {
            if (!lastRenderedOnline || roomIsPublic) return;
            privateCodeRevealed = !privateCodeRevealed;
            UpdateRoomCodePresentation(RoomVisible, true, false);
        }
        public Button DismissErrorButton => dismissErrorButton;
        public bool ErrorVisible => errorPanel != null && errorPanel.activeSelf;
        public string ErrorMessage => errorText != null ? errorText.text : "";
        public string SlotName(int index) => slotNames[index].text;
        public string SlotStatus(int index) => slotStatuses[index].text;
        public bool IsHostBadgeVisible(int index) => index >= 0 && index < hostBadges.Length && hostBadges[index] != null && hostBadges[index].activeSelf;
        public bool IsYouBadgeVisible(int index) => index >= 0 && index < youBadges.Length && youBadges[index] != null && youBadges[index].activeSelf;
        public RawImage SlotPortrait(int index) => index >= 0 && index < slotPortraits.Length ? slotPortraits[index] : null;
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
            if (bg != null) bg.color = new Color(37f / 255f, 61f / 255f, 96f / 255f, 0.58f);
            var card = errorPanel.transform.Find("ErrorCard");
            if (card != null)
            {
                PartyUiTheme.StyleCard(card.GetComponent<Image>(), PartyUiTheme.WarmCream);
                PartyUiTheme.EnsureOutline(card.gameObject, PartyUiTheme.SoftCoral, new Vector2(2f, -2f));
                var bar = card.Find("AccentBar");
                if (bar == null)
                {
                    bar = new GameObject("AccentBar", typeof(RectTransform), typeof(Image)).transform;
                    bar.SetParent(card, false);
                }
                var barRect = (RectTransform)bar;
                barRect.anchorMin = new Vector2(0.04f, 1f);
                barRect.anchorMax = new Vector2(0.96f, 1f);
                barRect.pivot = new Vector2(0.5f, 1f);
                barRect.anchoredPosition = Vector2.zero;
                barRect.sizeDelta = new Vector2(0f, 6f);
                var barImg = bar.GetComponent<Image>();
                barImg.color = PartyUiTheme.SoftCoral;
                barImg.raycastTarget = false;
            }
            foreach (var txt in errorPanel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (dismissErrorButton != null && txt.transform.IsChildOf(dismissErrorButton.transform)) continue;
                txt.color = PartyUiTheme.DeepOcean;
            }
            if (errorText != null) { errorText.color = PartyUiTheme.DeepOcean; errorText.richText = false; }
            if (dismissErrorButton != null)
            {
                var currentLabel = dismissErrorButton.GetComponentInChildren<TMP_Text>(true)?.text;
                PartyUiTheme.StylePrimaryButton(dismissErrorButton, string.IsNullOrEmpty(currentLabel) ? "OK" : currentLabel, 22f);
                var lbl = dismissErrorButton.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) { lbl.color = PartyUiTheme.DeepOcean; lbl.alignment = TextAlignmentOptions.Center; lbl.fontStyle = FontStyles.Bold; lbl.margin = Vector4.zero; }
                (dismissErrorButton.GetComponent<SaRoomCard>() ?? dismissErrorButton.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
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
            privateCodeRevealed = false; observedVisibilityRoom = null;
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
                {
                    leadershipNotice = !hasLeader ? "Choosing a new Leader..."
                        : leader.ConnectionId == snapshot.LocalConnectionId ? "You are now the Leader."
                        : $"Player {leader.ConnectionId + 1} is now the Leader.";
                    NotificationBannerView.Show(NotificationSeverity.Info, leadershipNotice);
                }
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
            if (inRoom) { ApplyRoomTheme(); ApplyResponsiveSlotGrid(force: true); }
            hostButton.interactable = joinButton.interactable = !connecting;
            address.interactable = !connecting;
            statusText.text = status;
            var members = snapshot.Members ?? new LobbyMember[0];
            membersText.text = $"ROOM  {members.Length} / 4";
            var isOnline = onlineSession || snapshot.IsDedicatedServer;
            lastRenderedOnline = isOnline;
            var isPublic = !isOnline || roomIsPublic;
            if (roomTitleText != null)
            {
                roomTitleText.text = string.IsNullOrWhiteSpace(roomName) ? "ROOM LOBBY" : roomName;
                SaMenuLayout.Anchor(roomTitleText.transform, 0.06f, 0.045f, 0.255f, 0.10f);
            }
            if (modeBadgeObject != null) modeBadgeObject.SetActive(true);
            if (modeBadgeText != null) modeBadgeText.text = isOnline ? "ONLINE" : "LAN";
            if (visibilityBadgeObject != null) visibilityBadgeObject.SetActive(isOnline);
            if (visibilityBadgeText != null)
            {
                visibilityBadgeText.text = isPublic ? "PUBLIC" : "PRIVATE";
                visibilityBadgeText.color = isPublic ? PartyUiTheme.DeepOcean : PartyUiTheme.SurfaceHighlight;
            }
            if (visibilityBadgeImage != null)
                visibilityBadgeImage.color = isPublic ? PartyUiTheme.WarmNeutral : PartyUiTheme.DeepOcean;
            var newCode = inRoom ? snapshot.RoomCode ?? "" : "";
            var visibilityRoomKey = inRoom ? (snapshot.RoomInstanceId ?? "") + "|" + (snapshot.LobbySessionId ?? "") + "|" + newCode : "";
            if (!inRoom || enteredRoom || visibilityRoomKey != observedVisibilityRoom || !isOnline || isPublic)
            {
                privateCodeRevealed = false;
                observedVisibilityRoom = visibilityRoomKey;
            }
            if (newCode != roomCode)
            {
                copiedUntil = 0;
                if (copyCodeLabel != null) copyCodeLabel.text = "Copy Code";
            }
            roomCode = newCode;
            UpdateRoomCodePresentation(inRoom, isOnline, isPublic);
            var allowGraphics = Application.isPlaying && ClientAccountRuntime.CanCreateAccountView;
            for (var index = 0; index < LobbyLimits.Capacity; index++)
            {
                var occupied = members.Any(member => member.SlotIndex == index);
                var member = members.FirstOrDefault(item => item.SlotIndex == index);
                var isLocal = occupied && member.ConnectionId == snapshot.LocalConnectionId;
                var isHost = occupied && member.IsLeader;
                if (index < slotNames.Length && slotNames[index] != null)
                {
                    slotNames[index].richText = false;
                    slotNames[index].text = occupied
                        ? $"{index + 1}. {(!string.IsNullOrEmpty(member.DisplayName) ? member.DisplayName : "Player")}{(isHost ? (isOnline ? " (Leader)" : " (Host)") : "")}{(isLocal ? " (You)" : "")}"
                        : $"{index + 1}. Empty slot";
                    slotNames[index].color = occupied ? PartyUiTheme.DeepOcean : PartyUiTheme.OceanMuted;
                }
                if (index < slotStatuses.Length && slotStatuses[index] != null)
                {
                    slotStatuses[index].text = !occupied ? "Waiting..." : member.IsDisconnectedGrace ? "Reconnecting..." : member.IsReady ? "READY" : "Not Ready";
                    slotStatuses[index].color = !occupied ? PartyUiTheme.OceanMuted
                        : member.IsDisconnectedGrace ? PartyUiTheme.AmberBevel
                        : member.IsReady ? PartyUiTheme.MeadowBevel : PartyUiTheme.DeepOcean;
                }
                if (slotCardImages[index] != null)
                {
                    slotCardImages[index].color = occupied ? PartyUiTheme.SurfaceHighlight : new Color(PartyUiTheme.WarmNeutral.r, PartyUiTheme.WarmNeutral.g, PartyUiTheme.WarmNeutral.b, 0.85f);
                    PartyUiTheme.EnsureOutline(slotCardImages[index].gameObject,
                        isHost ? PartyUiTheme.AmberBevel : isLocal ? PartyUiTheme.MeadowGreen : PartyUiTheme.WarmNeutralBorder,
                        new Vector2(2f, -2f));
                }
                if (hostBadges[index] != null)
                {
                    hostBadges[index].SetActive(isHost);
                    if (hostBadgeLabels[index] != null) hostBadgeLabels[index].text = isOnline ? "LEADER" : "HOST";
                }
                if (youBadges[index] != null) youBadges[index].SetActive(isLocal);
                if (slotPortraits[index] != null)
                {
                    slotPortraits[index].enabled = allowGraphics;
                    slotPortraits[index].texture = allowGraphics
                        ? Resources.Load<Texture2D>(occupied ? PortraitResourcePrefix + index : EmptyPortraitResourcePath)
                        : null;
                    slotPortraits[index].color = occupied ? Color.white : new Color(1f, 1f, 1f, 0.72f);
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
                PartyUiTheme.StyleSecondaryButton(startButton, "START MATCH", 24f);
                var sLbl = startButton.GetComponentInChildren<TMP_Text>(true);
                if (sLbl != null)
                {
                    sLbl.alignment = TextAlignmentOptions.Center; sLbl.margin = Vector4.zero;
                    sLbl.color = canStart ? PartyUiTheme.SurfaceHighlight : PartyUiTheme.DisabledText;
                }
                (startButton.GetComponent<SaRoomCard>() ?? startButton.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
                startReady = canStart;
            }
            leaveButton.interactable = snapshot.Phase == LobbyPhase.Waiting;
            var leaderName = isOnline ? "Leader" : "Host";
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

        private void ApplyResponsiveSlotGrid(bool force = false)
        {
            if (slotsContainer == null) return;
            var parentRect = roomPanel.GetComponent<RectTransform>();
            var aspect = parentRect != null && parentRect.rect.height > 10f ? parentRect.rect.width / parentRect.rect.height : 16f / 9f;
            var use2x2 = aspect < 1.45f;
            if (!force && use2x2 == grid2x2) return;
            grid2x2 = use2x2;
            var count = Mathf.Min(LobbyLimits.Capacity, slotsContainer.childCount);
            for (var i = 0; i < count; i++)
            {
                var card = slotsContainer.GetChild(i);
                if (use2x2)
                {
                    var col = i % 2;
                    var row = i / 2;
                    var x0 = col == 0 ? 0f : 0.515f;
                    var x1 = col == 0 ? 0.485f : 1f;
                    var y0 = row == 0 ? 0f : 0.525f;
                    var y1 = row == 0 ? 0.475f : 1f;
                    AnchorCanonical(card, x0, y0, x1, y1);
                }
                else
                {
                    var x0 = i * 0.255f;
                    var x1 = x0 + 0.235f;
                    AnchorCanonical(card, x0, 0f, x1, 1f);
                }
            }
        }

        public void ApplyRoomTheme()
        {
            if (roomStyled || roomPanel == null) return;
            roomStyled = true;
            var root = roomPanel.transform;
            var font = membersText != null ? membersText.font : readyLabel != null ? readyLabel.font : null;
            var bg = roomPanel.GetComponent<Image>();
            if (bg != null) { bg.sprite = null; bg.color = new Color32(245, 231, 206, 255); }

            // Reuse exact UI-03 MultiplayerHubBackground texture (shared Resources instance, zero extra camera/RT).
            var art = root.Find("PartyRoomBackground");
            if (art == null)
            {
                art = new GameObject("PartyRoomBackground", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter)).transform;
                art.SetParent(root, false); art.gameObject.layer = root.gameObject.layer;
            }
            art.SetAsFirstSibling();
            roomBackground = art.GetComponent<RawImage>(); roomBackground.raycastTarget = false;
            var fit = art.GetComponent<AspectRatioFitter>(); fit.aspectRatio = 1920f / 1080f;
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            roomBackground.enabled = Application.isPlaying && ClientAccountRuntime.CanCreateAccountView;
            roomBackground.texture = roomBackground.enabled ? Resources.Load<Texture2D>(MultiplayerHubView.BackgroundResourcePath) : null;

            // 1. Room Information Header Card
            var header = EnsurePanel(root, "RoomHeader", PartyUiTheme.WarmCream);
            PartyUiTheme.StyleCard(header.GetComponent<Image>(), PartyUiTheme.WarmCream);
            AnchorCanonical(header, 0.04f, 0.035f, 0.96f, 0.195f);
            if (header.Find("RoomAccent") is Transform oldAccent) oldAccent.gameObject.SetActive(false);

            modeBadgeText = EnsurePill(header, "RoomModeBadge", "LAN", font, PartyUiTheme.GoldenAmber, PartyUiTheme.DeepOcean, 0.24f, 0.14f, 0.34f, 0.48f);
            modeBadgeObject = modeBadgeText.transform.parent.gameObject;
            visibilityBadgeText = EnsurePill(header, "RoomVisibilityBadge", "PUBLIC", font, PartyUiTheme.WarmNeutral, PartyUiTheme.DeepOcean, 0.35f, 0.14f, 0.47f, 0.48f);
            visibilityBadgeObject = visibilityBadgeText.transform.parent.gameObject;
            visibilityBadgeImage = visibilityBadgeObject.GetComponent<Image>();

            if (root.Find("RoomTitle") is Transform rt && rt.GetComponent<TMP_Text>() is TMP_Text rtText)
            {
                roomTitleText = rtText;
                SaMenuLayout.Anchor(rt, 0.06f, 0.045f, 0.25f, 0.10f);
                rtText.text = "ROOM LOBBY"; rtText.fontSize = 26f; rtText.fontStyle = FontStyles.Bold;
                rtText.color = PartyUiTheme.DeepOcean; rtText.alignment = TextAlignmentOptions.MidlineLeft;
                rtText.textWrappingMode = TextWrappingModes.NoWrap; rtText.overflowMode = TextOverflowModes.Truncate;
                rtText.richText = false;
            }
            if (membersText != null)
            {
                SaMenuLayout.Anchor(membersText.transform, 0.06f, 0.10f, 0.25f, 0.15f);
                membersText.fontSize = 22f; membersText.fontStyle = FontStyles.Bold; membersText.color = PartyUiTheme.OceanMuted;
                membersText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (leadershipNoticeText != null)
            {
                SaMenuLayout.Anchor(leadershipNoticeText.transform, 0.06f, 0.135f, 0.54f, 0.185f);
                leadershipNoticeText.fontSize = 18f; leadershipNoticeText.fontStyle = FontStyles.Bold; leadershipNoticeText.color = PartyUiTheme.AmberBevel;
                leadershipNoticeText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            var codePill = EnsurePanel(header, "RoomCodePill", PartyUiTheme.SurfaceHighlight);
            roomCodePillObject = codePill.gameObject;
            PartyUiTheme.StylePillSurface(codePill.GetComponent<Image>(), PartyUiTheme.SurfaceHighlight);
            AnchorCanonical(codePill, 0.55f, 0.16f, 0.815f, 0.84f);
            if (roomCodeText != null)
            {
                SaMenuLayout.Anchor(roomCodeText.transform, 0.555f, 0.06f, 0.745f, 0.17f);
                roomCodeText.fontSize = 24f; roomCodeText.fontStyle = FontStyles.Bold; roomCodeText.color = PartyUiTheme.DeepOcean;
                roomCodeText.alignment = TextAlignmentOptions.Center; roomCodeText.richText = false;
            }
            var toggleNode = root.Find("ToggleCodeVisibilityButton");
            if (toggleNode == null)
            {
                toggleNode = new GameObject("ToggleCodeVisibilityButton", typeof(RectTransform), typeof(Image), typeof(Button)).transform;
                toggleNode.SetParent(root, false); toggleNode.gameObject.layer = root.gameObject.layer;
            }
            AnchorCanonical(toggleNode, 0.748f, 0.072f, 0.788f, 0.158f);
            toggleCodeVisibilityButton = toggleNode.GetComponent<Button>();
            ClientAudioController.RegisterButton(toggleCodeVisibilityButton);
            var toggleBg = toggleNode.GetComponent<Image>();
            PartyUiTheme.StylePillSurface(toggleBg, PartyUiTheme.WarmNeutral);
            toggleBg.raycastTarget = true;
            var toggleColors = toggleCodeVisibilityButton.colors;
            toggleColors.normalColor = PartyUiTheme.WarmNeutral;
            toggleColors.highlightedColor = PartyUiTheme.WarmNeutralHover;
            toggleColors.selectedColor = PartyUiTheme.WarmNeutralHover;
            toggleColors.pressedColor = PartyUiTheme.WarmNeutralPressed;
            toggleColors.disabledColor = PartyUiTheme.DisabledSurface;
            toggleCodeVisibilityButton.colors = toggleColors;
            (toggleCodeVisibilityButton.GetComponent<SaRoomCard>() ?? toggleCodeVisibilityButton.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
            var iconNode = toggleNode.Find("EyeIcon");
            if (iconNode == null)
            {
                iconNode = new GameObject("EyeIcon", typeof(RectTransform), typeof(Image)).transform;
                iconNode.SetParent(toggleNode, false); iconNode.gameObject.layer = root.gameObject.layer;
            }
            AnchorCanonical(iconNode, 0.16f, 0.16f, 0.84f, 0.84f);
            toggleCodeVisibilityIcon = iconNode.GetComponent<Image>();
            toggleCodeVisibilityIcon.color = PartyUiTheme.DeepOcean;
            toggleCodeVisibilityIcon.preserveAspect = true;
            toggleCodeVisibilityIcon.raycastTarget = false;
            toggleCodeVisibilityIcon.sprite = Application.isPlaying ? PartyUiTheme.EyeOffSprite : null;
            toggleNode.gameObject.SetActive(false);
            if (copyCodeButton != null)
            {
                SaMenuLayout.Anchor(copyCodeButton.transform, 0.798f, 0.068f, 0.94f, 0.162f);
                PartyUiTheme.StyleNeutralButton(copyCodeButton, "Copy Code", 20f);
                CenterLabel(copyCodeButton, PartyUiTheme.DeepOcean);
                (copyCodeButton.GetComponent<SaRoomCard>() ?? copyCodeButton.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
            }

            // 2. Central 4-Slot Party Player Cards
            var slots = root.Find("PlayerSlots");
            if (slots != null)
            {
                slotsContainer = (RectTransform)slots;
                SaMenuLayout.Anchor(slots, 0.04f, 0.225f, 0.96f, 0.745f);
                for (var i = 0; i < Mathf.Min(LobbyLimits.Capacity, slots.childCount); i++)
                {
                    var card = slots.GetChild(i);
                    var img = card.GetComponent<Image>();
                    if (img != null)
                    {
                        PartyUiTheme.StyleCard(img, PartyUiTheme.SurfaceHighlight);
                        slotCardImages[i] = img;
                    }
                    // Independent Host/Leader and YOU badges at top of card
                    var hostBadge = EnsurePanel(card, "HostBadge", PartyUiTheme.GoldenAmber);
                    PartyUiTheme.StylePillSurface(hostBadge.GetComponent<Image>(), PartyUiTheme.GoldenAmber);
                    AnchorCanonical(hostBadge, 0.06f, 0.05f, 0.52f, 0.145f);
                    hostBadges[i] = hostBadge.gameObject;
                    hostBadgeLabels[i] = EnsureLabel(hostBadge, "HostBadgeText", "HOST", font, 14f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
                    AnchorCanonical(hostBadgeLabels[i].transform, 0.04f, 0.04f, 0.96f, 0.96f);
                    hostBadge.gameObject.SetActive(false);

                    var youBadge = EnsurePanel(card, "YouBadge", PartyUiTheme.MeadowGreen);
                    PartyUiTheme.StylePillSurface(youBadge.GetComponent<Image>(), PartyUiTheme.MeadowGreen);
                    AnchorCanonical(youBadge, 0.56f, 0.05f, 0.94f, 0.145f);
                    youBadges[i] = youBadge.gameObject;
                    var youLbl = EnsureLabel(youBadge, "YouBadgeText", "YOU", font, 14f, FontStyles.Bold, PartyUiTheme.SurfaceHighlight, TextAlignmentOptions.Center);
                    AnchorCanonical(youLbl.transform, 0.04f, 0.04f, 0.96f, 0.96f);
                    youBadge.gameObject.SetActive(false);

                    // Static 2D Bean Portrait bounded inside PortraitFrame so AspectRatioFitter never overlaps PlayerName.
                    var portraitFrame = card.Find("PortraitFrame");
                    if (portraitFrame == null)
                    {
                        portraitFrame = new GameObject("PortraitFrame", typeof(RectTransform)).transform;
                        portraitFrame.SetParent(card, false); portraitFrame.gameObject.layer = card.gameObject.layer;
                    }
                    AnchorCanonical(portraitFrame, 0.14f, 0.17f, 0.86f, 0.65f);
                    var legacyPortrait = card.Find("Portrait");
                    if (legacyPortrait != null) legacyPortrait.SetParent(portraitFrame, false);
                    var portraitHolder = portraitFrame.Find("Portrait");
                    if (portraitHolder == null)
                    {
                        portraitHolder = new GameObject("Portrait", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter)).transform;
                        portraitHolder.SetParent(portraitFrame, false); portraitHolder.gameObject.layer = card.gameObject.layer;
                    }
                    AnchorCanonical(portraitHolder, 0f, 0f, 1f, 1f);
                    var raw = portraitHolder.GetComponent<RawImage>(); raw.raycastTarget = false;
                    var pFit = portraitHolder.GetComponent<AspectRatioFitter>(); pFit.aspectRatio = 1f; pFit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    slotPortraits[i] = raw;

                    if (i < slotNames.Length && slotNames[i] != null)
                    {
                        SaMenuLayout.Anchor(slotNames[i].transform, 0.06f, 0.69f, 0.94f, 0.82f);
                        slotNames[i].fontSize = 21f; slotNames[i].fontStyle = FontStyles.Bold;
                        slotNames[i].color = PartyUiTheme.DeepOcean; slotNames[i].alignment = TextAlignmentOptions.Center;
                        slotNames[i].textWrappingMode = TextWrappingModes.NoWrap; slotNames[i].overflowMode = TextOverflowModes.Truncate;
                    }
                    if (i < slotStatuses.Length && slotStatuses[i] != null)
                    {
                        SaMenuLayout.Anchor(slotStatuses[i].transform, 0.12f, 0.835f, 0.88f, 0.94f);
                        slotStatuses[i].fontSize = 18f; slotStatuses[i].fontStyle = FontStyles.Bold;
                        slotStatuses[i].alignment = TextAlignmentOptions.Center;
                    }
                }
                ApplyResponsiveSlotGrid(force: true);
            }

            // 3. Room Actions Footer Card
            var footer = EnsurePanel(root, "RoomFooter", PartyUiTheme.WarmCream);
            PartyUiTheme.StyleCard(footer.GetComponent<Image>(), PartyUiTheme.WarmCream);
            AnchorCanonical(footer, 0.04f, 0.775f, 0.96f, 0.955f);

            if (leaveButton != null)
            {
                SaMenuLayout.Anchor(leaveButton.transform, 0.06f, 0.805f, 0.24f, 0.895f);
                PartyUiTheme.StyleNeutralButton(leaveButton, "LEAVE ROOM", 21f);
                PartyUiTheme.EnsureOutline(leaveButton.gameObject, PartyUiTheme.SoftCoral, new Vector2(1.5f, -1.5f));
                CenterLabel(leaveButton, PartyUiTheme.DeepOcean);
                (leaveButton.GetComponent<SaRoomCard>() ?? leaveButton.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
            }
            if (leaveHintText != null)
            {
                SaMenuLayout.Anchor(leaveHintText.transform, 0.06f, 0.90f, 0.42f, 0.948f);
                leaveHintText.fontSize = 15f; leaveHintText.color = PartyUiTheme.OceanMuted;
                leaveHintText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (statusText != null)
            {
                SaMenuLayout.Anchor(statusText.transform, 0.26f, 0.795f, 0.56f, 0.86f);
                statusText.fontSize = 19f; statusText.fontStyle = FontStyles.Bold; statusText.color = PartyUiTheme.DeepOcean;
                statusText.alignment = TextAlignmentOptions.Center;
            }
            if (startReasonText != null)
            {
                SaMenuLayout.Anchor(startReasonText.transform, 0.26f, 0.862f, 0.56f, 0.935f);
                startReasonText.fontSize = 17f; startReasonText.color = PartyUiTheme.OceanMuted;
                startReasonText.alignment = TextAlignmentOptions.Center; startReasonText.textWrappingMode = TextWrappingModes.Normal;
            }
            if (readyButton != null)
            {
                SaMenuLayout.Anchor(readyButton.transform, 0.58f, 0.805f, 0.755f, 0.92f);
                PartyUiTheme.StylePrimaryButton(readyButton, readyLabel != null && !string.IsNullOrEmpty(readyLabel.text) ? readyLabel.text : "Ready", 23f);
                CenterLabel(readyButton, PartyUiTheme.DeepOcean);
                (readyButton.GetComponent<SaRoomCard>() ?? readyButton.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
            }
            if (startButton != null)
            {
                SaMenuLayout.Anchor(startButton.transform, 0.77f, 0.805f, 0.94f, 0.92f);
                PartyUiTheme.StyleSecondaryButton(startButton, "START MATCH", 23f);
                CenterLabel(startButton, PartyUiTheme.SurfaceHighlight);
                (startButton.GetComponent<SaRoomCard>() ?? startButton.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();
            }

            // Keep background behind cards, and cards behind existing serialized controls.
            header.SetSiblingIndex(art.GetSiblingIndex() + 1);
            footer.SetSiblingIndex(art.GetSiblingIndex() + 2);
        }

        private void UpdateRoomCodePresentation(bool inRoom, bool isOnline, bool isPublic)
        {
            var showCode = inRoom && isOnline;
            var showEye = showCode && !isPublic;
            var validCode = SmallArena.Domain.RoomCodeGenerator.IsValid(roomCode);
            if (roomCodePillObject != null) roomCodePillObject.SetActive(showCode);
            if (roomCodeText != null)
            {
                roomCodeText.gameObject.SetActive(showCode);
                if (!showCode) roomCodeText.text = "";
                else if (isPublic || privateCodeRevealed) roomCodeText.text = "ROOM CODE: " + roomCode;
                else roomCodeText.text = "ROOM CODE: ******";
                SaMenuLayout.Anchor(roomCodeText.transform, 0.555f, 0.06f, showEye ? 0.742f : 0.788f, 0.17f);
            }
            if (toggleCodeVisibilityButton != null)
            {
                toggleCodeVisibilityButton.gameObject.SetActive(showEye);
                toggleCodeVisibilityButton.interactable = showEye && validCode;
            }
            if (toggleCodeVisibilityIcon != null && Application.isPlaying)
                toggleCodeVisibilityIcon.sprite = privateCodeRevealed ? PartyUiTheme.EyeOpenSprite : PartyUiTheme.EyeOffSprite;
            if (copyCodeButton != null)
            {
                copyCodeButton.gameObject.SetActive(showCode);
                copyCodeButton.interactable = showCode && validCode;
            }
        }

        private static Transform EnsurePanel(Transform parent, string name, Color color)
        {
            var node = parent.Find(name);
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(Image)).transform; node.SetParent(parent, false); node.gameObject.layer = parent.gameObject.layer; }
            var img = node.GetComponent<Image>(); img.color = color; img.raycastTarget = false;
            return node;
        }

        private static void AnchorCanonical(Transform target, float x0, float y0, float x1, float y1)
        {
            SaMenuLayout.Anchor(target, x0, y0, x1, y1);
            var rect = (RectTransform)target; rect.sizeDelta = rect.anchoredPosition = Vector2.zero;
        }

        private static TMP_Text EnsurePill(Transform parent, string name, string text, TMP_FontAsset font, Color bg, Color fg, float x0, float y0, float x1, float y1)
        {
            var pill = EnsurePanel(parent, name, bg);
            PartyUiTheme.StylePillSurface(pill.GetComponent<Image>(), bg);
            AnchorCanonical(pill, x0, y0, x1, y1);
            var lbl = EnsureLabel(pill, name + "Text", text, font, 15f, FontStyles.Bold, fg, TextAlignmentOptions.Center);
            AnchorCanonical(lbl.transform, 0.04f, 0.04f, 0.96f, 0.96f);
            return lbl;
        }

        private static TMP_Text EnsureLabel(Transform parent, string name, string value, TMP_FontAsset font, float size, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var node = parent.Find(name);
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform; node.SetParent(parent, false); node.gameObject.layer = parent.gameObject.layer; }
            var label = node.GetComponent<TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.text = value; label.fontSize = size; label.fontStyle = style; label.color = color;
            label.alignment = align; label.raycastTarget = false; label.richText = false; label.enableAutoSizing = false;
            return label;
        }

        private static void CenterLabel(Button button, Color color)
        {
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;
            label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; label.color = color;
        }
    }
}
