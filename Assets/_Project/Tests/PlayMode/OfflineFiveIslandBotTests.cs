#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.Presentation;
using SmallArena.Client.UI;
using SmallArena.Core;
using SmallArena.Domain;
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
    /// <summary>End-to-end parity tests for Offline vs Bot (1 Player + 3 AI Bots) across all 5 islands.</summary>
    public sealed class OfflineFiveIslandBotTests : UiInputTestFixture
    {
        private Scene arena;
        private Keyboard keyboard;
        private Mouse mouse;
        private GameManager manager;
        private OfflineMatchCoordinator coordinator;
        private GameObject player;
        private CombatController playerCombat;
        private Health playerHealth;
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

        private IEnumerator LoadOfflineMatch(bool freezeBots = false)
        {
            yield return SceneManager.LoadSceneAsync("Arena_MVP", LoadSceneMode.Single);
            arena = SceneManager.GetActiveScene();
            yield return null;
            manager = Object.FindAnyObjectByType<GameManager>();
            coordinator = manager.OfflineCoordinator;
            Assert.That(coordinator, Is.Not.Null);
            player = coordinator.Combatants[0].Root;
            playerCombat = coordinator.Combatants[0].Combat;
            playerHealth = coordinator.Combatants[0].Health;
            if (freezeBots)
                foreach (var c in coordinator.Combatants)
                    if (c.BotBrain != null) c.BotBrain.enabled = false;
        }

        [UnityTearDown]
        public IEnumerator UnloadArena()
        {
            if (arena.IsValid() && arena.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("OfflineFiveIslandBotTests Cleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(arena);
            }
        }

        public override void TearDown()
        {
            Time.captureDeltaTime = previousCaptureDeltaTime;
            base.TearDown();
        }

        [UnityTest]
        public IEnumerator SprintBudget_ResetsOnRespawnAndNextIsland()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.1);
            yield return null;
            var controller = player.GetComponent<SmallArena.Client.PlayerController>();
            var bot = coordinator.Combatants[1].BotBrain;
            Assert.That(controller.Stamina, Is.EqualTo(100));
            for (var life = 0; life < 2; life++)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.RightShift));
                for (int i = 0; i < 8; i++) yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(controller.Stamina, Is.LessThan(100));
                Assert.That(bot.Stamina, Is.EqualTo(100), "Frozen bots do not spend the local budget.");
                if (life == 0)
                {
                    Assert.That(playerHealth.TakeDamage(10), Is.True);
                    coordinator.AdvanceClockForTesting(4.1);
                    Assert.That(playerHealth.IsDead, Is.False);
                }
                else
                {
                    coordinator.AdvanceClockForTesting(60);
                    Assert.That(coordinator.StageIndex, Is.EqualTo(1));
                    Assert.That(controller.IsSprinting, Is.False);
                }
                Assert.That(controller.Stamina, Is.EqualTo(100));
            }
        }

        [UnityTest]
        public IEnumerator OfflineMatch_UsesZeroNetworkSockets_SpawnsFourCombatants_AndCyclesAllFiveIslandsWith10sPrep()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            Assert.That(NetworkServer.active || NetworkClient.active, Is.False, "Offline mode must open zero sockets.");
            Assert.That(coordinator.Combatants.Count, Is.EqualTo(4));
            var lifecycleHud = Object.FindAnyObjectByType<MatchLifecycleHudView>();

            for (var stage = 0; stage < MatchStageRules.TotalStages; stage++)
            {
                var def = MatchStageRules.ForStage(stage);
                Assert.That(coordinator.StageIndex, Is.EqualTo(stage));
                Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
                Assert.That(coordinator.CountdownRemaining, Is.InRange(9.0, 10.1));
                // Combat input locked during 10s prep.
                Assert.That(playerCombat.CanInteract, Is.False);
                yield return null;
                Assert.That(lifecycleHud.StageBannerVisible, Is.True);
                Assert.That(lifecycleHud.StageBannerTitle, Is.EqualTo(def.Name));
                Assert.That(lifecycleHud.StageBannerSubtitle, Does.Contain(def.Subtitle));

                // All 4 combatants teleported inside the active island with full 10 HP and empty loadout.
                var island = ArenaTerrain.Islands[def.IslandIndex];
                foreach (var c in coordinator.Combatants)
                {
                    Assert.That(c.Health.CurrentHealth, Is.EqualTo(10));
                    Assert.That(c.Combat.HasEquippedWeapon, Is.False);
                    var pos = c.Root.transform.position;
                    Assert.That(island.Contains(pos.x, pos.z, 0.25), Is.True,
                        $"Slot {c.SlotIndex} at ({pos.x:F2},{pos.z:F2}) must be inside Stage {stage + 1} island.");
                }

                // End 10s prep -> enter InProgress.
                coordinator.AdvanceClockForTesting(4.1);
                yield return null;
                Assert.That(lifecycleHud.StageBannerVisible, Is.False, "Banner hides after four seconds while prep continues.");
                Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
                coordinator.AdvanceClockForTesting(6.4);
                yield return null;
                Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
                Assert.That(playerCombat.CanInteract, Is.True);
                Assert.That(lifecycleHud.StageBannerVisible, Is.False, "Island announcement never persists in combat.");
                Assert.That(coordinator.DisplayClock, Is.InRange(def.DurationSeconds - 2.0, def.DurationSeconds + 0.5));

                // End stage duration -> advance to next stage (or Ended after Stage 5).
                coordinator.AdvanceClockForTesting(def.DurationSeconds + 1.0);
                yield return null;
            }

            Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(Object.FindAnyObjectByType<MatchResultHudView>().IsVisible, Is.True);
        }

        [UnityTest]
        public IEnumerator StageWeaponSpawns_MatchPerIslandRules_AndBotsActAndPickUpOnIsland2()
        {
            yield return LoadOfflineMatch(freezeBots: false);
            // Stage 1 (Đảo Tát): establish a clear pursuit lane before prep ends so bot1 is guaranteed
            // alive, unobstructed, and chasing player (5.0m ahead vs 6.95m to parked bots 2 & 3).
            ClearObstaclesAround(Vector3.zero, 10f);
            ParkUnusedBots(1);
            Teleport(player, new Vector3(0f, (float)ArenaTerrain.Height(0, 2.5) + 1.05f, 2.5f));
            var bot1 = coordinator.Combatants[1].Root;
            Teleport(bot1, new Vector3(0f, (float)ArenaTerrain.Height(0, -2.5) + 1.05f, -2.5f));
            coordinator.Combatants[1].BotBrain.ResetMotionForTeleport();

            coordinator.AdvanceClockForTesting(10.5);
            yield return null;

            // Verify bots actively move and pursue targets on Stage 1 (not stationary dummies!).
            var startPos = bot1.transform.position;
            var startDistToPlayer = Vector3.Distance(startPos, player.transform.position);
            for (var i = 0; i < 20; i++) yield return new WaitForFixedUpdate();
            Assert.That(Vector3.Distance(bot1.transform.position, startPos), Is.GreaterThan(0.3f), "Bots must move and pursue targets.");
            Assert.That(Vector3.Distance(bot1.transform.position, player.transform.position), Is.LessThan(startDistToPlayer - 0.3f),
                "Bot 1 must actively close distance toward its nearest target on Stage 1.");

            // Keep Stage 1 active long enough for any errant wave timer to fire; zero weapons may spawn.
            yield return new WaitForSeconds(0.85f);
            var stage1Pickups = WeaponPickup.ActivePickups.Count(p => p != null && p.isActiveAndEnabled && !p.IsCollected && !p.IsBullet);
            Assert.That(stage1Pickups, Is.EqualTo(0), "Stage 1 must spawn no weapons.");

            // Stage 2 (Đảo Dép): each wave supplies the player and all three bots.
            EnterOfflineStage(1);
            coordinator.AdvanceClockForTesting(10.5);
            yield return new WaitForSeconds(3.5f);
            var stage2Items = WeaponPickup.ActivePickups.Where(p => p != null && p.isActiveAndEnabled && !p.IsCollected && !p.IsBullet).ToArray();
            var anyBotArmedWithSlipper = coordinator.Combatants.Skip(1).Any(c => c.Combat.EquippedKind == WeaponKind.Slipper);
            Assert.That(stage2Items.Length > 0 || anyBotArmedWithSlipper, Is.True, "Stage 2 must spawn Slippers on Island 2.");
            foreach (var item in stage2Items)
            {
                Assert.That(item.Kind, Is.EqualTo(CombatPickupKind.DamageBuff));
                Assert.That(ArenaTerrain.Islands[1].Contains(item.transform.position.x, item.transform.position.z, 0.0), Is.True);
            }
        }

        [UnityTest]
        public IEnumerator OfflineSlipper_RmbChargeScalesDamage_ShowsChargeBar_AndDurabilityDecrementsOnlyOnHit()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            EnterOfflineStage(4);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            var hud = Object.FindAnyObjectByType<CombatFeedbackPresenter>();

            // Equip Slipper (durability 4).
            var pickup = WeaponPickup.Create(null, player.transform.position, CombatPickupKind.DamageBuff);
            Physics.SyncTransforms();
            Assert.That(pickup.TryCollect(playerCombat, player.transform.position), Is.True);
            Assert.That(playerCombat.RemainingUses, Is.EqualTo(4));

            // Throw into empty space (miss) -> durability stays 4 when picked back up.
            var bot1 = coordinator.Combatants[1].Root;
            var centerY = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            ParkUnusedBots(1);
            Teleport(player, new Vector3(0f, centerY, -3f));
            Teleport(bot1, new Vector3(6f, (float)ArenaTerrain.Height(6, 0) + 1.05f, 0f));
            ClearObstaclesAround(Vector3.zero, 10f);
            Assert.That(playerCombat.TryThrow(0f, 0f, 1f), Is.True);
            var missedThrow = WeaponPickup.ActivePickups.Single(p => p != null && p.IsFlying && !p.IsBullet);
            WeaponPickup landed = null;
            for (var i = 0; i < 150 && landed == null; i++)
            {
                yield return new WaitForFixedUpdate();
                landed = missedThrow != null && !missedThrow.IsFlying ? missedThrow : null;
            }
            Assert.That(landed, Is.Not.Null, "Missed Slipper must land cleanly on the island.");
            Assert.That(landed.StoredDurability, Is.EqualTo(4), "Missing a Slipper throw must preserve full durability (4).");

            // Re-collect after thrower grace expires and charge throw (RMB charge bar visible!) to hit Bot 1.
            Teleport(player, landed.transform.position);
            yield return new WaitForSeconds((float)PickupContentionTracker.ThrowerRePickupGraceSeconds + 0.08f);
            for (var i = 0; i < 6 && !playerCombat.HasEquippedWeapon; i++) yield return new WaitForFixedUpdate();
            Assert.That(playerCombat.HasEquippedWeapon, Is.True);
            Assert.That(playerCombat.RemainingUses, Is.EqualTo(4));
            yield return new WaitForSeconds(0.45f);

            Teleport(player, new Vector3(0f, centerY, -3f));
            Teleport(bot1, new Vector3(0f, (float)ArenaTerrain.Height(0, 0) + 1.05f, 0f));
            player.transform.rotation = Quaternion.LookRotation(Vector3.forward);
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 2 }); // Hold RMB!
            InputSystem.Update();
            yield return new WaitForSeconds(1.25f);
            Assert.That(playerCombat.IsChargingSlipper, Is.True, "Holding RMB with Slipper must activate charge.");
            Assert.That(hud.ChargeBarVisible, Is.True);
            Assert.That(hud.ChargeFillAmount, Is.GreaterThan(0.9f));

            var hpBefore = coordinator.Combatants[1].Health.CurrentHealth;
            Assert.That(playerCombat.TryThrow(0f, 0f, 1f), Is.True);
            var chargedThrow = WeaponPickup.ActivePickups.Single(p => p != null && p.IsFlying && !p.IsBullet);
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 0 });
            InputSystem.Update();
            for (var i = 0; i < 60 && coordinator.Combatants[1].Health.CurrentHealth == hpBefore; i++)
                yield return new WaitForFixedUpdate();
            var dealt = hpBefore - coordinator.Combatants[1].Health.CurrentHealth;
            Assert.That(dealt, Is.GreaterThanOrEqualTo(3), "Full-charge Slipper throw must deal >= 3 damage.");

            var afterHit = chargedThrow;
            Assert.That(afterHit, Is.Not.Null);
            Assert.That(afterHit.StoredDurability, Is.EqualTo(3), "Hitting a target with Slipper must decrement durability 4 -> 3.");
        }

        [UnityTest]
        public IEnumerator OfflineHitZones_AwardFaceButtAndHeadshotBonuses_AndTabScoreboardSortsByKillMinusDeath()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            EnterOfflineStage(4);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            var hud = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
            var scoreboard = Object.FindAnyObjectByType<ScoreboardHudView>();

            var bot1 = coordinator.Combatants[1];
            var bot2 = coordinator.Combatants[2];
            var centerY = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            ClearObstaclesAround(Vector3.zero, 10f);
            ParkUnusedBots(1);

            // 1) Unarmed Face slap -> 1 base + 1 Face bonus = 2 damage + FACE! callout.
            Teleport(player, new Vector3(0f, centerY, -1.2f));
            Teleport(bot1.Root, new Vector3(0f, centerY, 0f));
            bot1.Root.transform.rotation = Quaternion.LookRotation(Vector3.back); // Facing player!
            playerCombat.SubmitAim3D(0f, 0.14f, 1f);
            yield return null;
            Assert.That(bot1.Health.CurrentHealth, Is.EqualTo(8), "Face slap must deal 2 damage (1 base + 1 Face bonus).");
            Assert.That(hud.LastHitZone, Is.EqualTo(HitZone.Face));
            Assert.That(hud.MarkerText, Does.Contain("FACE!"));

            // 2) Broom Butt hit -> 2 base + 2 Butt bonus = 4 damage + BUTT HIT! callout.
            yield return new WaitForSeconds(1.05f);
            Assert.That(playerCombat.TryApplyPickup(CombatPickupKind.Broom), Is.True);
            bot1.Root.transform.rotation = Quaternion.LookRotation(Vector3.forward); // Facing away -> rear/butt!
            playerCombat.SubmitAim(0f, 1f);
            yield return new WaitForSeconds(0.28f);
            Assert.That(bot1.Health.CurrentHealth, Is.EqualTo(4), "Broom butt hit must deal 4 damage (2 base + 2 Butt bonus).");
            Assert.That(hud.LastHitZone, Is.EqualTo(HitZone.Butt));
            Assert.That(hud.MarkerText, Does.Contain("BUTT HIT!"));

            // 3) FishGun Headshot -> 1 base + 4 Headshot bonus = 5 damage (eliminates 4 HP bot1!) + HEADSHOT! callout.
            yield return new WaitForSeconds(1.05f);
            Assert.That(playerCombat.TryThrow(1f, 0f), Is.True);
            yield return new WaitForSeconds(1.05f);
            Assert.That(playerCombat.TryApplyPickup(CombatPickupKind.RangedWeapon), Is.True);
            Teleport(player, new Vector3(0f, centerY, -3.0f));
            Teleport(bot1.Root, new Vector3(0f, centerY, 0f));
            playerCombat.SubmitAim3D(0f, 0.16f, 1f, 3.0f);
            for (var i = 0; i < 40 && !bot1.Health.IsDead; i++) yield return new WaitForFixedUpdate();
            Assert.That(bot1.Health.IsDead, Is.True, "FishGun headshot (5 dmg) must eliminate 4 HP bot.");
            Assert.That(hud.LastHitZone, Is.EqualTo(HitZone.Head));
            Assert.That(hud.MarkerText, Does.Contain("HEADSHOT!"));

            // 4) Give Bot 2 two kills (Score +2) and verify Tab scoreboard sorts Bot 2 (#1) > You (#2) > Bot 1 (#3) > Bot 3 (#4).
            Assert.That(coordinator.Combatants[3].Health.TakeDamageFrom(bot2.Health, 10), Is.True);
            coordinator.AdvanceClockForTesting(4.1); // Respawn Bot 1 & Bot 3
            coordinator.AdvanceClockForTesting(1.1); // Expire 1s respawn spawn-protection
            yield return null;
            Assert.That(coordinator.Combatants[3].Health.TakeDamageFrom(bot2.Health, 10), Is.True);
            yield return null;

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
            InputSystem.Update();
            yield return null;

            Assert.That(scoreboard.IsVisible, Is.True);
            Assert.That(scoreboard.LocalKdVisible, Is.True);
            Assert.That(scoreboard.LocalKdText, Does.Contain("K 1").And.Contain("D 0").And.Contain("+1"));
            var rows = scoreboard.RowsText;
            var idxBot2 = rows.IndexOf("Bot 2", System.StringComparison.Ordinal);
            var idxYou = rows.IndexOf("You", System.StringComparison.Ordinal);
            var idxBot1 = rows.IndexOf("Bot 1", System.StringComparison.Ordinal);
            var idxBot3 = rows.IndexOf("Bot 3", System.StringComparison.Ordinal);
            Assert.That(idxBot2, Is.GreaterThanOrEqualTo(0));
            Assert.That(idxBot2, Is.LessThan(idxYou), "Bot 2 (+2) must rank above You (+1).");
            Assert.That(idxYou, Is.LessThan(idxBot1), "You (+1) must rank above Bot 1 (-1).");
            Assert.That(idxBot1, Is.LessThan(idxBot3), "Bot 1 (-1) must rank above Bot 3 (-2).");

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
        }

        [UnityTest]
        public IEnumerator BlockedNewIslandKeepsBodiesLockedAndRetriesAfterObstacleClears()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.1);
            var island = ArenaTerrain.Islands[1];
            var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube); blocker.layer = 6;
            blocker.transform.position = new Vector3((float)island.CenterX, 1.5f, (float)island.CenterZ);
            blocker.transform.localScale = new Vector3((float)island.SizeX + 4, 3, (float)island.SizeZ + 4);
            Physics.SyncTransforms();
            try
            {
                coordinator.AdvanceClockForTesting(181);
                coordinator.AdvanceClockForTesting(10.1);
                yield return null;
                Assert.That(coordinator.StageIndex, Is.EqualTo(1));
                Assert.That(coordinator.Combatants.All(c => !c.Placed && !c.Controller.enabled && !c.Combat.CanInteract), Is.True);
                blocker.SetActive(false); Physics.SyncTransforms();
                coordinator.AdvanceClockForTesting(.6);
                yield return null;
                Assert.That(coordinator.Combatants.All(c => c.Placed && c.Combat.CanInteract), Is.True);
                foreach (var actor in coordinator.Combatants)
                    Assert.That(island.Contains(actor.Root.transform.position.x, actor.Root.transform.position.z), Is.True);
            }
            finally { Object.Destroy(blocker); }
        }

        [UnityTest]
        public IEnumerator OfflineBulletCannotDamageTheVictimsReplacementLife()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            EnterOfflineStage(4); coordinator.AdvanceClockForTesting(10.1);
            yield return null;
            var victim = coordinator.Combatants[1];
            var state = coordinator.Session.ByParticipant(victim.ParticipantId);
            var previousLife = state.LifeId;
            ClearObstaclesAround(Vector3.zero, 10);
            ParkUnusedBots(1);
            var y = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            Teleport(player, new Vector3(0, y, -3));
            Teleport(victim.Root, new Vector3(0, y, 0));
            Assert.That(playerCombat.TryApplyPickup(CombatPickupKind.RangedWeapon), Is.True);
            playerCombat.SubmitAim(0, 1);
            Assert.That(playerCombat.RemainingUses, Is.EqualTo(11));
            Assert.That(victim.Health.TakeDamage(10), Is.True);
            coordinator.AdvanceClockForTesting(4.1);
            coordinator.AdvanceClockForTesting(1.1);
            Assert.That(state.LifeId, Is.EqualTo(previousLife + 1));
            Teleport(victim.Root, new Vector3(0, y, 0));
            for (var step = 0; step < 20; step++) yield return new WaitForFixedUpdate();
            Assert.That(victim.Health.CurrentHealth, Is.EqualTo(10));
            Assert.That(coordinator.Session.ByParticipant(coordinator.LocalParticipantId).Kills, Is.Zero);
        }

        [UnityTest]
        public IEnumerator DamagePopupIncludesTheLethalHealthDeductionAndExpires()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.1); yield return null;
            var feedback = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
            Assert.That(playerHealth.TakeDamage(9), Is.True); yield return null;
            Assert.That(feedback.DamagePopupVisible, Is.True);
            Assert.That(feedback.DamagePopupText, Does.Contain("-9 HP"));
            Assert.That(playerHealth.TakeDamage(1), Is.True); yield return null;
            Assert.That(playerHealth.IsDead, Is.True);
            Assert.That(feedback.DamagePopupVisible, Is.True);
            Assert.That(feedback.DamagePopupText, Does.Contain("-1 HP"));
            Assert.That(feedback.ChargeBarVisible, Is.False);
            yield return new WaitForSecondsRealtime(1);
            Assert.That(feedback.DamagePopupVisible, Is.False);
        }

        [UnityTest]
        public IEnumerator OfflineWavesSpawnFourDistinctWeaponsAndThrowPreservesOldWaves()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            EnterOfflineStage(1); coordinator.AdvanceClockForTesting(10.1); yield return null;
            var loot = player.GetComponent<SmallArena.Server.Combat.OfflineLootRespawnController>();
            for (var frame = 0; frame < 420 && loot.ActivePickupCount == 0; frame++) yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(4));
            var item = WeaponPickup.ActivePickups.First(p => p != null && !p.IsBullet && !p.IsCollected);
            Teleport(player, item.transform.position);
            Assert.That(item.TryCollect(playerCombat, player.transform.position), Is.True);
            for (var frame = 0; frame < 300 && loot.ActivePickupCount < 7; frame++) yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(7), "Second wave must add four after the first collection.");
            var previousItems = WeaponPickup.ActivePickups.Where(p => p != null && !p.IsBullet && !p.IsCollected).ToArray();
            for (var a = 0; a < previousItems.Length; a++)
                for (var b = a + 1; b < previousItems.Length; b++)
                    Assert.That(Vector2.Distance(new Vector2(previousItems[a].transform.position.x, previousItems[a].transform.position.z),
                        new Vector2(previousItems[b].transform.position.x, previousItems[b].transform.position.z)), Is.GreaterThanOrEqualTo(2f));
            Assert.That(playerCombat.TryThrow(1, 0), Is.True);
            yield return null;
            Assert.That(previousItems.All(p => p != null && !p.IsCollected), Is.True, "Throw must preserve accumulated weapons.");
        }

        [UnityTest]
        public IEnumerator OfflineStageLoot_NeverExceedsMaxActiveWeaponsCapOnIsland2AndIsland5()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            var loot = player.GetComponent<SmallArena.Server.Combat.OfflineLootRespawnController>();

            // Stage 2 (Đảo Dép): interval 3.0s, cap 8.
            EnterOfflineStage(1);
            coordinator.AdvanceClockForTesting(10.1);
            yield return null;
            var stage2Cap = MatchStageRules.ForStage(1).MaxActiveWeapons;
            coordinator.AdvanceClockForTesting(3.2); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(4));
            coordinator.AdvanceClockForTesting(3.2); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(stage2Cap));
            coordinator.AdvanceClockForTesting(6.5); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(stage2Cap), "Offline Stage 2 must never exceed MaxActiveWeapons.");

            // Picking up 1 leaves 7; next wave must clamp batch of 4 to 1 -> back to cap 8.
            var collectedItem = WeaponPickup.ActivePickups.First(p => p != null && !p.IsBullet && !p.IsCollected);
            Teleport(player, collectedItem.transform.position);
            Assert.That(collectedItem.TryCollect(playerCombat, player.transform.position), Is.True);
            yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(stage2Cap - 1));
            coordinator.AdvanceClockForTesting(3.2); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(stage2Cap), "Clamped offline wave must top up to MaxActiveWeapons without overflowing.");

            // Stage 5 (Đảo Tổng Lực): interval 4.0s, cap 10.
            EnterOfflineStage(4);
            coordinator.AdvanceClockForTesting(10.1);
            yield return null;
            var stage5Cap = MatchStageRules.ForStage(4).MaxActiveWeapons;
            coordinator.AdvanceClockForTesting(4.2); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(4));
            coordinator.AdvanceClockForTesting(4.2); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(8));
            coordinator.AdvanceClockForTesting(4.2); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(stage5Cap), "Stage 5 wave 3 must clamp from 4 to 2 to hit cap 10.");
            coordinator.AdvanceClockForTesting(8.5); yield return null;
            Assert.That(loot.ActivePickupCount, Is.EqualTo(stage5Cap), "Offline Stage 5 must never exceed MaxActiveWeapons.");
            var stage5Items = WeaponPickup.ActivePickups.Where(p => p != null && !p.IsBullet && !p.IsCollected).ToArray();
            Assert.That(stage5Items.All(p => MatchStageRules.AllowsPickup(4, p.Kind)), Is.True);
        }

        [UnityTest]
        public IEnumerator BotKeepsApproachingPickupUntilCollectionSucceeds()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            EnterOfflineStage(1); coordinator.AdvanceClockForTesting(10.1); yield return null;
            player.GetComponent<OfflineLootRespawnController>().enabled = false;
            var bot = coordinator.Combatants[1];
            var island = ArenaTerrain.Islands[1];
            var position = new Vector3((float)island.CenterX, (float)ArenaTerrain.Height(island.CenterX, island.CenterZ) + 1.05f, (float)island.CenterZ);
            Teleport(bot.Root, position);
            var pickup = WeaponPickup.Create(null, position + new Vector3(1.35f, -1f, 0), CombatPickupKind.DamageBuff);
            Physics.SyncTransforms();
            Assert.That(pickup.CanCollect(position), Is.False, "Horizontal proximity alone does not put a ground weapon in the actor's 3D interaction radius.");
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(OfflineBotBrain).GetField("patrolTarget", flags).SetValue(bot.BotBrain, position + Vector3.left * 4);
            typeof(OfflineBotBrain).GetField("nextPatrolAt", flags).SetValue(bot.BotBrain, Time.timeAsDouble + 10);
            typeof(OfflineBotBrain).GetField("nextActionThinkAt", flags).SetValue(bot.BotBrain, Time.timeAsDouble + 10);
            var decide = typeof(OfflineBotBrain).GetMethod("DecideBehavior", flags);
            var decision = new object[] { Time.timeAsDouble, Vector3.zero, false, false };
            decide.Invoke(bot.BotBrain, decision);
            Assert.That(((Vector3)decision[1]).x, Is.GreaterThan(.99f), "Keep closing the pickup gap instead of switching to patrol after a rejected collection.");
            Assert.That(pickup.IsCollected, Is.False);
            Teleport(bot.Root, pickup.transform.position + Vector3.up);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Assert.That(pickup.IsCollected, Is.True);
            Assert.That(bot.Combat.EquippedKind, Is.EqualTo(WeaponKind.Slipper));
        }

        [UnityTest]
        public IEnumerator BotAvoidsRockThatClipsItsCapsuleOutsideTheCenterRay()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            var bot = coordinator.Combatants[1];
            ClearObstaclesAround(Vector3.zero, 10);
            var position = new Vector3(0, 2, 0);
            Teleport(bot.Root, position);
            var rock = GameObject.CreatePrimitive(PrimitiveType.Cube); rock.layer = 6;
            rock.transform.position = position + new Vector3(.7f, .25f, 1);
            rock.transform.localScale = new Vector3(.5f, 2, .5f);
            Physics.SyncTransforms();
            try
            {
                Assert.That(Physics.Raycast(position + Vector3.up * .25f, Vector3.forward, 1.4f, 1 << 6), Is.False);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var steering = typeof(OfflineBotBrain).GetMethod("ApplyIslandAndObstacleSteering", flags);
                var decision = new object[] { Vector3.forward, Time.timeAsDouble, false };
                var direction = (Vector3)steering.Invoke(bot.BotBrain, decision);
                Assert.That(Mathf.Abs(direction.x) > .1f || (bool)decision[2], Is.True,
                    "An obstacle touching the capsule must trigger avoidance even when its center ray is clear.");
            }
            finally { Object.Destroy(rock); }
        }

        [UnityTest]
        public IEnumerator BotCanApproachPickupNearCliffWhileItsNextStepStaysSafe()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            var bot = coordinator.Combatants[1];
            var island = ArenaTerrain.Islands[0];
            ClearObstaclesAround(Vector3.zero, 30);
            var position = new Vector3((float)(island.CenterX + island.RadiusAt(0) - 2.65), 2, (float)island.CenterZ);
            Teleport(bot.Root, position);
            Assert.That(island.Contains(position.x + .16, position.z, 1.65), Is.True);
            Assert.That(island.Contains(position.x + 1.6, position.z, 1.65), Is.False);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var steering = typeof(OfflineBotBrain).GetMethod("ApplyIslandAndObstacleSteering", flags);
            var decision = new object[] { Vector3.right, Time.timeAsDouble, false };
            var direction = (Vector3)steering.Invoke(bot.BotBrain, decision);
            Assert.That(direction.x, Is.GreaterThan(.99f), "A distant cliff probe must not reverse a safe next step toward a reachable ground weapon.");
        }

        [UnityTest]
        public IEnumerator BotsUsePermittedCombatActionsAcrossEveryIslandThroughTheSharedRuntime()
        {
            yield return LoadOfflineMatch(freezeBots: false);
            var attacks = new int[5];
            foreach (var actor in coordinator.Combatants.Skip(1))
                actor.Combat.AttackExecuted += action =>
                {
                    Assert.That(action.StageIndex, Is.EqualTo(coordinator.StageIndex));
                    Assert.That(MatchStageRules.AllowsAttack(action.StageIndex, action.Kind, action.IsThrow), Is.True);
                    attacks[action.StageIndex]++;
                };
            for (var stage = 0; stage < 5; stage++)
            {
                EnterOfflineStage(stage);
                var beforePrep = attacks[stage];
                coordinator.AdvanceClockForTesting(4.1); yield return null;
                Assert.That(attacks[stage], Is.EqualTo(beforePrep), "Bots cannot execute during preparation.");
                coordinator.AdvanceClockForTesting(6.4); yield return null;
                for (var frame = 0; frame < 3600 && attacks[stage] == 0; frame++) yield return null;
                Assert.That(attacks[stage], Is.GreaterThan(0), $"Stage {stage}: phase={coordinator.Phase}, pickups={player.GetComponent<SmallArena.Server.Combat.OfflineLootRespawnController>().ActivePickupCount}, bots=" + string.Join(";", coordinator.Combatants.Skip(1).Select(c => $"{c.Root.transform.position} hp={c.Health.CurrentHealth} weapon={c.Combat.EquippedKind} uses={c.Combat.RemainingUses} placed={c.Placed} can={c.Combat.CanInteract}"))
                    + ", ground=" + string.Join(";", WeaponPickup.ActivePickups.Where(p => p != null && !p.IsCollected && !p.IsFlying).Select(p => $"{p.Kind}@{p.transform.position}")));
                foreach (var actor in coordinator.Combatants)
                {
                    var participant = coordinator.Session.ByParticipant(actor.ParticipantId);
                    Assert.That(actor.Combat.RemainingUses, Is.EqualTo(participant.Character.Loadout.RemainingUses));
                    Assert.That(actor.Health.CurrentHealth, Is.EqualTo(participant.Character.Health));
                }
            }
        }

        private void EnterOfflineStage(int stage)
        {
            while (coordinator.StageIndex < stage)
            {
                if (coordinator.Phase == MatchLifecyclePhase.Countdown) coordinator.AdvanceClockForTesting(10.1);
                coordinator.AdvanceClockForTesting(coordinator.CurrentStage.DurationSeconds + .1);
            }
        }

        [UnityTest]
        public IEnumerator WeaponIslandsRejectUnarmedAndWrongPickupsAndProjectSessionLoadout()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            for (var stage = 1; stage <= 4; stage++)
            {
                EnterOfflineStage(stage);
                coordinator.AdvanceClockForTesting(10.1);
                yield return null;
                var p = coordinator.Session.ByParticipant(coordinator.LocalParticipantId);
                var victim = coordinator.Combatants[1].Health;
                var hp = victim.CurrentHealth;
                Assert.That(playerCombat.CanPunch, Is.EqualTo(stage == 4));
                if (stage < 4)
                {
                    playerCombat.SubmitAim(0, 1);
                    yield return null;
                    Assert.That(victim.CurrentHealth, Is.EqualTo(hp));
                    Assert.That(p.Character.NextShotAtSeconds, Is.Zero);
                }
                var kind = stage == 1 ? CombatPickupKind.DamageBuff : stage == 2 ? CombatPickupKind.Broom : CombatPickupKind.RangedWeapon;
                var wrong = stage == 1 ? CombatPickupKind.Broom : CombatPickupKind.DamageBuff;
                if (stage < 4) Assert.That(playerCombat.TryApplyPickup(wrong), Is.False);
                Assert.That(playerCombat.TryApplyPickup(kind), Is.True);
                Assert.That(playerCombat.EquippedKind, Is.EqualTo(p.Character.Loadout.Kind));
                Assert.That(playerCombat.RemainingUses, Is.EqualTo(p.Character.Loadout.RemainingUses));
                Assert.That(playerCombat.TryThrow(1, 0), Is.True);
                Assert.That(p.Character.Loadout.HasWeapon, Is.False);
                Assert.That(playerCombat.HasEquippedWeapon, Is.False);
                Assert.That(playerCombat.CooldownRemaining, Is.GreaterThan(0));
                Assert.That(playerCombat.TryThrow(1, 0), Is.False);
            }
        }

        [UnityTest]
        public IEnumerator OfflineBots_AnimateRigLegsContinuouslyAtHighFramerateWithoutIceSkating()
        {
            yield return LoadOfflineMatch(freezeBots: false);
            ClearObstaclesAround(Vector3.zero, 10f);
            ParkUnusedBots(1);
            var yPlayer = (float)ArenaTerrain.Height(0, 5.0) + 1.05f;
            var yBot = (float)ArenaTerrain.Height(0, -2.5) + 1.05f;
            Teleport(player, new Vector3(0f, yPlayer, 5.0f));
            var bot1 = coordinator.Combatants[1];
            Teleport(bot1.Root, new Vector3(0f, yBot, -2.5f));
            bot1.BotBrain.ResetMotionForTeleport();

            // Verify all 3 bots bind valid BeanVisual animal rigs and slots.
            for (var slot = 1; slot <= 3; slot++)
            {
                var v = coordinator.Combatants[slot].Root.GetComponentInChildren<BeanVisual>();
                Assert.That(v, Is.Not.Null, $"Bot {slot} must have BeanVisual.");
                var so = new UnityEditor.SerializedObject(v);
                Assert.That(so.FindProperty("animalRigs").arraySize, Is.EqualTo(4));
            }

            coordinator.AdvanceClockForTesting(10.5);
            yield return null;

            var visual = bot1.Root.GetComponentInChildren<BeanVisual>();
            var prefabVisual = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab")
                .GetComponent<BeanVisual>();
            var slotIdx = bot1.SlotIndex;
            var rigProp = new UnityEditor.SerializedObject(visual).FindProperty("animalRigs").GetArrayElementAtIndex(slotIdx);
            var restRigProp = new UnityEditor.SerializedObject(prefabVisual).FindProperty("animalRigs").GetArrayElementAtIndex(slotIdx);
            var hips = (Transform)rigProp.FindPropertyRelative("Hips").objectReferenceValue;
            var leftUpLeg = (Transform)rigProp.FindPropertyRelative("LeftUpLeg").objectReferenceValue;
            var rightUpLeg = (Transform)rigProp.FindPropertyRelative("RightUpLeg").objectReferenceValue;
            var restHips = (Transform)restRigProp.FindPropertyRelative("Hips").objectReferenceValue;
            var restLeftUpLeg = (Transform)restRigProp.FindPropertyRelative("LeftUpLeg").objectReferenceValue;
            var restRightUpLeg = (Transform)restRigProp.FindPropertyRelative("RightUpLeg").objectReferenceValue;

            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var walkWeightField = typeof(BeanVisual).GetField("walkWeight", flags);
            var strideField = typeof(BeanVisual).GetField("stride", flags);

            // Simulate 240 FPS (nearly 5 render frames per 50 Hz FixedUpdate) — the exact high-FPS regime that caused ice-skating.
            Time.captureDeltaTime = 1f / 240f;
            var startBotPos = bot1.Root.transform.position;
            var prevBotPos = startBotPos;
            var prevStride = (float)strideField.GetValue(visual);
            var highWalkWeightFrames = 0;
            var zeroDeltaStrideAdvances = 0;
            var maxLeftLegAngle = 0f;
            var maxRightLegAngle = 0f;
            var minHipsY = float.PositiveInfinity;
            var maxHipsY = float.NegativeInfinity;

            for (var frame = 0; frame < 180; frame++)
            {
                yield return null;
                var curPos = bot1.Root.transform.position;
                var posDeltaSqr = (curPos - prevBotPos).sqrMagnitude;
                prevBotPos = curPos;

                var w = (float)walkWeightField.GetValue(visual);
                var s = (float)strideField.GetValue(visual);
                var ds = s >= prevStride ? s - prevStride : (s + Mathf.PI * 2f) - prevStride;
                prevStride = s;

                if (frame >= 40)
                {
                    if (w > 0.5f) highWalkWeightFrames++;
                    if (posDeltaSqr < 1e-8f && ds > 0.005f) zeroDeltaStrideAdvances++;
                    maxLeftLegAngle = Mathf.Max(maxLeftLegAngle, Quaternion.Angle(leftUpLeg.localRotation, restLeftUpLeg.localRotation));
                    maxRightLegAngle = Mathf.Max(maxRightLegAngle, Quaternion.Angle(rightUpLeg.localRotation, restRightUpLeg.localRotation));
                    minHipsY = Mathf.Min(minHipsY, hips.localPosition.y);
                    maxHipsY = Mathf.Max(maxHipsY, hips.localPosition.y);
                }
            }

            Assert.That(Vector3.Distance(bot1.Root.transform.position, startBotPos), Is.GreaterThan(1.5f),
                "Bot 1 must actively traverse across the island during the test.");
            Assert.That(highWalkWeightFrames, Is.GreaterThan(100),
                "Bot BeanVisual must maintain walkWeight > 0.5 continuously across high-FPS frames without dropping to zero.");
            Assert.That(zeroDeltaStrideAdvances, Is.GreaterThan(40),
                "Bot stride must keep advancing smoothly on intermediate render frames between 50 Hz FixedUpdate ticks.");
            Assert.That(maxLeftLegAngle, Is.GreaterThan(20f), "Bot LeftUpLeg bone must swing visibly instead of skating.");
            Assert.That(maxRightLegAngle, Is.GreaterThan(20f), "Bot RightUpLeg bone must swing visibly instead of skating.");
            Assert.That(maxHipsY - minHipsY, Is.GreaterThan(0.005f), "Bot Hips must exhibit vertical step bounce.");

            visual.enabled = false;
            Assert.That(Vector3.Distance(hips.localPosition, restHips.localPosition), Is.LessThan(0.0005f),
                "Disabling BeanVisual must restore Hips.localPosition cleanly.");
            Assert.That(Quaternion.Angle(hips.localRotation, restHips.localRotation), Is.LessThan(0.05f));
            Assert.That(Quaternion.Angle(leftUpLeg.localRotation, restLeftUpLeg.localRotation), Is.LessThan(0.05f));
            Assert.That(Quaternion.Angle(rightUpLeg.localRotation, restRightUpLeg.localRotation), Is.LessThan(0.05f));
            Assert.That(visual.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(Vector3.Angle(visual.transform.up, Vector3.up), Is.LessThan(0.01f));
        }

        [UnityTest]
        public IEnumerator ReviewRegressions_CameraPitchIsUnmodified_AndAllBotsBindSprintAndCachedParticipants()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            // 1) View pitch must be preserved without remapping downward view into a horizontal shot.
            var camGo = new GameObject("AimCheckCam");
            var cam = camGo.AddComponent<Camera>();
            try
            {
                cam.transform.rotation = Quaternion.Euler(30f, 0f, 0f);
                Assert.That(SmallArena.Client.CameraAim.TryDirection3D(cam, out var neutralAim), Is.True);
                Assert.That(neutralAim.y, Is.EqualTo(-.5f).Within(.000001f));

                cam.transform.rotation = Quaternion.Euler(65f, 0f, 0f);
                Assert.That(SmallArena.Client.CameraAim.TryDirection3D(cam, out var downAim), Is.True);
                Assert.That(downAim.y, Is.LessThan(-.9f));

                cam.transform.rotation = Quaternion.Euler(-30f, 0f, 0f);
                Assert.That(SmallArena.Client.CameraAim.TryDirection3D(cam, out var upAim), Is.True);
                Assert.That(upAim.y, Is.EqualTo(.5f).Within(.000001f));
            }
            finally { Object.DestroyImmediate(camGo); }

            // 2) Offline player caches gameplay participants once; all 3 bots bind their OfflineBotBrain sprint source.
            Assert.That(coordinator.Combatants[0].GameplayParticipants, Is.Not.Null.And.Not.Empty);
            Assert.That(coordinator.Combatants[0].InputParticipants, Is.Not.Null.And.Not.Empty);
            var sprintField = typeof(CombatController).GetField("sprintSource",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            for (var slot = 1; slot <= 3; slot++)
            {
                var boundSprint = sprintField.GetValue(coordinator.Combatants[slot].Combat);
                Assert.That(boundSprint, Is.SameAs(coordinator.Combatants[slot].BotBrain),
                    $"Bot {slot} must bind its OfflineBotBrain as ISprintStateSource for sprint throw speed.");
            }
        }

        private static void Teleport(GameObject entity, Vector3 position)
        {
            var cc = entity.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            entity.transform.position = position;
            if (cc != null) cc.enabled = true;
            Physics.SyncTransforms();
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

        private void ClearObstaclesAround(Vector3 center, float radius)
        {
            var bounds = new Bounds(center, Vector3.one * (radius * 2f));
            foreach (var cover in arena.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ArenaObstacles>())
                .SelectMany(o => o.GetComponentsInChildren<Collider>()))
                if (cover.gameObject.layer == 6 && cover.bounds.Intersects(bounds)) cover.enabled = false;
            Physics.SyncTransforms();
        }
    }
}
#endif
