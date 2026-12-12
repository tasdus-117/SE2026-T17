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
    public sealed class OfflineFiveIslandBotTests : InputTestFixture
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
                coordinator.AdvanceClockForTesting(10.5);
                yield return null;
                Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
                Assert.That(playerCombat.CanInteract, Is.True);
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
            // Stage 1 (Đảo Tát): zero weapons spawn.
            coordinator.AdvanceClockForTesting(10.5);
            yield return new WaitForSeconds(1.2f);
            var stage1Pickups = WeaponPickup.ActivePickups.Count(p => p != null && p.isActiveAndEnabled && !p.IsCollected && !p.IsBullet);
            Assert.That(stage1Pickups, Is.EqualTo(0), "Stage 1 must spawn no weapons.");

            // Verify bots actively move on Stage 1 (not stationary dummies!).
            var bot1 = coordinator.Combatants[1].Root;
            var startPos = bot1.transform.position;
            for (var i = 0; i < 20; i++) yield return new WaitForFixedUpdate();
            Assert.That(Vector3.Distance(bot1.transform.position, startPos), Is.GreaterThan(0.3f), "Bots must move and pursue targets.");

            // Stage 2 (Đảo Dép): spawns Slippers every 1s on Island 2 (cap 4).
            coordinator.AdvanceClockForTesting(181.0);
            coordinator.AdvanceClockForTesting(10.5);
            yield return new WaitForSeconds(1.6f);
            var stage2Items = WeaponPickup.ActivePickups.Where(p => p != null && p.isActiveAndEnabled && !p.IsCollected && !p.IsBullet).ToArray();
            var anyBotArmedWithSlipper = coordinator.Combatants.Skip(1).Any(c => c.Combat.EquippedKind == WeaponKind.Slipper);
            Assert.That(stage2Items.Length > 0 || anyBotArmedWithSlipper, Is.True, "Stage 2 must spawn Slippers on Island 2.");
            foreach (var item in stage2Items)
            {
                Assert.That(item.Kind, Is.EqualTo(CombatPickupKind.DamageBuff));
                Assert.That(ArenaTerrain.Islands[1].Contains(item.transform.position.x, item.transform.position.z, 0.0), Is.True);
            }
            Assert.That(stage2Items.Length, Is.LessThanOrEqualTo(MatchStageRules.MaxWeaponsPerIsland));
        }

        [UnityTest]
        public IEnumerator OfflineSlipper_RmbChargeScalesDamage_ShowsChargeBar_AndDurabilityDecrementsOnlyOnHit()
        {
            yield return LoadOfflineMatch(freezeBots: true);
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
            Teleport(player, new Vector3(0f, centerY, -3f));
            Teleport(bot1, new Vector3(6f, (float)ArenaTerrain.Height(6, 0) + 1.05f, 0f));
            ClearObstaclesAround(Vector3.zero, 10f);
            Assert.That(playerCombat.TryThrow(0f, 0f, 1f), Is.True);
            WeaponPickup landed = null;
            for (var i = 0; i < 150 && landed == null; i++)
            {
                yield return new WaitForFixedUpdate();
                landed = WeaponPickup.ActivePickups.FirstOrDefault(p => p != null && p.IsRuntimeSpawned && !p.IsCollected && !p.IsFlying && !p.IsBullet && p.Kind == CombatPickupKind.DamageBuff);
            }
            Assert.That(landed, Is.Not.Null, "Missed Slipper must land cleanly on the island.");
            Assert.That(landed.StoredDurability, Is.EqualTo(4), "Missing a Slipper throw must preserve full durability (4).");

            // Re-collect and charge throw (RMB charge bar visible!) to hit Bot 1.
            Teleport(player, landed.transform.position);
            Assert.That(landed.TryCollect(playerCombat, player.transform.position), Is.True);
            Assert.That(playerCombat.RemainingUses, Is.EqualTo(4));
            yield return new WaitForSeconds(1.05f);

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
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 0 });
            InputSystem.Update();
            for (var i = 0; i < 60 && coordinator.Combatants[1].Health.CurrentHealth == hpBefore; i++)
                yield return new WaitForFixedUpdate();
            var dealt = hpBefore - coordinator.Combatants[1].Health.CurrentHealth;
            Assert.That(dealt, Is.GreaterThanOrEqualTo(3), "Full-charge Slipper throw must deal >= 3 damage.");

            var afterHit = WeaponPickup.ActivePickups.FirstOrDefault(p => p != null && p.IsRuntimeSpawned && !p.IsCollected && !p.IsBullet && p.Kind == CombatPickupKind.DamageBuff);
            Assert.That(afterHit, Is.Not.Null);
            Assert.That(afterHit.StoredDurability, Is.EqualTo(3), "Hitting a target with Slipper must decrement durability 4 -> 3.");
        }

        [UnityTest]
        public IEnumerator OfflineHitZones_AwardFaceButtAndHeadshotBonuses_AndTabScoreboardSortsByKillMinusDeath()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            var hud = Object.FindAnyObjectByType<CombatFeedbackPresenter>();
            var scoreboard = Object.FindAnyObjectByType<ScoreboardHudView>();

            var bot1 = coordinator.Combatants[1];
            var bot2 = coordinator.Combatants[2];
            var centerY = (float)ArenaTerrain.Height(0, 0) + 1.05f;
            ClearObstaclesAround(Vector3.zero, 10f);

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
            playerCombat.ResetForLife();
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
        public IEnumerator ReviewRegressions_CameraUpwardAimReachable_AndAllBotsBindSprintAndCachedParticipants()
        {
            yield return LoadOfflineMatch(freezeBots: true);
            // 1) CameraAim.TryDirection3D must stay horizontal at default 30-deg / downward 65-deg pitch,
            //    and produce positive upward Y at ThirdPersonCameraController's 5-deg minimum pitch.
            var camGo = new GameObject("AimCheckCam");
            var cam = camGo.AddComponent<Camera>();
            try
            {
                cam.transform.rotation = Quaternion.Euler(30f, 0f, 0f);
                Assert.That(SmallArena.Client.CameraAim.TryDirection3D(cam, out var neutralAim), Is.True);
                Assert.That(neutralAim.y, Is.EqualTo(0f));

                cam.transform.rotation = Quaternion.Euler(65f, 0f, 0f);
                Assert.That(SmallArena.Client.CameraAim.TryDirection3D(cam, out var downAim), Is.True);
                Assert.That(downAim.y, Is.EqualTo(0f));

                cam.transform.rotation = Quaternion.Euler(5f, 0f, 0f);
                Assert.That(SmallArena.Client.CameraAim.TryDirection3D(cam, out var upAim), Is.True);
                Assert.That(upAim.y, Is.GreaterThan(0.15f), "Tilting to 5-deg minimum pitch must allow upward headshot aim.");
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
