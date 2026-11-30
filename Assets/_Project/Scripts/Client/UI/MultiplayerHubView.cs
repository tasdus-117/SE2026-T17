using System;
using System.Collections.Generic;
using System.Linq;
using SmallArena.Domain;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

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
        private readonly List<GameObject> rows = new List<GameObject>();
        private string fingerprint;
        public bool Visible => panel != null && panel.activeSelf;
        public TMP_InputField RoomCodeInput => roomCodeInput;
        public Button HostButton => hostButton;
        public Button JoinCodeButton => joinCodeButton;
        public Button RefreshButton => refreshButton;
        public RectTransform CharacterPreviewSlot => characterPreviewSlot;
        public string StatusText => statusText.text;
        public int RowCount => rows.Count;
        public void SetVisible(bool visible) => panel.SetActive(visible);
        public void Render(RoomBrowserState state, Action<string> join)
        {
            statusText.text = state.Status;
            hostButton.interactable = joinCodeButton.interactable = roomCodeInput.interactable = !state.Busy;
            refreshButton.interactable = !state.Busy;
            var signature = string.Join("|", state.Rooms.Select(r => r.RoomCode + ":" + r.RoomName + ":" + r.HostDisplayName + ":" + r.CurrentPlayers + ":" + r.Phase));
            if (signature != fingerprint)
            {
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
            emptyText.gameObject.SetActive(rows.Count == 0);
            roomList.sizeDelta = new Vector2(roomList.sizeDelta.x, Mathf.Max(1, rows.Count * 96));
        }
    }
}
