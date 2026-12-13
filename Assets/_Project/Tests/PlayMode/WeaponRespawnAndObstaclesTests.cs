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
        private IEnumerator Begin(int stage = 1)
        {
            yield return Host();
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(countdownDurationSeconds: .2, matchDurationSeconds: 90,
                respawnDelaySeconds: 4, spawnProtectionSeconds: .01),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            Connect(2); yield return Until(() => server.Room.Count == 2);
            ReadyRemote(2, true); view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable); manager.RequestRoomStart();
            yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage()); transport.SendFromVirtual(2, new AddPlayerMessage());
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
        [UnityTest] public IEnumerator SlippersSpawnEverySecondUpToFourAtValidPositions()
        {
            yield return Begin();
            var started = lifecycle.Session.Match.StartedAtSeconds.Value;
            Assert.That(Items, Is.Empty);
            for (var count = 1; count <= 4; count++)
            {
                var expected = count;
                yield return Until(() => Items.Length == expected);
                Assert.That(NetworkTime.localTime - started, Is.GreaterThanOrEqualTo(count));
                Assert.That(Items.All(i => i.Kind == CombatPickupKind.DamageBuff), Is.True);
                foreach (var item in Items) AssertPlacement(item);
            }
            var ids = Items.Select(i => i.netId).ToArray();
            yield return new WaitForSeconds(1.2f);
            Assert.That(Items.Select(i => i.netId), Is.EquivalentTo(ids), "Full cap must retain existing weapons without replacement.");
        }
        [UnityTest] public IEnumerator ThrownSlipperCountsTowardTheSharedFourItemCap()
        {
            yield return Begin(); yield return Until(() => Items.Length == 4); yield return Collect();
            yield return Until(() => Items.Length == 4);
            host.GetComponent<NetworkCombat>().RequestThrow();
            yield return Until(() => !host.HasEquippedWeapon);
            yield return new WaitForSeconds(1.2f);
            Assert.That(Items.Length, Is.LessThanOrEqualTo(4));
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
                yield return new WaitForSeconds(1.3f); Assert.That(Items, Is.Empty);
                blocker.SetActive(false); Physics.SyncTransforms();
                yield return Until(() => Items.Length > 0);
                Assert.That(Items.Length, Is.EqualTo(1)); AssertPlacement(Items[0]);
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
            Assert.That(NetworkTime.localTime - started, Is.GreaterThanOrEqualTo(12));
            Assert.That(Items.All(i => i.Kind == CombatPickupKind.Broom), Is.True);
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
