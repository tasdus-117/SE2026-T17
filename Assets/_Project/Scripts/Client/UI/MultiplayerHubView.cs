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
            public Button Button;
            public string Code;
        }
        private readonly List<RoomRow> rows = new List<RoomRow>();
        private ScrollRect roomScroll;
        private Action<string> joinRoom;
        private int activeRows;
        private string fingerprint;
        private bool? displayedOnline;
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
        public Button LogoutButton { get; private set; }
        public Button SwitchAccountButton { get; private set; }
        private GameObject accountActions;
        public void EnsureAccountUi()
        {
            if (accountActions != null) return;
            // The Hub owns these controls; its inactive panel keeps the MainMenu completely clear.
            accountActions = new GameObject("HubAccountActions", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            accountActions.transform.SetParent(panel.transform, false);
            var rect = (RectTransform)accountActions.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
            rect.anchoredPosition = new Vector2(-84, -84); rect.sizeDelta = new Vector2(860, 78);
            var layout = accountActions.GetComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleRight; layout.spacing = 12;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = false; layout.childForceExpandHeight = true;
            SignInButton = AccountButton("Sign In / Register", 330);
            LogoutButton = AccountButton("Logout", 180);
            SwitchAccountButton = AccountButton("Switch Account", 270);
        }
        private Button AccountButton(string title, float width)
        {
            var button = Instantiate(hostButton, accountActions.transform);
            button.name = title; button.onClick = new Button.ButtonClickedEvent();
            button.transform.localScale = Vector3.one; button.gameObject.SetActive(true);
            var label = button.GetComponentInChildren<TMP_Text>(true); label.text = title; label.fontSize = 26;
            var layout = button.GetComponent<LayoutElement>();
            if (layout == null) layout = button.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = width;
            PocketArenaStyle.Button(button); return button;
        }
        public void RenderAccount(bool available, bool authenticated, bool interactable)
        {
            EnsureAccountUi(); accountActions.SetActive(available);
            SignInButton.gameObject.SetActive(!authenticated);
            LogoutButton.gameObject.SetActive(authenticated); SwitchAccountButton.gameObject.SetActive(authenticated);
            SignInButton.interactable = LogoutButton.interactable = SwitchAccountButton.interactable = interactable;
        }
        public void EnsureDirectConnectUi()
        { if (DirectConnect == null) DirectConnect = DirectConnectPanel.Create(panel.transform, roomCodeInput, joinCodeButton); }
        private void Awake() => roomScroll = roomList.GetComponentInParent<ScrollRect>(true);
        public void SetVisible(bool visible)
        {
            if (!visible && DirectConnect != null) DirectConnect.Hide();
            var opening = visible && !panel.activeSelf; panel.SetActive(visible);
            if (opening && EventSystem.current != null && hostButton.IsInteractable()) EventSystem.current.SetSelectedGameObject(hostButton.gameObject);
        }
        public void SetMode(bool online)
        {
            if (displayedOnline == online) return;
            displayedOnline = online;
            PocketArenaStyle.Button(lanButton, !online); PocketArenaStyle.Button(onlineButton, online);
            if (lanButton != null) lanButton.GetComponentInChildren<TMP_Text>().text = online ? "LAN" : "LAN  /  Selected";
            if (onlineButton != null) onlineButton.GetComponentInChildren<TMP_Text>().text = online ? "Online  /  Selected" : "Online";
            if (modeText != null) modeText.text = online ? "Dedicated room service" : "Play on the same local network.";
            if (actionHint != null) actionHint.text = online ? "Create or join a dedicated room." : "On the same local network.";
            if (listTitle != null) listTitle.text = online ? "Online rooms" : "Public LAN rooms";
            PocketArenaStyle.Button(hostButton, true);
            hostButton.GetComponentInChildren<TMP_Text>().text = online ? "Create Room" : "Host Room";
        }
        public void ShowOnlineSignInRequired()
        {
            ShowOnlineUnavailable();
            statusText.text = "Sign in for Online rooms. Guest can use Offline, LAN and Direct Connect.";
            emptyText.text = "Online rooms require an account. Use Sign In / Register in this Hub or choose LAN.";
            DirectConnect?.Render(false, statusText.text);
        }
        public void ShowOnlineUnavailable()
        {
            SetVisible(true); SetMode(true);
            if (lanButton != null) lanButton.interactable = true;
            if (onlineButton != null) onlineButton.interactable = true;
            statusText.text = "Online unavailable. Room service is not configured. Choose LAN or contact the game provider.";
            hostButton.interactable = joinCodeButton.interactable = refreshButton.interactable = roomCodeInput.interactable = false;
            hostButton.GetComponentInChildren<TMP_Text>().color = PocketArenaStyle.Muted;
            foreach (var row in rows) row.Root.SetActive(false);
            activeRows = 0;
            fingerprint = null; emptyText.gameObject.SetActive(true);
            emptyText.text = "Online rooms unavailable\nChoose LAN to host or join a local match.";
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
            if (DirectConnect != null) DirectConnect.Render(state.Busy, state.Status);
            joinRoom = join;
            var online = displayedOnline == true;
            emptyText.text = state.IsRefreshing ? (online ? "Loading Online rooms..." : "Loading LAN rooms...")
                : state.ListStatus.Length > 0 ? "Unable to load rooms. Use Refresh to try again."
                : online ? "No Online rooms yet. Create Room or enter a room code." : "No public rooms found. Host a room or refresh.";
            statusText.text = state.Status.Length > 0 ? state.Status
                : state.ListStatus + (state.IsRefreshing ? (state.ListStatus.Length == 0 ? "" : "\n") + "Refreshing rooms..." : "");
            hostButton.interactable = joinCodeButton.interactable = roomCodeInput.interactable = !state.Busy;
            refreshButton.interactable = !state.Busy;
            hostButton.GetComponentInChildren<TMP_Text>().color = state.Busy ? PocketArenaStyle.Muted : PocketArenaStyle.Ink;
            if (lanButton != null) lanButton.interactable = !state.Busy;
            if (onlineButton != null) onlineButton.interactable = !state.Busy;
            var signature = string.Join("|", state.Rooms.Select(r => r.RoomCode + ":" + r.RoomName + ":" + r.HostDisplayName + ":" + r.CurrentPlayers + ":" + r.Phase));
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
                    var row = new RoomRow { Root = instance, Label = instance.transform.Find("Details").GetComponent<TextMeshProUGUI>(), Button = instance.GetComponentInChildren<Button>(true) };
                    row.Label.richText = false;
                    row.Button.onClick.AddListener(() => joinRoom?.Invoke(row.Code));
                    rows.Add(row);
                }
                activeRows = state.Rooms.Count;
                for (var i = 0; i < rows.Count; i++)
                {
                    var row = rows[i]; var active = i < activeRows;
                    row.Root.SetActive(active);
                    if (!active) { row.Root.name = "PooledRoomRow"; continue; }
                    var room = state.Rooms[i]; row.Code = room.RoomCode; row.Root.name = "Room_" + room.RoomCode;
                    row.Label.text = $"{room.RoomName} / {room.HostDisplayName}\n{room.RoomCode}   {room.CurrentPlayers}/{room.MaxPlayers}   {(room.Phase == RoomDirectoryPhase.Lobby ? "Waiting" : "In-Game")}";
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(roomList);
                var overflow = Mathf.Max(0, roomList.rect.height - roomScroll.viewport.rect.height);
                var clamped = Mathf.Clamp(offset, 0, overflow);
                if (!Mathf.Approximately(clamped, offset)) roomScroll.StopMovement();
                // Keep the visible pixel offset as counts change; only clamp when the list becomes shorter.
                roomScroll.verticalNormalizedPosition = overflow > 0 ? 1 - clamped / overflow : 1;
            }
            for (var i = 0; i < activeRows; i++) rows[i].Button.interactable = !state.Busy && RoomBrowserState.CanJoin(state.Rooms[i]);
            if (selectedRow != null)
            {
                var replacement = rows.Take(activeRows).FirstOrDefault(row => row.Root.name == selectedRow)?.Button;
                EventSystem.current.SetSelectedGameObject(
                    replacement != null && replacement.IsActive() && replacement.IsInteractable() ? replacement.gameObject : null);
            }
            emptyText.gameObject.SetActive(activeRows == 0);
            FocusAvailable(state.Busy ? GetComponent<LobbyRoomView>()?.BackButton : hostButton);
        }
    }
}
