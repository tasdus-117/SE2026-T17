using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.Presentation
{
    /// <summary>Client-only runtime root that attaches procedural ENV-02 atmosphere on Arena_MVP load with zero server/headless overhead.</summary>
    [DisallowMultipleComponent]
    public sealed class ArenaWorldEnvironment : MonoBehaviour
    {
        public const string ArenaSceneName = "Arena_MVP";
        public const string RootObjectName = "WorldEnvironment";

        public ArenaGlobalAtmosphere Atmosphere { get; private set; }

        public static bool ShouldCreateForGraphicsDevice(GraphicsDeviceType deviceType)
        {
#if UNITY_SERVER
            return false;
#else
            return deviceType != GraphicsDeviceType.Null;
#endif
        }

#if !UNITY_SERVER
        private static bool hookRegistered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            if (hookRegistered)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                Application.quitting -= OnQuitting;
                hookRegistered = false;
            }
            ArenaGlobalAtmosphere.ResetStaticState();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallBootstrapHook()
        {
            if (hookRegistered) return;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.quitting += OnQuitting;
            hookRegistered = true;
        }

        private static void OnQuitting()
        {
            if (!hookRegistered) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Application.quitting -= OnQuitting;
            hookRegistered = false;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != ArenaSceneName) return;
            if (Application.isBatchMode || !ShouldCreateForGraphicsDevice(SystemInfo.graphicsDeviceType)) return;
            TryCreateForScene(scene, hasGraphicsDevice: true);
        }
#endif

        public static ArenaWorldEnvironment TryCreateForScene(Scene scene, bool hasGraphicsDevice)
        {
#if UNITY_SERVER
            return null;
#else
            if (!hasGraphicsDevice || !scene.IsValid() || !scene.isLoaded) return null;

            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                var existing = roots[i].GetComponent<ArenaWorldEnvironment>();
                if (existing != null) return existing;
            }

            var root = new GameObject(RootObjectName);
            root.layer = 0;
            if (root.scene != scene)
                SceneManager.MoveGameObjectToScene(root, scene);

            var env = root.AddComponent<ArenaWorldEnvironment>();
            env.InitializeAtmosphere();
            return env;
#endif
        }

#if !UNITY_SERVER
        private void InitializeAtmosphere()
        {
            if (Atmosphere != null) return;
            Atmosphere = gameObject.AddComponent<ArenaGlobalAtmosphere>();
            Atmosphere.Build();
        }
#endif
    }
}
