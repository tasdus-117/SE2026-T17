#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.Presentation;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Server.Sessions;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkBeanVisualTests : NetworkGameplayFixture
    {
        [UnityTest] public IEnumerator SyncedSlotsAndBuffSurviveDisableAndRespawn_WithoutSharedMaterialMutation()
        {
            yield return StartWorld();
            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(20, 1, 20);
            var markers = NetworkManager.startPositions.Where(t => t.name == "Combat start").ToArray();
            markers[0].position = new Vector3(997, 1, 997); markers[1].position = new Vector3(1003, 1, 1003);
            var statePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"); NetworkClient.RegisterPrefab(statePrefab);
            var lifecycle = manager.gameObject.AddComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1,
                shotRangeMetres: 1.8, countdownDurationSeconds: .1, matchDurationSeconds: 30, respawnDelaySeconds: .2,
                spawnProtectionSeconds: .01, minimumSafeSpawnDistanceMetres: .5), statePrefab, floor.GetComponent<BoxCollider>());
            lifecycle.BeginSession("visual-session", new[] { new LobbyMember { ConnectionId = 1, SlotIndex = 2 }, new LobbyMember { ConnectionId = 2, SlotIndex = 3 } });
            yield return Until(() => owner.CanAct && other.CanAct && owner.IsLifecycleBound);
            var mine = owner.GetComponentInChildren<BeanVisual>(); var theirs = other.GetComponentInChildren<BeanVisual>();
            yield return Until(() => mine.DisplayedSlot == 2 && theirs.DisplayedSlot == 3);
            var cream = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Bean/Cream.mat");
            var lavender = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Bean/Lavender.mat");
            var original = cream.GetColor("_BaseColor");
            Assert.That(mine.transform.Find("Body").GetComponent<Renderer>().sharedMaterial, Is.SameAs(cream));
            Assert.That(theirs.transform.Find("Body").GetComponent<Renderer>().sharedMaterial, Is.SameAs(lavender));
            Assert.That(mine.WeaponVisible, Is.False);
            var pickupPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab");
            NetworkClient.RegisterPrefab(pickupPrefab);
            var item = Track(Object.Instantiate(pickupPrefab, ownerServer.transform.position, Quaternion.identity)); NetworkServer.Spawn(item);
            Assert.That(item.GetComponent<NetworkLootItem>().TryCollectServer(ownerServer.GetComponent<NetworkPlayer>()), Is.True);
            yield return Until(() => mine.WeaponVisible && owner.GetComponent<NetworkCombat>().CurrentDamage == 2);
            Assert.That(theirs.WeaponVisible, Is.False);
            var official = owner.transform.position; var heading = owner.transform.rotation; var scale = owner.transform.localScale;
            yield return null; yield return null;
            Assert.That(owner.transform.position, Is.EqualTo(official)); Assert.That(owner.transform.rotation, Is.EqualTo(heading)); Assert.That(owner.transform.localScale, Is.EqualTo(scale));
            mine.enabled = false; yield return null; Assert.That(mine.WeaponVisible, Is.False);
            mine.enabled = true; yield return Until(() => mine.WeaponVisible && mine.DisplayedSlot == 2);
            var life = owner.LifeId;
            Assert.That(ownerServer.GetComponent<NetworkHealth>().TakeDamage(10), Is.True);
            yield return Until(() => !mine.WeaponVisible && owner.IsDead);
            yield return Until(() => owner.LifeId > life && owner.CanAct);
            Assert.That(mine.DisplayedSlot, Is.EqualTo(2)); Assert.That(mine.WeaponVisible, Is.False);
            Assert.That(cream.GetColor("_BaseColor"), Is.EqualTo(original));
            Assert.That(theirs.DisplayedSlot, Is.EqualTo(3));
        }
    }
}
#endif
