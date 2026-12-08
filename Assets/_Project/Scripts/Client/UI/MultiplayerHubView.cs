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
        private readonly List<GameObject> rows = new List<GameObject>();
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
        public int RowCount => rows.Count;
        public void SetVisible(bool visible)
        {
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
        public void ShowOnlineUnavailable()
        {
            SetVisible(true); SetMode(true);
            if (lanButton != null) lanButton.interactable = true;
            if (onlineButton != null) onlineButton.interactable = true;
            statusText.text = "Online unavailable. Room service is not configured. Choose LAN or contact the game provider.";
            hostButton.interactable = joinCodeButton.interactable = refreshButton.interactable = roomCodeInput.interactable = false;
            hostButton.GetComponentInChildren<TMP_Text>().color = PocketArenaStyle.Muted;
            foreach (var row in rows) row.SetActive(false);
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
                    selectedRow = rows.FirstOrDefault(row => selected.transform.IsChildOf(row.transform))?.name;
                fingerprint = signature;
                foreach (var row in rows) { row.SetActive(false); Destroy(row); }
                rows.Clear();
                foreach (var room in state.Rooms)
                {
                    var row = Instantiate(rowTemplate, roomList);
                    row.name = "Room_" + room.RoomCode;
                    var label = row.transform.Find("Details").GetComponent<TextMeshProUGUI>();
                    label.richText = false;
                    label.text = $"{room.RoomName} / {room.HostDisplayName}\n{room.RoomCode}   {room.CurrentPlayers}/{room.MaxPlayers}   {(room.Phase == RoomDirectoryPhase.Lobby ? "Waiting" : "In-Game")}";
                    var button = row.GetComponentInChildren<Button>(true);
                    var code = room.RoomCode; button.onClick.AddListener(() => join(code));
                    row.SetActive(true); rows.Add(row);
                }
            }
            for (var i = 0; i < rows.Count; i++) rows[i].GetComponentInChildren<Button>().interactable = !state.Busy && RoomBrowserState.CanJoin(state.Rooms[i]);
            if (selectedRow != null)
            {
                var replacement = rows.FirstOrDefault(row => row.name == selectedRow)?.GetComponentInChildren<Button>();
                if (replacement != null && replacement.IsActive() && replacement.IsInteractable())
                    EventSystem.current.SetSelectedGameObject(replacement.gameObject);
            }
            emptyText.gameObject.SetActive(rows.Count == 0);
            FocusAvailable(state.Busy ? GetComponent<LobbyRoomView>()?.BackButton : hostButton);
            var layout = roomList.GetComponent<VerticalLayoutGroup>();
            var height = rowTemplate.GetComponent<LayoutElement>().preferredHeight;
            var contentHeight = rows.Count * height + Mathf.Max(0, rows.Count - 1) * layout.spacing + layout.padding.top + layout.padding.bottom;
            roomList.sizeDelta = new Vector2(roomList.sizeDelta.x, Mathf.Max(1, contentHeight));
        }
    }
}
