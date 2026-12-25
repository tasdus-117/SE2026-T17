using System.Threading;
using SmallArena.Client.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmallArena.Client.UI
{
    public sealed class MainMenuController : MonoBehaviour
    {
        [SerializeField] private LobbyRoomController lobbyController = null;
        [SerializeField] private Camera characterPreviewCamera = null;
        private ClientAccountRuntime accountRuntime;
        private MainMenuBackgroundStage backgroundStage;
        private TMP_Text headerIdentity, logoutLabel;
        private Button tutorialButton, logoutButton;

        private int identityDirty;
        private bool previewAllowed = true;

        private void Awake()
        {
            SceneNavigation.ShowMenuCursor();
            tutorialButton = SaMenuLayout.Apply(this);
            if (GetComponent<CanvasGroup>() == null) gameObject.AddComponent<CanvasGroup>();
            _ = ClientSettingsService.Shared;
            foreach (var label in GetComponentsInChildren<TMP_Text>(true))
                if (label.name == "HeaderIdentity") { headerIdentity = label; break; }
            foreach (var button in GetComponentsInChildren<Button>(true))
                if (button.name == "LogoutButton")
                {
                    logoutButton = button;
                    logoutLabel = button.GetComponentInChildren<TMP_Text>(true);
                    break;
                }
        }

        private void Start()
        {
            var testRunner = System.Array.Exists(System.Environment.GetCommandLineArgs(), argument => argument == "-runTests");
            if (AuthMenuController.RedirectUnsignedMainMenu(testRunner)) { gameObject.SetActive(false); return; }
            DisableLegacyPreviewStage();
            backgroundStage = MainMenuBackgroundStage.TryCreateForScene(gameObject.scene, ClientAccountRuntime.CanCreateAccountView);
            ApplyPreviewCameraState();
            if (ClientAccountRuntime.CanCreateAccountView && GetComponent<MainMenuProfileView>() == null)
                gameObject.AddComponent<MainMenuProfileView>();
            BindIdentity();
        }

        private void OnEnable()
        {
            SceneNavigation.ShowMenuCursor();
            ApplyPreviewCameraState();
            BindIdentity();
        }

        private void Update()
        {
            if (Interlocked.Exchange(ref identityDirty, 0) != 0) RefreshIdentity();
        }

        private void OnDisable()
        {
            ConfirmDialogView.DismissOwned(this);
            UnbindIdentity();
            if (backgroundStage != null) backgroundStage.SetStageActive(false);
            if (characterPreviewCamera == null) return;
            characterPreviewCamera.enabled = false;
            if (characterPreviewCamera.targetTexture != null) characterPreviewCamera.targetTexture.Release();
        }

        private void OnDestroy() => UnbindIdentity();

        public void SetPreviewCameraActive(bool active)
        {
            previewAllowed = active;
            ApplyPreviewCameraState();
        }

        private void ApplyPreviewCameraState()
        {
            if (characterPreviewCamera != null) characterPreviewCamera.enabled = false;
            if (backgroundStage != null) backgroundStage.SetStageActive(previewAllowed);
        }

        private void DisableLegacyPreviewStage()
        {
            if (characterPreviewCamera != null)
            {
                characterPreviewCamera.enabled = false;
                if (characterPreviewCamera.targetTexture != null) characterPreviewCamera.targetTexture.Release();
            }
            var legacyStage = GameObject.Find("MenuCharacterStage");
            if (legacyStage != null) legacyStage.SetActive(false);
        }

        private void BindIdentity()
        {
            var runtime = ClientAccountRuntime.Instance;
            if (runtime == null || ReferenceEquals(accountRuntime, runtime)) { RefreshIdentity(); return; }
            UnbindIdentity();
            accountRuntime = runtime;
            accountRuntime.Store.Changed += QueueIdentityRefresh;
            RefreshIdentity();
        }

        private void UnbindIdentity()
        {
            if (!ReferenceEquals(accountRuntime, null)) accountRuntime.Store.Changed -= QueueIdentityRefresh;
            accountRuntime = null;
        }

        private void QueueIdentityRefresh() => Interlocked.Exchange(ref identityDirty, 1);

        private void RefreshIdentity()
        {
            var isGuest = accountRuntime?.IsGuest == true;
            var name = accountRuntime?.ActiveDisplayName;
            if (headerIdentity != null) headerIdentity.text = string.IsNullOrEmpty(name) ? "SIGN IN" : name;
            if (logoutLabel != null) logoutLabel.text = isGuest ? "SIGN IN" : "Log out";
        }

        public void OnSinglePlayerClicked() => SceneNavigation.LoadSinglePlayer();

        public void OnMultiplayerClicked()
        {
            if (!ClientAccountRuntime.RequirePlayer()) return;
            if (lobbyController != null) lobbyController.ShowConnectionPanel();
        }

        public void OnTutorialClicked()
        {
            if (!isActiveAndEnabled || tutorialButton == null || !tutorialButton.IsActive() || !tutorialButton.IsInteractable()
                || GetComponent<SettingsOverlayView>()?.IsVisible == true || ConfirmDialogView.IsAnyOpen) return;
            SceneNavigation.LoadTutorial();
        }

        public void OnSettingsClicked()
            => (GetComponent<SettingsOverlayView>() ?? gameObject.AddComponent<SettingsOverlayView>()).Show();

        public void OnLogoutClicked()
        {
            var runtime = ClientAccountRuntime.Instance ?? ClientAccountRuntime.EnsureForMenu();
            if (runtime == null) return;
            if (runtime.IsGuest)
            {
                const string guestMessage = "Exit Guest mode and return to the sign-in screen?";
                ConfirmDialogView.Show(this, "SIGN IN", guestMessage, "SIGN IN", "CANCEL", () => runtime.ExitGuestToAuth());
                return;
            }
            const string message = "Sign out of your account and return to the account screen?";
            ConfirmDialogView.Show(this, "LOG OUT", message, "LOG OUT", "CANCEL", () => runtime.SignOutToAuth());
        }
    }
}
