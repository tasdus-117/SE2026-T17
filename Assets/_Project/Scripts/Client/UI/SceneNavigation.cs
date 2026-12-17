using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;
using SmallArena.Networking;

namespace SmallArena.Client.UI
{
    /// <summary>Scene transitions only; match rules and initialization belong to the loaded scene.</summary>
    public static class SceneNavigation
    {
        public static void ShowMenuCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private const string OfflineArenaScene = "Arena_MVP";

        public static void LoadSinglePlayer()
        {
            if (!ClientAccountRuntime.RequirePlayer()) return;
            SceneManager.sceneLoaded -= BeginTutorial;
            SceneManager.LoadScene(OfflineArenaScene, LoadSceneMode.Single);
        }

        internal static void LoadTutorial()
        {
#if !UNITY_SERVER
            if (NetworkClient.active || NetworkServer.active || !ClientAccountRuntime.RequirePlayer()) return;
            SceneManager.sceneLoaded -= BeginTutorial;
            SceneManager.sceneLoaded += BeginTutorial;
            try { SceneManager.LoadScene(OfflineArenaScene, LoadSceneMode.Single); }
            catch
            {
                SceneManager.sceneLoaded -= BeginTutorial;
                throw;
            }
#endif
        }

        private static void BeginTutorial(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            SceneManager.sceneLoaded -= BeginTutorial;
            if (scene.name != OfflineArenaScene || NetworkClient.active || NetworkServer.active) return;
            var root = new GameObject("Arena Tutorial");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.AddComponent<TutorialView>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTutorialEntry() => SceneManager.sceneLoaded -= BeginTutorial;

        public static void LoadMainMenu() => MatchSessionNavigation.ReturnToMainMenu();

        public static void ReloadActiveScene() => SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex, LoadSceneMode.Single);
    }
}
