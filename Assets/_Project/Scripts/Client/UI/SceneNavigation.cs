using Mirror;
using SmallArena.Domain;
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
        private static ClientAccountRuntime tutorialAccount;
        private static long? tutorialAccountGeneration;

        public static void LoadSinglePlayer()
        {
            if (!ClientAccountRuntime.RequirePlayer()) return;
            ResetTutorialEntry();
            SceneManager.LoadScene(OfflineArenaScene, LoadSceneMode.Single);
        }

        internal static void LoadTutorial()
        {
            var account = ClientAccountRuntime.Instance;
            long? pendingGeneration = null;
            if (account != null && account.OnlineAuthorized)
            {
                var generation = account.Store.Generation;
                if (account.Store.CurrentAtGeneration(generation)?.TutorialStatus == FirstRunTutorialStatus.Pending)
                    pendingGeneration = generation;
            }
            TryLoadTutorial(pendingGeneration);
        }

        internal static bool TryLoadTutorial(long? accountGeneration)
        {
#if !UNITY_SERVER
            if (NetworkClient.active || NetworkServer.active || !ClientAccountRuntime.RequirePlayer()) return false;
            ResetTutorialEntry();
            tutorialAccount = accountGeneration.HasValue ? ClientAccountRuntime.Instance : null;
            tutorialAccountGeneration = accountGeneration;
            SceneManager.sceneLoaded += BeginTutorial;
            try
            {
                if (SceneManager.LoadSceneAsync(OfflineArenaScene, LoadSceneMode.Single) != null) return true;
                ResetTutorialEntry();
            }
            catch
            {
                ResetTutorialEntry();
                throw;
            }
#endif
            return false;
        }

        private static void BeginTutorial(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            var account = tutorialAccount;
            var generation = tutorialAccountGeneration;
            ResetTutorialEntry();
            if (scene.name != OfflineArenaScene || NetworkClient.active || NetworkServer.active) return;
            if (generation.HasValue && (account == null || account != ClientAccountRuntime.Instance
                || account.Store.CurrentAtGeneration(generation.Value) == null)) return;
            var root = new GameObject("Arena Tutorial");
            SceneManager.MoveGameObjectToScene(root, scene);
            var tutorial = root.AddComponent<TutorialView>();
            if (generation.HasValue) tutorial.TrackFirstRun(account, generation.Value);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTutorialEntry()
        {
            SceneManager.sceneLoaded -= BeginTutorial;
            tutorialAccount = null;
            tutorialAccountGeneration = null;
        }

        public static void LoadMainMenu() => MatchSessionNavigation.ReturnToMainMenu();

        public static void ReloadActiveScene() => SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex, LoadSceneMode.Single);
    }
}
