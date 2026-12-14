using Mirror;
using SmallArena.Client.Presentation;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.UI
{
    /// <summary>Interactive entry only; automation and servers retain their explicit startup routes.</summary>
    public sealed class AuthMenuController : MonoBehaviour
    {
        public static bool ShouldRouteToAuth(bool graphical, ArenaLaunchOptions launch) => graphical
            && launch.Role == ArenaNetworkRole.None && !launch.DedicatedServer.Enabled;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void RouteBootstrap()
        {
            if (SceneManager.GetActiveScene().name != "Bootstrap") return;
            var launch = ArenaLaunchOptions.ReadProcessOptions();
            if (launch.Role != ArenaNetworkRole.None || launch.DedicatedServer.Enabled) return;
            // The debug Bootstrap root must not survive and replace MainMenu's production room root.
            if (NetworkManager.singleton != null)
            { NetworkManager.singleton.enabled = false; Destroy(NetworkManager.singleton.gameObject); }
            if (!ClientAccountRuntime.CanCreateAccountView) { SceneManager.LoadSceneAsync("MainMenu"); return; }
            var runtime = ClientAccountRuntime.EnsureForMenu();
            runtime.Store.Clear();
            SceneManager.LoadSceneAsync("AuthMenu");
        }

        public static bool RedirectUnsignedMainMenu(bool automatedTestRun)
        {
            if (automatedTestRun || NetworkClient.active || NetworkServer.active
                || !ShouldRouteToAuth(ClientAccountRuntime.CanCreateAccountView, ArenaLaunchOptions.ReadProcessOptions())) return false;
            var runtime = ClientAccountRuntime.EnsureForMenu();
            if (runtime.Store.IsAuthenticated || runtime.Store.IsGuestMode) return false;
            runtime.ShowLogin(); return true;
        }

        private void Start()
        {
            if (!ShouldRouteToAuth(ClientAccountRuntime.CanCreateAccountView, ArenaLaunchOptions.ReadProcessOptions())) return;
            SceneNavigation.ShowMenuCursor();
            AuthMenuBackgroundStage.TryCreateForScene(gameObject.scene, ClientAccountRuntime.CanCreateAccountView);
            if (EventSystem.current == null)
            {
                var events = new GameObject("AuthEventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                events.transform.SetParent(transform, false);
            }
            var view = gameObject.AddComponent<ClientAccountView>();
            view.Bind(ClientAccountRuntime.EnsureForMenu()); view.Open();
        }
    }
}
