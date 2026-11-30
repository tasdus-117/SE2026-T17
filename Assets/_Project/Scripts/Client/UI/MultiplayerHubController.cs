using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client.UI
{
    [RequireComponent(typeof(MultiplayerHubView))]
    public sealed class MultiplayerHubController : MonoBehaviour
    {
        private MultiplayerHubView view;
        private RoomBrowserState state;
        private void OnEnable()
        {
            view = GetComponent<MultiplayerHubView>();
            view.HostButton.onClick.AddListener(Host);
            view.JoinCodeButton.onClick.AddListener(JoinCode);
            view.RefreshButton.onClick.AddListener(RefreshRooms);
            view.RoomCodeInput.onValueChanged.AddListener(NormalizeCode);
        }
        public void Bind(IRoomBrowserPort port)
        {
            state?.Dispose();
            view = GetComponent<MultiplayerHubView>();
            state = new RoomBrowserState(port); state.Changed += Render;
        }
        public void Show() { state?.Show(Time.unscaledTimeAsDouble); }
        public void Hide() { state?.Hide(); if (view != null) view.SetVisible(false); }
        public void ReportConnectionState(bool connecting, string status) => state?.ReportConnectionState(connecting, status);
        private void Update() => state?.Tick(Time.unscaledTimeAsDouble);
        private void Host() => state?.Host();
        private void JoinCode() => state?.Join(view.RoomCodeInput.text);
        private void RefreshRooms() => state?.Refresh();
        private void NormalizeCode(string code) => view.RoomCodeInput.SetTextWithoutNotify(RoomCodeGenerator.Normalize(code));
        private void Render() { view.SetVisible(state.Visible); view.Render(state, code => state.Join(code)); }
        private void OnDisable()
        {
            if (view != null)
            {
                view.HostButton.onClick.RemoveListener(Host);
                view.JoinCodeButton.onClick.RemoveListener(JoinCode);
                view.RefreshButton.onClick.RemoveListener(RefreshRooms);
                view.RoomCodeInput.onValueChanged.RemoveListener(NormalizeCode);
            }
            state?.Dispose(); state = null;
        }
    }
}
