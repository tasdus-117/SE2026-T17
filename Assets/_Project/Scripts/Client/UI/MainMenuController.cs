using UnityEngine;

namespace SmallArena.Client.UI
{
    public sealed class MainMenuController : MonoBehaviour
    {
        [SerializeField] private LobbyRoomController lobbyController = null;
        [SerializeField] private Camera characterPreviewCamera = null;
        private void Awake()
        {
            SceneNavigation.ShowMenuCursor(); SaMenuLayout.Apply(this);
            if (GetComponent<CanvasGroup>() == null) gameObject.AddComponent<CanvasGroup>();
            _ = ClientSettingsService.Shared;
        }
        private void Start()
        {
            var testRunner = System.Array.Exists(System.Environment.GetCommandLineArgs(), argument => argument == "-runTests");
            if (AuthMenuController.RedirectUnsignedMainMenu(testRunner)) { gameObject.SetActive(false); return; }
            if (ClientAccountRuntime.CanCreateAccountView && GetComponent<MainMenuProfileView>() == null)
                gameObject.AddComponent<MainMenuProfileView>();
        }

        private void OnEnable()
        {
            SceneNavigation.ShowMenuCursor();
            if (characterPreviewCamera != null)
                characterPreviewCamera.enabled = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
        }
        private void OnDisable()
        {
            if (characterPreviewCamera == null) return;
            characterPreviewCamera.enabled = false;
            if (characterPreviewCamera.targetTexture != null) characterPreviewCamera.targetTexture.Release();
        }

        public void OnSinglePlayerClicked() => SceneNavigation.LoadSinglePlayer();

        public void OnMultiplayerClicked()
        {
            if (lobbyController != null) lobbyController.ShowConnectionPanel();
        }

        public void OnTutorialClicked() => Debug.Log("Tutorial Coming Soon");

        public void OnSettingsClicked()
            => (GetComponent<SettingsOverlayView>() ?? gameObject.AddComponent<SettingsOverlayView>()).Show();

        public void OnLogoutClicked()
            => (ClientAccountRuntime.Instance ?? ClientAccountRuntime.EnsureForMenu())?.SignOutToAuth();
    }
}
