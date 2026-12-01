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
        private PlayerInputHandler localInput;
        private NetworkHealth cursorHealth;
        private InputAction toggle;
        private IMatchStateSource match;
        private bool leaving;
        private bool competitiveResultVisible;
        public bool CompetitiveResultVisible => competitiveResultVisible;
        public bool IsPaused => view != null && view.PauseVisible;
        private bool OfflineEnded => !NetworkClient.active && !NetworkServer.active && matchStateSource != null && match != null && (match.CurrentState == MatchState.Victory || match.CurrentState == MatchState.Defeat);
        private bool Blocked => leaving || IsPaused || view.ResultVisible || competitiveResultVisible || OfflineEnded || MatchSessionNavigation.IsReturning;

        private void OnEnable()
        {
            view = GetComponent<InGameMenuView>();
            if (toggle == null) toggle = new InputAction("InGameMenu", InputActionType.Button, "<Keyboard>/escape");
            toggle.performed += Toggle;
            toggle.Enable();
            view.ResumeButton.onClick.AddListener(Resume);
            view.LeaveButton.onClick.AddListener(LeaveMatch);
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
            if (NetworkManager.singleton is ArenaNetworkManager network && !network.ClientBaselineReady) return;
            if (leaving || view.ResultVisible || competitiveResultVisible || OfflineEnded || MatchSessionNavigation.IsReturning) return;
            if (IsPaused) Resume();
            else
            {
                view.ShowPause(true);
                ApplyInputGate();
                SceneNavigation.ShowMenuCursor();
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(view.ResumeButton.gameObject);
            }
        }
        public void Resume()
        {
            if (NetworkManager.singleton is ArenaNetworkManager network && !network.ClientBaselineReady) return;
            if (leaving || view.ResultVisible || competitiveResultVisible || OfflineEnded || MatchSessionNavigation.IsReturning) return;
            view.ShowPause(false);
            ApplyInputGate();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            GameplayCursor();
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
            if (visible) { view.ShowPause(false); SceneNavigation.ShowMenuCursor(); }
            ApplyInputGate();
        }
        private void ShowResult(string header)
        {
            if (leaving) return;
            view.ShowResult(header);
            ApplyInputGate();
            SceneNavigation.ShowMenuCursor();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(view.ResultReturnButton.gameObject);
        }
        private void GameplayCursor()
        {
            var aim = cursorHealth != null && cursorHealth.IsLifecycleBound
                && cursorHealth.GetComponent<NetworkShotIntentAdapter>() != null;
            Cursor.lockState = aim ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = aim;
        }
        private void RefreshGameplayCursor() { if (!Blocked) GameplayCursor(); }
        private void LocalSpawned(NetworkPlayer player) { if (player.isLocalPlayer) BindInput(); }
        private void LocalDespawned(NetworkPlayer player)
        {
            if (localInput != null && player.gameObject == localInput.gameObject)
            {
                if (cursorHealth != null) cursorHealth.OnLifecycleChanged -= RefreshGameplayCursor;
                cursorHealth = null; localInput.SetMenuInputBlocked(false); localInput = null;
            }
        }
        private void BindInput()
        {
            if (cursorHealth != null) cursorHealth.OnLifecycleChanged -= RefreshGameplayCursor;
            var next = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.GetComponent<PlayerInputHandler>()
                : !NetworkClient.active && !NetworkServer.active ? offlineInput : null;
            if (localInput != next && localInput != null) localInput.SetMenuInputBlocked(false);
            localInput = next;
            cursorHealth = next != null ? next.GetComponent<NetworkHealth>() : null;
            if (cursorHealth != null) cursorHealth.OnLifecycleChanged += RefreshGameplayCursor;
            ApplyInputGate();
            RefreshGameplayCursor();
        }
        private void ApplyInputGate() { if (localInput != null) localInput.SetMenuInputBlocked(Blocked); }
        private void MatchChanged(MatchState state)
        {
            if ((state != MatchState.Victory && state != MatchState.Defeat) || NetworkClient.active || NetworkServer.active) return;
            view.ShowPause(false); // Preserve the existing offline Victory banner/replay controls.
            ApplyInputGate();
            SceneNavigation.ShowMenuCursor();
        }
        private void OnDisable()
        {
            if (cursorHealth != null) cursorHealth.OnLifecycleChanged -= RefreshGameplayCursor;
            cursorHealth = null;
            if (toggle != null) { toggle.performed -= Toggle; toggle.Disable(); }
            view.ResumeButton.onClick.RemoveListener(Resume);
            view.LeaveButton.onClick.RemoveListener(LeaveMatch);
            view.ResultReturnButton.onClick.RemoveListener(LeaveMatch);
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
