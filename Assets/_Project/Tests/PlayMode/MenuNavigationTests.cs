#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Core;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Pickups;
using SmallArena.Player;
using SmallArena.Server.Combat;
using SmallArena.Server.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class MenuNavigationTests : UiInputTestFixture
    {
        private Mouse mouse;
        private float previousCaptureDeltaTime;
        private CursorLockMode previousCursorLock;
        private bool previousCursorVisible;

        public override void Setup()
        {
            base.Setup();
            previousCaptureDeltaTime = Time.captureDeltaTime;
            previousCursorLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            Time.captureDeltaTime = 1f / 60f;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            mouse = InputSystem.AddDevice<Mouse>();
        }

        [UnityTearDown]
        public IEnumerator UnloadNavigationScene()
        {
            var previous = SceneManager.GetActiveScene();
            if (previous.buildIndex >= 0)
            {
                var cleanup = SceneManager.CreateScene("MenuNavigationTests Cleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(previous);
            }
        }

        public override void TearDown()
        {
            Time.captureDeltaTime = previousCaptureDeltaTime;
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;
            base.TearDown();
        }

        [UnityTest]
        public IEnumerator MainMenu_HasFourActions_AndInputSystemMouseSupport()
        {
            yield return LoadMainMenu();
            var canvas = Object.FindAnyObjectByType<MainMenuController>().GetComponent<Canvas>();
            Assert.That(SceneManager.GetActiveScene().buildIndex, Is.EqualTo(2));
            Assert.That(SceneUtility.GetScenePathByBuildIndex(0), Does.EndWith("Bootstrap.unity"));
            Assert.That(SceneUtility.GetScenePathByBuildIndex(1), Does.EndWith("AuthMenu.unity"));
            Assert.That(SceneUtility.GetScenePathByBuildIndex(2), Does.EndWith("MainMenu.unity"));
            Assert.That(SceneUtility.GetScenePathByBuildIndex(3), Does.EndWith("Arena_MVP.unity"));
            Assert.That(canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(canvas.GetComponent<CanvasScaler>().referenceResolution, Is.EqualTo(new Vector2(1920f, 1080f)));
            Assert.That(canvas.GetComponent<GraphicRaycaster>().enabled, Is.True);
            Assert.That(canvas.GetComponentsInChildren<Button>().Select(button => button.name),
                Is.EquivalentTo(new[] { "SinglePlayerButton", "MultiplayerButton", "TutorialButton", "SettingsButton", "LogoutButton" }));
            Assert.That(canvas.GetComponentsInChildren<Transform>(true).Any(t => t.name == "ArenaModeSummary"), Is.False);
            var multi = ButtonNamed("MultiplayerButton");
            var single = ButtonNamed("SinglePlayerButton");
            var tutorial = ButtonNamed("TutorialButton");
            var logout = ButtonNamed("LogoutButton");
            Assert.That(multi.interactable, Is.True);
            Assert.That(single.interactable, Is.True);
            Assert.That(tutorial.interactable, Is.True);
            Assert.That(tutorial.navigation.mode, Is.EqualTo(Navigation.Mode.Explicit));
            Assert.That(tutorial.onClick.GetPersistentMethodName(0), Is.EqualTo("OnTutorialClicked"));
            Assert.That(logout.interactable, Is.True);
            Assert.That(((RectTransform)multi.transform).anchorMax.y, Is.GreaterThan(((RectTransform)single.transform).anchorMax.y));
            Assert.That(((RectTransform)single.transform).anchorMax.y, Is.GreaterThan(((RectTransform)tutorial.transform).anchorMax.y));
            Assert.That(((RectTransform)tutorial.transform).anchorMax.y, Is.GreaterThan(((RectTransform)logout.transform).anchorMax.y));
            Assert.That(multi.colors.normalColor, Is.EqualTo(PartyUiTheme.GoldenAmber));
            Assert.That(single.colors.normalColor, Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(logout.GetComponentInChildren<TMPro.TMP_Text>().text, Is.EqualTo("Log out"));
            Assert.That(logout.onClick.GetPersistentMethodName(0), Is.EqualTo("OnLogoutClicked"));
            Assert.That(EventSystem.current.currentInputModule, Is.TypeOf<InputSystemUIInputModule>());
            Assert.That(Object.FindObjectsByType<EventSystem>().Length, Is.EqualTo(1));
            AssertMenuCursor();
        }

        [UnityTest]
        public IEnumerator SinglePlayerButtonCallback_LoadsArenaAndStartsFiveIslandOfflineBotMatch()
        {
            yield return LoadMainMenu();
            ButtonNamed("SinglePlayerButton").onClick.Invoke();
            yield return WaitForScene("Arena_MVP");
            AssertFreshMatch();
            Assert.That(Mirror.NetworkClient.active || Mirror.NetworkServer.active, Is.False);
            Assert.That(Object.FindObjectsByType<TMPro.TextMeshProUGUI>()
                .Count(text => text.gameObject.activeInHierarchy && text.text != null && text.text.StartsWith("Damage:")), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator MouseClickOnSinglePlayer_UsesRealUiRaycastAndLoadsArena()
        {
            yield return LoadMainMenu();
            var module = (InputSystemUIInputModule)EventSystem.current.currentInputModule;
            module.AssignDefaultActions();
            Canvas.ForceUpdateCanvases();
            var button = ButtonNamed("SinglePlayerButton");
            var point = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
            SetMouse(point, false);
            yield return null;
            var hitResults = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hitResults);
            Assert.That(hitResults.Any(hit => hit.gameObject == button.gameObject), Is.True);
            SetMouse(point, true);
            yield return null;
            SetMouse(point, false);
            yield return WaitForScene("Arena_MVP");
            AssertFreshMatch();
        }

        [UnityTest]
        public IEnumerator PlayAgainButton_ReloadsWithFreshFiveIslandMatch()
        {
            yield return LoadMainMenu();
            Object.FindAnyObjectByType<MainMenuController>().OnSinglePlayerClicked();
            yield return WaitForScene("Arena_MVP");
            var oldManager = Object.FindAnyObjectByType<GameManager>();
            FinishAllStages(oldManager.OfflineCoordinator);
            yield return null;
            var resultHud = Object.FindAnyObjectByType<MatchResultHudView>();
            Assert.That(resultHud.IsVisible, Is.True);
            AssertMenuCursor();
            var oldScene = SceneManager.GetActiveScene();
            var loads = 0;
            void OnLoaded(Scene scene, LoadSceneMode mode) { if (scene.name == "Arena_MVP") loads++; }
            SceneManager.sceneLoaded += OnLoaded;
            try
            {
                resultHud.ReturnButton.onClick.Invoke();
                yield return WaitForReload(oldScene);
                Assert.That(oldManager == null, Is.True, "Replay must destroy the previous lifecycle instance.");
                Assert.That(loads, Is.EqualTo(1));
                AssertFreshMatch();
            }
            finally { SceneManager.sceneLoaded -= OnLoaded; }
        }

        [UnityTest]
        public IEnumerator ExitToMenuButton_ReturnsToMainMenu_AndSinglePlayerCanStartAgain()
        {
            yield return LoadMainMenu();
            ButtonNamed("SinglePlayerButton").onClick.Invoke();
            yield return WaitForScene("Arena_MVP");
            var previousManager = Object.FindAnyObjectByType<GameManager>();
            FinishAllStages(previousManager.OfflineCoordinator);
            yield return null;
            var resultHud = Object.FindAnyObjectByType<MatchResultHudView>();
            Assert.That(resultHud.IsVisible, Is.True);
            resultHud.LeaveButton.onClick.Invoke();
            yield return WaitForScene("MainMenu");
            Assert.That(previousManager == null, Is.True);
            Assert.That(Object.FindAnyObjectByType<GameManager>(), Is.Null);
            Assert.That(Object.FindObjectsByType<EventSystem>().Length, Is.EqualTo(1));
            AssertMenuCursor();
            ButtonNamed("SinglePlayerButton").onClick.Invoke();
            yield return WaitForScene("Arena_MVP");
            AssertFreshMatch();
        }

        // Preserve the historical CI inventory identity while testing the enabled tutorial.
        [UnityTest]
        public IEnumerator MultiplayerOpensConnectionPanel_WhileTutorialRemainsComingSoon()
        {
            yield return LoadMainMenu();
            var controller = Object.FindAnyObjectByType<MainMenuController>();
            var tutorial = ButtonNamed("TutorialButton");
            var multiplayer = ButtonNamed("MultiplayerButton");
            var keyboard = InputSystem.AddDevice<Keyboard>();
            ((InputSystemUIInputModule)EventSystem.current.currentInputModule).AssignDefaultActions();
            Canvas.ForceUpdateCanvases();
            var point = RectTransformUtility.WorldToScreenPoint(null, tutorial.transform.position);
            SetMouse(point, false);
            yield return null;
            SetMouse(point, true);
            yield return null;
            SetMouse(point, false);
            yield return null;
            var view = controller.GetComponent<TutorialView>();
            Assert.That(view.IsOpen, Is.True);
            Assert.That(multiplayer.IsInteractable(), Is.False);
            Assert.That(EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("TutorialTopic_Controls"));
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("MainMenu"));
            Assert.That(Mirror.NetworkClient.active || Mirror.NetworkServer.active, Is.False);

            // Clicking the covered Single Player action must neither load the arena nor start networking.
            var singlePoint = RectTransformUtility.WorldToScreenPoint(null, ButtonNamed("SinglePlayerButton").transform.position);
            SetMouse(singlePoint, true);
            yield return null;
            SetMouse(singlePoint, false);
            yield return null;
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("MainMenu"));
            Assert.That(view.IsOpen, Is.True);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
            yield return null;
            Assert.That(EventSystem.current.currentSelectedGameObject.transform.IsChildOf(view.transform.Find("TutorialOverlay")), Is.True);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;

            // The covered screen coordinate may hit a topic inside the modal.
            ButtonNamed("TutorialTopic_Controls").onClick.Invoke();

            var labels = view.GetComponentsInChildren<TMP_Text>();
            var body = labels.Single(label => label.name == "TutorialBody");
            var heading = labels.Single(label => label.name == "TutorialHeading");
            Assert.That(heading.text, Is.EqualTo("Controls"));
            Assert.That(body.text, Does.Contain("Settings > Keybind"));

            var topics = new[]
            {
                ("FiveIslands", "Five Islands", "Fish Gun Island"),
                ("SinglePlayer", "Single Player", "three bots"),
                ("Lan", "Multiplayer: LAN", "LAN Rooms"),
                ("Online", "Multiplayer: Online", "six-character room code"),
                ("DirectConnect", "Direct Connect", "7777")
            };
            foreach (var (button, title, copy) in topics)
            {
                ButtonNamed("TutorialTopic_" + button).onClick.Invoke();
                Assert.That(heading.text, Is.EqualTo(title));
                Assert.That(body.text, Does.Contain(copy));
            }

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            yield return null;
            Assert.That(view.IsOpen, Is.False);
            Assert.That(multiplayer.IsInteractable(), Is.True);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(tutorial.gameObject));

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(view.IsOpen, Is.True, "Keyboard submit must reopen the tutorial from restored menu focus.");
            Assert.That(heading.text, Is.EqualTo("Controls"));
            ButtonNamed("TutorialClose").onClick.Invoke();
            Assert.That(view.IsOpen, Is.False);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(tutorial.gameObject));

            var bindings = ClientKeybindService.Shared;
            var jump = ClientKeybindService.Entries.Single(entry => entry.Id == "jump");
            var oldPath = bindings.GetEffectivePath(jump);
            var hadPreference = PlayerPrefs.HasKey("SmallArena.UI.Keybinds");
            var savedPreference = PlayerPrefs.GetString("SmallArena.UI.Keybinds");
            try
            {
                Assert.That(bindings.TrySetBinding(jump, "<Keyboard>/k", out var error), Is.True, error);
                tutorial.onClick.Invoke();
                Assert.That(body.text, Does.Contain("Jump: K."));
                ButtonNamed("TutorialClose").onClick.Invoke();
            }
            finally
            {
                Assert.That(bindings.TrySetBinding(jump, oldPath, out var error), Is.True, error);
                if (hadPreference) PlayerPrefs.SetString("SmallArena.UI.Keybinds", savedPreference);
                else PlayerPrefs.DeleteKey("SmallArena.UI.Keybinds");
                PlayerPrefs.Save();
                bindings.Dispose();
            }
            yield return null;
            multiplayer.onClick.Invoke();
            Assert.That(controller.GetComponent<LobbyRoomView>().ConnectionVisible, Is.True);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("MainMenu"));
        }

        [UnityTest]
        public IEnumerator SinglePlayer_UsesBothFiniteWeaponsAndSharedHud_ThenReplaysFresh()
        {
            yield return LoadMainMenu();
            Object.FindAnyObjectByType<MainMenuController>().OnSinglePlayerClicked();
            yield return WaitForScene("Arena_MVP"); yield return null;
            Assert.That(Mirror.NetworkClient.active || Mirror.NetworkServer.active, Is.False);
            var coordinator = Object.FindAnyObjectByType<GameManager>().OfflineCoordinator;
            foreach (var c in coordinator.Combatants) if (c.BotBrain != null) c.BotBrain.enabled = false;
            for (var stage = 0; stage < 4; stage++)
            {
                coordinator.AdvanceClockForTesting(10.5);
                coordinator.AdvanceClockForTesting(coordinator.CurrentStage.DurationSeconds + .1);
            }
            coordinator.AdvanceClockForTesting(10.5); // Mixed stage InProgress
            yield return null;
            var combat = GameObject.Find("Player").GetComponent<CombatController>();
            var visual = combat.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            var hud = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
            var playerHud = Object.FindAnyObjectByType<NetworkHealthHUD>();
            Assert.That(playerHud.IsVisible, Is.True, "Singleplayer must show the same local-player HP bar as multiplayer.");
            Assert.That(playerHud.HealthView.HealthBar.value, Is.EqualTo(10));
            combat.GetComponent<Health>().TakeDamage(1); yield return null;
            Assert.That(playerHud.HealthView.HealthBar.value, Is.EqualTo(9));
            Assert.That(hud.DamagePopupVisible, Is.True);
            Assert.That(hud.DamagePopupText, Is.EqualTo("-1 HP"));
            var slipper = WeaponPickup.Create(null, combat.transform.position, CombatPickupKind.DamageBuff);
            Physics.SyncTransforms();
            Assert.That(slipper.TryCollect(combat, combat.transform.position), Is.True);
            yield return null;
            Assert.That(visual.WeaponVisible, Is.True); Assert.That(hud.WeaponText, Does.Contain("SLIPPER").And.Contain("4/4"));
            combat.SubmitAim(0, -1); Assert.That(combat.RemainingUses, Is.EqualTo(4), "Slipper melee is rejected without spending durability.");
            yield return new WaitForSeconds(1.05f); Assert.That(combat.TryThrow(0, -1), Is.True);
            var gun = WeaponPickup.Create(null, combat.transform.position, CombatPickupKind.RangedWeapon);
            Physics.SyncTransforms();
            Assert.That(gun.TryCollect(combat, combat.transform.position), Is.True);
            yield return null;
            Assert.That(visual.GunVisible, Is.True); Assert.That(visual.WeaponVisible, Is.False);
            Assert.That(hud.WeaponText, Does.Contain("GUN").And.Contain("12/12"));
            yield return new WaitForSeconds(1.05f); combat.SubmitAim(0, -1); yield return null;
            Assert.That(combat.RemainingUses, Is.EqualTo(11)); Assert.That(hud.WeaponText, Does.Contain("11/12"));
            FinishAllStages(coordinator);
            yield return null;
            var previousScene = SceneManager.GetActiveScene();
            Object.FindAnyObjectByType<MatchResultHudView>().ReturnButton.onClick.Invoke();
            yield return WaitForReload(previousScene); AssertFreshMatch();
            Assert.That(GameObject.Find("Player").GetComponent<CombatController>().HasEquippedWeapon, Is.False);
            Assert.That(Object.FindAnyObjectByType<NetworkHealthHUD>().HealthView.HealthBar.value, Is.EqualTo(10));
        }

        private static void FinishAllStages(OfflineMatchCoordinator coordinator)
        {
            for (var i = 0; i < MatchStageRules.TotalStages + 1 && coordinator.Phase != MatchLifecyclePhase.Ended; i++)
            {
                if (coordinator.Phase == MatchLifecyclePhase.Countdown) coordinator.AdvanceClockForTesting(10.5);
                if (coordinator.Phase == MatchLifecyclePhase.InProgress)
                    coordinator.AdvanceClockForTesting(coordinator.CurrentStage.DurationSeconds + 1.0);
            }
        }

        private static IEnumerator LoadMainMenu()
        {
            yield return SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
            yield return null;
        }

        private static IEnumerator WaitForScene(string name)
        {
            for (var frame = 0; frame < 180 && SceneManager.GetActiveScene().name != name; frame++) yield return null;
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(name));
            yield return null;
        }

        private static IEnumerator WaitForReload(Scene previousScene)
        {
            for (var frame = 0; frame < 180 && SceneManager.GetActiveScene() == previousScene; frame++) yield return null;
            Assert.That(SceneManager.GetActiveScene(), Is.Not.EqualTo(previousScene));
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Arena_MVP"));
            yield return null;
        }

        private static Button ButtonNamed(string name) => SceneManager.GetActiveScene().GetRootGameObjects()
            .SelectMany(item => item.GetComponentsInChildren<Button>(true)).Single(item => item.name == name);

        private static void AssertFreshMatch()
        {
            Assert.That(SceneManager.GetActiveScene().buildIndex, Is.EqualTo(3));
            var manager = Object.FindAnyObjectByType<GameManager>();
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Playing));
            Assert.That(manager.OfflineCoordinator, Is.Not.Null);
            Assert.That(manager.OfflineCoordinator.Combatants.Count, Is.EqualTo(4));
            Assert.That(manager.OfflineCoordinator.StageIndex, Is.EqualTo(0));
            Assert.That(GameObject.Find("Player").GetComponent<Health>().CurrentHealth, Is.EqualTo(10));
            Assert.That(GameObject.Find("Bot").GetComponent<Health>().CurrentHealth, Is.EqualTo(10));
            Assert.That(Object.FindAnyObjectByType<PlayerController>().enabled, Is.True);
            Assert.That(Object.FindAnyObjectByType<PlayerInputHandler>().enabled, Is.True);
            Assert.That(Object.FindAnyObjectByType<MatchResultHudView>().IsVisible, Is.False);
        }

        private static void AssertMenuCursor()
        {
            Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.None));
            Assert.That(Cursor.visible, Is.True);
        }

        private void SetMouse(Vector2 position, bool pressed)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = position, buttons = (ushort)(pressed ? 1 : 0) });
            InputSystem.Update();
            EventSystem.current.currentInputModule.Process();
        }
    }
}
#endif
