#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Mirror;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Server.Combat;
using SmallArena.Server.Sessions;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class WeaponRespawnAndObstaclesTests : LobbyTestFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private NetworkHealth host, guest;
        private NetworkLootItem[] Items => NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>())
            .Where(i => i != null && !i.IsBullet && !i.IsCollected).ToArray();

        [Test] public void BatchPlacementFailsWithoutPartialResultsWhenOnlyOneSpotFits()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.layer = 6;
            floor.transform.position = new Vector3(4000, -.1f, 4000);
            floor.transform.localScale = new Vector3(3, .2f, 3);
            try
            {
                Physics.SyncTransforms();
                Assert.That(LootSpawnPlacement.TrySelectBatch(floor.GetComponent<Collider>(), Array.Empty<Vector3>(),
                    Array.Empty<Vector3>(), 17, 1, out var single, out _, -1), Is.True);
                Assert.That(single.Length, Is.EqualTo(1));
                Assert.That(LootSpawnPlacement.TrySelectBatch(floor.GetComponent<Collider>(), Array.Empty<Vector3>(),
                    Array.Empty<Vector3>(), 17, 2, out var batch, out _, -1), Is.False);
                Assert.That(batch, Is.Empty, "A cramped island must retry the entire wave, not expose a partial spawn.");
            }
            finally { Object.DestroyImmediate(floor); }
        }
        private IEnumerator Begin(int stage = 1, int playerCount = 2)
        {
            yield return Host();
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(countdownDurationSeconds: .2, matchDurationSeconds: 90,
                respawnDelaySeconds: 4, spawnProtectionSeconds: .01),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            for (var id = 2; id <= playerCount; id++) Connect(id);
            yield return Until(() => server.Room.Count == playerCount);
            for (var id = 2; id <= playerCount; id++) ReadyRemote(id, true);
            view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable); manager.RequestRoomStart();
            yield return Until(() => NetworkClient.localPlayer != null);
            for (var id = 2; id <= playerCount; id++)
            {
                transport.SendFromVirtual(id, new ReadyMessage());
                transport.SendFromVirtual(id, new AddPlayerMessage());
            }
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            host = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            guest = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
            while (lifecycle.Session.StageIndex < stage)
            {
                ExpireStage();
                yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            }
        }
        private void ExpireStage() => typeof(MatchSessionRuntime)
            .GetMethod("AdvanceOrEndStage", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
        private IEnumerator Collect()
        {
            yield return Until(() => host.CanAct && Items.Length > 0);
            var item = Items[0];
            host.GetComponent<NetworkTransformReliable>().ServerTeleport(item.transform.position + Vector3.up * .74f, Quaternion.identity);
            Physics.SyncTransforms();
            Assert.That(item.TryCollectServer(host.GetComponent<NetworkPlayer>()), Is.True);
            Assert.That(host.WeaponKind, Is.EqualTo(WeaponKind.Slipper));
        }
        private void AssertPlacement(NetworkLootItem item)
        {
            var p = item.transform.position;
            Assert.That(ArenaTerrain.Islands[lifecycle.Session.CurrentStage.IslandIndex].Contains(p.x, p.z), Is.True);
            Assert.That(Physics.Raycast(p + Vector3.up * 3, Vector3.down, out var hit, 5, 1 << 6), Is.True);
            Assert.That(hit.collider, Is.SameAs(lifecycle.ArenaFloor));
            Assert.That(p.y - hit.point.y, Is.EqualTo(.3f).Within(.01f));
            Assert.That(Physics.OverlapBox(new Vector3(p.x, hit.point.y + .94f, p.z), Vector3.one * .8f,
                Quaternion.identity, (1 << 6) | (1 << 7), QueryTriggerInteraction.Ignore).Any(c => c != lifecycle.ArenaFloor), Is.False);
        }
        [UnityTest] public IEnumerator SlapIslandHasNoPickupsDuringPreparationOrCombat()
        {
            yield return Begin(0); yield return new WaitForSeconds(1.2f);
            Assert.That(Items, Is.Empty);
        }
        [UnityTest] public IEnumerator TwoPlayerWavesSpawnTwoDistinctWeaponsAndAccumulate() => AssertWaves(2);
        [UnityTest] public IEnumerator ThreePlayerWavesSpawnThreeDistinctWeaponsAndAccumulate() => AssertWaves(3);
        [UnityTest] public IEnumerator FourPlayerWavesSpawnFourDistinctWeaponsAndAccumulate() => AssertWaves(4);
        private IEnumerator AssertWaves(int playerCount)
        {
            yield return Begin(playerCount: playerCount);
            var started = lifecycle.Session.Match.StartedAtSeconds.Value;
            var stageDef = MatchStageRules.ForStage(1);
            var cap = stageDef.MaxActiveWeapons;
            var interval = stageDef.WeaponSpawnIntervalSeconds;
            Assert.That(Items, Is.Empty);
            uint[] previousIds = Array.Empty<uint>();
            for (var wave = 1; wave <= 3; wave++)
            {
                var previousCount = Items.Length;
                var expected = Math.Min(cap, previousCount + playerCount);
                if (expected == previousCount)
                {
                    yield return new WaitForSeconds((float)interval + .5f);
                    Assert.That(Items.Length, Is.EqualTo(cap), "Active ground weapons must never exceed MaxActiveWeapons.");
                    break;
                }
                yield return Until(() => Items.Length > previousCount);
                Assert.That(Items.Length, Is.EqualTo(expected), "Each spawn must commit a player-sized wave clamped to MaxActiveWeapons.");
                Assert.That(NetworkTime.localTime - started, Is.GreaterThanOrEqualTo(wave * interval));
                Assert.That(Items.All(i => i.Kind == CombatPickupKind.DamageBuff), Is.True);
                foreach (var item in Items) AssertPlacement(item);
                var current = Items;
                Assert.That(previousIds.All(id => current.Any(item => item.netId == id)), Is.True, "New waves must preserve old weapons.");
                for (var a = 0; a < current.Length; a++)
                    for (var b = a + 1; b < current.Length; b++)
                        Assert.That(Vector2.Distance(new Vector2(current[a].transform.position.x, current[a].transform.position.z),
                            new Vector2(current[b].transform.position.x, current[b].transform.position.z)), Is.GreaterThanOrEqualTo(2f));
                previousIds = current.Select(item => item.netId).ToArray();
            }
        }
        [UnityTest] public IEnumerator ThrowPreservesAccumulatedGroundWeapons()
        {
            yield return Begin(); yield return Until(() => Items.Length == 4); yield return Collect();
            yield return Until(() => Items.Length >= 5);
            var ids = Items.Select(item => item.netId).ToArray();
            host.GetComponent<NetworkCombat>().RequestThrow();
            yield return Until(() => !host.HasEquippedWeapon);
            Assert.That(ids.All(id => Items.Any(item => item.netId == id)), Is.True, "Throwing must not evict earlier waves.");
        }
        [UnityTest] public IEnumerator DeathClearsHeldWeaponAndRespawnsAfterFourSeconds()
        {
            yield return Begin(); yield return Collect();
            var life = host.LifeId; var diedAt = NetworkTime.localTime;
            Assert.That(host.TakeDamage(10), Is.True);
            Assert.That(host.HasEquippedWeapon, Is.False);
            yield return new WaitForSeconds(3.8f);
            Assert.That(host.LifeId, Is.EqualTo(life)); Assert.That(host.CanAct, Is.False);
            yield return Until(() => host.LifeId == life + 1 && host.CanAct);
            Assert.That(NetworkTime.localTime - diedAt, Is.GreaterThanOrEqualTo(4));
            Assert.That(host.CurrentHealth, Is.EqualTo(10)); Assert.That(host.HasEquippedWeapon, Is.False);
            Assert.That(ArenaTerrain.Islands[1].Contains(host.transform.position.x, host.transform.position.z), Is.True);
        }
        [UnityTest] public IEnumerator GuestDisconnectDoesNotChangeStageSpawnPolicyOrLeakItemsOnTeardown()
        {
            yield return Begin(); transport.DisconnectVirtual(2);
            yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            yield return Until(() => Items.Length > 0);
            Assert.That(Items.All(i => i.Kind == CombatPickupKind.DamageBuff), Is.True);
            manager.StopHost(); yield return null;
            Assert.That(NetworkServer.active, Is.False); Assert.That(NetworkServer.spawned, Is.Empty);
        }
        [UnityTest] public IEnumerator BlockedIslandRetriesWithoutBurstAndPlacesAfterClearanceReturns()
        {
            yield return Begin();
            var island = ArenaTerrain.Islands[1];
            var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube); blocker.layer = 6;
            blocker.transform.position = new Vector3((float)island.CenterX, 1.5f, (float)island.CenterZ);
            blocker.transform.localScale = new Vector3((float)island.SizeX + 4, 3, (float)island.SizeZ + 4);
            Physics.SyncTransforms();
            try
            {
                yield return new WaitForSeconds(3.3f); Assert.That(Items, Is.Empty);
                blocker.SetActive(false); Physics.SyncTransforms();
                yield return Until(() => Items.Length > 0);
                Assert.That(Items.Length, Is.EqualTo(2)); foreach (var item in Items) AssertPlacement(item);
            }
            finally { Object.Destroy(blocker); }
        }
        [UnityTest] public IEnumerator StageTransitionClearsSlippersAndOnlySpawnsBroomAfterTwelveSeconds()
        {
            yield return Begin(); yield return Collect();
            host.GetComponent<NetworkCombat>().RequestThrow();
            yield return Until(() => Items.Any(i => i.IsFlying));
            ExpireStage(); yield return null;
            Assert.That(Items, Is.Empty); Assert.That(host.CanAct, Is.False);
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            var started = lifecycle.Session.Match.StartedAtSeconds.Value;
            yield return new WaitForSeconds(1.2f); Assert.That(Items, Is.Empty);
            yield return Until(() => Items.Length > 0);
            Assert.That(NetworkTime.localTime - started, Is.GreaterThanOrEqualTo(MatchStageRules.ForStage(2).WeaponSpawnIntervalSeconds));
            Assert.That(Items.All(i => i.Kind == CombatPickupKind.Broom), Is.True);
        }
        [UnityTest] public IEnumerator OnlineStage5_RespectsMaxActiveWeaponsCapAndSpawnsOnlyAllowedPickups()
        {
            yield return Begin(stage: 4, playerCount: 4);
            var cap = MatchStageRules.ForStage(4).MaxActiveWeapons;
            var interval = MatchStageRules.ForStage(4).WeaponSpawnIntervalSeconds;
            yield return Until(() => Items.Length == 4);
            yield return Until(() => Items.Length == 8);
            yield return Until(() => Items.Length == cap);
            Assert.That(Items.Length, Is.EqualTo(cap), "Stage 5 wave 3 must clamp batch to MaxActiveWeapons (10).");
            yield return new WaitForSeconds((float)interval + .5f);
            Assert.That(Items.Length, Is.EqualTo(cap), "Online Stage 5 must never exceed MaxActiveWeapons.");
            Assert.That(Items.All(i => MatchStageRules.AllowsPickup(4, i.Kind)), Is.True);
            foreach (var item in Items) AssertPlacement(item);
        }
        [UnityTest] public IEnumerator MatchEndCancelsStageScheduleAndDestroysRoundLoot()
        {
            yield return Begin(); yield return Until(() => Items.Length > 0);
            typeof(MatchSessionRuntime).GetMethod("End", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
            yield return null; yield return null;
            Assert.That(Items, Is.Empty);
            yield return new WaitForSeconds(1.2f); Assert.That(Items, Is.Empty);
        }
    }
}
#endif
