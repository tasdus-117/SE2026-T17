using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client.UI
{
    [RequireComponent(typeof(MultiplayerHubView))]
    public sealed class MultiplayerHubController : MonoBehaviour
    {
        private MultiplayerHubView view;
        private RoomBrowserState state;
        private bool connecting;
        public bool OnlineSelected { get; private set; }
        private void OnEnable()
        {
            view = GetComponent<MultiplayerHubView>();
            view.HostButton.onClick.AddListener(Host);
            view.JoinCodeButton.onClick.AddListener(JoinCode);
            view.RefreshButton.onClick.AddListener(RefreshRooms);
            view.RoomCodeInput.onValueChanged.AddListener(NormalizeCode);
            if (view.LanButton != null) view.LanButton.onClick.AddListener(SelectLan);
            if (view.OnlineButton != null) view.OnlineButton.onClick.AddListener(SelectOnline);
        }
        public void Bind(IRoomBrowserPort port)
        {
            state?.Dispose();
            view = GetComponent<MultiplayerHubView>();
            state = new RoomBrowserState(port); state.Changed += Render;
        }
        public void Show() { if (OnlineSelected) view.ShowOnlineUnavailable(); else state?.Show(Time.unscaledTimeAsDouble); }
        public void SelectOnline()
        {
            if (connecting) return;
            state?.Hide(); OnlineSelected = true; view.ShowOnlineUnavailable();
        }
        public void SelectLan()
        {
            if (connecting) return;
            OnlineSelected = false; view.SetMode(false); state?.Show(Time.unscaledTimeAsDouble);
        }
        public void Hide() { connecting = false; state?.Hide(); if (view != null) view.SetVisible(false); }
        public void ReportConnectionState(bool connecting, string status)
        { this.connecting = connecting; if (!OnlineSelected) state?.ReportConnectionState(connecting, status); }
        private void Update() => state?.Tick(Time.unscaledTimeAsDouble);
        private void Host() { if (!OnlineSelected) state?.Host(); }
        private void JoinCode() { if (!OnlineSelected) state?.Join(view.RoomCodeInput.text); }
        private void RefreshRooms() { if (!OnlineSelected) state?.Refresh(); }
        private void NormalizeCode(string code) => view.RoomCodeInput.SetTextWithoutNotify(RoomCodeGenerator.Normalize(code));
        private void Render() { if (OnlineSelected) return; view.SetMode(false); view.SetVisible(state.Visible); view.Render(state, code => state.Join(code)); }
        private void OnDisable()
        {
            if (view != null)
            {
                view.HostButton.onClick.RemoveListener(Host);
                view.JoinCodeButton.onClick.RemoveListener(JoinCode);
                view.RefreshButton.onClick.RemoveListener(RefreshRooms);
                view.RoomCodeInput.onValueChanged.RemoveListener(NormalizeCode);
                if (view.LanButton != null) view.LanButton.onClick.RemoveListener(SelectLan);
                if (view.OnlineButton != null) view.OnlineButton.onClick.RemoveListener(SelectOnline);
            }
            state?.Dispose(); state = null;
        }
    }
}
