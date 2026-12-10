using UnityEngine;

namespace SmallArena.Client.UI
{
    public sealed class MainMenuController : MonoBehaviour
    {
        [SerializeField] private LobbyRoomController lobbyController = null;
        [SerializeField] private Camera characterPreviewCamera = null;
        private void Awake() => SceneNavigation.ShowMenuCursor();
        private void Start()
        {
            var testRunner = System.Array.Exists(System.Environment.GetCommandLineArgs(), argument => argument == "-runTests");
            if (AuthMenuController.RedirectUnsignedMainMenu(testRunner)) gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            SceneNavigation.ShowMenuCursor();
            if (ClientAccountRuntime.CanCreateAccountView && ClientAccountRuntime.EnsureForMenu() != null
                && GetComponent<ClientAccountStatusBar>() == null) gameObject.AddComponent<ClientAccountStatusBar>();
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

        public void OnExitClicked()
        {
            Application.Quit();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#endif
        }
    }
}
