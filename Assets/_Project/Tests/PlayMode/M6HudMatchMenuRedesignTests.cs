#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.UI;
using SmallArena.Client.Presentation;
using SmallArena.Input;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Player;
using SmallArena.Protocol;
using SmallArena.Server.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UIDocument = UnityEngine.UIElements.UIDocument;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    /// <summary>UI-05 uses real offline/server state; screenshot states are deterministic local fixtures, not WAN sessions.</summary>
    public sealed class M6HudMatchMenuRedesignTests : LobbyTestFixture
    {
        private OfflineMatchCoordinator offline;
        private NetworkHealthHUD hud;
        private float captureDelta;
        private Keyboard keyboard;
        public override void Setup()
        {
            base.Setup(); captureDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = InputSystem.AddDevice<Keyboard>(); InputSystem.AddDevice<Mouse>();
        }
        public override void TearDown() { Time.captureDeltaTime = captureDelta; base.TearDown(); }
        private IEnumerator Offline()
        {
            TestAccount.Login(ClientAccountRuntime.EnsureForMenu());
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            menu.OnSinglePlayerClicked();
            yield return Until(() => Object.FindAnyObjectByType<OfflineMatchCoordinator>() != null);
            offline = Object.FindAnyObjectByType<OfflineMatchCoordinator>();
            foreach (var actor in offline.Combatants) if (actor.BotBrain != null) actor.BotBrain.enabled = false;
            hud = Object.FindAnyObjectByType<NetworkHealthHUD>();
            // Instance-only custom charge binding exercises gameplay input without touching persisted user overrides.
            var input = offline.Combatants[0].Root.GetComponent<PlayerInputHandler>();
            var actions = (InputActionAsset)typeof(PlayerInputHandler).GetField("ownedActions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(input);
            actions.FindAction("Gameplay/ChargeThrow", true).ApplyBindingOverride("<Keyboard>/k");
            yield return null;
        }
        private void Enter(int stage, bool active = true)
        {
            while (offline.StageIndex < stage)
            {
                if (offline.Phase == MatchLifecyclePhase.Countdown) offline.AdvanceClockForTesting(10.1);
                offline.AdvanceClockForTesting(offline.CurrentStage.DurationSeconds + .1);
            }
            if (active && offline.Phase == MatchLifecyclePhase.Countdown) offline.AdvanceClockForTesting(10.1);
        }
        private void DropWeapon()
        {
            var player = offline.Combatants[0];
            if (!player.Combat.HasEquippedWeapon) return;
            offline.AdvanceClockForTesting(1.1);
            Assert.That(offline.Session.TryThrowWeapon(player.ParticipantId, offline.Session.ByParticipant(player.ParticipantId).LifeId, offline.MatchNow, out _), Is.True);
            offline.AdvanceClockForTesting(1.1);
        }
        [UnityTest] public IEnumerator ActualHealthAndLoadout_UpdateImmediatelyWithoutChangingStageRules()
        {
            yield return Offline(); Enter(4); yield return null;
            var player = offline.Combatants[0]; var presenter = hud.GetComponent<CombatFeedbackPresenter>();
            Assert.That(hud.PlayerName, Is.EqualTo("Player"));
            player.Health.ApplyRuntimeHealth(3, 10, false);
            Assert.That(hud.HealthView.HealthText, Is.EqualTo("HP: 3/10"));
            Assert.That(hud.HealthView.HealthBar.fillRect.GetComponent<Image>().color, Is.EqualTo(PartyUiTheme.SoftCoral));
            foreach (var kind in new[] { CombatPickupKind.DamageBuff, CombatPickupKind.Broom, CombatPickupKind.RangedWeapon })
            {
                DropWeapon(); Assert.That(player.Combat.TryApplyPickup(kind), Is.True); yield return null;
                var expected = kind == CombatPickupKind.DamageBuff ? WeaponIconCatalog.SlipperKey : kind == CombatPickupKind.Broom ? WeaponIconCatalog.BroomKey : WeaponIconCatalog.FishGunKey;
                Assert.That(presenter.ActiveWeaponIconKey, Is.EqualTo(expected));
                Assert.That(hud.DamageText, Is.EqualTo($"Damage: {player.Combat.CurrentDamage} HP"));
                Assert.That(presenter.WeaponText, Does.Contain(player.Combat.RemainingUses + "/" + player.Combat.MaximumUses));
                var icon = hud.transform.Find("Combat feedback/Loadout panel/WeaponIconSlot/WeaponIcon").GetComponent<Image>();
                Assert.That(icon.sprite, Is.EqualTo(WeaponIconCatalog.Load(expected))); Assert.That(icon.preserveAspect, Is.True);
            }
            DropWeapon(); yield return null;
            Assert.That(presenter.ActiveWeaponIconKey, Is.EqualTo(WeaponIconCatalog.FistKey));
            Assert.That(presenter.WeaponText, Is.EqualTo("UNARMED"));
            Assert.That(hud.transform.Find("Combat feedback/Weapon uses").gameObject.activeSelf, Is.False);
            Assert.That(hud.transform.Find("Combat feedback/Cooldown").GetComponent<TMP_Text>().enabled, Is.False);
            player.Health.ResetForStage(); Assert.That(hud.HealthView.HealthText, Is.EqualTo("HP: 10/10"));
        }
        [UnityTest] public IEnumerator Stamina_LocalGameplayOnly_DrainsRecoversAndRebinds()
        {
            yield return Offline();
            var panel = (RectTransform)hud.transform.Find("LocalHealthPanel");
            var row = panel.Find("Stamina");
            Assert.That(row, Is.Not.Null);
            Assert.That(row.gameObject.activeInHierarchy, Is.False, "No sprint during preparation.");
            Enter(0); yield return null; yield return null;
            Assert.That(row.gameObject.activeInHierarchy, Is.True);
            var hp = (RectTransform)hud.HealthView.HealthBar.transform;
            var track = (RectTransform)row.Find("Track");
            var fill = track.Find("Fill").GetComponent<Image>();
            var label = row.Find("Value").GetComponent<TMP_Text>();
            Assert.That(track.rect.width, Is.EqualTo(hp.rect.width).Within(.1f));
            Assert.That(track.rect.height / hp.rect.height, Is.InRange(.55f, .65f));
            Assert.That(track.TransformPoint(track.rect.max).y, Is.LessThan(hp.TransformPoint(hp.rect.min).y));
            Assert.That(row.GetComponentsInChildren<Graphic>().Any(g => g.raycastTarget), Is.False);
            Assert.That(label.text, Is.EqualTo("100/100"));
            Assert.That(fill.color, Is.EqualTo((Color)new Color32(56, 189, 248, 255)));
            Assert.That(row.Find("Lightning").GetComponent<Image>().sprite, Is.Not.Null);

            // Reverse direction on the spawn island so a fall cannot reset the sprint budget.
            Time.captureDeltaTime = .05f;
            var sawAmber = false;
            for (var frame = 0; frame < 180 && !label.text.StartsWith("LOCKED"); frame++)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift, frame % 6 < 3 ? Key.W : Key.S));
                yield return null;
                if (fill.color == PartyUiTheme.GoldenAmber && fill.rectTransform.anchorMax.x < .35f) sawAmber = true;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            Assert.That(sawAmber, Is.True);
            Assert.That(label.text, Is.EqualTo("LOCKED 0/100"));
            Assert.That(fill.color, Is.EqualTo(PartyUiTheme.SoftCoral));
            yield return Until(() => fill.rectTransform.anchorMax.x > .05f && fill.rectTransform.anchorMax.x < .2f);
            Assert.That(label.text, Does.StartWith("LOCKED"));
            yield return Until(() => label.text == "100/100");
            var menu = Object.FindAnyObjectByType<InGameMenuController>();
            menu.OpenMenu(); yield return null;
            Assert.That(row.gameObject.activeInHierarchy, Is.False);
            menu.Resume();
            hud.enabled = false;
            Assert.That(row.gameObject.activeInHierarchy, Is.False);
            hud.enabled = true; yield return null;
            Assert.That(panel.Cast<Transform>().Count(t => t.name == "Stamina"), Is.EqualTo(1));
            Assert.That(row.gameObject.activeInHierarchy, Is.True);
            Assert.That(fill.rectTransform.anchorMax.x, Is.EqualTo(1f));
        }
        [UnityTest] public IEnumerator SlipperCharge_UsesActualSourceAndClearsOnMenuAndStageChange()
        {
            yield return Offline(); Enter(1); yield return null;
            var combat = offline.Combatants[0].Combat; Assert.That(combat.TryApplyPickup(CombatPickupKind.DamageBuff), Is.True);
            Press(keyboard.kKey); Assert.That(combat.BeginSlipperCharge(), Is.True); yield return null;
            var presenter = hud.GetComponent<CombatFeedbackPresenter>();
            Assert.That(presenter.ChargeBarVisible, Is.True); Assert.That(presenter.ChargeFillAmount, Is.EqualTo(combat.ChargeProgress).Within(.02f));
            var menu = Object.FindAnyObjectByType<InGameMenuController>(); menu.OpenMenu(); yield return null;
            Assert.That(presenter.ChargeBarVisible, Is.False); Assert.That(combat.IsChargingSlipper, Is.False);
            Release(keyboard.kKey); menu.Resume(); Enter(2); yield return null;
            Assert.That(presenter.ChargeBarVisible, Is.False); Assert.That(presenter.ActiveWeaponIconKey, Is.EqualTo(WeaponIconCatalog.FistKey));
        }
        [UnityTest] public IEnumerator StageBannerClockAndResults_FollowAuthoritativeFiveIslandLifecycle()
        {
            yield return Offline(); var lifecycle = hud.GetComponent<MatchLifecycleHudView>();
            for (var stage = 0; stage < 5; stage++)
            {
                Assert.That(offline.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown)); yield return null;
                Assert.That(lifecycle.StageBannerVisible, Is.True); Assert.That(lifecycle.StageBannerTitle, Is.EqualTo(offline.StageName));
                Assert.That(lifecycle.StageBannerSubtitle, Does.Contain(offline.StageSubtitle));
                Assert.That(hud.transform.Find("ClockPlate/StageInfo").GetComponent<TMP_Text>().text, Does.Contain((stage + 1) + " / 5"));
                offline.AdvanceClockForTesting(4.1); yield return null;
                Assert.That(lifecycle.StageBannerVisible, Is.False); Assert.That(offline.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
                offline.AdvanceClockForTesting(6.1); yield return null;
                Assert.That(offline.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
                Assert.That(lifecycle.StageBannerVisible, Is.False);
                if (stage == 4)
                {
                    var menu = Object.FindAnyObjectByType<InGameMenuController>();
                    menu.OpenMenu(); menu.OpenSettings();
                    Assert.That(menu.IsSettingsOpen, Is.EqualTo(ClientAccountRuntime.CanCreateAccountView));
                }
                offline.AdvanceClockForTesting(offline.CurrentStage.DurationSeconds + .1); yield return null;
            }
            var result = hud.GetComponent<MatchResultHudView>(); Assert.That(result.IsVisible, Is.True);
            Assert.That(hud.transform.Find("LocalHealthPanel/Stamina").gameObject.activeInHierarchy, Is.False);
            Assert.That(Object.FindAnyObjectByType<InGameMenuController>().IsSettingsOpen, Is.False);
            var table = hud.transform.Find("MatchResultPanel/StandingsCard");
            Assert.That(table.GetComponent<Image>().color, Is.EqualTo(PartyUiTheme.WarmCream));
            for (var i = 0; i < offline.Scores.Count; i++)
            {
                Assert.That(table.Find("StandingRow" + i + "/Cell0").GetComponent<TMP_Text>().text, Is.EqualTo("#" + offline.Scores[i].Rank));
                Assert.That(table.Find("StandingRow" + i + "/Cell5").GetComponent<TMP_Text>().text, Is.EqualTo(offline.Scores[i].Score.ToString()));
            }
            result.ReturnButton.onClick.Invoke(); yield return null;
            yield return Until(() => Object.FindAnyObjectByType<OfflineMatchCoordinator>()?.Phase == MatchLifecyclePhase.Countdown);
            Assert.That(Object.FindObjectsByType<NetworkHealthHUD>().Length, Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator OfflineMenu_SettingsResumeAndLeave_PreserveInputAndNavigation()
        {
            yield return Offline(); Enter(0); yield return null;
            var menu = Object.FindAnyObjectByType<InGameMenuController>(); var view = menu.GetComponent<InGameMenuView>();
            var scale = Time.timeScale; view.OpenButton.onClick.Invoke(); yield return null;
            Assert.That(menu.IsPaused, Is.True); Assert.That(Time.timeScale, Is.EqualTo(scale), "Existing offline menu is a local input gate, not a simulation pause.");
            Assert.That(view.ResumeButton.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("RESUME GAME"));
            Assert.That(view.ResumeButton.colors.normalColor, Is.EqualTo(PartyUiTheme.MeadowGreen));
            Assert.That(view.LeaveButton.colors.normalColor, Is.EqualTo(PartyUiTheme.SoftCoral));
            Assert.That(view.ResultReturnButton.GetComponentInChildren<TMP_Text>().color, Is.EqualTo(PartyUiTheme.DeepOcean));
            view.SettingsButton.onClick.Invoke(); yield return null;
            if (ClientAccountRuntime.CanCreateAccountView)
            {
                Assert.That(menu.IsSettingsOpen, Is.True); menu.GetComponent<SettingsOverlayView>().Close(); yield return null;
                Assert.That(view.PauseVisible, Is.True); Assert.That(menu.IsSettingsOpen, Is.False);
            }
            view.ResumeButton.onClick.Invoke(); Assert.That(menu.IsPaused, Is.False);
            menu.OpenMenu(); view.LeaveButton.onClick.Invoke();
            ConfirmDialogView.Active.ConfirmButton.onClick.Invoke();
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && !MatchSessionNavigation.IsReturning);
            Assert.That(NetworkClient.active || NetworkServer.active, Is.False);
        }
        [UnityTest] public IEnumerator MultiplayerMenu_DoesNotPauseServerAndUsesExistingSettingsReturn()
        {
            yield return Host(); Connect(2); yield return Until(() => server.Room.Count == 2);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke(); yield return Until(() => view.StartButton.interactable);
            view.StartButton.onClick.Invoke(); yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && manager.ClientBaselineReady);
            var menu = Object.FindAnyObjectByType<InGameMenuController>(); var scale = Time.timeScale;
            menu.OpenMenu(); yield return null; Assert.That(menu.IsPaused, Is.True);
            Assert.That(NetworkServer.active, Is.True); Assert.That(Time.timeScale, Is.EqualTo(scale));
            Assert.That(menu.GetComponent<InGameMenuView>().transform.Find("PausePanel/MatchMenuCard/PauseHeader").GetComponent<TMP_Text>().text, Is.EqualTo("MATCH MENU"));
            if (ClientAccountRuntime.CanCreateAccountView) yield return Capture(1920, 1080, "match_menu_multiplayer_1920x1080.png");
            menu.Resume(); Assert.That(menu.IsPaused, Is.False); Assert.That(NetworkServer.active, Is.True);
        }
        [UnityTest] public IEnumerator RepeatedActivation_KeepsOneHudOneMenuAndCenteredCrosshair()
        {
            yield return Offline(); Enter(0); yield return null;
            var presenter = hud.GetComponent<CombatFeedbackPresenter>();
            for (var i = 0; i < 3; i++)
            {
                presenter.enabled = false; yield return null; presenter.enabled = true; yield return null;
                Assert.That(hud.transform.Cast<Transform>().Count(t => t.name == "Combat feedback"), Is.EqualTo(1));
                var crosshair = (RectTransform)hud.transform.Find("Combat feedback/Crosshair");
                Assert.That(crosshair, Is.Not.Null);
                var dot = crosshair.Find("CenterDot");
                Assert.That(dot, Is.Not.Null);
                Assert.That(dot.GetComponent<Image>(), Is.Not.Null);
                Assert.That(dot.GetComponent<Outline>(), Is.Not.Null);
                Assert.That(crosshair.GetComponentsInChildren<Image>(true).All(img => !img.raycastTarget), Is.True);
                Assert.That(hud.transform.Find("ClockPlate/MatchClock").GetComponent<TMP_Text>().fontMaterial.IsKeywordEnabled("OUTLINE_ON"), Is.True);
                Assert.That(crosshair.anchorMin, Is.EqualTo(new Vector2(.5f, .5f))); Assert.That(crosshair.anchoredPosition, Is.EqualTo(Vector2.zero));
                var view = Object.FindAnyObjectByType<InGameMenuView>(); view.EnsureDesignSystem();
                Assert.That(view.transform.Cast<Transform>().Count(t => t.name == "MatchMenuButton"), Is.EqualTo(1));
            }
        }
        [UnityTest] public IEnumerator GraphicalGameplayFixtures_CaptureResponsiveHudMenusAndActualWeaponStates()
        {
            yield return Offline();
            if (!ClientAccountRuntime.CanCreateAccountView)
            { Assert.That(hud, Is.Not.Null); yield break; }
            var lifecycle = hud.GetComponent<MatchLifecycleHudView>();
            yield return Capture(1920, 1080, "hud_stage_transition_1920x1080.png");
            Enter(0); yield return null; yield return Capture(1920, 1080, "hud_unarmed_1920x1080.png");
            var menu = Object.FindAnyObjectByType<InGameMenuController>(); menu.OpenMenu(); yield return null;
            yield return Capture(1920, 1080, "match_menu_offline_1920x1080.png");
            yield return Capture(1280, 720, "match_menu_1280x720.png");
            menu.OpenSettings(); yield return null; yield return null;
            Assert.That(menu.IsSettingsOpen, Is.True); yield return Capture(1920, 1080, "match_settings_1920x1080.png"); menu.GetComponent<SettingsOverlayView>().Close(); menu.Resume();
            Enter(4); yield return null; var player = offline.Combatants[0];
            yield return Capture(1920, 1080, "hud_stage5_1920x1080.png");
            foreach (var kind in new[] { CombatPickupKind.DamageBuff, CombatPickupKind.Broom, CombatPickupKind.RangedWeapon })
            {
                DropWeapon(); Assert.That(player.Combat.TryApplyPickup(kind), Is.True); yield return null;
                var slug = kind == CombatPickupKind.RangedWeapon ? "fishgun" : kind == CombatPickupKind.Broom ? "broom" : "slipper";
                yield return Capture(1920, 1080, "hud_" + slug + "_1920x1080.png");
                if (kind == CombatPickupKind.DamageBuff)
                {
                    Press(keyboard.kKey); Assert.That(player.Combat.BeginSlipperCharge(), Is.True);
                    player.Combat.GetType().GetField("chargeStartedAt", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(player.Combat, Time.timeAsDouble - .75);
                    yield return null; yield return Capture(1920, 1080, "hud_weapon_charge_1920x1080.png"); Release(keyboard.kKey); player.Combat.CancelSlipperCharge();
                }
            }
            offline.AdvanceClockForTesting(1.1); Assert.That(player.Health.TakeDamage(7), Is.True); yield return null;
            yield return Capture(1920, 1080, "hud_low_health_1920x1080.png");
            foreach (var size in new[] { new Vector2Int(1280,720), new Vector2Int(1440,1080), new Vector2Int(2560,1440) })
                yield return Capture(size.x, size.y, $"hud_{size.x}x{size.y}.png");
            offline.AdvanceClockForTesting(offline.CurrentStage.DurationSeconds + .1); yield return null;
            Assert.That(lifecycle.ActiveState.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            yield return Capture(1920, 1080, "match_results_1920x1080.png");

            typeof(SceneNavigation).GetMethod("LoadTutorial", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            yield return Until(() => Object.FindAnyObjectByType<TutorialView>() != null);
            var coach = Object.FindAnyObjectByType<TutorialView>();
            yield return Until(() => coach.GetComponentInChildren<TMP_Text>() != null);
            offline = null;
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var setStep = typeof(TutorialView).GetMethod("SetStep", instance);
            var stepType = setStep.GetParameters()[0].ParameterType;
            setStep.Invoke(coach, new[] { Enum.Parse(stepType, "Sprint") });
            foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(1440, 1080), new Vector2Int(1920, 1080), new Vector2Int(2560, 1440) })
                yield return Capture(size.x, size.y, $"tutorial_sprint_{size.x}x{size.y}.png");

            typeof(TutorialView).GetField("island", instance).SetValue(coach, 1);
            typeof(TutorialView).GetMethod("BeginIsland", instance).Invoke(coach, null);
            yield return null;
            var arena = Object.FindAnyObjectByType<TutorialArena>();
            var combat = arena.Player.GetComponent<CombatController>();
            Assert.That(combat.TryApplyPickup(CombatPickupKind.DamageBuff), Is.True);
            yield return null;
            setStep.Invoke(coach, new[] { Enum.Parse(stepType, "ChargedThrow") });
            yield return null;
            var secondaryButton = Mouse.current.rightButton;
            Press(secondaryButton);
            var feedback = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
            yield return Until(() => feedback.ChargeBarVisible && feedback.ChargeFillAmount > .4f);
            yield return Capture(1280, 720, "tutorial_charge_1280x720.png");
            yield return Capture(1920, 1080, "tutorial_charge_1920x1080.png");
            Release(secondaryButton);
        }
        private IEnumerator Capture(int width, int height, string name)
        {
            var camera = Camera.main; Assert.That(camera, Is.Not.Null);
            var orbit = camera.GetComponent<ThirdPersonCameraController>();
            if (orbit != null && orbit.Target != null) yield return Until(() => Vector3.Distance(camera.transform.position, orbit.Target.position) < 6);
            var capturedHud = Object.FindAnyObjectByType<NetworkHealthHUD>(); Assert.That(capturedHud, Is.Not.Null);
            if (offline != null)
                foreach (var actor in offline.Combatants.Where(a => a.BotBrain != null))
                    actor.Root.transform.position = offline.Combatants[0].Root.transform.position + new Vector3((actor.SlotIndex - 2) * 2.5f, 0, 3 + actor.SlotIndex);
            var uiCameraObject = new GameObject("HudScreenshotUiCamera", typeof(Camera));
            var uiCamera = uiCameraObject.GetComponent<Camera>(); uiCamera.orthographic = true; uiCamera.clearFlags = CameraClearFlags.Depth;
            uiCamera.cullingMask = 1 << 31; uiCamera.nearClipPlane = .1f; uiCamera.farClipPlane = 100;
            var oldMask = camera.cullingMask; camera.cullingMask &= ~(1 << 31);
            var layers = new Dictionary<GameObject, int>();
            var target = new RenderTexture(width, height, 24); target.Create();
            var sceneTarget = new RenderTexture(width, height, 24); sceneTarget.Create();
            var background = new GameObject("GameplayScreenshotBackground", typeof(RectTransform), typeof(Canvas), typeof(RawImage)); background.layer = 31;
            var backgroundCanvas = background.GetComponent<Canvas>(); backgroundCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            backgroundCanvas.worldCamera = uiCamera; backgroundCanvas.planeDistance = 20; backgroundCanvas.sortingOrder = -1000;
            background.GetComponent<RawImage>().texture = sceneTarget; background.GetComponent<RawImage>().raycastTarget = false;
            var previous = RenderTexture.active; var cameraTarget = camera.targetTexture;
            var canvases = Object.FindObjectsByType<Canvas>().Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
            var oldCameras = canvases.Select(c => c.worldCamera).ToArray(); var planes = canvases.Select(c => c.planeDistance).ToArray();
            var uiDocuments = Object.FindObjectsByType<UIDocument>().Where(d => d.panelSettings != null && d.rootVisualElement.visible).ToArray();
            var uiTargets = new List<RenderTexture>(); var oldUiTargets = new List<RenderTexture>(); var overlays = new List<GameObject>();
            Texture2D pixels = null;
            try
            {
                camera.targetTexture = sceneTarget; uiCamera.targetTexture = target;
                foreach (var canvas in canvases)
                {
                    foreach (var node in canvas.GetComponentsInChildren<Transform>(true)) { layers[node.gameObject] = node.gameObject.layer; node.gameObject.layer = 31; }
                    canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = uiCamera; canvas.planeDistance = 10;
                }
                foreach (var document in uiDocuments)
                {
                    var rt = new RenderTexture(width, height, 0); rt.Create(); uiTargets.Add(rt); oldUiTargets.Add(document.panelSettings.targetTexture); document.panelSettings.targetTexture = rt;
                    var go = new GameObject("SettingsScreenshotComposite", typeof(RectTransform), typeof(Canvas), typeof(RawImage)); overlays.Add(go);
                    var canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = uiCamera; canvas.planeDistance = 5; canvas.sortingOrder = 1000;
                    go.layer = 31; var raw = go.GetComponent<RawImage>(); raw.texture = rt; raw.raycastTarget = false;
                    var rect = (RectTransform)go.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
                }
                yield return null; yield return null; Canvas.ForceUpdateCanvases(); yield return new WaitForEndOfFrame();
                var regions = new List<Rect>();
                foreach (var path in new[] { "LocalHealthPanel", "ClockPlate", "Combat feedback/Loadout panel" })
                {
                    var node = capturedHud.transform.Find(path); if (node == null || !node.gameObject.activeInHierarchy) continue;
                    var corners = new Vector3[4]; ((RectTransform)node).GetWorldCorners(corners);
                    var a = uiCamera.WorldToScreenPoint(corners[0]); var b = uiCamera.WorldToScreenPoint(corners[2]);
                    Assert.That(a.x, Is.GreaterThanOrEqualTo(-1), path); Assert.That(b.x, Is.LessThanOrEqualTo(width + 1), path);
                    Assert.That(a.y, Is.GreaterThanOrEqualTo(-1), path); Assert.That(b.y, Is.LessThanOrEqualTo(height + 1), path);
                    var region = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
                    Assert.That(region.Contains(new Vector2(width / 2f, height / 2f)), Is.False, path + " covers aim center");
                    Assert.That(regions.Any(r => r.Overlaps(region)), Is.False, path + " overlaps another HUD region"); regions.Add(region);
                }
                var tutorial = Object.FindAnyObjectByType<TutorialView>();
                if (tutorial != null)
                {
                    var coach = tutorial.GetComponentsInChildren<TMP_Text>().Single(label => label.name == "Tutorial prompt");
                    var card = (RectTransform)coach.transform.parent;
                    var corners = new Vector3[4]; card.GetWorldCorners(corners);
                    var a = uiCamera.WorldToScreenPoint(corners[0]); var b = uiCamera.WorldToScreenPoint(corners[2]);
                    var region = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
                    Assert.That(region.center.x, Is.EqualTo(width / 2f).Within(1));
                    Assert.That(region.xMin, Is.GreaterThanOrEqualTo(0));
                    Assert.That(region.xMax, Is.LessThanOrEqualTo(width));
                    Assert.That(region.yMin, Is.GreaterThanOrEqualTo(0));
                    Assert.That(region.yMax, Is.LessThan(height / 2f));
                    Assert.That(regions.Any(r => r.Overlaps(region)), Is.False, "Tutorial card overlaps combat HUD.");
                    foreach (var label in card.GetComponentsInChildren<TMP_Text>())
                    {
                        label.ForceMeshUpdate();
                        Assert.That(label.isTextOverflowing, Is.False, label.name);
                    }
                }
                foreach (var view in Object.FindObjectsByType<InGameMenuView>())
                {
                    if (!view.PauseVisible) continue;
                    var card = (RectTransform)view.transform.Find("PausePanel/MatchMenuCard"); var corners = new Vector3[4]; card.GetWorldCorners(corners);
                    var a = uiCamera.WorldToScreenPoint(corners[0]); var b = uiCamera.WorldToScreenPoint(corners[2]);
                    Assert.That(a.x, Is.GreaterThanOrEqualTo(0)); Assert.That(b.x, Is.LessThanOrEqualTo(width));
                    Assert.That(a.y, Is.GreaterThanOrEqualTo(0)); Assert.That(b.y, Is.LessThanOrEqualTo(height));
                }
                camera.Render(); uiCamera.Render(); RenderTexture.active = target; pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
                var directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../TestResults/M6HudMatchMenu/screenshots")); Directory.CreateDirectory(directory);
                UiTestPng.WritePng(Path.Combine(directory, name), width, height, pixels.GetPixels32());
            }
            finally
            {
                RenderTexture.active = previous; camera.targetTexture = cameraTarget; camera.cullingMask = oldMask; uiCamera.targetTexture = null;
                foreach (var entry in layers) if (entry.Key != null) entry.Key.layer = entry.Value;
                Object.Destroy(uiCameraObject);
                for (var i = 0; i < canvases.Length; i++) { canvases[i].renderMode = RenderMode.ScreenSpaceOverlay; canvases[i].worldCamera = oldCameras[i]; canvases[i].planeDistance = planes[i]; }
                for (var i = 0; i < uiDocuments.Length; i++) { uiDocuments[i].panelSettings.targetTexture = oldUiTargets[i]; uiTargets[i].Release(); Object.Destroy(uiTargets[i]); Object.Destroy(overlays[i]); }
                Object.Destroy(background); sceneTarget.Release(); Object.Destroy(sceneTarget);
                target.Release(); Object.Destroy(target); if (pixels != null) Object.Destroy(pixels);
            }
        }
    }
}
#endif
