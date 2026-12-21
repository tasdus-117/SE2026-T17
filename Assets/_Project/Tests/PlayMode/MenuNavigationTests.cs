#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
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
            var originalBindings = ClientKeybindService.Entries.Select(bindings.GetEffectivePath).ToArray();
            LoadTutorialBindings(bindings, ClientKeybindService.Entries.Select(entry => entry.DefaultPath).ToArray());
            try
            {
                SetBinding("move_up", "i");
                SetBinding("sprint", "u");
                SetBinding("jump", "k");
                SetBinding("attack", "h");
                SetBinding("throw", "v");
                ButtonNamed("TutorialButton").onClick.Invoke();
                yield return WaitForScene("Arena_MVP");
                var arena = Object.FindAnyObjectByType<TutorialArena>();
                var coach = Object.FindAnyObjectByType<TutorialView>();
                var prompt = TutorialLabel(coach, "Tutorial prompt");
                var status = TutorialLabel(coach, "Tutorial status");
                Assert.That(Object.FindAnyObjectByType<OfflineMatchCoordinator>(), Is.Null);
                Assert.That(Object.FindAnyObjectByType<OfflineBotBrain>(), Is.Null);
                Assert.That(Mirror.NetworkClient.active || Mirror.NetworkServer.active, Is.False);
                Assert.That(Object.FindObjectsByType<Health>().Length, Is.EqualTo(2));
                var menu = Object.FindAnyObjectByType<InGameMenuController>();
                var combat = arena.Player.GetComponent<CombatController>();
                var player = arena.Player.GetComponent<PlayerController>();
                var healthPanel = (RectTransform)Object.FindAnyObjectByType<NetworkHealthHUD>().transform.Find("LocalHealthPanel");
                var staminaRow = healthPanel.Find("Stamina");
                var card = (RectTransform)prompt.transform.parent;
                yield return Frames(5);
                Assert.That(card.anchorMin, Is.EqualTo(new Vector2(.5f, 0)));
                Assert.That(card.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
                Assert.That(card.TransformPoint(card.rect.max).y, Is.LessThan(healthPanel.TransformPoint(healthPanel.rect.min).y));
                Assert.That(prompt.text, Does.Contain("look around"));
                Assert.That(status.text, Does.Contain("Island 1/5"));
                var start = arena.Player.position;
                yield return Keys(keyboard, 5, Key.I, Key.K);
                Assert.That(Vector3.ProjectOnPlane(arena.Player.position - start, Vector3.up).magnitude, Is.LessThan(.01f));
                menu.OpenMenu();
                double pauseTime = Time.timeAsDouble;
                yield return Frames(4);
                Assert.That(Time.timeAsDouble, Is.EqualTo(pauseTime));
                Assert.That(card.gameObject.activeSelf, Is.False);
                menu.Resume();
                yield return Frames(4);
                InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(25, 0));
                yield return WaitForText(prompt, "Walk to");
                Assert.That(prompt.text, Does.Contain(BindingLabel("move_up")));
                Camera.main.GetComponent<ThirdPersonCameraController>().enabled = false;
                AimTrainingCamera(arena, true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.I));
                yield return WaitForText(prompt, "while moving to sprint");
                yield return WaitForText(status, "Release held controls");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(3);
                Assert.That(prompt.text, Does.Contain(BindingLabel("sprint")));

                yield return Keys(keyboard, 15, Key.U);
                Assert.That(player.Stamina, Is.EqualTo(SprintStamina.Maximum));
                yield return Keys(keyboard, 6, Key.I);
                Assert.That(player.Stamina, Is.EqualTo(SprintStamina.Maximum));
                ExhaustTutorialStamina(player);
                yield return Keys(keyboard, 6, Key.I, Key.U);
                Assert.That(player.IsSprinting, Is.False);
                Assert.That(prompt.text, Does.Contain("to sprint"));
                PlaceTrainingPlayer(arena, arena.Spawn + Vector3.down * 15);
                yield return Frames(6);
                Assert.That(prompt.text, Does.Contain("to sprint"), "Teleporting must not count as sprint distance.");
                Assert.That(Vector3.Distance(arena.Player.position, arena.Spawn), Is.LessThan(.5f));
                AssertTutorialStaminaRefilled(player, staminaRow);

                AimTrainingCamera(arena, true);
                yield return Keys(keyboard, 14, Key.I, Key.U);
                yield return WaitForText(prompt, "watch the stamina bar");
                float spent = player.Stamina;
                Assert.That(spent, Is.LessThan(SprintStamina.Maximum));
                yield return Frames(28);
                Assert.That(player.Stamina, Is.EqualTo(spent), "Regeneration has a delay.");
                yield return WaitForText(prompt, "to jump");
                Assert.That(player.Stamina, Is.GreaterThan(spent));
                menu.OpenMenu();
                SetBinding("jump", "l");
                Assert.That(prompt.text, Does.Contain(BindingLabel("jump")));
                menu.Resume();
                yield return Frames(5);
                yield return Keys(keyboard, 3, Key.Space);
                Assert.That(prompt.text, Does.Contain("to jump"));
                yield return Keys(keyboard, 3, Key.L);
                yield return WaitForText(prompt, "to slap");
                yield return Frames(40);
                PlaceForAttack(arena, 1.25f, false);
                yield return Keys(keyboard, 2, Key.H);
                yield return Frames(62);
                Assert.That(prompt.text, Does.Contain("to slap"), "A primary miss must leave the drill open.");
                AimTrainingCamera(arena, true);
                yield return Click(2, 2);
                Assert.That(prompt.text, Does.Contain("to slap"), "Secondary is gated in the primary drill.");
                yield return Keys(keyboard, 2, Key.H);
                yield return WaitForText(prompt, "three times");
                yield return Frames(60);
                yield return Click(2, 18);
                yield return Click(2, 18);
                Assert.That(status.text, Does.Contain("Island 1/5"), "Two secondary slaps are incomplete.");
                yield return Click(2, 18);
                yield return WaitForText(status, "Island 2/5");
                yield return null;
                AssertTutorialStaminaRefilled(player, staminaRow);

                var missing = WeaponPickup.ActivePickups.Single();
                Object.Destroy(missing.gameObject);
                yield return Frames(4);
                Assert.That(WeaponPickup.ActivePickups.Count, Is.EqualTo(1));
                SetTutorialField(coach, "deadline", 0d);
                yield return WaitForText(prompt, "Time is up");
                yield return null;
                Assert.That(staminaRow.gameObject.activeInHierarchy, Is.False);
                ExhaustTutorialStamina(player);
                TutorialButton(coach, "Retry Island").onClick.Invoke();
                yield return WaitForText(status, "Island 2/5");
                yield return Frames(3);
                AssertTutorialStaminaRefilled(player, staminaRow);
                yield return Collect(arena, CombatPickupKind.DamageBuff);
                yield return WaitForText(prompt, "quick-throw");
                Assert.That(prompt.text, Does.Contain(BindingLabel("attack")));
                PlaceForAttack(arena, 1.65f, true);
                yield return Keys(keyboard, 3, Key.V);
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Slipper));
                yield return Keys(keyboard, 2, Key.H);
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Unarmed), "Quick throw must launch and empty the slot.");
                yield return WaitForText(prompt, "Release to throw");
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Slipper));
                yield return Keys(keyboard, 3, Key.H);
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Slipper), "Primary is gated in the charge drill.");
                yield return Click(2, 4);
                yield return Frames(70);
                Assert.That(status.text, Does.Contain("Island 2/5"));
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Slipper));

                SetBinding("charge", "n");
                Assert.That(prompt.text, Does.Contain(BindingLabel("charge")));
                yield return Frames(3);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.N));
                yield return Frames(45);
                Assert.That(combat.IsChargingSlipper, Is.True);
                menu.OpenMenu();
                menu.Resume();
                yield return Frames(5);
                Assert.That(combat.IsChargingSlipper, Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(5);
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Slipper), "Releasing a pre-pause hold cannot launch.");
                yield return Keys(keyboard, 42, Key.N);
                yield return WaitForText(status, "Island 3/5");

                yield return Collect(arena, CombatPickupKind.Broom);
                PlaceTrainingPlayer(arena, arena.Spawn + Vector3.down * 15);
                yield return Frames(6);
                Assert.That(Vector3.Distance(arena.Player.position, arena.Spawn), Is.LessThan(.5f));
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Broom));
                PlaceForAttack(arena, 1.25f, true);
                yield return WaitForText(prompt, "swing the Broom");
                yield return Keys(keyboard, 2, Key.H);
                yield return WaitForText(prompt, "Wait for the Broom");
                yield return Keys(keyboard, 3, Key.V);
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Broom), "Throw is gated during the swing.");
                yield return WaitForText(prompt, "throw the Broom");
                Assert.That(prompt.text, Does.Contain(BindingLabel("throw")));
                yield return Keys(keyboard, 3, Key.G);
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Broom), "The replaced Throw key cannot launch.");
                yield return Keys(keyboard, 2, Key.V);
                Assert.That(arena.Equipped, Is.EqualTo(WeaponKind.Unarmed));
                yield return WaitForText(status, "Island 4/5");

                yield return Collect(arena, CombatPickupKind.RangedWeapon);
                yield return WaitForText(prompt, "hold");
                var dummyHealth = Object.FindObjectsByType<Health>().Single(h => h.transform != arena.Player);
                var target = arena.Target;
                PlaceForAttack(arena, 2.5f, false);
                var nearlyEmpty = CombatLoadout.Empty.Pickup(CombatPickupKind.RangedWeapon, true);
                while (nearlyEmpty.RemainingUses > 2) nearlyEmpty = nearlyEmpty.Consume();
                typeof(CombatController).GetMethod("SetLoadout", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(combat, new object[] { nearlyEmpty });
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H));
                yield return Frames(4);
                Assert.That(combat.RemainingUses, Is.EqualTo(1), "An accepted miss still spends ammo.");
                var recoveryDeadline = Time.realtimeSinceStartupAsDouble + 5;
                while (combat.RemainingUses < WeaponProfile.Ranged.Magazine && Time.realtimeSinceStartupAsDouble < recoveryDeadline)
                    yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(3);
                Assert.That(combat.RemainingUses, Is.EqualTo(WeaponProfile.Ranged.Magazine), "The empty practice FishGun is replaced.");
                Assert.That(status.text, Does.Contain("Island 4/5"));
                Assert.That(dummyHealth.CurrentHealth, Is.EqualTo(dummyHealth.MaxHealth));
                Assert.That(arena.Target, Is.EqualTo(target));

                PlaceForAttack(arena, 3.2f, true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H));
                for (var f = 0; f < 6 && combat.RemainingUses == WeaponProfile.Ranged.Magazine; f++) yield return null;
                Assert.That(combat.RemainingUses, Is.LessThan(WeaponProfile.Ranged.Magazine));
                menu.OpenMenu();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(3);
                menu.Resume();
                yield return Frames(75);
                Assert.That(status.text, Does.Contain("Island 4/5"), "A shot launched before pause cannot finish the drill on resume.");
                PlaceForAttack(arena, 2.5f, true);
                yield return Keys(keyboard, 2, Key.H);
                yield return WaitForText(status, "Island 5/5");

                foreach (var pickup in new[] { CombatPickupKind.Broom, CombatPickupKind.DamageBuff, CombatPickupKind.RangedWeapon })
                {
                    yield return Collect(arena, pickup);
                    if (pickup == CombatPickupKind.Broom)
                    {
                        PlaceForAttack(arena, 1.25f, true);
                        yield return WaitForText(prompt, "swing the Broom");
                        yield return Keys(keyboard, 2, Key.H);
                    }
                    else if (pickup == CombatPickupKind.DamageBuff)
                    {
                        PlaceForAttack(arena, 1.65f, true);
                        yield return WaitForText(prompt, "Release to throw");
                        yield return Keys(keyboard, 42, Key.N);
                    }
                    else
                    {
                        PlaceForAttack(arena, 2.5f, true);
                        yield return WaitForText(prompt, "crosshair");
                        yield return Keys(keyboard, 2, Key.H);
                    }
                    yield return WaitForText(prompt, "Tutorial Complete");
                    TutorialButton(coach, "Replay Tutorial").onClick.Invoke();
                    yield return WaitForText(prompt, "look around");
                    if (pickup == CombatPickupKind.RangedWeapon) break;
                    SetTutorialField(coach, "island", 4);
                    typeof(TutorialView).GetMethod("BeginIsland", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(coach, null);
                    yield return WaitForText(status, "Island 5/5");
                }

                menu.LeaveMatch();
                yield return WaitForScene("MainMenu");
                ButtonNamed("SinglePlayerButton").onClick.Invoke();
                yield return WaitForScene("Arena_MVP");
                AssertFreshMatch();
                Assert.That(Object.FindAnyObjectByType<TutorialView>(), Is.Null);
            }
            finally { LoadTutorialBindings(bindings, originalBindings); }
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
            // Seed exhaustion so the drill can test lockout independently of the sprint required to advance.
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

        private static TMP_Text TutorialLabel(TutorialView coach, string name) =>
            coach.GetComponentsInChildren<TMP_Text>(true).Single(label => label.name == name);

        private static Button TutorialButton(TutorialView coach, string text) =>
            coach.GetComponentsInChildren<Button>().Single(button => button.GetComponentInChildren<TMP_Text>().text == text);

        private static IEnumerator WaitForText(TMP_Text label, string text)
        {
            for (var frame = 0; frame < 360 && !label.text.Contains(text); frame++) yield return null;
            Assert.That(label.text, Does.Contain(text));
        }

        private static void SetTutorialField(TutorialView coach, string field, object value) =>
            typeof(TutorialView).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(coach, value);

        private static void SetBinding(string id, string key)
        {
            var entry = ClientKeybindService.Entries.Single(binding => binding.Id == id);
            Assert.That(ClientKeybindService.Shared.TrySetBinding(entry, "<Keyboard>/" + key, out var error), Is.True, error);
        }

        private static string BindingLabel(string id) => ClientKeybindService.Shared.GetDisplayString(
            ClientKeybindService.Entries.Single(binding => binding.Id == id));

        private static void LoadTutorialBindings(ClientKeybindService service, string[] paths) =>
            typeof(ClientKeybindService).GetMethod("LoadProfile", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(service, new object[] { paths });

        private static IEnumerator Keys(Keyboard keyboard, int frames, params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            yield return Frames(frames);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return Frames(3);
        }

        private IEnumerator Click(ushort button, int frames)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = button });
            yield return Frames(1);
            InputSystem.QueueStateEvent(mouse, new MouseState());
            yield return Frames(frames);
        }

        private static IEnumerator Collect(TutorialArena arena, CombatPickupKind kind)
        {
            var pickup = WeaponPickup.ActivePickups.Single(item => !item.IsCollected && item.Kind == kind);
            PlaceTrainingPlayer(arena, pickup.transform.position);
            for (var frame = 0; frame < 20 && arena.Equipped == WeaponKind.Unarmed; frame++) yield return null;
            Assert.That(arena.Equipped, Is.EqualTo(WeaponProfile.KindOf(kind)));
            yield return Frames(5);
        }

        private static void PlaceForAttack(TutorialArena arena, float distance, bool hit)
        {
            PlaceTrainingPlayer(arena, arena.Target - Vector3.forward * distance);
            AimTrainingCamera(arena, hit);
        }

        private static void AimTrainingCamera(TutorialArena arena, bool hit)
        {
            var camera = Camera.main.transform;
            var chest = arena.Player.position + Vector3.up * .25f;
            var direction = hit ? Vector3.forward : Vector3.back;
            camera.SetPositionAndRotation(chest - direction * 3, Quaternion.LookRotation(direction));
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
