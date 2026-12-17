using System.Linq;
using Mirror;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    [RequireComponent(typeof(LobbyRoomView))]
    public sealed class LobbyRoomController : MonoBehaviour
    {
        [SerializeField] private ArenaNetworkManager manager = null;
        private LobbyRoomView view;
        private MultiplayerHubController hub;
        private MainMenuController mainMenu;
        private bool visible;
        private bool wasConnecting;
        private bool openBrowserOnStart;

        private void OnEnable()
        {
            view = GetComponent<LobbyRoomView>();
            hub = GetComponent<MultiplayerHubController>();
            mainMenu = GetComponent<MainMenuController>();
            if (NetworkManager.singleton is ArenaNetworkManager existing && existing != null
                && (existing.gameObject.scene.name == "DontDestroyOnLoad" || existing.gameObject.scene == gameObject.scene)) manager = existing;
            ReleaseIdleManager();
            if (hub != null && manager != null) hub.Bind(manager);
            else view.HostButton.onClick.AddListener(Host);
            view.JoinButton.onClick.AddListener(Join);
            view.BackButton.onClick.AddListener(Back);
            view.ReadyButton.onClick.AddListener(Ready);
            view.StartButton.onClick.AddListener(StartMatch);
            view.LeaveButton.onClick.AddListener(Leave);
            if (view.DismissErrorButton != null) view.DismissErrorButton.onClick.AddListener(view.DismissError);
            if (manager != null) { manager.RoomChanged += Refresh; manager.RoomRejected += Rejected; }
            ArenaLoadingOverlay.Observe(manager);
            ReconnectOverlay.Observe(manager);
            if (hub != null && manager != null) hub.BindAccount(ClientAccountRuntime.Ensure(manager));
            var notice = MatchSessionNavigation.TakeNotice();
            if (!string.IsNullOrEmpty(notice)) view.ShowSessionError(notice);
            openBrowserOnStart = MatchSessionNavigation.TakeRoomBrowserRequest();
            if (NetworkClient.isConnected && manager != null) ShowConnectionPanel();
        }
        // All sibling views must finish Awake before the returning Hub renders its scroll hierarchy.
        private void Start() { if (openBrowserOnStart) ShowConnectionPanel(); }
        private void OnDisable()
        {
            view.HostButton.onClick.RemoveListener(Host);
            if (hub != null) hub.Hide();
            view.JoinButton.onClick.RemoveListener(Join);
            view.BackButton.onClick.RemoveListener(Back);
            view.ReadyButton.onClick.RemoveListener(Ready);
            view.StartButton.onClick.RemoveListener(StartMatch);
            view.LeaveButton.onClick.RemoveListener(Leave);
            ConfirmDialogView.DismissOwned(this);
            if (view.DismissErrorButton != null) view.DismissErrorButton.onClick.RemoveListener(view.DismissError);
            if (manager != null) { manager.RoomChanged -= Refresh; manager.RoomRejected -= Rejected; }
        }
        private void ReleaseIdleManager()
        {
            // Idle roots belong to the menu scene. Only active sessions persist across arena loads.
            if (manager == null || manager.IsReconnecting || manager.ReconnectFailed || NetworkClient.active || NetworkServer.active || NetworkClient.connection != null) return;
            manager.dontDestroyOnLoad = false;
            if (manager.gameObject.scene != gameObject.scene) SceneManager.MoveGameObjectToScene(manager.gameObject, gameObject.scene);
        }
        private void Update()
        {
            HandleMenuKeys();
            ReleaseIdleManager();
            // A startup failure can return to the already active MainMenu without reloading it.
            if (!MatchSessionNavigation.IsReturning)
            {
                var notice = MatchSessionNavigation.TakeNotice();
                if (!string.IsNullOrEmpty(notice)) view.ShowSessionError(notice);
            }
            // Mirror finishes its connection-state change after the disconnect callback returns.
            // Refresh once when that transition completes, not every frame.
            if (visible && manager != null && wasConnecting != (NetworkClient.active && manager.CurrentRoom.Phase == LobbyPhase.Offline)) Refresh();
        }
        private void HandleMenuKeys()
        {
            if (mainMenu != null && mainMenu.IsTutorialOpen) return;
            if (ClientAccountRuntime.Instance != null && ClientAccountRuntime.Instance.GateVisible) return;
            if (ConfirmDialogView.IsAnyOpen || ConfirmDialogView.WasDismissedThisFrame) return;
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (view.ErrorVisible)
            {
                if (keyboard.escapeKey.wasPressedThisFrame) view.DismissError();
                return;
            }
            if (visible && keyboard.escapeKey.wasPressedThisFrame)
            {
                var hubView = GetComponent<MultiplayerHubView>();
                if (hubView != null && hubView.HostRoom != null && hubView.HostRoom.IsOpen) { hubView.HostRoom.Cancel.onClick.Invoke(); return; }
                if (hubView != null && hubView.DirectConnect != null && hubView.DirectConnect.IsOpen) { hubView.DirectConnect.Hide(); return; }
                if (view.RoomVisible) { if (view.LeaveButton.IsInteractable()) Leave(); }
                else Back();
                return;
            }
            if (!keyboard.tabKey.wasPressedThisFrame || EventSystem.current == null) return;
            var controls = GetComponentsInChildren<Selectable>().Where(control => control.IsActive() && control.IsInteractable()).ToArray();
            if (controls.Length == 0) return;
            var current = EventSystem.current.currentSelectedGameObject;
            var index = System.Array.FindIndex(controls, control => control.gameObject == current);
            var step = keyboard.shiftKey.isPressed ? -1 : 1;
            if (index < 0) index = step > 0 ? -1 : 0;
            EventSystem.current.SetSelectedGameObject(controls[(index + step + controls.Length) % controls.Length].gameObject);
        }
        public void ShowConnectionPanel()
        {
            if (!visible && hub != null && manager != null && !NetworkClient.active && !NetworkServer.active
                && manager.CurrentRoom.Phase == LobbyPhase.Offline)
                hub.PrepareDefaultOnlineMode();
            visible = true;
            SceneNavigation.ShowMenuCursor();
            Refresh();
        }
        private void Rejected(string reason) { view.ShowError(reason); Refresh(); }
        private void Host() { view.DismissError(); if (manager != null) manager.HostRoom(); Refresh(); }
        private void Join() { view.DismissError(); if (manager != null) manager.JoinRoom(view.Address.text); Refresh(); }
        private void Back()
        {
            if (view.RoomVisible && manager != null && manager.CurrentRoom.Phase != LobbyPhase.Offline)
            {
                if (ConfirmDialogView.IsAnyOpen) return;
                var hint = SessionUiText.LeaveHint(manager.ActiveSessionMode, NetworkClient.activeHost, inMatch: false,
                    dedicatedServer: manager.CurrentRoom.IsDedicatedServer);
                ConfirmDialogView.Show(this, "LEAVE ROOM", hint, "LEAVE ROOM", "CANCEL", ConfirmBackToMenu);
                return;
            }
            visible = false;
            if (manager != null) manager.LeaveRoom();
            view.ShowMenu();
        }
        private void Leave()
        {
            if (manager == null || ConfirmDialogView.IsAnyOpen) return;
            var hint = SessionUiText.LeaveHint(manager.ActiveSessionMode, NetworkClient.activeHost, inMatch: false,
                dedicatedServer: manager.CurrentRoom.IsDedicatedServer);
            ConfirmDialogView.Show(this, "LEAVE ROOM", hint, "LEAVE ROOM", "CANCEL", ConfirmLeave);
        }
        private void ConfirmLeave() { if (manager != null) manager.LeaveRoom(); Refresh(); }
        private void ConfirmBackToMenu()
        {
            if (manager != null) manager.LeaveRoom();
            visible = false;
            view.ShowMenu();
        }
        private void Ready()
        {
            if (manager == null) return;
            var local = (manager.CurrentRoom.Members ?? new LobbyMember[0]).FirstOrDefault(member => member.ConnectionId == manager.CurrentRoom.LocalConnectionId);
            manager.RequestReady(!local.IsReady);
        }
        private void StartMatch() { if (manager != null) manager.RequestRoomStart(); }
        private void Refresh()
        {
            if (manager == null) return;
            if (!visible && NetworkClient.isConnected && manager.CurrentRoom.Phase != LobbyPhase.Offline) visible = true;
            if (!visible) return;
            ReleaseIdleManager();
            SceneNavigation.ShowMenuCursor();
            wasConnecting = NetworkClient.active && manager.CurrentRoom.Phase == LobbyPhase.Offline;
            view.SetOnlineSession(manager.ActiveSessionMode == SmallArena.Domain.RoomSessionMode.Online);
            view.SetRoomVisibility(manager.IsRoomPublic);
            view.SetRoomName(manager.CurrentRoomName);
            view.Render(manager.CurrentRoom, wasConnecting, manager.ConnectionStatus);
            if (hub != null)
            {
                if (manager.CurrentRoom.Phase != LobbyPhase.Offline) hub.Hide();
                else { hub.Show(); hub.ReportConnectionState(wasConnecting, manager.DirectoryStatus); }
            }
        }
    }
}
