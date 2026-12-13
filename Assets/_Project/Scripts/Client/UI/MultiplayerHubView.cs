using System;
using System.Collections.Generic;
using System.Linq;
using SmallArena.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SmallArena.Client.UI
{
    public sealed class MultiplayerHubView : MonoBehaviour
    {
        [SerializeField] private GameObject panel = null;
        [SerializeField] private TMP_InputField roomCodeInput = null;
        [SerializeField] private Button hostButton = null, joinCodeButton = null, refreshButton = null;
        [SerializeField] private TextMeshProUGUI statusText = null, emptyText = null;
        [SerializeField] private RectTransform roomList = null, characterPreviewSlot = null;
        [SerializeField] private GameObject rowTemplate = null;
        [SerializeField] private Button lanButton = null, onlineButton = null;
        [SerializeField] private TextMeshProUGUI modeText = null;
        [SerializeField] private TextMeshProUGUI listTitle = null, actionHint = null;

        private sealed class RoomRow
        {
            public GameObject Root;
            public TextMeshProUGUI Label;
            public TextMeshProUGUI PlayersLabel;
            public TextMeshProUGUI StatusLabel;
            public Image[] Segments;
            public Button Button;
            public TMP_Text ButtonLabel;
            public string Code;
        }

        private readonly List<RoomRow> rows = new List<RoomRow>();
        private ScrollRect roomScroll;
        private CanvasGroup hubCanvasGroup;
        private float fadeElapsed = 1f;
        private const float FadeDuration = 0.22f;
        private Action<string> joinRoom;
        private int activeRows;
        private string fingerprint;
        private bool? displayedOnline;
        private bool lastBusy;
        private bool layoutApplied;
        private GameObject accountGatePanel;
        private TMP_Text accountGateText;

        public bool Visible => panel != null && panel.activeSelf;
        public TMP_InputField RoomCodeInput => roomCodeInput;
        public Button HostButton => hostButton;
        public Button JoinCodeButton => joinCodeButton;
        public Button RefreshButton => refreshButton;
        public Button LanButton => lanButton;
        public Button OnlineButton => onlineButton;
        public RectTransform CharacterPreviewSlot => characterPreviewSlot;
        public string StatusText => statusText.text;
        public int RowCount => activeRows;
        public DirectConnectPanel DirectConnect { get; private set; }
        public Button SignInButton { get; private set; }
        public Button SwitchToLanButton { get; private set; }

        public void EnsureAccountUi()
        {
            ApplySplitPanelLayout();
            if (accountGatePanel != null) return;
            var font = hostButton.GetComponentInChildren<TMP_Text>(true)?.font;

            accountGatePanel = new GameObject("AccountGateOverlay", typeof(RectTransform), typeof(Image));
            accountGatePanel.transform.SetParent(panel.transform, false);
            SaMenuLayout.Anchor(accountGatePanel.transform, 0.445f, 0.425f, 0.945f, 0.815f);
            var bg = accountGatePanel.GetComponent<Image>();
            bg.sprite = PocketArenaStyle.Angular; bg.type = Image.Type.Sliced;
            bg.color = PocketArenaStyle.Header;
            PocketArenaStyle.EnsureBorder(accountGatePanel, PocketArenaStyle.Border);

            var heading = MakeText(accountGatePanel.transform, "GateHeading", "ACCOUNT REQUIRED", font, 28f, FontStyles.Bold, PocketArenaStyle.Text, TextAlignmentOptions.Center);
            SaMenuLayout.Anchor(heading.transform, 0.06f, 0.12f, 0.94f, 0.28f);

            accountGateText = MakeText(accountGatePanel.transform, "GateMessage",
                "Online rooms require a signed-in account. Sign in or switch to LAN to play on your local network.",
                font, 21f, FontStyles.Normal, PocketArenaStyle.Muted, TextAlignmentOptions.Center);
            accountGateText.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(accountGateText.transform, 0.08f, 0.30f, 0.92f, 0.56f);

            SignInButton = Instantiate(hostButton, accountGatePanel.transform);
            SignInButton.name = "Sign In / Register";
            SignInButton.onClick = new Button.ButtonClickedEvent();
            SignInButton.interactable = true;
            SaMenuLayout.Anchor(SignInButton.transform, 0.10f, 0.62f, 0.48f, 0.84f);
            var signLabel = SignInButton.GetComponentInChildren<TMP_Text>(true);
            signLabel.text = "SIGN IN / REGISTER"; signLabel.fontSize = 21f; signLabel.fontStyle = FontStyles.Bold;
            signLabel.alignment = TextAlignmentOptions.Center; signLabel.margin = Vector4.zero;
            PocketArenaStyle.SaButton(SignInButton, true);

            SwitchToLanButton = Instantiate(hostButton, accountGatePanel.transform);
            SwitchToLanButton.name = "SwitchToLanButton";
            SwitchToLanButton.onClick = new Button.ButtonClickedEvent();
            SwitchToLanButton.interactable = true;
            SaMenuLayout.Anchor(SwitchToLanButton.transform, 0.52f, 0.62f, 0.90f, 0.84f);
            var lanLabel = SwitchToLanButton.GetComponentInChildren<TMP_Text>(true);
            lanLabel.text = "SWITCH TO LAN"; lanLabel.fontSize = 21f; lanLabel.fontStyle = FontStyles.Bold;
            lanLabel.alignment = TextAlignmentOptions.Center; lanLabel.margin = Vector4.zero;
            PocketArenaStyle.SaButton(SwitchToLanButton, false);
            PocketArenaStyle.EnsureBorder(SwitchToLanButton.gameObject, PocketArenaStyle.Border);

            accountGatePanel.SetActive(false);
        }

        public void RenderAccount(bool available, bool authenticated, bool interactable)
        {
            EnsureAccountUi();
            if (SignInButton != null)
            {
                SignInButton.gameObject.SetActive(available && !authenticated);
                SignInButton.interactable = interactable;
                SetButtonLabel(SignInButton, "SIGN IN / REGISTER", 21f, interactable ? PocketArenaStyle.Ink : PocketArenaStyle.Muted);
            }
        }

        public void EnsureDirectConnectUi()
        {
            ApplySplitPanelLayout();
            if (DirectConnect == null) DirectConnect = DirectConnectPanel.Create(panel.transform, roomCodeInput, joinCodeButton);
        }

        private void Awake()
        {
            roomScroll = roomList.GetComponentInParent<ScrollRect>(true);
            ApplySplitPanelLayout();
        }

        private void Update()
        {
            if (hubCanvasGroup != null && fadeElapsed < FadeDuration && panel != null && panel.activeSelf)
            {
                fadeElapsed += Time.unscaledDeltaTime;
                hubCanvasGroup.alpha = Mathf.Clamp01(fadeElapsed / FadeDuration);
            }
        }

        public void UpdateCodeJoinInteractable(bool busy)
        {
            lastBusy = busy;
            if (joinCodeButton == null || roomCodeInput == null) return;
            joinCodeButton.interactable = !busy && (hostButton == null || hostButton.interactable);
        }

        public void SetVisible(bool visible)
        {
            if (!visible && DirectConnect != null) DirectConnect.Hide();
            var opening = visible && !panel.activeSelf;
            panel.SetActive(visible);
            if (opening)
            {
                ApplySplitPanelLayout();
                GetComponent<MainMenuController>()?.SetPreviewCameraActive(false);
                hubCanvasGroup = panel.GetComponent<CanvasGroup>();
                if (hubCanvasGroup == null) hubCanvasGroup = panel.AddComponent<CanvasGroup>();
                hubCanvasGroup.alpha = Application.isPlaying ? 0f : 1f;
                fadeElapsed = 0f;
                if (EventSystem.current != null && hostButton.IsInteractable())
                    EventSystem.current.SetSelectedGameObject(hostButton.gameObject);
            }
        }

        public void SetMode(bool online)
        {
            ApplySplitPanelLayout();
            if (displayedOnline == online) return;
            displayedOnline = online;
            PocketArenaStyle.SaButton(onlineButton, online);
            PocketArenaStyle.SaButton(lanButton, !online);
            SetButtonLabel(onlineButton, "ONLINE", 22f, online ? PocketArenaStyle.Ink : PocketArenaStyle.Muted);
            SetButtonLabel(lanButton, "LAN", 22f, !online ? PocketArenaStyle.Ink : PocketArenaStyle.Muted);
            if (modeText != null) modeText.text = online ? "Play using dedicated server rooms." : "Play with friends on the same local network.";
            if (actionHint != null) actionHint.text = online ? "Dedicated server rooms" : "Same local network";
            if (listTitle != null) listTitle.text = online ? "PUBLIC ONLINE ROOMS" : "PUBLIC LAN ROOMS";
            PocketArenaStyle.SaButton(hostButton, true);
            SetButtonLabel(hostButton, online ? "+ CREATE ROOM" : "+ HOST ROOM", 26f, PocketArenaStyle.Ink);
        }

        public void ShowOnlineSignInRequired()
        {
            ShowOnlineUnavailable();
            statusText.text = "Sign in for Online rooms. Guest can use Offline, LAN and Direct Connect.";
            emptyText.text = "";
            emptyText.gameObject.SetActive(false);
            EnsureAccountUi();
            if (accountGatePanel != null)
            {
                accountGatePanel.SetActive(true);
                if (accountGateText != null)
                    accountGateText.text = "Online rooms require a signed-in account.\nSign in to create or join Online rooms, or switch to LAN.";
                if (SignInButton != null) SignInButton.gameObject.SetActive(true);
            }
            DirectConnect?.Render(false, statusText.text);
        }

        public void ShowOnlineUnavailable()
        {
            SetVisible(true); SetMode(true);
            if (lanButton != null) lanButton.interactable = true;
            if (onlineButton != null) onlineButton.interactable = true;
            statusText.text = "Online unavailable. Room service is not configured. Choose LAN or contact the game provider.";
            hostButton.interactable = joinCodeButton.interactable = refreshButton.interactable = roomCodeInput.interactable = false;
            SetButtonLabel(hostButton, "+ CREATE ROOM", 26f, PocketArenaStyle.Muted);
            foreach (var row in rows) row.Root.SetActive(false);
            activeRows = 0;
            fingerprint = null;
            EnsureAccountUi();
            if (accountGatePanel != null)
            {
                accountGatePanel.SetActive(true);
                if (accountGateText != null)
                    accountGateText.text = "Online room service is currently unavailable.\nSwitch to LAN to host or join a local match.";
                if (SignInButton != null) SignInButton.gameObject.SetActive(false);
            }
            emptyText.gameObject.SetActive(false);
            FocusAvailable(lanButton);
        }

        private void FocusAvailable(Button fallback)
        {
            if (!Visible || EventSystem.current == null || fallback == null || !fallback.IsActive() || !fallback.IsInteractable()) return;
            var selected = EventSystem.current.currentSelectedGameObject;
            if (selected == null || selected.transform.IsChildOf(panel.transform)
                && (!selected.activeInHierarchy || selected.GetComponent<Selectable>() is Selectable control && !control.IsInteractable()))
                EventSystem.current.SetSelectedGameObject(fallback.gameObject);
        }

        public void Render(RoomBrowserState state, Action<string> join)
        {
            ApplySplitPanelLayout();
            if (accountGatePanel != null) accountGatePanel.SetActive(false);
            if (DirectConnect != null) DirectConnect.Render(state.Busy, state.Status);
            joinRoom = join;
            var online = displayedOnline == true;
            emptyText.text = state.IsRefreshing ? (online ? "Loading Online rooms..." : "Loading LAN rooms...")
                : state.ListStatus.Length > 0 ? "Unable to load rooms.\nUse Refresh to try again."
                : online ? "No rooms found\nUse Create Room to start playing." : "No rooms found\nUse Host Room to start playing.";
            statusText.text = state.Status.Length > 0 ? state.Status
                : state.ListStatus + (state.IsRefreshing ? (state.ListStatus.Length == 0 ? "" : "  ") + "Refreshing rooms..." : "");
            statusText.gameObject.SetActive(true);
            statusText.color = !state.Busy && (state.Status.Length > 0 || state.ListStatus.Length > 0) ? PocketArenaStyle.Error : PocketArenaStyle.Muted;
            hostButton.interactable = roomCodeInput.interactable = !state.Busy;
            refreshButton.interactable = !state.Busy;
            UpdateCodeJoinInteractable(state.Busy);
            SetButtonLabel(hostButton, online ? "+ CREATE ROOM" : "+ HOST ROOM", 26f, state.Busy ? PocketArenaStyle.Muted : PocketArenaStyle.Ink);
            if (lanButton != null) lanButton.interactable = !state.Busy;
            if (onlineButton != null) onlineButton.interactable = !state.Busy;

            var signature = string.Join("|", state.Rooms.Select(r => r.RoomCode + ":" + r.RoomName + ":" + r.HostDisplayName + ":" + r.CurrentPlayers + ":" + r.MaxPlayers + ":" + r.Phase));
            string selectedRow = null;
            if (signature != fingerprint)
            {
                var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                if (selected != null)
                    selectedRow = rows.Take(activeRows).FirstOrDefault(row => selected.transform.IsChildOf(row.Root.transform))?.Root.name;
                fingerprint = signature;
                var offset = roomList.anchoredPosition.y;
                while (rows.Count < state.Rooms.Count)
                {
                    var instance = Instantiate(rowTemplate, roomList);
                    rows.Add(ConfigureRow(instance));
                }
                activeRows = state.Rooms.Count;
                for (var i = 0; i < rows.Count; i++)
                {
                    var row = rows[i]; var active = i < activeRows;
                    row.Root.SetActive(active);
                    if (!active) { row.Root.name = "PooledRoomRow"; continue; }
                    var room = state.Rooms[i]; row.Code = room.RoomCode; row.Root.name = "Room_" + room.RoomCode;
                    var bg = row.Root.GetComponent<Image>();
                    if (bg != null) bg.color = (i % 2 == 0) ? PocketArenaStyle.Surface : PocketArenaStyle.Raised;
                    row.Label.text = $"{room.RoomName}\n<color=#91A3B3><size=20>{room.HostDisplayName}  ·  {room.RoomCode}</size></color>";
                    row.Label.richText = true;
                    var max = Mathf.Max(1, room.MaxPlayers);
                    var cur = Mathf.Clamp(room.CurrentPlayers, 0, max);
                    if (row.PlayersLabel != null) row.PlayersLabel.text = $"{cur}/{max}";
                    if (row.Segments != null)
                    {
                        for (var s = 0; s < row.Segments.Length; s++)
                        {
                            row.Segments[s].gameObject.SetActive(s < max);
                            row.Segments[s].color = s < cur ? PocketArenaStyle.Accent : PocketArenaStyle.Header;
                        }
                    }
                    var inGame = room.Phase != RoomDirectoryPhase.Lobby;
                    var full = !inGame && cur >= max;
                    if (row.StatusLabel != null)
                    {
                        row.StatusLabel.text = inGame ? "IN-GAME" : full ? "FULL" : "WAITING";
                        row.StatusLabel.color = inGame || full ? PocketArenaStyle.Muted : PocketArenaStyle.Health;
                    }
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(roomList);
                var overflow = Mathf.Max(0, roomList.rect.height - roomScroll.viewport.rect.height);
                var clamped = Mathf.Clamp(offset, 0, overflow);
                if (!Mathf.Approximately(clamped, offset)) roomScroll.StopMovement();
                roomScroll.verticalNormalizedPosition = overflow > 0 ? 1 - clamped / overflow : 1;
            }
            for (var i = 0; i < activeRows; i++)
            {
                var room = state.Rooms[i];
                var canJoin = !state.Busy && RoomBrowserState.CanJoin(room);
                rows[i].Button.interactable = canJoin;
                PocketArenaStyle.SaButton(rows[i].Button, canJoin);
                if (rows[i].ButtonLabel != null)
                {
                    rows[i].ButtonLabel.text = room.Phase != RoomDirectoryPhase.Lobby ? "IN-GAME" : room.CurrentPlayers >= room.MaxPlayers ? "FULL" : "JOIN";
                    rows[i].ButtonLabel.color = canJoin ? PocketArenaStyle.Ink : PocketArenaStyle.Muted;
                }
            }
            if (selectedRow != null)
            {
                var replacement = rows.Take(activeRows).FirstOrDefault(row => row.Root.name == selectedRow)?.Button;
                EventSystem.current.SetSelectedGameObject(
                    replacement != null && replacement.IsActive() && replacement.IsInteractable() ? replacement.gameObject : null);
            }
            emptyText.gameObject.SetActive(activeRows == 0);
            FocusAvailable(state.Busy ? GetComponent<LobbyRoomView>()?.BackButton : hostButton);
        }

        private RoomRow ConfigureRow(GameObject instance)
        {
            var label = instance.transform.Find("Details").GetComponent<TextMeshProUGUI>();
            var btn = instance.GetComponentInChildren<Button>(true);
            var btnLabel = btn.GetComponentInChildren<TMP_Text>(true);
            var font = label.font;

            var bg = instance.GetComponent<Image>();
            if (bg != null) { bg.color = PocketArenaStyle.Surface; bg.sprite = PocketArenaStyle.Angular; bg.type = Image.Type.Sliced; }
            PocketArenaStyle.EnsureBorder(instance, PocketArenaStyle.Border);

            SaMenuLayout.Anchor(label.transform, 0.02f, 0.08f, 0.48f, 0.92f);
            label.fontSize = 24f; label.fontStyle = FontStyles.Bold; label.color = PocketArenaStyle.Text;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.overflowMode = TextOverflowModes.Ellipsis;

            // Occupancy: 4 segments + numeric count
            var segs = new Image[4];
            for (var s = 0; s < 4; s++)
            {
                var segObj = new GameObject("Seg" + s, typeof(RectTransform), typeof(Image));
                segObj.transform.SetParent(instance.transform, false);
                var x0 = 0.50f + s * 0.026f;
                SaMenuLayout.Anchor(segObj.transform, x0, 0.36f, x0 + 0.021f, 0.64f);
                var img = segObj.GetComponent<Image>(); img.raycastTarget = false; img.color = PocketArenaStyle.Header;
                segs[s] = img;
            }
            var playersLabel = MakeText(instance.transform, "PlayersCount", "0/4", font, 20f, FontStyles.Bold, PocketArenaStyle.Text, TextAlignmentOptions.MidlineLeft);
            SaMenuLayout.Anchor(playersLabel.transform, 0.615f, 0.15f, 0.69f, 0.85f);

            var statusLabel = MakeText(instance.transform, "RoomPhase", "WAITING", font, 18f, FontStyles.Bold, PocketArenaStyle.Health, TextAlignmentOptions.Center);
            SaMenuLayout.Anchor(statusLabel.transform, 0.695f, 0.15f, 0.82f, 0.85f);

            SaMenuLayout.Anchor(btn.transform, 0.835f, 0.18f, 0.98f, 0.82f);
            if (btnLabel != null)
            {
                btnLabel.fontSize = 20f; btnLabel.fontStyle = FontStyles.Bold;
                btnLabel.alignment = TextAlignmentOptions.Center; btnLabel.margin = Vector4.zero;
            }
            var row = new RoomRow { Root = instance, Label = label, PlayersLabel = playersLabel, StatusLabel = statusLabel, Segments = segs, Button = btn, ButtonLabel = btnLabel };
            btn.onClick.AddListener(() => joinRoom?.Invoke(row.Code));
            return row;
        }

        private void ApplySplitPanelLayout()
        {
            if (layoutApplied || panel == null) return;
            layoutApplied = true;
            var root = panel.transform;
            var bg = panel.GetComponent<Image>();
            if (bg != null) bg.color = PocketArenaStyle.Background;
            var font = hostButton?.GetComponentInChildren<TMP_Text>(true)?.font;

            // Shared top header (Y: 0-12%)
            var header = EnsurePanel(root, "HubHeader", PocketArenaStyle.Header);
            SaMenuLayout.Anchor(header, 0f, 0f, 1f, 0.12f);
            var hBorder = EnsurePanel(header, "HubHeaderBorder", PocketArenaStyle.Border);
            var hRect = (RectTransform)hBorder;
            hRect.anchorMin = new Vector2(0, 0); hRect.anchorMax = new Vector2(1, 0); hRect.pivot = new Vector2(.5f, 0);
            hRect.anchoredPosition = Vector2.zero; hRect.sizeDelta = new Vector2(0, 1f);
            var accent = EnsurePanel(header, "HubLogoAccent", PocketArenaStyle.Accent);
            SaMenuLayout.Anchor(accent, 0.04f, 0.30f, 0.044f, 0.70f);
            var wordmark = MakeText(header, "HubWordmark", "SMALL ARENA", font, 32f, FontStyles.Bold, PocketArenaStyle.Text, TextAlignmentOptions.MidlineLeft);
            wordmark.characterSpacing = 3f;
            SaMenuLayout.Anchor(wordmark.transform, 0.052f, 0.18f, 0.30f, 0.82f);

            // Page heading (X: 4-96%, Y: 14-25%)
            var title = root.Find("HubTitle");
            if (title != null)
            {
                SaMenuLayout.Anchor(title, 0.04f, 0.14f, 0.50f, 0.21f);
                var t = title.GetComponent<TMP_Text>();
                if (t != null) { t.text = "MULTIPLAYER"; t.fontSize = 54f; t.fontStyle = FontStyles.Bold; t.color = PocketArenaStyle.Text; }
            }
            var desc = root.Find("HubDescription");
            if (desc != null)
            {
                SaMenuLayout.Anchor(desc, 0.04f, 0.21f, 0.60f, 0.255f);
                var d = desc.GetComponent<TMP_Text>();
                if (d != null) { d.text = "Create or join a room with your friends."; d.fontSize = 23f; d.color = PocketArenaStyle.Muted; }
            }

            // Left column (X: 4-40%, Y: 28-84%)
            var actionsBg = root.Find("ActionsBackground");
            if (actionsBg != null)
            {
                SaMenuLayout.Anchor(actionsBg, 0.04f, 0.28f, 0.40f, 0.84f);
                var aImg = actionsBg.GetComponent<Image>();
                if (aImg != null) { aImg.color = PocketArenaStyle.Surface; aImg.sprite = PocketArenaStyle.Angular; aImg.type = Image.Type.Sliced; }
                PocketArenaStyle.EnsureBorder(actionsBg.gameObject, PocketArenaStyle.Border);
            }
            var modeBg = root.Find("ModeBackground");
            if (modeBg != null)
            {
                SaMenuLayout.Anchor(modeBg, 0.055f, 0.305f, 0.385f, 0.375f);
                var mImg = modeBg.GetComponent<Image>();
                if (mImg != null) { mImg.color = PocketArenaStyle.Header; mImg.sprite = PocketArenaStyle.Angular; mImg.type = Image.Type.Sliced; }
                PocketArenaStyle.EnsureBorder(modeBg.gameObject, PocketArenaStyle.Border);
            }
            if (onlineButton != null) SaMenuLayout.Anchor(onlineButton.transform, 0.058f, 0.31f, 0.219f, 0.37f);
            if (lanButton != null) SaMenuLayout.Anchor(lanButton.transform, 0.221f, 0.31f, 0.382f, 0.37f);
            if (modeText != null)
            {
                SaMenuLayout.Anchor(modeText.transform, 0.055f, 0.385f, 0.385f, 0.435f);
                modeText.fontSize = 20f; modeText.color = PocketArenaStyle.Muted; modeText.alignment = TextAlignmentOptions.MidlineLeft;
            }
            var actionsTitle = root.Find("ActionsTitle"); if (actionsTitle != null) actionsTitle.gameObject.SetActive(false);
            if (actionHint != null) actionHint.gameObject.SetActive(false);
            if (hostButton != null) SaMenuLayout.Anchor(hostButton.transform, 0.055f, 0.45f, 0.385f, 0.54f);

            // Join With Code card inside left column
            var codeCard = EnsurePanel(root, "JoinCodeCard", PocketArenaStyle.Header);
            codeCard.GetComponent<Image>().sprite = PocketArenaStyle.Angular;
            codeCard.GetComponent<Image>().type = Image.Type.Sliced;
            PocketArenaStyle.EnsureBorder(codeCard.gameObject, PocketArenaStyle.Border);
            SaMenuLayout.Anchor(codeCard, 0.055f, 0.565f, 0.385f, 0.815f);
            if (actionsBg != null) codeCard.SetSiblingIndex(actionsBg.GetSiblingIndex() + 1);

            var prompt = root.Find("RoomCodePrompt");
            if (prompt != null)
            {
                SaMenuLayout.Anchor(prompt, 0.07f, 0.578f, 0.37f, 0.618f);
                var p = prompt.GetComponent<TMP_Text>();
                if (p != null) { p.text = "JOIN WITH CODE"; p.fontSize = 18f; p.fontStyle = FontStyles.Bold; p.color = PocketArenaStyle.Muted; p.characterSpacing = 2f; }
            }

            // Clean bordered 6-char room code input with 6 subtle bottom slot ticks
            if (roomCodeInput != null)
            {
                roomCodeInput.characterLimit = 6;
                SaMenuLayout.Anchor(roomCodeInput.transform, 0.07f, 0.625f, 0.37f, 0.705f);
                var inputBg = roomCodeInput.GetComponent<Image>();
                if (inputBg != null) { inputBg.color = PocketArenaStyle.Background; inputBg.sprite = PocketArenaStyle.Angular; inputBg.type = Image.Type.Sliced; }
                PocketArenaStyle.EnsureBorder(roomCodeInput.gameObject, PocketArenaStyle.Border);
                foreach (var txt in roomCodeInput.GetComponentsInChildren<TMP_Text>(true))
                {
                    txt.fontSize = 30f; txt.fontStyle = FontStyles.Bold; txt.characterSpacing = 14f;
                    txt.alignment = TextAlignmentOptions.Center; txt.margin = Vector4.zero;
                    txt.color = txt == roomCodeInput.placeholder ? PocketArenaStyle.Border : PocketArenaStyle.Text;
                }
            }
            for (var s = 0; s < 6; s++)
            {
                var tick = EnsurePanel(codeCard, "CodeSlot" + s, PocketArenaStyle.Border);
                var sx0 = 0.08f + s * 0.145f;
                SaMenuLayout.Anchor(tick, sx0, 0.555f, sx0 + 0.115f, 0.568f);
            }
            if (joinCodeButton != null)
            {
                SaMenuLayout.Anchor(joinCodeButton.transform, 0.07f, 0.725f, 0.37f, 0.795f);
                PocketArenaStyle.SaButton(joinCodeButton, false);
                PocketArenaStyle.EnsureBorder(joinCodeButton.gameObject, PocketArenaStyle.Border);
                SetButtonLabel(joinCodeButton, "JOIN ROOM", 22f, PocketArenaStyle.Text);
            }

            // Right column — Public Room Browser (X: 43-96%, Y: 28-84%)
            var browserBg = EnsurePanel(root, "BrowserPanel", PocketArenaStyle.Surface);
            browserBg.GetComponent<Image>().sprite = PocketArenaStyle.Angular;
            browserBg.GetComponent<Image>().type = Image.Type.Sliced;
            PocketArenaStyle.EnsureBorder(browserBg.gameObject, PocketArenaStyle.Border);
            SaMenuLayout.Anchor(browserBg, 0.43f, 0.28f, 0.96f, 0.84f);
            browserBg.SetAsFirstSibling();

            if (listTitle != null)
            {
                SaMenuLayout.Anchor(listTitle.transform, 0.45f, 0.295f, 0.80f, 0.355f);
                listTitle.fontSize = 26f; listTitle.fontStyle = FontStyles.Bold; listTitle.color = PocketArenaStyle.Text;
                listTitle.characterSpacing = 1.5f;
            }
            if (refreshButton != null)
            {
                SaMenuLayout.Anchor(refreshButton.transform, 0.83f, 0.298f, 0.945f, 0.355f);
                PocketArenaStyle.CancelButton(refreshButton);
                PocketArenaStyle.EnsureBorder(refreshButton.gameObject, PocketArenaStyle.Border);
                SetButtonLabel(refreshButton, "Refresh", 18f, PocketArenaStyle.Text);
            }

            // Column headers (ROOM / HOST | PLAYERS | STATUS | ACTION)
            var colHeader = EnsurePanel(root, "BrowserColumns", PocketArenaStyle.Header);
            SaMenuLayout.Anchor(colHeader, 0.44f, 0.365f, 0.95f, 0.405f);
            SaMenuLayout.Anchor(MakeText(colHeader, "ColRoom", "ROOM / HOST", font, 15f, FontStyles.Bold, PocketArenaStyle.Muted, TextAlignmentOptions.MidlineLeft).transform, 0.02f, 0f, 0.48f, 1f);
            SaMenuLayout.Anchor(MakeText(colHeader, "ColPlayers", "PLAYERS", font, 15f, FontStyles.Bold, PocketArenaStyle.Muted, TextAlignmentOptions.MidlineLeft).transform, 0.50f, 0f, 0.69f, 1f);
            SaMenuLayout.Anchor(MakeText(colHeader, "ColStatus", "STATUS", font, 15f, FontStyles.Bold, PocketArenaStyle.Muted, TextAlignmentOptions.Center).transform, 0.695f, 0f, 0.82f, 1f);
            SaMenuLayout.Anchor(MakeText(colHeader, "ColAction", "ACTION", font, 15f, FontStyles.Bold, PocketArenaStyle.Muted, TextAlignmentOptions.Center).transform, 0.835f, 0f, 0.98f, 1f);

            var viewportRoot = root.Find("RoomListViewport");
            if (viewportRoot != null)
            {
                SaMenuLayout.Anchor(viewportRoot, 0.44f, 0.415f, 0.95f, 0.825f);
                var vImg = viewportRoot.GetComponent<Image>();
                if (vImg != null) { vImg.color = PocketArenaStyle.Background; vImg.sprite = PocketArenaStyle.Angular; vImg.type = Image.Type.Sliced; }
                var bar = viewportRoot.Find("RoomListScrollbar");
                if (bar != null)
                {
                    var barRect = (RectTransform)bar;
                    barRect.sizeDelta = new Vector2(10f, -8f);
                    barRect.anchoredPosition = new Vector2(-6f, 0f);
                    var trackImg = bar.GetComponent<Image>();
                    if (trackImg != null) { trackImg.color = PocketArenaStyle.Header; trackImg.sprite = PocketArenaStyle.Angular; trackImg.type = Image.Type.Sliced; }
                    var handle = bar.Find("SlidingArea/Handle")?.GetComponent<Image>();
                    if (handle != null) { handle.color = PocketArenaStyle.Border; handle.sprite = PocketArenaStyle.Angular; handle.type = Image.Type.Sliced; }
                }
                var innerVp = viewportRoot.Find("Viewport") as RectTransform;
                if (innerVp != null) innerVp.offsetMax = new Vector2(-16f, 0f);
            }
            if (emptyText != null)
            {
                SaMenuLayout.Anchor(emptyText.transform, 0.08f, 0.20f, 0.92f, 0.80f);
                emptyText.fontSize = 24f; emptyText.color = PocketArenaStyle.Muted;
                emptyText.alignment = TextAlignmentOptions.Center;
                var emptyArt = emptyText.transform.Find("EmptyRoomArtwork");
                if (emptyArt != null) emptyArt.gameObject.SetActive(false);
            }
            if (statusText != null)
            {
                SaMenuLayout.Anchor(statusText.transform, 0.43f, 0.852f, 0.96f, 0.905f);
                statusText.fontSize = 20f; statusText.alignment = TextAlignmentOptions.MidlineLeft;
            }

            // Footer (X: 4-96%, Y: 92-98%)
            var back = GetComponent<LobbyRoomView>()?.BackButton;
            if (back != null)
            {
                SaMenuLayout.Anchor(back.transform, 0.04f, 0.915f, 0.16f, 0.975f);
                PocketArenaStyle.SaButton(back, false);
                PocketArenaStyle.EnsureBorder(back.gameObject, PocketArenaStyle.Border);
                SetButtonLabel(back, "← BACK", 22f, PocketArenaStyle.Text);
            }
            var capLabel = MakeText(root, "CapacityLabel", "MAX 4 PLAYERS / ROOM", font, 18f, FontStyles.Bold, PocketArenaStyle.Muted, TextAlignmentOptions.MidlineRight);
            capLabel.characterSpacing = 1.5f;
            SaMenuLayout.Anchor(capLabel.transform, 0.65f, 0.92f, 0.96f, 0.975f);
        }

        private static void SetButtonLabel(Button button, string text, float size, Color color)
        {
            if (button == null) return;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;
            label.text = text; label.fontSize = size; label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center; label.margin = Vector4.zero; label.color = color;
        }

        private static Transform EnsurePanel(Transform parent, string name, Color color)
        {
            var node = parent.Find(name);
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(Image)).transform; node.SetParent(parent, false); }
            var img = node.GetComponent<Image>(); img.color = color; img.raycastTarget = false;
            return node;
        }

        private static TextMeshProUGUI MakeText(Transform parent, string name, string value, TMP_FontAsset font, float size, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var node = parent.Find(name);
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform; node.SetParent(parent, false); }
            var label = node.GetComponent<TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.text = value; label.fontSize = size; label.fontStyle = style; label.color = color;
            label.alignment = align; label.raycastTarget = false; label.richText = false; label.enableAutoSizing = false;
            return label;
        }
    }
}
