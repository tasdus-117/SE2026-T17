#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Core;
using SmallArena.Domain;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Pickups;
using SmallArena.Player;
using SmallArena.Server.Combat;
using SmallArena.Server.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    // Real offline 5-stage 1v3 Bot startup, combat, respawn, HUD and Stage 5 completion behavior.
    public sealed class VictoryFlowTests : InputTestFixture
    {
        private Scene arena;
        private Keyboard keyboard;
        private GameObject player;
        private GameManager manager;
        private OfflineMatchCoordinator coordinator;
        private Health botHealth;
        private CombatController combat;
        private MatchUI legacyUi;
        private MatchLifecycleHudView lifecycleHud;
        private ScoreboardHudView scoreboardHud;
        private MatchResultHudView resultHud;
        private float previousCaptureDeltaTime;

        public override void Setup()
        {
            base.Setup();
            previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = InputSystem.AddDevice<Keyboard>();
        }

        private IEnumerator LoadArena(bool advancePastPrep = true, bool freezeBots = true)
        {
            yield return SceneManager.LoadSceneAsync("Arena_MVP", LoadSceneMode.Additive);
            arena = SceneManager.GetSceneByName("Arena_MVP");
            yield return null;
            var roots = arena.GetRootGameObjects();
            player = roots.Single(item => item.name == "Player");
            manager = roots.Single(item => item.name == "_GameManager").GetComponent<GameManager>();
            coordinator = manager.OfflineCoordinator;
            botHealth = roots.Single(item => item.name == "Bot").GetComponent<Health>();
            combat = player.GetComponent<CombatController>();
            legacyUi = roots.Single(item => item.name == "MatchCanvas").GetComponent<MatchUI>();
            lifecycleHud = Object.FindAnyObjectByType<MatchLifecycleHudView>();
            scoreboardHud = Object.FindAnyObjectByType<ScoreboardHudView>();
            resultHud = Object.FindAnyObjectByType<MatchResultHudView>();
            if (freezeBots)
                foreach (var c in coordinator.Combatants)
                    if (c.BotBrain != null) c.BotBrain.enabled = false;
            if (advancePastPrep)
            {
                coordinator.AdvanceClockForTesting(10.5);
                yield return null;
            }
        }

        [UnityTearDown]
        public IEnumerator UnloadArena()
        {
            if (arena.IsValid() && arena.isLoaded) yield return SceneManager.UnloadSceneAsync(arena);
        }

        public override void TearDown()
        {
            Time.captureDeltaTime = previousCaptureDeltaTime;
            base.TearDown();
        }

        [UnityTest]
        public IEnumerator Startup_EntersStage1Countdown_WithUnifiedFiveIslandHud()
        {
            yield return LoadArena(advancePastPrep: false);
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Playing));
            Assert.That(coordinator, Is.Not.Null);
            Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            Assert.That(coordinator.StageIndex, Is.EqualTo(0));
            Assert.That(coordinator.Combatants.Count, Is.EqualTo(4));
            Assert.That(legacyUi.gameObject.activeSelf, Is.False);
            yield return null;
            Assert.That(lifecycleHud.StageBannerVisible, Is.True);
            Assert.That(lifecycleHud.StageBannerTitle, Does.Contain("Đảo 1"));
            Assert.That(scoreboardHud.LocalKdVisible, Is.True);
            Assert.That(resultHud.IsVisible, Is.False);
        }

        [UnityTest]
        public IEnumerator Slaps_EliminateBot_CreditKillsAndScore_AndRespawnBotAfter4s()
        {
            yield return LoadArena(advancePastPrep: true, freezeBots: true);
            var input = player.GetComponent<PlayerInputHandler>();
            Assert.That(input.TryReadAim(out var aimX, out var aimZ), Is.True);
            var aim = new Vector3(aimX, 0, aimZ).normalized;
            var targetPos = new Vector3(0f, (float)ArenaTerrain.Height(0, 0) + 1.05f, 0f);
            ParkUnusedBots(1);
            Teleport(botHealth.gameObject, targetPos);
            botHealth.transform.rotation = Quaternion.LookRotation(aim); // Facing away -> Body hits (1 dmg each).
            MovePlayerTo(targetPos - aim * 1.2f);
            ClearCoverCorridor(player.transform.position, botHealth.transform.position);

            var deaths = 0;
            botHealth.OnDeath += () => deaths++;
            for (var punch = 1; punch <= 10; punch++)
            {
                for (var frame = 0; frame < 180 && !combat.CanPunch; frame++) yield return null;
                Assert.That(combat.CanPunch, Is.True);
                SetKeys(Key.J);
                for (var frame = 0; frame < 120 && botHealth.CurrentHealth == 11 - punch; frame++) yield return null;
                Assert.That(botHealth.CurrentHealth, Is.EqualTo(10 - punch));
                SetKeys();
                yield return null;
            }

            Assert.That(deaths, Is.EqualTo(1));
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Playing));
            var playerRow = coordinator.Scores.Single(s => s.ParticipantId == coordinator.LocalParticipantId);
            Assert.That(playerRow.Kills, Is.EqualTo(1));
            Assert.That(playerRow.Score, Is.EqualTo(1));

            coordinator.AdvanceClockForTesting(4.1);
            yield return null;
            Assert.That(botHealth.IsDead, Is.False);
            Assert.That(botHealth.CurrentHealth, Is.EqualTo(10));
        }

        [UnityTest]
        public IEnumerator LethalDamage_UpdatesTopRightKdAndKillFeedSynchronously()
        {
            yield return LoadArena(advancePastPrep: true, freezeBots: true);
            var playerHealth = player.GetComponent<Health>();
            Assert.That(botHealth.TakeDamageFrom(playerHealth, 10), Is.True);
            yield return null;
            Assert.That(botHealth.CurrentHealth, Is.Zero);
            Assert.That(scoreboardHud.LocalKdText, Does.Contain("K 1").And.Contain("D 0").And.Contain("+1"));
            var feedHud = Object.FindAnyObjectByType<KillFeedHudView>();
            Assert.That(feedHud.FeedText, Does.Contain(KillFeedHudView.FormatEntry("Player", "Bot 1")));
        }

        [UnityTest]
        public IEnumerator Stage2Pickup_UpdatesWeaponHud_WithoutResettingBotHp()
        {
            yield return LoadArena(advancePastPrep: true, freezeBots: true);
            coordinator.AdvanceClockForTesting(181.0); // Stage 2 prep
            coordinator.AdvanceClockForTesting(10.5);  // Stage 2 InProgress
            yield return null;
            botHealth.TakeDamage(3);
            Assert.That(botHealth.CurrentHealth, Is.EqualTo(7));
            var slipper = WeaponPickup.Create(null, player.transform.position, CombatPickupKind.DamageBuff);
            SceneManager.MoveGameObjectToScene(slipper.gameObject, arena);
            Physics.SyncTransforms();
            for (var frame = 0; frame < 10 && !slipper.IsCollected; frame++) yield return new WaitForFixedUpdate();
            Assert.That(slipper.IsCollected, Is.True);
            Assert.That(combat.EquippedKind, Is.EqualTo(WeaponKind.Slipper));
            Assert.That(botHealth.CurrentHealth, Is.EqualTo(7));
        }

        [UnityTest]
        public IEnumerator Stage5Completion_LocksCombatAndMovement_ShowsResultHud_AndKeepsCameraActive()
        {
            yield return LoadArena(advancePastPrep: true, freezeBots: true);
            var playerHealth = player.GetComponent<Health>();
            Assert.That(botHealth.TakeDamageFrom(playerHealth, 10), Is.True);
            // Finish all 5 stages.
            coordinator.AdvanceClockForTesting(181.0);
            for (var stage = 1; stage < MatchStageRules.TotalStages; stage++)
            {
                coordinator.AdvanceClockForTesting(10.5);
                coordinator.AdvanceClockForTesting(MatchStageRules.ForStage(stage).DurationSeconds + 1.0);
            }
            yield return null;
            Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Victory));
            Assert.That(resultHud.IsVisible, Is.True);
            Assert.That(resultHud.HeaderText, Is.EqualTo("VICTORY"));
            Assert.That(resultHud.StandingsText, Does.Contain("You").And.Contain("Bot 1"));
            Assert.That(combat.CanPunch || combat.CanInteract, Is.False);
            Assert.That(player.GetComponent<PlayerInputHandler>().enabled, Is.False);
            Assert.That(player.GetComponent<PlayerController>().enabled, Is.False);
            Assert.That(arena.GetRootGameObjects().Single(item => item.name == "Main Camera")
                .GetComponent<ThirdPersonCameraController>().enabled, Is.True);
        }

        [UnityTest]
        public IEnumerator Readiness_RejectsEquippedGunAndDisabledHud()
        {
            yield return LoadArena(advancePastPrep: true, freezeBots: true);
            var coordinator = manager.OfflineCoordinator;
            while (coordinator.StageIndex < 4)
            {
                if (coordinator.Phase == MatchLifecyclePhase.Countdown) coordinator.AdvanceClockForTesting(10.5);
                coordinator.AdvanceClockForTesting(coordinator.CurrentStage.DurationSeconds + .1);
            }
            coordinator.AdvanceClockForTesting(10.5);
            legacyUi.gameObject.SetActive(true);
            var probe = manager.GetComponent<OfflineMatchReadinessProbe>();
            Assert.That(combat.TryApplyPickup(CombatPickupKind.RangedWeapon), Is.True);
            Assert.That(probe.ValidateReadiness().IsReady, Is.False);
            Assert.That(combat.TryThrow(1, 0), Is.True);
            legacyUi.enabled = false;
            Assert.That(probe.ValidateReadiness().IsReady, Is.False);
        }

        private void MovePlayerTo(Vector3 position)
        {
            player.GetComponent<PlayerController>().enabled = false;
            Teleport(player, position);
        }

        private void ParkUnusedBots(params int[] activeSlots)
        {
            var island = ArenaTerrain.Islands[coordinator.ActiveIslandIndex];
            var slot = 0;
            for (var i = 1; i < coordinator.Combatants.Count; i++)
            {
                if (System.Array.IndexOf(activeSlots, i) >= 0) continue;
                var x = (float)island.CenterX + (slot++ % 2 == 0 ? 6f : -6f);
                var z = (float)island.CenterZ - 6f;
                var y = (float)ArenaTerrain.Height(x, z) + 1.05f;
                Teleport(coordinator.Combatants[i].Root, new Vector3(x, y, z));
            }
        }

        private static void Teleport(GameObject entity, Vector3 position)
        {
            var character = entity.GetComponent<CharacterController>();
            if (character != null) character.enabled = false;
            entity.transform.position = position;
            if (character != null) character.enabled = true;
            Physics.SyncTransforms();
        }

        private void ClearCoverCorridor(Vector3 a, Vector3 b)
        {
            var corridor = new Bounds((a + b) * 0.5f, new Vector3(3.5f, 3.5f, 3.5f));
            foreach (var cover in arena.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<ArenaObstacles>())
                .SelectMany(obstacles => obstacles.GetComponentsInChildren<Collider>()))
                if (cover.gameObject.layer == 6 && cover.bounds.Intersects(corridor)) cover.enabled = false;
            Physics.SyncTransforms();
        }

        private void SetKeys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }
    }
}
#endif
