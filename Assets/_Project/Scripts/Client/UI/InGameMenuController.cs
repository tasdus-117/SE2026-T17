using Mirror;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace SmallArena.Client.UI
{
    [RequireComponent(typeof(InGameMenuView))]
    public sealed class InGameMenuController : MonoBehaviour
    {
        [SerializeField] private PlayerInputHandler offlineInput = null;
        [SerializeField] private MonoBehaviour matchStateSource = null;
        private InGameMenuView view;
        private SettingsOverlayView settingsOverlay;
        private PlayerInputHandler localInput;
        private InputAction toggle;
        private IMatchStateSource match;
        private bool leaving;
        private bool competitiveResultVisible;
        public bool CompetitiveResultVisible => competitiveResultVisible;
        public bool IsSettingsOpen => settingsOverlay != null && settingsOverlay.IsVisible;
        public bool IsPaused => (view != null && view.PauseVisible) || IsSettingsOpen;
        private bool OfflineEnded => !NetworkClient.active && !NetworkServer.active && matchStateSource != null && match != null && (match.CurrentState == MatchState.Victory || match.CurrentState == MatchState.Defeat);
        private bool Blocked => leaving || IsPaused || view.ResultVisible || competitiveResultVisible || OfflineEnded || MatchSessionNavigation.IsReturning;

        private void OnEnable()
        {
            view = GetComponent<InGameMenuView>();
            view.EnsureDesignSystem();
            if (toggle == null) toggle = new InputAction("InGameMenu", InputActionType.Button, "<Keyboard>/escape");
            toggle.performed += Toggle;
            toggle.Enable();
            view.ResumeButton.onClick.AddListener(Resume);
            if (view.OpenButton != null) view.OpenButton.onClick.AddListener(OpenMenu);
            if (view.SettingsButton != null) view.SettingsButton.onClick.AddListener(OpenSettings);
            view.LeaveButton.onClick.AddListener(RequestLeaveMatch);
            view.ResultReturnButton.onClick.AddListener(LeaveMatch);
            NetworkPlayer.OnLocalPlayerSpawned += LocalSpawned;
            NetworkPlayer.OnLocalPlayerDespawned += LocalDespawned;
            match = matchStateSource as IMatchStateSource;
            if (match != null) match.OnMatchStateChanged += MatchChanged;
            BindInput();
        }
        private void Start()
        {
            if (Blocked) SceneNavigation.ShowMenuCursor();
            else GameplayCursor();
        }
        private void Toggle(InputAction.CallbackContext context)
        {
            if (IsSettingsOpen || ConfirmDialogView.IsAnyOpen || ConfirmDialogView.WasDismissedThisFrame) return;
            if (NetworkManager.singleton is ArenaNetworkManager network && !network.ClientBaselineReady) return;
            if (leaving || view.ResultVisible || competitiveResultVisible || OfflineEnded || MatchSessionNavigation.IsReturning) return;
            if (IsPaused) Resume();
            else OpenMenu();
        }
        public void OpenMenu()
        {
            if (IsSettingsOpen || IsPaused || leaving || view.ResultVisible || competitiveResultVisible || OfflineEnded || MatchSessionNavigation.IsReturning) return;
            if (NetworkManager.singleton is ArenaNetworkManager network && !network.ClientBaselineReady) return;
            var session = NetworkManager.singleton as ArenaNetworkManager;
            view.SetSessionContext(session != null && (NetworkClient.active || NetworkServer.active)
                ? session.ActiveSessionMode : RoomSessionMode.Offline, NetworkClient.activeHost,
                (NetworkManager.singleton as ArenaNetworkManager)?.CurrentRoom.IsDedicatedServer == true);
            view.ShowPause(true);
            ApplyInputGate();
            SceneNavigation.ShowMenuCursor();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(view.ResumeButton.gameObject);
        }
        private void Update()
        {
            if (view.OpenButton == null) return;
            var available = !Blocked && (!(NetworkManager.singleton is ArenaNetworkManager network) || network.ClientBaselineReady);
            if (view.OpenButton.gameObject.activeSelf != available) view.OpenButton.gameObject.SetActive(available);
        }
        public void OpenSettings()
        {
            if (leaving || !view.PauseVisible) return;
            settingsOverlay = GetComponent<SettingsOverlayView>();
            if (settingsOverlay == null) settingsOverlay = gameObject.AddComponent<SettingsOverlayView>();
            settingsOverlay.Show();
            ApplyInputGate();
            SceneNavigation.ShowMenuCursor();
        }
        public void Resume()
        {
            if (IsSettingsOpen) settingsOverlay.Close();
            if (NetworkManager.singleton is ArenaNetworkManager network && !network.ClientBaselineReady) return;
            if (leaving || view.ResultVisible || competitiveResultVisible || OfflineEnded || MatchSessionNavigation.IsReturning) return;
            view.ShowPause(false);
            ApplyInputGate();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            GameplayCursor();
        }
        private void RequestLeaveMatch()
        {
            if (leaving || ConfirmDialogView.IsAnyOpen) return;
            var session = NetworkManager.singleton as ArenaNetworkManager;
            var mode = session != null && (NetworkClient.active || NetworkServer.active)
                ? session.ActiveSessionMode : RoomSessionMode.Offline;
            var hint = SessionUiText.LeaveHint(mode, NetworkClient.activeHost, inMatch: true,
                dedicatedServer: session?.CurrentRoom.IsDedicatedServer == true);
            ConfirmDialogView.Show(this, "LEAVE MATCH", hint, "LEAVE MATCH", "CANCEL", LeaveMatch);
        }
        public void LeaveMatch()
        {
            if (leaving) return;
            leaving = true;
            view.SetLeaving();
            ApplyInputGate();
            SceneNavigation.ShowMenuCursor();
            SceneNavigation.LoadMainMenu();
        }
        /// <summary>Presentation hook for a future authoritative M3 result; does not decide the outcome.</summary>
        public void ShowMatchResult(bool isWinner)
            => ShowResult(isWinner ? "VICTORY" : "DEFEAT");
        public void ShowMatchEnded() => ShowResult("MATCH ENDED");
        public void SetCompetitiveResultVisible(bool visible)
        {
            competitiveResultVisible = visible;
            if (visible) { CloseSettingsAndConfirmation(); view.ShowPause(false); SceneNavigation.ShowMenuCursor(); }
            ApplyInputGate();
        }
        private void CloseSettingsAndConfirmation()
        {
            settingsOverlay?.Close();
            ConfirmDialogView.DismissOwned(this);
        }
        private void ShowResult(string header)
        {
            if (leaving) return;
            CloseSettingsAndConfirmation();
            view.ShowResult(header);
            ApplyInputGate();
            SceneNavigation.ShowMenuCursor();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(view.ResultReturnButton.gameObject);
        }
        private void GameplayCursor()
        {
            var allowed = localInput != null && localInput.CanCaptureCursor;
            Cursor.lockState = allowed ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !allowed;
        }
        private void RefreshGameplayCursor() { if (!Blocked) GameplayCursor(); }
        private void LocalSpawned(NetworkPlayer player) { if (player.isLocalPlayer) BindInput(); }
        private void LocalDespawned(NetworkPlayer player)
        {
            if (localInput != null && player.gameObject == localInput.gameObject)
            {
                localInput.AvailabilityChanged -= RefreshGameplayCursor;
                localInput.SetMenuInputBlocked(false); localInput = null;
                SceneNavigation.ShowMenuCursor();
            }
        }
        private void BindInput()
        {
            if (localInput != null) localInput.AvailabilityChanged -= RefreshGameplayCursor;
            var next = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<PlayerInputHandler>()
                : !NetworkClient.active && !NetworkServer.active ? offlineInput : null;
            if (localInput != next && localInput != null) localInput.SetMenuInputBlocked(false);
            localInput = next;
            if (localInput != null) localInput.AvailabilityChanged += RefreshGameplayCursor;
            ApplyInputGate();
            RefreshGameplayCursor();
        }
        internal event System.Action PauseChanged;
        private void ApplyInputGate()
        {
            if (localInput != null) localInput.SetMenuInputBlocked(Blocked);
            PauseChanged?.Invoke();
        }
        private void MatchChanged(MatchState state)
        {
            if ((state != MatchState.Victory && state != MatchState.Defeat) || NetworkClient.active || NetworkServer.active) return;
            CloseSettingsAndConfirmation();
            view.ShowPause(false); // Preserve the existing offline Victory banner/replay controls.
            ApplyInputGate();
            SceneNavigation.ShowMenuCursor();
        }
        private void OnDisable()
        {
            if (localInput != null) localInput.AvailabilityChanged -= RefreshGameplayCursor;
            if (toggle != null) { toggle.performed -= Toggle; toggle.Disable(); }
            view.ResumeButton.onClick.RemoveListener(Resume);
            if (view.OpenButton != null) view.OpenButton.onClick.RemoveListener(OpenMenu);
            if (view.SettingsButton != null) view.SettingsButton.onClick.RemoveListener(OpenSettings);
            view.LeaveButton.onClick.RemoveListener(RequestLeaveMatch);
            view.ResultReturnButton.onClick.RemoveListener(LeaveMatch);
            ConfirmDialogView.DismissOwned(this);
            if (settingsOverlay != null) settingsOverlay.Close();
            NetworkPlayer.OnLocalPlayerSpawned -= LocalSpawned;
            NetworkPlayer.OnLocalPlayerDespawned -= LocalDespawned;
            if (match != null) match.OnMatchStateChanged -= MatchChanged;
            if (localInput != null) localInput.SetMenuInputBlocked(false);
            localInput = null;
            SceneNavigation.ShowMenuCursor();
        }
        private void OnDestroy() => toggle?.Dispose();
    }
}
