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
        private RawImage hubBackground;
        private Image feedbackAccent;
        private TMP_Text roomCountText, refreshStateText, connectionText;
        private Transform roomCodePrompt;
        public const string BackgroundResourcePath = "UI/Backgrounds/MultiplayerHubBackground";
        public RawImage Background => hubBackground;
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
        public HostRoomPanel HostRoom { get; private set; }
        public Button SignInButton { get; private set; }
        public Button SwitchToLanButton { get; private set; }

        public void EnsureAccountUi()
        {
            ApplyPartyLayout();
            if (accountGatePanel != null) return;
            var font = hostButton.GetComponentInChildren<TMP_Text>(true)?.font;

            accountGatePanel = new GameObject("AccountGateOverlay", typeof(RectTransform), typeof(Image));
            accountGatePanel.transform.SetParent(panel.transform, false);
            SaMenuLayout.Anchor(accountGatePanel.transform, .37f, .44f, .94f, .83f);
            var bg = accountGatePanel.GetComponent<Image>();
            PartyUiTheme.StyleCard(bg, PartyUiTheme.WarmCream);

            var heading = MakeText(accountGatePanel.transform, "GateHeading", "ACCOUNT REQUIRED", font, 28f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
            SaMenuLayout.Anchor(heading.transform, 0.06f, 0.12f, 0.94f, 0.28f);

            accountGateText = MakeText(accountGatePanel.transform, "GateMessage",
                "Sign in to create or join rooms.",
                font, 21f, FontStyles.Normal, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
            accountGateText.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(accountGateText.transform, 0.08f, 0.30f, 0.92f, 0.56f);

            SignInButton = Instantiate(hostButton, accountGatePanel.transform);
            SignInButton.name = "Sign In / Register";
            SignInButton.onClick = new Button.ButtonClickedEvent();
            ClientAudioController.RegisterButton(SignInButton);
            SignInButton.interactable = true;
            SaMenuLayout.Anchor(SignInButton.transform, 0.10f, 0.62f, 0.48f, 0.84f);
            var signLabel = SignInButton.GetComponentInChildren<TMP_Text>(true);
            signLabel.text = "SIGN IN / REGISTER"; signLabel.fontSize = 21f; signLabel.fontStyle = FontStyles.Bold;
            signLabel.alignment = TextAlignmentOptions.Center; signLabel.margin = Vector4.zero;
            PartyUiTheme.StylePrimaryButton(SignInButton, "SIGN IN / REGISTER", 21f);

            SwitchToLanButton = Instantiate(hostButton, accountGatePanel.transform);
            SwitchToLanButton.name = "SwitchToLanButton";
            SwitchToLanButton.onClick = new Button.ButtonClickedEvent();
            ClientAudioController.RegisterButton(SwitchToLanButton);
            SwitchToLanButton.interactable = true;
            SaMenuLayout.Anchor(SwitchToLanButton.transform, 0.52f, 0.62f, 0.90f, 0.84f);
            var lanLabel = SwitchToLanButton.GetComponentInChildren<TMP_Text>(true);
            lanLabel.text = "SWITCH TO LAN"; lanLabel.fontSize = 21f; lanLabel.fontStyle = FontStyles.Bold;
            lanLabel.alignment = TextAlignmentOptions.Center; lanLabel.margin = Vector4.zero;
            PartyUiTheme.StyleNeutralButton(SwitchToLanButton, "SWITCH TO LAN", 21f);

            accountGatePanel.SetActive(false);
            PartyUiTheme.EnsureOutline(accountGatePanel, PartyUiTheme.SoftCoral, new Vector2(2f, -2f));
            PartyFocus(SignInButton); PartyFocus(SwitchToLanButton);
        }

        public void RenderAccount(bool available, bool authenticated, bool interactable)
        {
            EnsureAccountUi();
            if (SignInButton != null)
            {
                SignInButton.gameObject.SetActive(available && !authenticated);
                SignInButton.interactable = interactable;
                SetButtonLabel(SignInButton, "SIGN IN / REGISTER", 21f, interactable ? PartyUiTheme.DeepOcean : PartyUiTheme.DisabledText);
            }
        }

        public void EnsureHostRoomUi()
        {
            ApplyPartyLayout();
            if (HostRoom == null)
                HostRoom = HostRoomPanel.CreateView(panel.transform, roomCodeInput, hostButton);
        }

        public void EnsureDirectConnectUi()
        {
            ApplyPartyLayout();
            if (DirectConnect == null)
            {
                DirectConnect = DirectConnectPanel.Create(panel.transform, roomCodeInput, joinCodeButton);
                PartyUiTheme.StyleNeutralButton(DirectConnect.Open, "DIRECT CONNECT", 24f);
                PartyFocus(DirectConnect.Open);
            }
            UpdateModeActionLayout(displayedOnline == true);
        }

        private void Awake()
        {
            roomScroll = roomList.GetComponentInParent<ScrollRect>(true);
            ApplyPartyLayout();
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
            if (!visible && HostRoom != null) HostRoom.Hide();
            var opening = visible && !panel.activeSelf;
            panel.SetActive(visible);
            if (opening)
            {
                ApplyPartyLayout();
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
            ApplyPartyLayout();
            if (displayedOnline == online) return;
            displayedOnline = online;
            fingerprint = null;
            PartyUiTheme.StyleNeutralButton(onlineButton, "Online", 25f);
            PartyUiTheme.StyleNeutralButton(lanButton, "LAN", 25f);
            PartyUiTheme.StylePrimaryButton(online ? onlineButton : lanButton, online ? "Online" : "LAN", 25f);
            SetButtonLabel(onlineButton, "Online", 25f, PartyUiTheme.DeepOcean);
            SetButtonLabel(lanButton, "LAN", 25f, PartyUiTheme.DeepOcean);
            PartyFocus(onlineButton); PartyFocus(lanButton);
            if (modeText != null) modeText.text = online ? "Play using dedicated server rooms." : "Play with friends on the same local network.";
            if (actionHint != null) actionHint.text = "Host / IP + Port (LAN / direct)";
            if (listTitle != null) listTitle.text = online ? "PUBLIC ONLINE ROOMS" : "LAN ROOMS";
            UpdateModeActionLayout(online);
            StyleCreateButton();
        }

        private void UpdateModeActionLayout(bool online)
        {
            if (roomCodePrompt != null) roomCodePrompt.gameObject.SetActive(online);
            if (roomCodeInput != null) roomCodeInput.gameObject.SetActive(online);
            if (joinCodeButton != null) joinCodeButton.gameObject.SetActive(online);
            if (DirectConnect != null && DirectConnect.Open != null)
            {
                if (online) SaMenuLayout.Anchor(DirectConnect.Open.transform, .06f, .79f, .305f, .855f);
                else SaMenuLayout.Anchor(DirectConnect.Open.transform, .06f, .535f, .305f, .615f);
            }
            if (actionHint != null)
            {
                if (online) SaMenuLayout.Anchor(actionHint.transform, .06f, .862f, .305f, .905f);
                else SaMenuLayout.Anchor(actionHint.transform, .06f, .625f, .305f, .675f);
            }
        }

        public void ShowOnlineSignInRequired(bool allowSwitchToLan = false)
        {
            ShowOnlineUnavailable();
            connectionText.text = "ACCOUNT REQUIRED";
            statusText.text = allowSwitchToLan
                ? "Sign in to create or join Online rooms. LAN remains available."
                : "Sign in to create or join rooms.";
            emptyText.text = "";
            emptyText.gameObject.SetActive(false);
            EnsureAccountUi();
            if (accountGatePanel != null)
            {
                accountGatePanel.SetActive(true);
                if (accountGateText != null)
                    accountGateText.text = allowSwitchToLan
                        ? "Online rooms require an account.\nSign in to play Online, or switch to LAN."
                        : "Sign in to play.\nReturn to the account screen and try again.";
                if (SignInButton != null) SignInButton.gameObject.SetActive(true);
            }
            DirectConnect?.Render(false, statusText.text);
            if (DirectConnect != null) DirectConnect.Open.interactable = false;
            if (SwitchToLanButton != null) SwitchToLanButton.gameObject.SetActive(allowSwitchToLan);
            if (SignInButton != null)
            {
                if (allowSwitchToLan) SaMenuLayout.Anchor(SignInButton.transform, .10f, .62f, .48f, .84f);
                else SaMenuLayout.Anchor(SignInButton.transform, .25f, .62f, .75f, .84f);
            }
        }

        public void ShowOnlineUnavailable()
        {
            SetVisible(true); SetMode(true);
            if (SwitchToLanButton != null) SwitchToLanButton.gameObject.SetActive(true);
            if (lanButton != null) lanButton.interactable = true;
            if (onlineButton != null) onlineButton.interactable = true;
            statusText.text = "Online unavailable. Room service is not configured. Choose LAN or contact the game provider.";
            hostButton.interactable = joinCodeButton.interactable = refreshButton.interactable = roomCodeInput.interactable = false;
            StyleCreateButton();
            connectionText.text = "SERVICE NOT CONFIGURED";
            feedbackAccent.enabled = true;
            roomCountText.text = "0 PUBLIC ROOMS";
            refreshStateText.text = "";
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
            ApplyPartyLayout();
            if (accountGatePanel != null) accountGatePanel.SetActive(false);
            if (DirectConnect != null) DirectConnect.Render(state.Busy, state.Status);
            if (HostRoom != null && HostRoom.IsOpen) HostRoom.Render(displayedOnline == true, state.Busy, state.Status);
            joinRoom = join;
            var online = displayedOnline == true;
            emptyText.text = state.IsRefreshing ? (online ? "Loading Online rooms..." : "Loading LAN rooms...")
                : state.ListStatus.Length > 0 ? "Unable to load rooms.\nUse Refresh to try again."
                : "No rooms found\nUse Create Room to start playing.";
            statusText.text = state.Status.Length > 0 ? state.Status
                : state.ListStatus + (state.IsRefreshing ? (state.ListStatus.Length == 0 ? "" : "  ") + "Refreshing rooms..." : "");
            statusText.gameObject.SetActive(true);
            statusText.color = PartyUiTheme.DeepOcean;
            feedbackAccent.enabled = !state.Busy && (state.Status.Length > 0 || state.ListStatus.Length > 0);
            roomCountText.text = online
                ? state.Rooms.Count + (state.Rooms.Count == 1 ? " PUBLIC ROOM" : " PUBLIC ROOMS")
                : state.Rooms.Count + (state.Rooms.Count == 1 ? " LAN ROOM" : " LAN ROOMS");
            refreshStateText.text = state.IsRefreshing ? "REFRESHING..." : state.Visible ? "AUTO REFRESH" : "";
            connectionText.text = state.Busy ? "CONNECTION PENDING" : state.ListStatus.Length > 0 ? "DIRECTORY UNAVAILABLE"
                : state.IsRefreshing ? (online ? "CHECKING DIRECTORY" : "SEARCHING LAN") : online ? "ONLINE ROOM DIRECTORY" : "LAN DISCOVERY";
            hostButton.interactable = roomCodeInput.interactable = !state.Busy;
            refreshButton.interactable = !state.Busy;
            UpdateCodeJoinInteractable(state.Busy);
            StyleCreateButton();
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
                    if (bg != null) bg.color = PartyUiTheme.SurfaceHighlight;
                    row.Label.text = online
                        ? room.RoomName + "\n" + (string.IsNullOrEmpty(room.HostDisplayName) ? "" : room.HostDisplayName + " / ") + room.RoomCode
                        : room.RoomName + "\n" + (string.IsNullOrEmpty(room.HostDisplayName) ? "Local Host" : room.HostDisplayName);
                    row.Label.richText = false;
                    var max = Mathf.Max(1, room.MaxPlayers);
                    var cur = Mathf.Clamp(room.CurrentPlayers, 0, max);
                    if (row.PlayersLabel != null) row.PlayersLabel.text = $"{cur}/{max}";
                    if (row.Segments != null)
                    {
                        for (var s = 0; s < row.Segments.Length; s++)
                        {
                            row.Segments[s].gameObject.SetActive(s < max);
                            row.Segments[s].color = s < cur ? PartyUiTheme.MeadowGreen : PartyUiTheme.WarmNeutral;
                        }
                    }
                    var inGame = room.Phase != RoomDirectoryPhase.Lobby;
                    var full = !inGame && cur >= max;
                    if (row.StatusLabel != null)
                    {
                        row.StatusLabel.text = inGame ? "IN-GAME" : full ? "FULL" : "WAITING";
                        row.StatusLabel.color = inGame || full ? PartyUiTheme.OceanMuted : PartyUiTheme.MeadowBevel;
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
                PartyUiTheme.StylePrimaryButton(rows[i].Button, "JOIN", 20f);
                PartyFocus(rows[i].Button);
                if (rows[i].ButtonLabel != null)
                {
                    rows[i].ButtonLabel.text = room.Phase != RoomDirectoryPhase.Lobby ? "IN-GAME" : room.CurrentPlayers >= room.MaxPlayers ? "FULL" : "JOIN";
                    rows[i].ButtonLabel.color = canJoin ? PartyUiTheme.DeepOcean : PartyUiTheme.DisabledText;
                }
            }
            if (selectedRow != null)
            {
                var replacement = rows.Take(activeRows).FirstOrDefault(row => row.Root.name == selectedRow)?.Button;
                EventSystem.current.SetSelectedGameObject(
                    replacement != null && replacement.IsActive() && replacement.IsInteractable() ? replacement.gameObject : null);
            }
            emptyText.gameObject.SetActive(activeRows == 0);
            FocusAvailable(HostRoom != null && HostRoom.IsOpen ? HostRoom.Cancel
                : state.Busy ? GetComponent<LobbyRoomView>()?.BackButton : hostButton);
        }

        private RoomRow ConfigureRow(GameObject instance)
        {
            var label = instance.transform.Find("Details").GetComponent<TextMeshProUGUI>();
            var btn = instance.GetComponentInChildren<Button>(true);
            var btnLabel = btn.GetComponentInChildren<TMP_Text>(true);
            var font = label.font;

            var bg = instance.GetComponent<Image>();
            if (bg != null) PartyUiTheme.StyleCard(bg, PartyUiTheme.SurfaceHighlight);

            SaMenuLayout.Anchor(label.transform, 0.02f, 0.08f, 0.48f, 0.92f);
            label.fontSize = 24f; label.fontStyle = FontStyles.Bold; label.color = PartyUiTheme.DeepOcean;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            // The bundled font lacks U+2026; native clipping avoids missing-glyph warnings.
            label.overflowMode = TextOverflowModes.Truncate;

            // Occupancy: 4 segments + numeric count
            var segs = new Image[4];
            for (var s = 0; s < 4; s++)
            {
                var segObj = new GameObject("Seg" + s, typeof(RectTransform), typeof(Image));
                segObj.transform.SetParent(instance.transform, false);
                var x0 = 0.50f + s * 0.026f;
                SaMenuLayout.Anchor(segObj.transform, x0, 0.36f, x0 + 0.021f, 0.64f);
                var img = segObj.GetComponent<Image>(); img.raycastTarget = false; img.color = PartyUiTheme.WarmNeutral;
                segs[s] = img;
            }
            var playersLabel = MakeText(instance.transform, "PlayersCount", "0/4", font, 22f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft);
            SaMenuLayout.Anchor(playersLabel.transform, 0.615f, 0.15f, 0.69f, 0.85f);

            var statusLabel = MakeText(instance.transform, "RoomPhase", "WAITING", font, 18f, FontStyles.Bold, PartyUiTheme.MeadowBevel, TextAlignmentOptions.Center);
            SaMenuLayout.Anchor(statusLabel.transform, 0.695f, 0.15f, 0.82f, 0.85f);

            SaMenuLayout.Anchor(btn.transform, 0.835f, 0.18f, 0.98f, 0.82f);
            if (btnLabel != null)
            {
                btnLabel.fontSize = 20f; btnLabel.fontStyle = FontStyles.Bold;
                btnLabel.alignment = TextAlignmentOptions.Center; btnLabel.margin = Vector4.zero;
            }
            var row = new RoomRow { Root = instance, Label = label, PlayersLabel = playersLabel, StatusLabel = statusLabel, Segments = segs, Button = btn, ButtonLabel = btnLabel };
            btn.onClick.AddListener(() => joinRoom?.Invoke(row.Code));
            ClientAudioController.RegisterButton(btn);
            PartyFocus(btn);
            return row;
        }

        // Shared by runtime and the narrow scene builder; no discovery or session work here.
        public void ApplyPartyLayout()
        {
            if (layoutApplied || panel == null) return;
            layoutApplied = true;
            var root = panel.transform;
            var font = hostButton.GetComponentInChildren<TMP_Text>(true).font;
            var bg = panel.GetComponent<Image>();
            if (bg != null) { bg.sprite = null; bg.color = new Color32(245, 231, 206, 255); }

            var art = root.Find("PartyHubBackground");
            if (art == null)
            {
                art = new GameObject("PartyHubBackground", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter)).transform;
                art.SetParent(root, false); art.gameObject.layer = root.gameObject.layer;
            }
            art.SetAsFirstSibling();
            hubBackground = art.GetComponent<RawImage>(); hubBackground.raycastTarget = false;
            var fit = art.GetComponent<AspectRatioFitter>(); fit.aspectRatio = 1920f / 1080f;
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            hubBackground.enabled = Application.isPlaying && ClientAccountRuntime.CanCreateAccountView;
            hubBackground.texture = hubBackground.enabled ? Resources.Load<Texture2D>(BackgroundResourcePath) : null;

            var header = Card(root, "HubHeader", .04f, .035f, .96f, .18f);
            var title = root.Find("HubTitle");
            SaMenuLayout.Anchor(title, .18f, .05f, .67f, .108f);
            var titleText = title.GetComponent<TMP_Text>(); titleText.text = "MULTIPLAYER";
            titleText.fontSize = 46f; titleText.fontStyle = FontStyles.Bold; titleText.color = PartyUiTheme.DeepOcean;
            var desc = root.Find("HubDescription");
            SaMenuLayout.Anchor(desc, .18f, .112f, .69f, .16f);
            var description = desc.GetComponent<TMP_Text>(); description.text = "Find your friends. Join the party!";
            description.fontSize = 23f; description.color = PartyUiTheme.DeepOcean;
            foreach (var name in new[] { "HubHeaderBorder", "HubLogoAccent", "HubWordmark" })
                if (header.Find(name) is Transform old) old.gameObject.SetActive(false);
            var back = GetComponent<LobbyRoomView>()?.BackButton;
            if (back != null)
            {
                back.transform.SetParent(header, false);
                SaMenuLayout.Anchor(back.transform, .018f, .19f, .135f, .81f);
                PartyUiTheme.StyleNeutralButton(back, "BACK", 25f);
            }
            var connection = EnsurePanel(root, "ConnectionBadge", PartyUiTheme.WarmNeutral);
            PartyUiTheme.StylePillSurface(connection.GetComponent<Image>(), PartyUiTheme.WarmNeutral);
            SaMenuLayout.Anchor(connection, .745f, .075f, .94f, .14f);
            connectionText = MakeText(connection, "ConnectionState", "LAN DISCOVERY", font, 19f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center);
            SaMenuLayout.Anchor(connectionText.transform, .04f, .05f, .96f, .95f);

            Card(root, "ActionsBackground", .04f, .22f, .325f, .92f);
            Card(root, "BrowserPanel", .35f, .22f, .96f, .92f);
            foreach (var name in new[] { "ModeBackground", "ActionsTitle", "RoomCodeCard", "CapacityLabel" })
                if (root.Find(name) is Transform old) old.gameObject.SetActive(false);
            SaMenuLayout.Anchor(onlineButton.transform, .06f, .255f, .178f, .32f);
            SaMenuLayout.Anchor(lanButton.transform, .185f, .255f, .305f, .32f);
            SaMenuLayout.Anchor(modeText.transform, .06f, .33f, .305f, .405f);
            modeText.fontSize = 23f; modeText.color = PartyUiTheme.DeepOcean; modeText.textWrappingMode = TextWrappingModes.Normal;
            SaMenuLayout.Anchor(hostButton.transform, .06f, .425f, .305f, .51f);
            StyleCreateButton();
            roomCodePrompt = root.Find("RoomCodePrompt");
            SaMenuLayout.Anchor(roomCodePrompt, .06f, .535f, .305f, .57f);
            var promptText = roomCodePrompt.GetComponent<TMP_Text>(); promptText.text = "JOIN BY CODE";
            promptText.fontSize = 22f; promptText.fontStyle = FontStyles.Bold; promptText.color = PartyUiTheme.DeepOcean;
            roomCodeInput.characterLimit = 6;
            roomCodeInput.customCaretColor = true; roomCodeInput.caretColor = PartyUiTheme.DeepOcean;
            roomCodeInput.selectionColor = new Color(PartyUiTheme.GoldenAmber.r, PartyUiTheme.GoldenAmber.g, PartyUiTheme.GoldenAmber.b, .35f);
            SaMenuLayout.Anchor(roomCodeInput.transform, .06f, .58f, .305f, .65f);
            var inputBg = roomCodeInput.GetComponent<Image>(); inputBg.sprite = PartyUiTheme.ButtonSprite;
            inputBg.type = Image.Type.Sliced; inputBg.color = PartyUiTheme.SurfaceHighlight;
            PartyUiTheme.EnsureOutline(roomCodeInput.gameObject, PartyUiTheme.WarmNeutralBorder, new Vector2(2f, -2f));
            var inputColors = roomCodeInput.colors; inputColors.highlightedColor = Color.white;
            inputColors.selectedColor = PartyUiTheme.WarmCream; roomCodeInput.colors = inputColors;
            foreach (var text in roomCodeInput.GetComponentsInChildren<TMP_Text>(true))
            {
                text.fontSize = 29f; text.fontStyle = FontStyles.Bold; text.characterSpacing = 8f;
                text.color = text == roomCodeInput.placeholder ? PartyUiTheme.OceanMuted : PartyUiTheme.DeepOcean;
                if (text == roomCodeInput.placeholder) text.text = "ABC234";
                text.alignment = TextAlignmentOptions.Center; text.margin = Vector4.zero;
            }
            SaMenuLayout.Anchor(joinCodeButton.transform, .06f, .665f, .305f, .74f);
            PartyUiTheme.StylePrimaryButton(joinCodeButton, "JOIN ROOM", 27f);
            if (actionHint != null)
            {
                SaMenuLayout.Anchor(actionHint.transform, .06f, .862f, .305f, .905f);
                actionHint.fontSize = 18f; actionHint.color = PartyUiTheme.DeepOcean;
            }
            if (characterPreviewSlot != null)
            {
                characterPreviewSlot.gameObject.SetActive(false);
                foreach (var image in characterPreviewSlot.GetComponentsInChildren<RawImage>(true)) image.texture = null;
            }
            SaMenuLayout.Anchor(listTitle.transform, .375f, .25f, .79f, .307f);
            listTitle.fontSize = 28f; listTitle.fontStyle = FontStyles.Bold; listTitle.color = PartyUiTheme.DeepOcean;
            roomCountText = MakeText(root, "PublicRoomCount", "0 PUBLIC ROOMS", font, 20f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft);
            SaMenuLayout.Anchor(roomCountText.transform, .375f, .315f, .72f, .355f);
            refreshStateText = MakeText(root, "RefreshState", "", font, 19f, FontStyles.Normal, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineRight);
            SaMenuLayout.Anchor(refreshStateText.transform, .75f, .32f, .94f, .355f);
            SaMenuLayout.Anchor(refreshButton.transform, .805f, .25f, .94f, .315f);
            PartyUiTheme.StyleNeutralButton(refreshButton, "Refresh", 23f);
            var columns = EnsurePanel(root, "BrowserColumns", PartyUiTheme.WarmNeutral);
            columns.GetComponent<Image>().sprite = PartyUiTheme.ButtonSprite; columns.GetComponent<Image>().type = Image.Type.Sliced;
            SaMenuLayout.Anchor(columns, .365f, .375f, .945f, .42f);
            SaMenuLayout.Anchor(MakeText(columns, "ColRoom", "ROOM / HOST", font, 18f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft).transform, .02f, 0f, .48f, 1f);
            SaMenuLayout.Anchor(MakeText(columns, "ColPlayers", "PLAYERS", font, 18f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.MidlineLeft).transform, .50f, 0f, .69f, 1f);
            SaMenuLayout.Anchor(MakeText(columns, "ColStatus", "STATUS", font, 18f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center).transform, .695f, 0f, .82f, 1f);
            SaMenuLayout.Anchor(MakeText(columns, "ColAction", "JOIN", font, 18f, FontStyles.Bold, PartyUiTheme.DeepOcean, TextAlignmentOptions.Center).transform, .835f, 0f, .98f, 1f);
            var viewportRoot = root.Find("RoomListViewport");
            SaMenuLayout.Anchor(viewportRoot, .365f, .435f, .945f, .84f);
            var viewportImage = viewportRoot.GetComponent<Image>(); viewportImage.sprite = null;
            viewportImage.color = new Color(1, 1, 1, 0); // ScrollRect still receives drag/wheel input.
            var bar = viewportRoot.Find("RoomListScrollbar");
            if (bar != null)
            {
                var rect = (RectTransform)bar; rect.sizeDelta = new Vector2(10f, -8f); rect.anchoredPosition = new Vector2(-6f, 0f);
                var track = bar.GetComponent<Image>(); track.color = PartyUiTheme.WarmNeutral; track.sprite = PartyUiTheme.PillSprite; track.type = Image.Type.Sliced;
                var handle = bar.Find("SlidingArea/Handle").GetComponent<Image>(); handle.color = PartyUiTheme.MeadowGreen;
                handle.sprite = PartyUiTheme.PillSprite; handle.type = Image.Type.Sliced;
            }
            if (viewportRoot.Find("Viewport") is RectTransform viewport) viewport.offsetMax = new Vector2(-18, 0);
            var layout = roomList.GetComponent<VerticalLayoutGroup>(); layout.spacing = 16f;
            var height = rowTemplate.GetComponent<LayoutElement>(); height.preferredHeight = height.minHeight = 112f;
            PartyUiTheme.StyleCard(rowTemplate.GetComponent<Image>(), PartyUiTheme.SurfaceHighlight);
            PartyUiTheme.StylePrimaryButton(rowTemplate.GetComponentInChildren<Button>(true), "JOIN", 20f);
            SaMenuLayout.Anchor(emptyText.transform, .08f, .20f, .92f, .80f);
            emptyText.fontSize = 25f; emptyText.color = PartyUiTheme.DeepOcean; emptyText.alignment = TextAlignmentOptions.Center;
            var emptyArt = emptyText.transform.Find("EmptyRoomArtwork");
            if (emptyArt != null)
            {
                emptyArt.gameObject.SetActive(false);
                if (emptyArt.GetComponent<RawImage>() is RawImage legacy) legacy.texture = null;
            }
            SaMenuLayout.Anchor(statusText.transform, .375f, .85f, .94f, .91f);
            statusText.fontSize = 21f; statusText.color = PartyUiTheme.DeepOcean;
            statusText.alignment = TextAlignmentOptions.MidlineLeft; statusText.textWrappingMode = TextWrappingModes.Normal;
            var feedback = EnsurePanel(root, "FeedbackAccent", PartyUiTheme.SoftCoral);
            SaMenuLayout.Anchor(feedback, .365f, .858f, .368f, .905f);
            feedbackAccent = feedback.GetComponent<Image>(); feedbackAccent.enabled = false;
            // Cards sit behind all controls, with artwork behind the cards.
            root.Find("BrowserPanel").SetSiblingIndex(art.GetSiblingIndex() + 1);
            root.Find("ActionsBackground").SetSiblingIndex(art.GetSiblingIndex() + 1);
            header.SetSiblingIndex(art.GetSiblingIndex() + 1);
            SetMode(displayedOnline ?? false);
            foreach (var control in new Selectable[] { onlineButton, lanButton, hostButton, joinCodeButton, refreshButton, roomCodeInput, back })
                if (control != null) PartyFocus(control);
        }

        private static void PartyFocus(Selectable control)
            => (control.GetComponent<SaRoomCard>() ?? control.gameObject.AddComponent<SaRoomCard>()).UsePartyTheme();

        private static Transform Card(Transform root, string name, float x0, float y0, float x1, float y1)
        {
            var card = EnsurePanel(root, name, PartyUiTheme.WarmCream);
            PartyUiTheme.StyleCard(card.GetComponent<Image>(), PartyUiTheme.WarmCream);
            SaMenuLayout.Anchor(card, x0, y0, x1, y1);
            // Canonical stretch values avoid offset-setter rounding on the first scene save.
            var rect = (RectTransform)card; rect.sizeDelta = rect.anchoredPosition = Vector2.zero;
            return card;
        }

        private void StyleCreateButton()
        {
            PartyUiTheme.StyleSecondaryButton(hostButton, "CREATE ROOM", 30f);
            SetButtonLabel(hostButton, "CREATE ROOM", 30f, hostButton.interactable ? PartyUiTheme.DeepOcean : PartyUiTheme.DisabledText);
            PartyFocus(hostButton);
        }

        private void OnDestroy()
        {
            joinRoom = null;
            if (hubBackground != null) hubBackground.texture = null;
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
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(Image)).transform; node.SetParent(parent, false); node.gameObject.layer = parent.gameObject.layer; }
            var img = node.GetComponent<Image>(); img.color = color; img.raycastTarget = false;
            return node;
        }

        private static TextMeshProUGUI MakeText(Transform parent, string name, string value, TMP_FontAsset font, float size, FontStyles style, Color color, TextAlignmentOptions align)
        {
            var node = parent.Find(name);
            if (node == null) { node = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).transform; node.SetParent(parent, false); node.gameObject.layer = parent.gameObject.layer; }
            var label = node.GetComponent<TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.text = value; label.fontSize = size; label.fontStyle = style; label.color = color;
            label.alignment = align; label.raycastTarget = false; label.richText = false; label.enableAutoSizing = false;
            return label;
        }
    }
}
