#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Core;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Player;
using SmallArena.Protocol;
using SmallArena.Server.Combat;
using SmallArena.Server.Sessions;
using SmallArena.Server.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class SlapComboAndHandsTests : InputTestFixture
    {
        private Scene arena;
        private Keyboard keyboard;
        private Mouse mouse;
        private GameManager manager;
        private OfflineMatchCoordinator coordinator;
        private GameObject player;
        private CombatController playerCombat;
        private float previousCaptureDeltaTime;

        public override void Setup()
        {
            base.Setup();
            previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
        }

        [UnityTearDown]
        public IEnumerator UnloadArena()
        {
            if (arena.IsValid() && arena.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("SlapComboAndHandsTests Cleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(arena);
            }
        }

        public override void TearDown()
        {
            Time.captureDeltaTime = previousCaptureDeltaTime;
            base.TearDown();
        }

        private IEnumerator LoadOfflineMatch(bool freezeBots = true)
        {
            yield return SceneManager.LoadSceneAsync("Arena_MVP", LoadSceneMode.Single);
            arena = SceneManager.GetActiveScene();
            yield return null;
            manager = Object.FindAnyObjectByType<GameManager>();
            coordinator = manager.OfflineCoordinator;
            Assert.That(coordinator, Is.Not.Null);
            player = coordinator.Combatants[0].Root;
            playerCombat = coordinator.Combatants[0].Combat;
            if (freezeBots)
                foreach (var c in coordinator.Combatants)
                    if (c.BotBrain != null) c.BotBrain.enabled = false;
        }

        private void EnterOfflineStage(int targetStage)
        {
            var guard = 0;
            while (coordinator.StageIndex < targetStage && guard++ < 20)
            {
                if (coordinator.Phase == MatchLifecyclePhase.Countdown)
                    coordinator.AdvanceClockForTesting(10.5);
                else if (coordinator.Phase == MatchLifecyclePhase.InProgress)
                    coordinator.AdvanceClockForTesting(coordinator.DisplayClock + 1.0);
            }
            Assert.That(coordinator.StageIndex, Is.EqualTo(targetStage));
        }

        private static void Teleport(GameObject root, Vector3 position)
        {
            var cc = root.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            root.transform.position = position;
            if (cc != null) cc.enabled = true;
            Physics.SyncTransforms();
        }

        private static void ClearObstaclesAround(Vector3 center, float radius)
        {
            foreach (var col in Physics.OverlapSphere(center, radius, 1 << 6, QueryTriggerInteraction.Ignore))
                if (col != null && col.name != "ArenaFloor" && !col.name.Contains("Terrain") && !col.name.Contains("Floor"))
                    col.gameObject.SetActive(false);
            Physics.SyncTransforms();
        }

        private void ParkUnusedBots(params int[] activeSlots)
        {
            var slot = 0;
            for (var i = 1; i < coordinator.Combatants.Count; i++)
            {
                if (Array.IndexOf(activeSlots, i) >= 0) continue;
                // Authored Island-0 diagonal pads (±6, -6): >3m cliff margin, flat footing, >7.6m behind the attacker.
                var x = slot++ % 2 == 0 ? 6f : -6f;
                const float z = -6f;
                var y = (float)ArenaTerrain.Height(x, z) + 1.05f;
                Teleport(coordinator.Combatants[i].Root, new Vector3(x, y, z));
            }
        }

        [UnityTest]
        public IEnumerator Offline_FocusLossResetsSlapChain() => OfflineInputReset(true);

        [Test]
        public void SlapArc_ContactLiesOnRoundedCapsuleCap()
        {
            var attacker = new GameObject("Slap cap attacker");
            var victim = new GameObject("Slap cap victim");
            try
            {
                victim.layer = 8;
                victim.transform.position = new Vector3(1000, 1, 1001.5f);
                var body = victim.AddComponent<CharacterController>();
                body.height = 2;
                body.radius = .5f;
                Physics.SyncTransforms();
                var contacts = new List<MeleeHitGeometry.SlapArcContact>();
                MeleeHitGeometry.ResolveSlapArc(attacker.transform, new Vector3(1000, 1.95f, 1000), Vector3.forward,
                    SlapComboStep.LeftSlap, 1.8f, 1 << 8, contacts, out _, out _);
                Assert.That(contacts.Count, Is.EqualTo(1));
                Assert.That(Vector3.Distance(contacts[0].Point, new Vector3(1000, 1.5f, 1001.5f)),
                    Is.EqualTo(.5f).Within(.001f), "Contact must lie on the spherical cap, not its bounding cylinder.");
            }
            finally { Object.DestroyImmediate(attacker); Object.DestroyImmediate(victim); }
        }

        [UnityTest]
        public IEnumerator Offline_MenuResetsSlapChain() => OfflineInputReset(false);

        [UnityTest]
        public IEnumerator DoubleClapHandsMeetAtAuthoritativeContact()
        {
            var actor = new GameObject("Clap contact actor");
            var source = actor.AddComponent<PresentationCombatSource>();
            source.EquippedKind = WeaponKind.Unarmed;
            source.EquippedWeapon = WeaponMode.Melee;
            source.HasEquippedWeapon = false;
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            try
            {
                yield return null;
                var visual = model.GetComponent<BeanVisual>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(BeanVisual).GetMethod("ObserveAction", flags).Invoke(visual, new object[] { new AttackExecutedEvent {
                    Kind = WeaponKind.Unarmed, Weapon = WeaponMode.Melee, ComboStep = SlapComboStep.DoubleClap,
                    Sequence = 1, ServerTime = Time.timeAsDouble, ContactAt = Time.timeAsDouble + .10 } });
                typeof(BeanVisual).GetField("actionStarted", flags).SetValue(visual, Time.timeAsDouble - .10);
                typeof(BeanVisual).GetMethod("UpdateSlapHands", flags).Invoke(visual, new object[] { true });
                var left = model.transform.Find("LeftSlapHand");
                var right = model.transform.Find("RightSlapHand");
                Assert.That(Vector3.Distance(left.localPosition, right.localPosition), Is.LessThan(.3f),
                    "Both hands must close at the damage boundary, rather than starting their inward swing then.");
            }
            finally { Object.Destroy(actor); }
        }

        private IEnumerator OfflineInputReset(bool focusLoss)
        {
            yield return LoadOfflineMatch();
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            var steps = new List<SlapComboStep>();
            Action<AttackExecutedEvent> observe = value => steps.Add(value.ComboStep);
            playerCombat.AttackExecuted += observe;
            try
            {
                playerCombat.SubmitSecondarySlap(0, 0, 1);
                coordinator.AdvanceClockForTesting(.25);
                playerCombat.SubmitSecondarySlap(0, 0, 1);
                Assert.That(steps, Is.EqualTo(new[] { SlapComboStep.LeftSlap, SlapComboStep.RightSlap }));
                var input = player.GetComponent<PlayerInputHandler>();
                if (focusLoss)
                {
                    input.SendMessage("OnApplicationFocus", false);
                    input.SendMessage("OnApplicationFocus", true);
                }
                else { input.SetMenuInputBlocked(true); input.SetMenuInputBlocked(false); }
                coordinator.AdvanceClockForTesting(.25);
                yield return null;
                playerCombat.SubmitSecondarySlap(0, 0, 1);
                Assert.That(steps.Last(), Is.EqualTo(SlapComboStep.LeftSlap), "Input invalidation must restart the authoritative chain.");
                Assert.That(steps.Count, Is.EqualTo(3));
            }
            finally { playerCombat.AttackExecuted -= observe; }
        }

        [UnityTest]
        public IEnumerator Offline_SessionBoundLastBroomUseKeepsCapturedDamage()
        {
            yield return LoadOfflineMatch();
            EnterOfflineStage(4);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            var victim = coordinator.Combatants[1];
            var y = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            ClearObstaclesAround(Vector3.zero, 10);
            ParkUnusedBots(1);
            Teleport(player, new Vector3(0, y, -1.2f));
            Teleport(victim.Root, new Vector3(0, y, 0));
            victim.Root.transform.rotation = Quaternion.LookRotation(Vector3.right);
            Assert.That(playerCombat.TryRecoverWeapon(new CombatWeaponDrop(CombatPickupKind.Broom, 0, 1, 0)), Is.True);
            playerCombat.SubmitAim(0, 1);
            Assert.That(playerCombat.RemainingUses, Is.Zero);
            for (var i = 0; i < 20; i++) yield return new WaitForFixedUpdate();
            Assert.That(victim.Health.CurrentHealth, Is.EqualTo(8), "Spending the last use must not reduce accepted broom damage.");
        }

        [UnityTest]
        public IEnumerator GiantSlapHands_ShowStrictlyOnStagesZeroAndFourUnarmed_LayerZeroNoPhysics()
        {
            var actor = new GameObject("SlapHandsActor");
            var source = actor.AddComponent<PresentationCombatSource>();
            source.EquippedWeapon = WeaponMode.Melee;
            source.EquippedKind = WeaponKind.Unarmed;
            source.HasEquippedWeapon = false;
            source.StageIndex = 0;
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            try
            {
                yield return null;
                var visual = model.GetComponent<BeanVisual>();
                Assert.That(visual.SlapHandsVisible, Is.True, "Stage 0 Unarmed must display giant slap hands.");

                var leftHand = model.transform.Find("LeftSlapHand");
                var rightHand = model.transform.Find("RightSlapHand");
                Assert.That(leftHand, Is.Not.Null);
                Assert.That(rightHand, Is.Not.Null);

                foreach (var hand in new[] { leftHand, rightHand })
                {
                    Assert.That(hand.gameObject.layer, Is.EqualTo(0), "Giant hand root must be Layer 0.");
                    foreach (var t in hand.GetComponentsInChildren<Transform>(true))
                        Assert.That(t.gameObject.layer, Is.EqualTo(0), $"Giant hand part {t.name} must be Layer 0.");
                    Assert.That(hand.GetComponentsInChildren<Collider>(true), Is.Empty, "Giant hands must have 0 Colliders.");
                    Assert.That(hand.GetComponentsInChildren<Rigidbody>(true), Is.Empty, "Giant hands must have 0 Rigidbodies.");
                }

                // Stages 1..3 hide giant hands even when Unarmed.
                for (var stage = 1; stage <= 3; stage++)
                {
                    source.StageIndex = stage;
                    yield return null;
                    Assert.That(visual.SlapHandsVisible, Is.False, $"Stage {stage} must hide giant slap hands.");
                }

                // Stage 4 Unarmed shows giant hands again.
                source.StageIndex = 4;
                yield return null;
                Assert.That(visual.SlapHandsVisible, Is.True, "Stage 4 Unarmed must show giant slap hands.");

                // Equipping any weapon on Stage 4 hides giant hands immediately.
                foreach (var weapon in new[] { WeaponKind.Slipper, WeaponKind.Broom, WeaponKind.FishGun })
                {
                    source.EquippedKind = weapon;
                    source.EquippedWeapon = weapon == WeaponKind.FishGun ? WeaponMode.Ranged : WeaponMode.Melee;
                    source.HasEquippedWeapon = true;
                    yield return null;
                    Assert.That(visual.SlapHandsVisible, Is.False, $"Equipping {weapon} on Stage 4 must hide giant slap hands.");
                }

                // Returning to Unarmed restores giant hands.
                source.EquippedKind = WeaponKind.Unarmed;
                source.EquippedWeapon = WeaponMode.Melee;
                source.HasEquippedWeapon = false;
                yield return null;
                Assert.That(visual.SlapHandsVisible, Is.True);
            }
            finally { Object.Destroy(actor); }
        }

        [UnityTest]
        public IEnumerator Offline_LayerSixObstacleBlocksSlap_AndThreeHitComboAppliesLightThenStrongKnockback()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            Assert.That(coordinator.StageIndex, Is.EqualTo(0));
            Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));

            var bot1 = coordinator.Combatants[1];
            bot1.BotBrain.enabled = false;
            var hitMove = bot1.Root.GetComponent<OfflineHitMovement>();
            if (hitMove != null) { hitMove.enabled = true; hitMove.SetGameplayAllowed(true); }

            var centerY = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            ClearObstaclesAround(Vector3.zero, 10f);
            ParkUnusedBots(1);
            Teleport(player, new Vector3(0f, centerY, -1.2f));
            Teleport(bot1.Root, new Vector3(0f, centerY, 0f));
            bot1.Root.transform.rotation = Quaternion.LookRotation(Vector3.forward); // Facing away -> Body hits (1 / 1 / 2 DMG).

            // 1) Layer-6 obstacle between attacker and victim must block the slap completely.
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.layer = 6;
            wall.transform.position = new Vector3(0f, centerY, -0.6f);
            wall.transform.localScale = new Vector3(3f, 3f, 0.2f);
            Physics.SyncTransforms();
            try
            {
                AttackExecutedEvent observed = default;
                Action<AttackExecutedEvent> capture = e => observed = e;
                playerCombat.ImpactConfirmed += capture;
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                yield return null;
                playerCombat.ImpactConfirmed -= capture;
                Assert.That(bot1.Health.CurrentHealth, Is.EqualTo(10), "Layer-6 rock/wall must block slap damage.");
                Assert.That(observed.Outcome, Is.EqualTo(HitOutcome.BlockedByObstacle));
            }
            finally { Object.Destroy(wall); }
            yield return null;
            Physics.SyncTransforms();

            // Wait out chain window so we start a clean 3-hit combo.
            coordinator.AdvanceClockForTesting(0.6);
            yield return null;

            var events = new List<AttackExecutedEvent>();
            Action<AttackExecutedEvent> onImpact = e => events.Add(e);
            playerCombat.ImpactConfirmed += onImpact;
            try
            {
                // Hit 1 (LeftSlap): 1 DMG + light knockback.
                var z0 = bot1.Root.transform.position.z;
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                for (var i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
                var lightDisp = bot1.Root.transform.position.z - z0;
                Assert.That(bot1.Health.CurrentHealth, Is.EqualTo(9), "Hit 1 body slap must deal 1 damage.");
                Assert.That(lightDisp, Is.GreaterThan(0.20f).And.LessThan(0.95f), "Hit 1 must apply light knockback.");

                // Re-close distance within rhythmic window (~0.25s) and fire Hit 2 (RightSlap): 1 DMG + light knockback.
                Teleport(player, bot1.Root.transform.position - Vector3.forward * 1.15f);
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                for (var i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
                Assert.That(bot1.Health.CurrentHealth, Is.EqualTo(8), "Hit 2 body slap must deal 1 damage.");

                // Re-close distance within 1.0s total span and fire Hit 3 (DoubleClap): 2 DMG + strong knockback!
                Teleport(player, bot1.Root.transform.position - Vector3.forward * 1.15f);
                var zBeforeClap = bot1.Root.transform.position.z;
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                // Wait for 0.10s DoubleClap windup + 0.38s strong knockback motion.
                for (var i = 0; i < 35; i++) yield return new WaitForFixedUpdate();
                var strongDisp = bot1.Root.transform.position.z - zBeforeClap;

                Assert.That(bot1.Health.CurrentHealth, Is.EqualTo(6), "Hit 3 DoubleClap body hit must deal 2 damage (8 -> 6).");
                Assert.That(strongDisp, Is.GreaterThan(lightDisp * 2.5f), "Hit 3 DoubleClap knockback must significantly exceed Hit 1 light knockback.");
                Assert.That(strongDisp, Is.GreaterThan(2.0f), "Strong knockback must travel >2m to knock edge targets into void.");
                Assert.That(events.Select(e => e.ComboStep).ToArray(), Is.EqualTo(new[]
                {
                    SlapComboStep.RightSlap, SlapComboStep.LeftSlap, SlapComboStep.DoubleClap
                }));
            }
            finally { playerCombat.ImpactConfirmed -= onImpact; }
        }

        [UnityTest]
        public IEnumerator StageFour_RmbSlipperChargeThrow_HasZeroConflictWithSlapCombo()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            EnterOfflineStage(4);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;

            Assert.That(playerCombat.TryApplyPickup(CombatPickupKind.DamageBuff), Is.True);
            Assert.That(playerCombat.EquippedKind, Is.EqualTo(WeaponKind.Slipper));
            var visual = player.GetComponentInChildren<BeanVisual>();
            yield return null;
            Assert.That(visual.SlapHandsVisible, Is.False, "Giant hands must hide when Slipper is equipped on Stage 4.");

            // Hold RMB -> Slipper ChargeThrow must activate and throw cleanly on release, never firing slap combo.
            var launched = new List<AttackExecutedEvent>();
            Action<AttackExecutedEvent> onAttack = e => launched.Add(e);
            playerCombat.AttackExecuted += onAttack;
            try
            {
                Press(mouse.rightButton);
                yield return null;
                yield return new WaitForSeconds(0.35f);
                Assert.That(playerCombat.IsChargingSlipper, Is.True, "RMB on Stage 4 with Slipper must drive ChargeThrow.");
                Assert.That(playerCombat.ChargeProgress, Is.GreaterThan(0.15f));
                Release(mouse.rightButton);
                yield return null;

                Assert.That(launched.Count, Is.EqualTo(1));
                Assert.That(launched[0].IsThrow, Is.True);
                Assert.That(launched[0].Kind, Is.EqualTo(WeaponKind.Slipper));
                Assert.That(launched[0].ComboStep, Is.EqualTo(SlapComboStep.None));
                Assert.That(playerCombat.EquippedKind, Is.EqualTo(WeaponKind.Unarmed));
                yield return null;
                Assert.That(visual.SlapHandsVisible, Is.True, "Giant hands must return after throwing Slipper on Stage 4.");
            }
            finally { playerCombat.AttackExecuted -= onAttack; }
        }

        [UnityTest]
        public IEnumerator OfflineBots_ShowGiantHandsAndExecuteGenuineSlapComboOnStageZero()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            Assert.That(coordinator.StageIndex, Is.EqualTo(0));

            // Every unarmed bot on Stage 0 displays giant slap hands.
            for (var i = 1; i < coordinator.Combatants.Count; i++)
            {
                var visual = coordinator.Combatants[i].Root.GetComponentInChildren<BeanVisual>();
                Assert.That(visual, Is.Not.Null);
                Assert.That(visual.SlapHandsVisible, Is.True, $"Bot {i} must show giant slap hands on Stage 0.");
            }

            // Place Bot 1 right next to frozen Bot 2 and verify Bot 1 executes genuine ComboStep slaps via CombatController.
            var bot1 = coordinator.Combatants[1];
            var bot2 = coordinator.Combatants[2];
            coordinator.Combatants[3].BotBrain.enabled = false;
            bot2.BotBrain.enabled = false;
            var centerY = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            ClearObstaclesAround(Vector3.zero, 10f);
            Teleport(player, new Vector3(0f, centerY, -8f));
            Teleport(coordinator.Combatants[3].Root, new Vector3(8f, centerY, 0f));
            Teleport(bot1.Root, new Vector3(0f, centerY, -1.2f));
            Teleport(bot2.Root, new Vector3(0f, centerY, 0f));

            var botSteps = new List<SlapComboStep>();
            Action<AttackExecutedEvent> onBotAttack = e => { if (e.ComboStep != SlapComboStep.None) botSteps.Add(e.ComboStep); };
            bot1.Combat.AttackExecuted += onBotAttack;
            try
            {
                bot1.BotBrain.enabled = true;
                for (var step = 0; step < 120 && !botSteps.Contains(SlapComboStep.DoubleClap); step++)
                {
                    if (Vector3.Distance(bot1.Root.transform.position, bot2.Root.transform.position) > 1.5f)
                        Teleport(bot2.Root, bot1.Root.transform.position + bot1.Root.transform.forward * 1.15f);
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(botSteps, Does.Contain(SlapComboStep.LeftSlap));
                Assert.That(botSteps, Does.Contain(SlapComboStep.DoubleClap), "Offline bot must execute genuine 3-hit slap combo via CombatController.");
            }
            finally { bot1.Combat.AttackExecuted -= onBotAttack; }
        }

        [UnityTest]
        public IEnumerator Offline_LayerSixObstacleBlocksBehindTarget_WhileUnobstructedFrontTargetStillTakesHit()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;

            var blockedBot = coordinator.Combatants[1];
            var frontBot = coordinator.Combatants[2];
            ParkUnusedBots(1, 2);

            var centerY = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            ClearObstaclesAround(Vector3.zero, 10f);
            Teleport(player, new Vector3(0f, centerY, -1.2f));
            Teleport(blockedBot.Root, new Vector3(0f, centerY, 0f));
            Teleport(frontBot.Root, new Vector3(-0.35f, centerY, -0.95f));
            blockedBot.Root.transform.rotation = Quaternion.LookRotation(Vector3.forward);
            frontBot.Root.transform.rotation = Quaternion.LookRotation(Vector3.forward);

            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.layer = 6;
            wall.transform.position = new Vector3(0f, centerY, -0.55f);
            wall.transform.localScale = new Vector3(3f, 3f, 0.2f);
            Physics.SyncTransforms();
            try
            {
                AttackExecutedEvent observed = default;
                Action<AttackExecutedEvent> capture = e => observed = e;
                playerCombat.ImpactConfirmed += capture;
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                yield return null;
                playerCombat.ImpactConfirmed -= capture;

                Assert.That(blockedBot.Health.CurrentHealth, Is.EqualTo(10), "Target behind Layer-6 wall must remain protected.");
                Assert.That(frontBot.Health.CurrentHealth, Is.EqualTo(9), "Unobstructed target in front of wall must take slap damage.");
                Assert.That(observed.Outcome, Is.EqualTo(HitOutcome.Normal));
            }
            finally { Object.Destroy(wall); }
        }

        [UnityTest]
        public IEnumerator Offline_RmbSlapCombo_SpendsFiveFiveTenStamina_RejectsWhenLowOrExhausted_AndEnforcesFinisherCooldown()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;

            var controller = player.GetComponent<PlayerController>();
            Assert.That(controller.Stamina, Is.EqualTo(50f).Within(0.01f));

            var steps = new List<SlapComboStep>();
            Action<AttackExecutedEvent> capture = e => steps.Add(e.ComboStep);
            playerCombat.AttackExecuted += capture;
            try
            {
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                Assert.That(steps.Count, Is.EqualTo(1));
                Assert.That(steps[0], Is.EqualTo(SlapComboStep.LeftSlap));
                Assert.That(controller.Stamina, Is.EqualTo(45f).Within(0.01f));

                coordinator.AdvanceClockForTesting(0.25);
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                Assert.That(steps.Count, Is.EqualTo(2));
                Assert.That(steps[1], Is.EqualTo(SlapComboStep.RightSlap));
                Assert.That(controller.Stamina, Is.EqualTo(40f).Within(0.01f));

                coordinator.AdvanceClockForTesting(0.25);
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                Assert.That(steps.Count, Is.EqualTo(3));
                Assert.That(steps[2], Is.EqualTo(SlapComboStep.DoubleClap));
                Assert.That(controller.Stamina, Is.EqualTo(30f).Within(0.01f));

                // Finisher recovery must block RMB past old 0.85s until 1.80s elapses.
                coordinator.AdvanceClockForTesting(1.20);
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                Assert.That(steps.Count, Is.EqualTo(3), "RMB must remain blocked before 1.80s finisher recovery.");
                Assert.That(controller.Stamina, Is.EqualTo(30f).Within(0.01f));

                coordinator.AdvanceClockForTesting(0.65);
                Assert.That(controller.TrySpendStamina(11), Is.True); // 30 -> 19
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f); // 19 -> 14
                Assert.That(steps.Count, Is.EqualTo(4));
                Assert.That(steps[3], Is.EqualTo(SlapComboStep.LeftSlap));
                Assert.That(controller.Stamina, Is.EqualTo(14f).Within(0.01f));

                coordinator.AdvanceClockForTesting(0.25);
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f); // 14 -> 9
                Assert.That(steps.Count, Is.EqualTo(5));
                Assert.That(steps[4], Is.EqualTo(SlapComboStep.RightSlap));
                Assert.That(controller.Stamina, Is.EqualTo(9f).Within(0.01f));

                // Hit 3 (cost 10) rejected when stamina is 9 without advancing combo or spending stamina.
                coordinator.AdvanceClockForTesting(0.25);
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                Assert.That(steps.Count, Is.EqualTo(5), "DoubleClap must be rejected when stamina < 10.");
                Assert.That(controller.Stamina, Is.EqualTo(9f).Within(0.01f));

                // Exhausted player cannot RMB, but LMB remains free (0 stamina).
                Assert.That(controller.TrySpendStamina(9), Is.True);
                Assert.That(controller.IsExhausted, Is.True);
                playerCombat.SubmitSecondarySlap(0f, 0f, 1f);
                Assert.That(steps.Count, Is.EqualTo(5), "RMB must be rejected while exhausted.");

                playerCombat.SubmitAim(0f, 1f);
                Assert.That(steps.Count, Is.EqualTo(6), "LMB must succeed with 0 stamina cost even while exhausted.");
                Assert.That(controller.Stamina, Is.Zero);
                Assert.That(controller.IsExhausted, Is.True);
            }
            finally { playerCombat.AttackExecuted -= capture; }
        }
    }

    public sealed class OnlineSlapComboTests : LobbyTestFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private NetworkHealth shooter, target;
        private readonly List<AttackExecutedEvent> confirmedEvents = new List<AttackExecutedEvent>();
        private Action<HitConfirmedMessage> onConfirmed;

        private IEnumerator BootOnlineStageZero()
        {
            yield return Host();
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(
                maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1, shotRangeMetres: 1.8,
                countdownDurationSeconds: 0.1, spawnProtectionSeconds: 0.01, respawnDelaySeconds: 3,
                matchDurationSeconds: 60, enableRangedWeapons: true, weaponRespawnDelaySeconds: 30,
                stageCount: MatchStageRules.TotalStages),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Connect(2);
            yield return Until(() => server.Room.Count == 2);
            ReadyRemote(2, true);
            view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart();
            yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage());
            transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => lifecycle.Session != null && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            shooter = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            target = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
            yield return Until(() => shooter.CanAct && shooter.CanBeDamaged && target.CanBeDamaged);
            foreach (var arenaObj in Object.FindObjectsByType<ArenaObstacles>())
                foreach (var col in arenaObj.GetComponentsInChildren<Collider>())
                    if (col.enabled && col != arenaObj.FloorCollider && col.bounds.Intersects(new Bounds(new Vector3(0, 1, 0), new Vector3(4, 3, 12))))
                        col.enabled = false;
            onConfirmed = msg => confirmedEvents.Add(msg.Attack);
            shooter.GetComponent<NetworkCombat>().HitConfirmed += onConfirmed;
        }

        [UnityTearDown]
        public IEnumerator DetachObserver()
        {
            if (shooter != null && onConfirmed != null && shooter.TryGetComponent<NetworkCombat>(out var combat))
                combat.HitConfirmed -= onConfirmed;
            confirmedEvents.Clear();
            yield break;
        }

        private static void Place(NetworkHealth actor, Vector3 position, Vector3 facing)
        {
            var cc = actor.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            actor.transform.SetPositionAndRotation(position, Quaternion.LookRotation(facing));
            if (cc != null) cc.enabled = true;
            if (actor.TryGetComponent<NetworkCombat>(out var c)) c.PublishMovementFacing(facing);
            Physics.SyncTransforms();
        }

        [UnityTest]
        public IEnumerator Online_FocusLossResetsSlapChain() => OnlineInputReset(true);

        [UnityTest]
        public IEnumerator Online_MenuResetsSlapChain() => OnlineInputReset(false);

        [UnityTest]
        public IEnumerator Online_PendingClapCannotHitReboundVictim()
        {
            yield return BootOnlineStageZero();
            var adapter = shooter.GetComponent<NetworkShotIntentAdapter>();
            var combat = shooter.GetComponent<NetworkCombat>();
            adapter.SubmitSecondarySlap(0, 0, 1);
            yield return Until(() => confirmedEvents.Count == 1);
            yield return new WaitForSeconds(.23f);
            adapter.SubmitSecondarySlap(0, 0, 1);
            yield return Until(() => confirmedEvents.Count == 2);
            yield return new WaitForSeconds(.23f);
            var previousScale = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                adapter.SubmitSecondarySlap(0, 0, 1);
                yield return Until(() => combat.PendingAttack.Sequence != 0);
                var y = (float)ArenaTerrain.Height(0, 0) + 1.05f;
                Place(shooter, new Vector3(0, y, -1.2f), Vector3.forward);
                Place(target, new Vector3(0, y, 0), Vector3.forward);
                yield return Until(() => NetworkTime.time >= combat.PendingAttack.ContactAt);
                // Change binding at the contact boundary, before the lifecycle's next publication.
                target.PublishBinding(target.BindingGeneration + 1, true, SessionConnectionState.Connected);
                typeof(NetworkCombat).GetMethod("FixedUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(combat, null);
                Assert.That(target.CurrentHealth, Is.EqualTo(10), "A contact accepted before rebinding must not hit the new binding.");
            }
            finally { Time.timeScale = previousScale; }
        }

        private IEnumerator OnlineInputReset(bool focusLoss)
        {
            yield return BootOnlineStageZero();
            var adapter = shooter.GetComponent<NetworkShotIntentAdapter>();
            var combat = shooter.GetComponent<NetworkCombat>();
            var steps = new List<SlapComboStep>();
            Action<AttackExecutedEvent> observe = value => steps.Add(value.ComboStep);
            combat.AttackExecuted += observe;
            try
            {
                adapter.SubmitSecondarySlap(0, 0, 1);
                yield return Until(() => steps.Count == 1);
                yield return new WaitForSeconds(.23f);
                adapter.SubmitSecondarySlap(0, 0, 1);
                yield return Until(() => steps.Count == 2);
                Assert.That(steps[1], Is.EqualTo(SlapComboStep.RightSlap));
                var input = shooter.GetComponent<PlayerInputHandler>();
                if (focusLoss)
                {
                    input.SendMessage("OnApplicationFocus", false);
                    input.SendMessage("OnApplicationFocus", true);
                }
                else { input.SetMenuInputBlocked(true); input.SetMenuInputBlocked(false); }
                yield return new WaitForSeconds(.23f);
                adapter.SubmitSecondarySlap(0, 0, 1);
                yield return Until(() => steps.Count == 3);
                Assert.That(steps[2], Is.EqualTo(SlapComboStep.LeftSlap), "The server must discard the chain when input loses context.");
            }
            finally { combat.AttackExecuted -= observe; }
        }

        [UnityTest]
        public IEnumerator Online_RmbThreeHitCombo_EnforcesServerAuthorityObstacleOcclusionAndKnockback()
        {
            yield return BootOnlineStageZero();
            Assert.That(shooter.StageIndex, Is.EqualTo(0));
            var y = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            Place(shooter, new Vector3(0f, y, -1.2f), Vector3.forward);
            Place(target, new Vector3(0f, y, 0f), Vector3.forward); // Facing away -> Body hits (1 / 1 / 2 DMG).
            yield return null;

            // Giant hands visible on both local shooter and remote target on Stage 0.
            Assert.That(shooter.GetComponentInChildren<BeanVisual>().SlapHandsVisible, Is.True);
            Assert.That(target.GetComponentInChildren<BeanVisual>().SlapHandsVisible, Is.True);

            var adapter = shooter.GetComponent<NetworkShotIntentAdapter>();

            // Layer-6 wall blocks online slap.
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.layer = 6;
            wall.transform.position = new Vector3(0f, y, -0.6f);
            wall.transform.localScale = new Vector3(3f, 3f, 0.2f);
            Physics.SyncTransforms();
            try
            {
                confirmedEvents.Clear();
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                yield return Until(() => confirmedEvents.Count == 1);
                Assert.That(confirmedEvents[0].Outcome, Is.EqualTo(HitOutcome.BlockedByObstacle));
                Assert.That(target.CurrentHealth, Is.EqualTo(10));
            }
            finally { Object.Destroy(wall); }
            yield return new WaitForSeconds(0.55f); // Clear chain window cleanly.
            Physics.SyncTransforms();

            confirmedEvents.Clear();

            // Hit 1 (LeftSlap): 1 DMG + light knockback.
            var z0 = target.transform.position.z;
            adapter.SubmitSecondarySlap(0f, 0f, 1f);
            yield return Until(() => confirmedEvents.Count == 1);
            for (var i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
            var lightDisp = target.transform.position.z - z0;
            Assert.That(confirmedEvents[0].ComboStep, Is.EqualTo(SlapComboStep.RightSlap));
            Assert.That(target.CurrentHealth, Is.EqualTo(9));
            Assert.That(lightDisp, Is.GreaterThan(0.15f).And.LessThan(0.95f));

            // Hit 2 (RightSlap): 1 DMG + light knockback.
            Place(shooter, target.transform.position - Vector3.forward * 1.15f, Vector3.forward);
            adapter.SubmitSecondarySlap(0f, 0f, 1f);
            yield return Until(() => confirmedEvents.Count == 2);
            for (var i = 0; i < 12; i++) yield return new WaitForFixedUpdate();
            Assert.That(confirmedEvents[1].ComboStep, Is.EqualTo(SlapComboStep.LeftSlap));
            Assert.That(target.CurrentHealth, Is.EqualTo(8));

            // Hit 3 (DoubleClap): 2 DMG + strong knockback after 0.10s windup.
            Place(shooter, target.transform.position - Vector3.forward * 1.15f, Vector3.forward);
            var zBeforeClap = target.transform.position.z;
            adapter.SubmitSecondarySlap(0f, 0f, 1f);
            yield return Until(() => confirmedEvents.Count == 3);
            for (var i = 0; i < 25; i++) yield return new WaitForFixedUpdate();
            var strongDisp = target.transform.position.z - zBeforeClap;

            Assert.That(confirmedEvents[2].ComboStep, Is.EqualTo(SlapComboStep.DoubleClap));
            Assert.That(target.CurrentHealth, Is.EqualTo(6));
            Assert.That(strongDisp, Is.GreaterThan(lightDisp * 2.5f));
            Assert.That(strongDisp, Is.GreaterThan(2.0f));
        }

        [UnityTest]
        public IEnumerator Online_BroomFrontArc_HitsOffCenterTarget_AndRespectsLayerSixObstacle()
        {
            yield return BootOnlineStageZero();
            // Advance to Stage 4 (Mixed) where Broom pickup/attacks are enabled.
            var advance = typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var adapter = shooter.GetComponent<NetworkShotIntentAdapter>();
            for (var s = 0; s < 4; s++)
            {
                advance.Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
                yield return Until(() => shooter.StageIndex == s + 1 && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress
                    && adapter.CanSubmit && target.CanBeDamaged);
            }
            var island = ArenaTerrain.Islands[4];
            var origin = new Vector3((float)island.CenterX, (float)ArenaTerrain.Height(island.CenterX, island.CenterZ) + 1.05f, (float)island.CenterZ - 1.2f);
            foreach (var arenaObj in Object.FindObjectsByType<ArenaObstacles>())
                foreach (var col in arenaObj.GetComponentsInChildren<Collider>())
                    if (col.enabled && col != arenaObj.FloorCollider && col.bounds.Intersects(new Bounds(origin, new Vector3(6, 4, 6))))
                        col.enabled = false;
            Place(shooter, origin, Vector3.forward);
            Assert.That(shooter.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.Broom, 0, 4, 0)), Is.True);
            // Place target 40 deg off-center at 1.9m facing back (Body hit = 2 dmg; thin raycast along +Z would miss).
            Place(target, shooter.transform.position + Quaternion.Euler(0f, 40f, 0f) * Vector3.forward * 1.9f, Vector3.back);

            // Layer 6 obstacle between shooter and off-center target must block the Broom arc.
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.layer = 6;
            wall.transform.position = shooter.transform.position + Quaternion.Euler(0f, 40f, 0f) * Vector3.forward * 0.9f;
            wall.transform.localScale = new Vector3(3f, 3f, 0.2f);
            Physics.SyncTransforms();
            try
            {
                confirmedEvents.Clear();
                adapter.SubmitAim(0f, 1f);
                yield return Until(() => confirmedEvents.Count == 1);
                Assert.That(confirmedEvents[0].Outcome, Is.EqualTo(HitOutcome.BlockedByObstacle));
                Assert.That(target.CurrentHealth, Is.EqualTo(10));
            }
            finally { Object.Destroy(wall); }

            yield return new WaitForSeconds(1.0f);
            Physics.SyncTransforms();
            confirmedEvents.Clear();
            adapter.SubmitAim(0f, 1f);
            yield return Until(() => confirmedEvents.Count == 1);
            Assert.That(target.CurrentHealth, Is.EqualTo(8), "Online Broom front arc must hit 40 deg off-center target for 2 damage.");
            Assert.That(confirmedEvents[0].Kind, Is.EqualTo(WeaponKind.Broom));
        }

        [UnityTest]
        public IEnumerator Online_RmbSlapCombo_SpendsFiveFiveTenStamina_RejectsWhenLowOrExhausted_AndEnforcesFinisherCooldown()
        {
            yield return BootOnlineStageZero();
            var adapter = shooter.GetComponent<NetworkShotIntentAdapter>();
            var combat = shooter.GetComponent<NetworkCombat>();
            var movement = shooter.GetComponent<NetworkMovement>();
            var serverMovement = shooter.GetComponent<ServerPlayerMovement>();
            Assert.That(movement.Stamina, Is.EqualTo(50));

            var steps = new List<SlapComboStep>();
            Action<AttackExecutedEvent> capture = e => steps.Add(e.ComboStep);
            combat.AttackExecuted += capture;
            try
            {
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                yield return Until(() => steps.Count == 1);
                Assert.That(steps[0], Is.EqualTo(SlapComboStep.LeftSlap));
                Assert.That(movement.Stamina, Is.EqualTo(45));

                yield return new WaitForSeconds(0.25f);
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                yield return Until(() => steps.Count == 2);
                Assert.That(steps[1], Is.EqualTo(SlapComboStep.RightSlap));
                Assert.That(movement.Stamina, Is.EqualTo(40));

                yield return new WaitForSeconds(0.25f);
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                yield return Until(() => steps.Count == 3);
                Assert.That(steps[2], Is.EqualTo(SlapComboStep.DoubleClap));
                Assert.That(movement.Stamina, Is.EqualTo(30));

                // Finisher recovery must block RMB past old 0.85s until 1.80s elapses.
                yield return new WaitForSeconds(1.10f);
                var staminaBeforeBlocked = movement.Stamina;
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                for (var i = 0; i < 4; i++) yield return null;
                Assert.That(steps.Count, Is.EqualTo(3), "Online RMB must remain blocked before 1.80s finisher recovery.");
                Assert.That(movement.Stamina, Is.GreaterThanOrEqualTo(staminaBeforeBlocked));

                yield return new WaitForSeconds(0.80f);
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                yield return Until(() => steps.Count == 4);
                Assert.That(steps[3], Is.EqualTo(SlapComboStep.LeftSlap));

                // Regen adds fractional stamina. The replicated byte would leave a remainder after spending 14.
                var budget = (SprintStamina)typeof(ServerPlayerMovement)
                    .GetField("stamina", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .GetValue(serverMovement);
                var drainToFourteen = budget.Current - 14;
                Assert.That(drainToFourteen, Is.GreaterThan(0));
                Assert.That(serverMovement.TrySpendStamina(drainToFourteen), Is.True);
                Assert.That(budget.Current, Is.EqualTo(14));
                Assert.That(movement.Stamina, Is.EqualTo(14));

                yield return new WaitForSeconds(0.25f);
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                yield return Until(() => steps.Count == 5);
                Assert.That(steps[4], Is.EqualTo(SlapComboStep.RightSlap));
                Assert.That(movement.Stamina, Is.EqualTo(9));

                yield return new WaitForSeconds(0.25f);
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                for (var i = 0; i < 4; i++) yield return null;
                Assert.That(steps.Count, Is.EqualTo(5), "Online DoubleClap must be rejected when stamina < 10.");
                Assert.That(movement.Stamina, Is.EqualTo(9));

                // Exhausted player cannot RMB, but LMB remains free (0 stamina).
                Assert.That(serverMovement.TrySpendStamina(9), Is.True);
                Assert.That(movement.Stamina, Is.Zero);
                Assert.That(movement.IsExhausted, Is.True);
                adapter.SubmitSecondarySlap(0f, 0f, 1f);
                for (var i = 0; i < 4; i++) yield return null;
                Assert.That(steps.Count, Is.EqualTo(5), "Online RMB must be rejected while exhausted.");

                adapter.SubmitAim(0f, 1f);
                yield return Until(() => steps.Count == 6);
                Assert.That(movement.Stamina, Is.Zero);
                Assert.That(movement.IsExhausted, Is.True);
            }
            finally { combat.AttackExecuted -= capture; }
        }
    }
}
#endif
