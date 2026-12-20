#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
            Assert.That(multi.colors.normalColor, Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(single.colors.normalColor, Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(multi.colors.normalColor, Is.EqualTo(single.colors.normalColor));
            Assert.That(tutorial.colors.normalColor, Is.EqualTo(PartyUiTheme.GoldenAmber));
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

        // Historical name retained for the exact CI inventory.
        [UnityTest]
        public IEnumerator MultiplayerOpensConnectionPanel_WhileTutorialRemainsComingSoon()
        {
            yield return LoadMainMenu();
            var controller = Object.FindAnyObjectByType<MainMenuController>();
            ButtonNamed("MultiplayerButton").onClick.Invoke();
            Assert.That(controller.GetComponent<LobbyRoomView>().ConnectionVisible, Is.True);
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("MainMenu"));

            yield return LoadMainMenu();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var bindings = ClientKeybindService.Shared;
            var jump = ClientKeybindService.Entries.Single(entry => entry.Id == "jump");
            var oldPath = bindings.GetEffectivePath(jump);
            const string prefKey = "SmallArena.UI.Keybinds";
            var hadPreference = PlayerPrefs.HasKey(prefKey);
            var savedPreference = PlayerPrefs.GetString(prefKey);
            try
            {
                Assert.That(bindings.TrySetBinding(jump, "<Keyboard>/k", out var error), Is.True, error);
                ButtonNamed("TutorialButton").onClick.Invoke();
                yield return WaitForScene("Arena_MVP");
                var arena = Object.FindAnyObjectByType<TutorialArena>();
                var coach = Object.FindAnyObjectByType<TutorialView>();
                var prompt = coach.GetComponentInChildren<TMP_Text>(true);
                Assert.That(Object.FindAnyObjectByType<OfflineMatchCoordinator>(), Is.Null);
                Assert.That(Object.FindAnyObjectByType<OfflineBotBrain>(), Is.Null);
                Assert.That(Mirror.NetworkClient.active || Mirror.NetworkServer.active, Is.False);
                var menu = Object.FindAnyObjectByType<InGameMenuController>();
                var combat = arena.Player.GetComponent<CombatController>();
                var player = arena.Player.GetComponent<PlayerController>();
                var healthPanel = (RectTransform)Object.FindAnyObjectByType<NetworkHealthHUD>().transform.Find("LocalHealthPanel");
                var staminaRow = healthPanel.Find("Stamina");
                yield return Frames(5);
                var tutorialCard = (RectTransform)coach.GetComponentInChildren<Image>().transform;
                Assert.That(tutorialCard.TransformPoint(tutorialCard.rect.max).y, Is.LessThan(healthPanel.TransformPoint(healthPanel.rect.min).y));
                Assert.That(prompt.text, Does.Contain("look around"));
                var start = arena.Player.position;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.K));
                yield return Frames(5);
                Assert.That(Vector3.ProjectOnPlane(arena.Player.position - start, Vector3.up).magnitude, Is.LessThan(.01f));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(3);
                menu.OpenMenu();
                double pauseTime = Time.timeAsDouble;
                yield return Frames(4);
                Assert.That(Time.timeAsDouble, Is.EqualTo(pauseTime));
                menu.Resume();
                yield return Frames(4);
                InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(45, 0));
                yield return Frames(3);
                Assert.That(prompt.text, Does.Contain("Walk to"));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                for (int i = 0; i < 55 && !prompt.text.Contains("to jump"); i++) yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(4);
                Assert.That(prompt.text, Does.Contain("to jump"));
                menu.OpenMenu();
                Assert.That(bindings.TrySetBinding(jump, "<Keyboard>/l", out error), Is.True, error);
                Assert.That(prompt.text, Does.Contain(bindings.GetDisplayString(jump)));
                menu.Resume();
                yield return Frames(4);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.L));
                yield return Frames(3);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(45);
                Assert.That(prompt.text, Does.Contain("hit it"));

                for (int stage = 0; stage < 5; stage++)
                {
                    Assert.That(Object.FindObjectsByType<Health>().Length, Is.EqualTo(2));
                    Assert.That(Object.FindAnyObjectByType<OfflineBotBrain>(), Is.Null);
                    if (stage > 0)
                    {
                        if (stage == 1)
                        {
                            var missing = WeaponPickup.ActivePickups.Single();
                            Object.Destroy(missing.gameObject);
                            yield return Frames(3);
                            Assert.That(WeaponPickup.ActivePickups.Count, Is.EqualTo(1));
                            yield return new WaitForSecondsRealtime(30.1f);
                            yield return null;
                            Assert.That(prompt.text, Is.EqualTo("Time is up"));
                            Assert.That(staminaRow.gameObject.activeInHierarchy, Is.False);
                            ExhaustTutorialStamina(player);
                            coach.GetComponentsInChildren<Button>().Single(btn => btn.GetComponentInChildren<TMP_Text>().text == "Retry Island").onClick.Invoke();
                            yield return Frames(5);
                            Assert.That(prompt.text, Does.Contain("Island 2/5"));
                            AssertTutorialStaminaRefilled(player, staminaRow);
                        }
                        var pickup = WeaponPickup.ActivePickups.First(item => !item.IsCollected && (stage != 4 || item.Kind == CombatPickupKind.Broom));
                        PlaceTrainingPlayer(arena, pickup.transform.position + (stage == 4 ? Vector3.left * .65f : Vector3.zero));
                        for (var f = 0; f < 10 && arena.Equipped == WeaponKind.Unarmed; f++) yield return new WaitForFixedUpdate();
                        Assert.That(arena.Equipped, Is.Not.EqualTo(WeaponKind.Unarmed), "Tutorial must auto-pickup when walking onto a weapon.");
                        yield return Frames(4);
                    }
                    if (stage == 2)
                    {
                        PlaceTrainingPlayer(arena, arena.Spawn + Vector3.down * 15);
                        yield return Frames(5);
                        Assert.That(Vector3.Distance(arena.Player.position, arena.Spawn), Is.LessThan(.5f));
                        Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Broom));
                    }
                    var target = arena.Target;
                    PlaceTrainingPlayer(arena, target - Vector3.forward * (stage == 1 || stage == 3 ? 2.5f : 1.25f));
                    yield return Frames(5);
                    combat.SubmitAim3D(0, 0, -1);
                    yield return Frames(70);
                    Assert.That(prompt.text, Does.Contain("Island " + (stage + 1) + "/5"));
                    if (stage == 3)
                    {
                        // Fire the rest of the magazine into a clear miss lane. Recoil must not move the exercise.
                        for (int round = 1; round < WeaponProfile.Ranged.Magazine; ++round)
                        {
                            PlaceTrainingPlayer(arena, target - Vector3.forward * 2.5f);
                            combat.SubmitAim3D(0, .1f, -1);
                            yield return Frames(70);
                        }
                        yield return Frames(90);
                        Assert.That(combat.RemainingUses, Is.EqualTo(WeaponProfile.Ranged.Magazine));
                        Assert.That(prompt.text, Does.Contain("Island 4/5"));
                        PlaceTrainingPlayer(arena, target - Vector3.forward * 2.5f);
                        yield return Frames(5);
                    }
                    var dummyHealth = Object.FindObjectsByType<Health>().Single(h => h.transform != arena.Player);
                    Assert.That(dummyHealth.CurrentHealth, Is.EqualTo(dummyHealth.MaxHealth));
                    Assert.That(arena.Target, Is.EqualTo(target));
                    if (stage == 0) ExhaustTutorialStamina(player);
                    if (stage == 1)
                    {
                        Assert.That(combat.TryThrow(0, 0, 1, 2.5f), Is.True);
                        yield return Frames(75);
                        Assert.That(prompt.text, Does.Contain("Island 2/5"));
                        Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Slipper));
                        InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 2 });
                        yield return Frames(60);
                        Assert.That(combat.IsChargingSlipper, Is.True);
                        Assert.That(combat.TryThrow(0, 0, 1, 2.5f), Is.True);
                        InputSystem.QueueStateEvent(mouse, new MouseState());
                    }
                    else
                    {
                        var aim = arena.Target - arena.Player.position;
                        float horizontal = new Vector2(aim.x, aim.z).magnitude;
                        combat.SubmitAim3D(aim.x / horizontal, aim.y / horizontal, aim.z / horizontal, aim.magnitude);
                    }
                    var expectedPrompt = stage == 4 ? "Tutorial Complete" : "Island " + (stage + 2) + "/5";
                    var transitionDeadline = Time.realtimeSinceStartupAsDouble + 5;
                    while (!prompt.text.Contains(expectedPrompt) && Time.realtimeSinceStartupAsDouble < transitionDeadline)
                        yield return null;
                    Assert.That(prompt.text, Does.Contain(expectedPrompt),
                        $"Stage {stage}, last observed prompt: {prompt.text}");
                    if (stage == 0)
                    {
                        yield return null;
                        AssertTutorialStaminaRefilled(player, staminaRow);
                    }
                }
                coach.GetComponentsInChildren<Button>().Single(btn => btn.GetComponentInChildren<TMP_Text>().text == "Replay Tutorial").onClick.Invoke();
                yield return Frames(4);
                Assert.That(prompt.text, Does.Contain("look around"));

                Object.FindAnyObjectByType<InGameMenuController>().LeaveMatch();
                yield return WaitForScene("MainMenu");
                ButtonNamed("SinglePlayerButton").onClick.Invoke();
                yield return WaitForScene("Arena_MVP");
                AssertFreshMatch();
                Assert.That(Object.FindAnyObjectByType<TutorialView>(), Is.Null);
            }
            finally
            {
                Assert.That(bindings.TrySetBinding(jump, oldPath, out var error), Is.True, error);
                Assert.That(PlayerPrefs.HasKey(prefKey), Is.EqualTo(hadPreference));
                Assert.That(PlayerPrefs.GetString(prefKey), Is.EqualTo(savedPreference));
            }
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

        private static IEnumerator Frames(int count)
        {
            while (count-- > 0) yield return null;
        }

        private static void ExhaustTutorialStamina(PlayerController player)
        {
            // The lessons gate sprint input. Seed an exhausted budget to exercise the teleport reset.
            var field = typeof(PlayerController).GetField("stamina", BindingFlags.Instance | BindingFlags.NonPublic);
            var stamina = (SprintStamina)field.GetValue(player);
            stamina.Step(true, 1, 0, 5);
            Assert.That(player.Stamina, Is.Zero);
            Assert.That(player.IsExhausted, Is.True);
        }

        private static void AssertTutorialStaminaRefilled(PlayerController player, Transform row)
        {
            Assert.That(player.Stamina, Is.EqualTo(SprintStamina.Maximum));
            Assert.That(player.IsExhausted, Is.False);
            Assert.That(row.gameObject.activeInHierarchy, Is.True);
            Assert.That(row.Find("Value").GetComponent<TMP_Text>().text, Is.EqualTo("100/100"));
        }

        private static void PlaceTrainingPlayer(TutorialArena arena, Vector3 position)
        {
            var controller = arena.Player.GetComponent<CharacterController>();
            controller.enabled = false;
            arena.Player.position = position;
            controller.enabled = true;
            Physics.SyncTransforms();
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
