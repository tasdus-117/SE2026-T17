#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Domain;
using SmallArena.Pickups;
using SmallArena.Input;
using SmallArena.Player;
using SmallArena.Server.Combat;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    // AC-008/009/010/011: local press-edge melee and observable, terminal health.
    public sealed class CombatTests : InputTestFixture
    {
        [UnityTest] public IEnumerator ExpressiveProjectileAndThrowDamageDoNotRequireImpactObservers()
        {
            yield return null;Assert.That(combat.TryApplyPickup(CombatPickupKind.RangedWeapon),Is.True);
            combat.SubmitAim(0,1);Assert.That(combat.RemainingUses,Is.EqualTo(11));
            yield return WaitForHealthChange(health);Assert.That(health.CurrentHealth,Is.EqualTo(9));
            yield return new WaitForSeconds(1.02f);
            Assert.That(combat.TryThrow(0,1),Is.True);
            var deadline=Time.timeAsDouble+1;
            while(health.CurrentHealth==9 && Time.timeAsDouble<deadline)yield return new WaitForFixedUpdate();
            Assert.That(health.CurrentHealth,Is.EqualTo(8));Assert.That(combat.HasEquippedWeapon,Is.False);
        }
        [UnityTest] public IEnumerator ExpressiveOfflineProtectionRejectsDamageWithoutAddingAnAttackOrThrowLock()
        {
            yield return null;var ownHealth=player.GetComponent<Health>();
            ownHealth.BeginSpawnProtection(Time.timeAsDouble);
            Assert.That(ownHealth.TakeDamage(1),Is.False);
            combat.SubmitAim(0,1);
            Assert.That(health.CurrentHealth,Is.EqualTo(9),"Offline protection must not add an outgoing input lock.");
            yield return new WaitForSeconds(1.02f);
            Assert.That(combat.TryApplyPickup(CombatPickupKind.RangedWeapon),Is.True);
            ownHealth.BeginSpawnProtection(Time.timeAsDouble);
            Assert.That(combat.TryThrow(0,-1),Is.True);
        }
        [UnityTest] public IEnumerator ExpressiveImmediateHitPublishesResolvedActionBeforeImpact()
        {
            yield return null;var events=new List<string>();SmallArena.Protocol.AttackExecutedEvent accepted=default;
            combat.AttackExecuted+=e=>{events.Add("attack");accepted=e;};
            combat.ImpactConfirmed+=e=>events.Add("impact");
            combat.SubmitAim(0,1);
            Assert.That(events,Is.EqualTo(new[]{"attack","impact"}));
            Assert.That(accepted.Outcome,Is.EqualTo(HitOutcome.Normal));Assert.That(accepted.Damage,Is.EqualTo(1));
            Assert.That(accepted.ImpactZ-accepted.OriginZ,Is.LessThan(1.2f));
        }
        [UnityTest] public IEnumerator ExpressiveOfflineHitDisplacesBotAndStopsAtWall()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000,-.1f,1000); floor.transform.localScale = new Vector3(10,.2f,10);
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube); wall.layer = 6;
            wall.transform.position = bot.transform.position + Vector3.forward * .70f; wall.transform.localScale = new Vector3(3,3,.2f);
            try
            {
                bot.GetComponent<OfflineHitMovement>().enabled = true;
                bot.GetComponent<OfflineHitMovement>().SetGameplayAllowed(true);
                Physics.SyncTransforms(); var start = bot.transform.position;
                combat.SubmitAim(0,1); Assert.That(health.CurrentHealth, Is.EqualTo(9));
                for(var i=0;i<20;i++)yield return new WaitForFixedUpdate();
                Assert.That(bot.transform.position.z-start.z,Is.GreaterThan(.02f));
                Assert.That(bot.transform.position.z-start.z,Is.LessThan(.20f),"The actual collider must stop at the wall.");
            }
            finally { Object.Destroy(floor); Object.Destroy(wall); }
        }
        private Keyboard keyboard;
        private GameObject player;
        private GameObject bot;
        private GameObject extra;
        private CombatController combat;
        private Health health;
        private float previousCaptureDeltaTime;

        public override void Setup()
        {
            base.Setup();
            previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = InputSystem.AddDevice<Keyboard>();
            player = OfflinePlayerFixture.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab"),
                new Vector3(1000f, 1f, 1000f), Quaternion.identity);
            player.GetComponent<PlayerController>().enabled = false;
            combat = player.GetComponent<CombatController>();
            bot = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Bot.prefab"),
                player.transform.position + Vector3.forward * 1.2f, Quaternion.identity);
            health = bot.GetComponent<Health>();
            if (bot.TryGetComponent<OfflineHitMovement>(out var motor)) motor.enabled = false;
            Assert.That(combat, Is.Not.Null);
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
            Physics.SyncTransforms();
        }

        public override void TearDown()
        {
            try
            {
                if (player != null) Object.DestroyImmediate(player);
                if (bot != null) Object.DestroyImmediate(bot);
                if (extra != null) Object.DestroyImmediate(extra);
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDeltaTime;
                base.TearDown();
            }
        }

        [TestCase(10)]
        [TestCase(int.MaxValue)]
        public void LethalOrOverkillDamage_ClampsAndNotifiesDeathExactlyOnce(int damage)
        {
            var changes = 0;
            var deaths = 0;
            health.OnHealthChanged += (current, maximum) =>
            {
                changes++;
                Assert.That(current, Is.EqualTo(0));
                Assert.That(maximum, Is.EqualTo(10));
                Assert.That(health.TakeDamage(1), Is.False, "Reentrant damage after lethal HP commit must be rejected.");
            };
            health.OnDeath += () => deaths++;
            Assert.That(health.TakeDamage(damage), Is.True);
            Assert.That(health.IsDead, Is.True);
            Assert.That(health.CurrentHealth, Is.Zero);
            Assert.That(health.TakeDamage(1), Is.False);
            Assert.That(health.TakeDamage(int.MaxValue), Is.False);
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(deaths, Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MinValue)]
        public void NonPositiveDamage_IsRejectedWithoutEvents(int damage)
        {
            var changes = 0;
            var deaths = 0;
            health.OnHealthChanged += (_, __) => changes++;
            health.OnDeath += () => deaths++;
            Assert.That(health.TakeDamage(damage), Is.False);
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
            Assert.That(changes + deaths, Is.Zero);
        }

        [TestCase(5, 99, 5, 5)]
        [TestCase(-1, 20, 1, 1)]
        [TestCase(5, -20, 5, 0)]
        public void SerializedHealth_IsClampedOnAwake(int maximum, int current, int expectedMax, int expectedCurrent)
        {
            extra = new GameObject("Serialized health under test");
            extra.SetActive(false);
            var configured = extra.AddComponent<Health>();
            JsonUtility.FromJsonOverwrite($"{{\"maxHealth\":{maximum},\"currentHealth\":{current}}}", configured);
            extra.SetActive(true);
            Assert.That(configured.MaxHealth, Is.EqualTo(expectedMax));
            Assert.That(configured.CurrentHealth, Is.EqualTo(expectedCurrent));
        }

        [Test]
        public void HealthObserverException_DoesNotSuppressDeathOrAllowMoreDamage()
        {
            var deaths = 0;
            health.OnHealthChanged += (_, __) => throw new InvalidOperationException("Observer failed");
            health.OnDeath += () => deaths++;
            Assert.Throws<InvalidOperationException>(() => health.TakeDamage(10));
            Assert.That(health.CurrentHealth, Is.Zero);
            Assert.That(deaths, Is.EqualTo(1));
            Assert.That(health.TakeDamage(1), Is.False);
        }

        [Test]
        public void DisableAndReenable_DoesNotResetHealth()
        {
            health.TakeDamage(3);
            bot.SetActive(false);
            bot.SetActive(true);
            Assert.That(health.CurrentHealth, Is.EqualTo(7));
        }

        [UnityTest]
        public IEnumerator FreshPunch_DealsOneDamage_HeldJDoesNotRepeat()
        {
            SetKeys(Key.J);
            yield return null;
            Assert.That(health.CurrentHealth, Is.EqualTo(9));
            for (var frame = 0; frame < 70; frame++) yield return null;
            Assert.That(combat.CanPunch, Is.True);
            Assert.That(health.CurrentHealth, Is.EqualTo(9), "Holding J past the cooldown must not punch again.");
            SetKeys();
            yield return null;
            SetKeys(Key.J);
            yield return null;
            Assert.That(health.CurrentHealth, Is.EqualTo(8));
        }

        [UnityTest]
        public IEnumerator CooldownPressWithinPointOneSeconds_IsDroppedAndNotQueued()
        {
            SetKeys(Key.J);
            yield return null;
            var firstHitTime = Time.time;
            Assert.That(health.CurrentHealth, Is.EqualTo(9));
            SetKeys();
            yield return null;
            SetKeys(Key.J);
            yield return null;
            Assert.That(Time.time - firstHitTime, Is.LessThan(0.1f));
            Assert.That(health.CurrentHealth, Is.EqualTo(9));
            Assert.That(combat.CanPunch, Is.False);
            SetKeys();
            for (var frame = 0; frame < 70; frame++) yield return null;
            Assert.That(combat.CanPunch, Is.True);
            Assert.That(health.CurrentHealth, Is.EqualTo(9), "Rejected input must not run when the cooldown expires.");
            SetKeys(Key.J);
            yield return null;
            Assert.That(health.CurrentHealth, Is.EqualTo(8));
        }

        [UnityTest]
        public IEnumerator OutOfRangePunch_MissesButStillConsumesCooldown()
        {
            bot.transform.position = player.transform.position + Vector3.forward * 3f;
            Physics.SyncTransforms();
            SetKeys(Key.J);
            yield return null;
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
            Assert.That(combat.CanPunch, Is.False);
        }

        [UnityTest]
        public IEnumerator BotBehindPlayer_IsNotHit()
        {
            bot.transform.position = player.transform.position - Vector3.forward * 1.2f;
            Physics.SyncTransforms();
            SetKeys(Key.J);
            yield return null;
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
        }

        [UnityTest]
        public IEnumerator AimedPunch_EnvironmentBlocksBotDamage_AndCannotDamageEnvironmentHealth()
        {
            var self = player.GetComponent<Health>();
            extra = GameObject.CreatePrimitive(PrimitiveType.Cube);
            extra.layer = LayerMask.NameToLayer("Environment");
            extra.transform.position = player.transform.position + new Vector3(0f, .25f, 0.8f);
            var environment = extra.AddComponent<Health>();
            Physics.SyncTransforms();
            SetKeys(Key.J);
            yield return null;
            Assert.That(self.CurrentHealth, Is.EqualTo(10));
            Assert.That(environment.CurrentHealth, Is.EqualTo(10));
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
        }

        [UnityTest]
        public IEnumerator CompoundBotColliders_ReceiveOnlyOneDamagePerPunch()
        {
            var child = new GameObject("Bot child collider");
            child.transform.SetParent(bot.transform, false);
            child.transform.localPosition = Vector3.up * 0.6f;
            child.layer = LayerMask.NameToLayer("Bot");
            child.AddComponent<SphereCollider>().radius = 0.5f;
            Physics.SyncTransforms();
            SetKeys(Key.J);
            yield return null;
            Assert.That(health.CurrentHealth, Is.EqualTo(9));
        }

        [UnityTest]
        public IEnumerator SetDamage_ChangesSubsequentPunchWithoutResettingHealth()
        {
            bot.transform.rotation = Quaternion.Euler(0, 90, 0);
            health.TakeDamage(3);
            combat.SetDamage(2);
            Assert.That(combat.CurrentDamage, Is.EqualTo(2));
            Assert.That(health.CurrentHealth, Is.EqualTo(7));
            SetKeys(Key.J);
            yield return null;
            yield return WaitForMeleeContact(health,7);
            Assert.That(combat.RemainingUses,Is.EqualTo(11),"Equipped keyboard attack must be accepted before contact.");
            Assert.That(health.CurrentHealth, Is.EqualTo(5));
        }

        [UnityTest]
        public IEnumerator Club_TwelfthAcceptedMissConsumesLastUse_ThenReturnsToUnarmed()
        {
            bot.transform.position += Vector3.forward * 5;
            Physics.SyncTransforms();
            combat.SetDamage(2);
            for (var attack = 0; attack < 12; attack++)
            {
                SetKeys(Key.J);
                yield return null;
                Assert.That(combat.CurrentDamage, Is.EqualTo(attack == 11 ? 1 : 2));
                SetKeys();
                for (var frame = 0; frame < 64; frame++) yield return null;
            }
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
        }

        [UnityTest]
        public IEnumerator LastClubUse_DealsTwoDamage_AndRejectedCooldownDoesNotSpendUses()
        {
            bot.transform.rotation = Quaternion.Euler(0, 90, 0);
            Assert.That(combat.TryRecoverWeapon(new CombatWeaponDrop(CombatPickupKind.Broom, 0, 1, 0)), Is.True);
            combat.SubmitAim(0, 1);
            Assert.That(combat.RemainingUses,Is.Zero,"The last use must be accepted before contact.");
            Assert.That(health.CurrentHealth, Is.EqualTo(10), "Last-use broom must wait for contact.");
            yield return WaitForMeleeContact(health,10);
            Assert.That(health.CurrentHealth, Is.EqualTo(8));
            Assert.That(combat.HasEquippedWeapon, Is.False);
            combat.SubmitAim(0, 1);
            Assert.That(health.CurrentHealth, Is.EqualTo(8));
            for (var frame = 0; frame < 64; frame++) yield return null;
            combat.SubmitAim(0, 1);
            Assert.That(health.CurrentHealth, Is.EqualTo(7));
        }

        [UnityTest]
        public IEnumerator RangedShot_TravelsBeforeDamage_AndSpendsOnlyAcceptedAmmo()
        {
            var diagnostic = "No impact";
            combat.ImpactConfirmed += value => diagnostic = $"{value.Outcome} damage={value.Damage} impact=({value.ImpactX},{value.ImpactY},{value.ImpactZ})";
            Assert.That(combat.TryApplyPickup(CombatPickupKind.RangedWeapon), Is.True);
            combat.SubmitAim(float.NaN, 1);
            Assert.That(combat.RemainingUses, Is.EqualTo(12));
            combat.SubmitAim(0, 1);
            Assert.That(combat.RemainingUses, Is.EqualTo(11));
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
            combat.SubmitAim(0, 1);
            Assert.That(combat.RemainingUses, Is.EqualTo(11));
            yield return WaitForHealthChange(health);
            Assert.That(health.CurrentHealth, Is.EqualTo(9), diagnostic + " remaining=" + string.Join(",", WeaponPickup.ActivePickups.Select(item => item.transform.position.ToString())));
        }

        [UnityTest]
        public IEnumerator EmptyGun_RemainsEquipped_AndCanBeThrown()
        {
            yield return null;
            var diagnostic = "No impact";
            combat.ImpactConfirmed += value => diagnostic = $"{value.Outcome} damage={value.Damage} impact=({value.ImpactX},{value.ImpactY},{value.ImpactZ})";
            Assert.That(combat.TryRecoverWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 0, 0, 0)), Is.True);
            combat.SubmitAim(0, 1);
            Assert.That(combat.RemainingUses, Is.Zero);
            Assert.That(combat.CooldownRemaining, Is.Zero);
            Assert.That(combat.HasEquippedWeapon, Is.True);
            Assert.That(combat.TryApplyPickup(CombatPickupKind.DamageBuff), Is.False);
            Assert.That(combat.TryThrow(0, 1), Is.True);
            Assert.That(combat.HasEquippedWeapon, Is.False);
            yield return WaitForHealthChange(health);
            Assert.That(health.CurrentHealth, Is.EqualTo(9), diagnostic + " remaining=" + string.Join(",", WeaponPickup.ActivePickups.Select(item => item.transform.position.ToString())));
        }

        [UnityTest]
        public IEnumerator AutoPickupWithUnarmedThrowKey_KeepsFullSlipperWithoutLaunching()
        {
            SetKeys();
            yield return null;
            bot.transform.position += Vector3.forward * 5;
            var pickup = WeaponPickup.Create(null, player.transform.position + Vector3.forward * 3f, CombatPickupKind.DamageBuff);
            extra = pickup.gameObject;
            Physics.SyncTransforms();
            Assert.That(combat.HasEquippedWeapon, Is.False);
            var executions = 0;
            Action<SmallArena.Protocol.AttackExecutedEvent> observe = _ => executions++;
            combat.AttackExecuted += observe;
            try
            {
                // Pressing G while unarmed must not launch or consume cooldown, then entering pickup range auto-equips without E.
                SetKeys(Key.G);
                yield return null;
                SetKeys();
                pickup.transform.position = player.transform.position + Vector3.forward * .5f;
                Physics.SyncTransforms();
                for (var frame = 0; frame < 10 && !pickup.IsCollected; frame++) yield return new WaitForFixedUpdate();
                yield return null;
                Assert.That(pickup.IsCollected, Is.True, "Auto-pickup must collect nearby ground loot without pressing E.");
                Assert.That(combat.HasEquippedWeapon, Is.True);
                Assert.That(combat.CurrentDamage, Is.EqualTo(2));
                Assert.That(combat.RemainingUses, Is.EqualTo(4));
                Assert.That(combat.CooldownRemaining, Is.Zero);
                Assert.That(executions, Is.Zero, "An empty throw must not launch or consume cooldown.");
                Assert.That(WeaponPickup.ActivePickups.Any(item => item.IsFlying), Is.False);
            }
            finally { combat.AttackExecuted -= observe; SetKeys(); }
        }

        [UnityTest]
        public IEnumerator GameplayRevoked_CleansFlightsBeforeTheyCanDamage()
        {
            combat.TryApplyPickup(CombatPickupKind.RangedWeapon);
            combat.SubmitAim(0, 1);
            combat.SetGameplayAllowed(false);
            for (var frame = 0; frame < 20; frame++) yield return null;
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
            Assert.That(combat.CanSubmit, Is.False);
        }

        [UnityTest]
        public IEnumerator MenuBlocksNewShots_WhileAcceptedProjectileStillFinishes()
        {
            yield return null;
            var diagnostic = "No impact";
            combat.ImpactConfirmed += value => diagnostic = $"{value.Outcome} damage={value.Damage} impact=({value.ImpactX},{value.ImpactY},{value.ImpactZ})";
            combat.TryApplyPickup(CombatPickupKind.RangedWeapon);
            combat.SubmitAim(0, 1);
            Assert.That(combat.RemainingUses, Is.EqualTo(11));
            player.GetComponent<PlayerInputHandler>().SetMenuInputBlocked(true);
            Assert.That(combat.CanSubmit, Is.False);
            Assert.That(combat.CanInteract, Is.True);
            yield return WaitForHealthChange(health);
            Assert.That(health.CurrentHealth, Is.EqualTo(9), diagnostic + " remaining=" + string.Join(",", WeaponPickup.ActivePickups.Select(item => item.transform.position.ToString())));
        }

        [UnityTest]
        public IEnumerator RangedShot_EnvironmentHealthIsObstacle_AndCannotReceiveDamage()
        {
            yield return null;
            var diagnostic = "No impact";
            var outcome = HitOutcome.Missed;
            combat.ImpactConfirmed += value => { outcome = value.Outcome; diagnostic = $"damage={value.Damage} impact=({value.ImpactX},{value.ImpactY},{value.ImpactZ})"; };
            bot.transform.position += Vector3.forward * 3;
            extra = GameObject.CreatePrimitive(PrimitiveType.Cube);
            extra.layer = 6;
            extra.transform.position = player.transform.position + new Vector3(0, .25f, 2);
            var wallHealth = extra.AddComponent<Health>();
            Physics.SyncTransforms();
            combat.TryApplyPickup(CombatPickupKind.RangedWeapon);
            combat.SubmitAim(0, 1);
            Assert.That(combat.RemainingUses, Is.EqualTo(11));
            for (var frame = 0; frame < 20; frame++) yield return null;
            Assert.That(outcome, Is.EqualTo(HitOutcome.BlockedByObstacle), diagnostic + " remaining=" + string.Join(",", WeaponPickup.ActivePickups.Select(item => item.transform.position.ToString())));
            Assert.That(wallHealth.CurrentHealth, Is.EqualTo(10));
            Assert.That(health.CurrentHealth, Is.EqualTo(10));
        }

        [UnityTest]
        public IEnumerator TenFreshPunches_DefeatBot_AndFurtherPunchCannotDamageIt()
        {
            var deaths = 0;
            health.OnDeath += () => deaths++;
            for (var punch = 1; punch <= 11; punch++)
            {
                SetKeys(Key.J);
                yield return null;
                Assert.That(health.CurrentHealth, Is.EqualTo(Mathf.Max(0, 10 - punch)));
                SetKeys();
                for (var frame = 0; frame < 64; frame++) yield return null;
            }
            Assert.That(deaths, Is.EqualTo(1));
            Assert.That(health.IsDead, Is.True);
        }

        [UnityTest]
        public IEnumerator ArenaInstances_InheritCombatAndHealthWiring()
        {
            yield return SceneManager.LoadSceneAsync("Arena_MVP", LoadSceneMode.Additive);
            var arena = SceneManager.GetSceneByName("Arena_MVP");
            var roots = arena.GetRootGameObjects();
            try
            {
                var arenaPlayer = roots.Single(item => item.name == "Player");
                var arenaBot = roots.Single(item => item.name == "Bot");
                var arenaCombat = arenaPlayer.GetComponent<CombatController>();
                var arenaHealth = arenaBot.GetComponent<Health>();
                Assert.That(arenaCombat.enabled && arenaHealth.enabled, Is.True);
                Assert.That(arenaBot.layer, Is.EqualTo(8));
                Assert.That(arenaHealth.CurrentHealth, Is.EqualTo(10));
                Assert.That(arenaHealth.MaxHealth, Is.EqualTo(10));
                var serialized = new SerializedObject(arenaCombat);
                Assert.That(serialized.FindProperty("inputHandler").objectReferenceValue, Is.SameAs(arenaPlayer.GetComponent<PlayerInputHandler>()));
                Assert.That(serialized.FindProperty("targetLayerMask").intValue, Is.EqualTo(1 << 8));
            }
            finally { SceneManager.UnloadSceneAsync(arena); }
        }

        [UnityTest]
        public IEnumerator OfflineSprintThrow_LaunchesWeaponFasterThanNormalThrow()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000f, -0.5f, 1000f); floor.transform.localScale = new Vector3(40f, 1f, 40f);
            Physics.SyncTransforms();
            var controller = player.GetComponent<PlayerController>();
            controller.enabled = true;
            controller.SetGameplayAllowed(true);
            try
            {
                yield return null;
                Assert.That(combat.TryApplyPickup(CombatPickupKind.RangedWeapon), Is.True);
                Assert.That(combat.TryThrow(0, -1), Is.True);
                var normalThrow = WeaponPickup.ActivePickups.Last(p => p.IsRuntimeSpawned && !p.IsBullet);
                var normalHorizontalSpeed = new Vector2(normalThrow.VelocityX, normalThrow.VelocityZ).magnitude;
                Assert.That(normalHorizontalSpeed, Is.EqualTo((float)SprintRules.BaseThrowSpeed).Within(0.05f));

                yield return new WaitForSeconds(1.05f);
                Assert.That(combat.TryApplyPickup(CombatPickupKind.RangedWeapon), Is.True);
                SetKeys(Key.W, Key.LeftShift);
                yield return null;
                Assert.That(controller.IsSprinting, Is.True);
                Assert.That(combat.TryThrow(0, -1), Is.True);
                var sprintThrow = WeaponPickup.ActivePickups.Last(p => p.IsRuntimeSpawned && !p.IsBullet);
                var sprintHorizontalSpeed = new Vector2(sprintThrow.VelocityX, sprintThrow.VelocityZ).magnitude;
                Assert.That(sprintHorizontalSpeed, Is.EqualTo((float)SprintRules.ThrowSpeed(true)).Within(0.05f));
                Assert.That(sprintHorizontalSpeed, Is.GreaterThan(normalHorizontalSpeed));
                SetKeys();
            }
            finally { Object.Destroy(floor); }
        }

        private static IEnumerator WaitForHealthChange(Health target)
        {
            var deadline = Time.timeAsDouble + 1;
            while (target.CurrentHealth == 10 && Time.timeAsDouble < deadline)
                yield return new WaitForFixedUpdate();
        }

        private static IEnumerator WaitForMeleeContact(Health target,int previous)
        {
            var deadline=Time.timeAsDouble+.3;
            while(target.CurrentHealth==previous && Time.timeAsDouble<deadline)yield return new WaitForFixedUpdate();
        }

        private void SetKeys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }
    }
}
#endif
