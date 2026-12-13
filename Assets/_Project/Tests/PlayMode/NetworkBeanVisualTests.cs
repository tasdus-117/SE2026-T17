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
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkBeanVisualTests : NetworkGameplayFixture
    {
        [UnityTest] public IEnumerator OwnerReplica_WalksAfterJumpWithServerComparableStride()
        {
            yield return StartWorld();
            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); floor.layer = 6;
            floor.transform.position = new Vector3(0, -.5f, 0); floor.transform.localScale = new Vector3(100, 1, 100);
            otherServer.transform.position = new Vector3(30, 1, 30);
            ownerServer.GetComponent<ArenaNetworkTransform>().ServerTeleport(new Vector3(-6, 1, -6), Quaternion.identity);
            ownerServer.GetComponent<SmallArena.Server.Simulation.ServerPlayerMovement>().enabled = true;
            owner.GetComponent<SmallArena.Client.PlayerController>().enabled = true;
            Physics.SyncTransforms();
            for (var i = 0; i < 60; i++) yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.Space)); InputSystem.Update();
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W)); InputSystem.Update();
            var serverFoot = ownerServer.transform.Find("VisualRoot/Foot0");
            var clientFoot = owner.transform.Find("VisualRoot/Foot0");
            var serverMin = float.PositiveInfinity; var serverMax = float.NegativeInfinity;
            var clientMin = float.PositiveInfinity; var clientMax = float.NegativeInfinity;
            var startY = ownerServer.transform.position.y; var highestY = startY;
            for (var i = 0; i < 180; i++)
            {
                yield return null;
                highestY = Mathf.Max(highestY, ownerServer.transform.position.y);
                if (i < 60) continue;
                serverMin = Mathf.Min(serverMin, serverFoot.localPosition.z); serverMax = Mathf.Max(serverMax, serverFoot.localPosition.z);
                clientMin = Mathf.Min(clientMin, clientFoot.localPosition.z); clientMax = Mathf.Max(clientMax, clientFoot.localPosition.z);
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            Debug.Log($"GAIT serverY={ownerServer.transform.position.y:R} clientY={owner.transform.position.y:R} serverRange={serverMax-serverMin:R} clientRange={clientMax-clientMin:R} clientFoot={clientFoot.localPosition}");
            Assert.That(highestY - startY, Is.GreaterThan(.5f), "The input must actually jump before testing the landing gait.");
            Assert.That(serverMax - serverMin, Is.GreaterThan(.4f), "The server must visibly swing its feet while walking.");
            Assert.That(clientMax - clientMin, Is.GreaterThan((serverMax - serverMin) * .75f), "The joiner's owner replica must retain the server's walking gait.");
            Assert.That(owner.GetComponent<CharacterController>().enabled, Is.False);
        }

        [UnityTest] public IEnumerator EightKeyboardDirections_ReplicateAuthoritativeHeadingAndKeepMuzzleLocalPose()
        {
            yield return StartWorld();
            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(100, 1, 100);
            otherServer.transform.position = new Vector3(1030, 1, 1030);
            var motor = ownerServer.GetComponent<SmallArena.Server.Simulation.ServerPlayerMovement>(); motor.enabled = true;
            owner.GetComponent<SmallArena.Client.PlayerController>().enabled = true;
            var keys = new[] { new[] { Key.W }, new[] { Key.S }, new[] { Key.A }, new[] { Key.D },
                new[] { Key.W, Key.A }, new[] { Key.S, Key.D }, new[] { Key.W, Key.D }, new[] { Key.S, Key.A } };
            var expected = new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right,
                new Vector2(-1,1).normalized, new Vector2(1,-1).normalized,
                new Vector2(1,1).normalized, new Vector2(-1,-1).normalized };
            var muzzle = owner.transform.Find("ShotMuzzle"); var visual = owner.GetComponentInChildren<BeanVisual>();
            for (var direction = 0; direction < keys.Length; direction++)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys[direction])); InputSystem.Update();
                yield return Until(() => Vector2.Distance(motor.AcceptedMove, expected[direction]) < .001f);
                var serverStart = ownerServer.transform.position; var clientStart = owner.transform.position;
                for (var i = 0; i < 60; i++) yield return null;
                var heading = new Vector3(expected[direction].x, 0, expected[direction].y);
                var serverDelta = ownerServer.transform.position - serverStart; var clientDelta = owner.transform.position - clientStart;
                Debug.Log($"BEAN keyboard={string.Join("+", keys[direction])} accepted={motor.AcceptedMove} serverDelta={serverDelta} clientDelta={clientDelta} actorForward={owner.transform.forward} visualForward={visual.transform.forward}");
                Assert.That(Vector3.Dot(serverDelta, heading), Is.GreaterThan(3));
                Assert.That(Vector3.Dot(clientDelta, heading), Is.GreaterThan(3));
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(visual.transform.forward, Vector3.up), heading), Is.LessThan(10));
                Assert.That(owner.GetComponent<CharacterController>().enabled, Is.False);
                Assert.That(Vector3.Angle(ownerServer.transform.forward, heading), Is.LessThan(.1f));
                Assert.That(Vector3.Angle(owner.transform.forward, heading), Is.LessThan(.1f));
                Assert.That(muzzle.localPosition, Is.EqualTo(new Vector3(0, .25f, 0)));
                Assert.That(muzzle.localRotation, Is.EqualTo(Quaternion.identity));
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
        }

        [UnityTest] public IEnumerator SeparateNativeClient_AnimatesRemoteReplicatedPoseWithoutLocalInput()
        {
            yield return StartWorld();
            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var visual = other.GetComponentInChildren<BeanVisual>();
            Assert.That(other.GetComponent<CharacterController>().enabled, Is.False);
            var rest = visual.transform.localRotation;
            for (var i = 0; i < 30; i++) yield return null;
            var start = otherServer.transform.position; var maximumAngle = 0f;
            for (var i = 0; i < 100; i++)
            {
                otherServer.transform.position = start + Vector3.right * (i * .04f); Physics.SyncTransforms(); yield return null;
                maximumAngle = Mathf.Max(maximumAngle, Quaternion.Angle(rest, visual.transform.localRotation));
            }
            Assert.That(Vector3.Distance(other.transform.position, start), Is.GreaterThan(2));
            Assert.That(maximumAngle, Is.GreaterThan(4), "A non-owner replica must animate received pose.");
            Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(visual.transform.forward, Vector3.up), Vector3.right), Is.LessThan(10));
            Assert.That(other.transform.localScale, Is.EqualTo(Vector3.one));
        }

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
            typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress && owner.CanAct && other.CanAct
                && owner.LifeId == lifecycle.Session.ByConnection(1).LifeId);
            var pickupPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab");
            NetworkClient.RegisterPrefab(pickupPrefab);
            var item = Track(Object.Instantiate(pickupPrefab, ownerServer.transform.position, Quaternion.identity)); NetworkServer.Spawn(item);
            Assert.That(item.GetComponent<NetworkLootItem>().TryCollectServer(ownerServer.GetComponent<NetworkPlayer>()), Is.True);
            yield return Until(() => mine.WeaponVisible && owner.GetComponent<NetworkCombat>().CurrentDamage == 2);
            Assert.That(theirs.WeaponVisible, Is.False);
            var official = owner.transform.position; var heading = owner.transform.rotation; var scale = owner.transform.localScale;
            yield return null; yield return null;
            Assert.That(owner.transform.position, Is.EqualTo(official)); Assert.That(owner.transform.rotation, Is.EqualTo(heading)); Assert.That(owner.transform.localScale, Is.EqualTo(scale));
            var stableHeading = Vector3.ProjectOnPlane(mine.transform.forward, Vector3.up);
            mine.enabled = false; yield return null; Assert.That(mine.WeaponVisible, Is.False);
            Assert.That(mine.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(Vector3.Angle(mine.transform.forward, stableHeading), Is.LessThan(.01f));
            Assert.That(Vector3.Angle(mine.transform.up, Vector3.up), Is.LessThan(.01f));
            mine.enabled = true; yield return Until(() => mine.WeaponVisible && mine.DisplayedSlot == 2);
            var life = owner.LifeId;
            Assert.That(ownerServer.GetComponent<NetworkHealth>().TakeDamage(10), Is.True);
            yield return Until(() => !mine.WeaponVisible && owner.IsDead);
            yield return null;
            Assert.That(mine.transform.localScale.y, Is.InRange(.84f, 1f), "Death uses its bounded comic squash, not the previous gait.");
            Assert.That(mine.transform.Find("Face/DeathEyes").gameObject.activeSelf, Is.True);
            Assert.That(mine.transform.Find("Face/Tongue").gameObject.activeSelf, Is.True);
            yield return Until(() => owner.LifeId > life && owner.CanAct);
            Assert.That(mine.DisplayedSlot, Is.EqualTo(2)); Assert.That(mine.WeaponVisible, Is.False);
            Assert.That(mine.transform.localScale.y, Is.InRange(.84f, 1.08f), "Respawn uses a bounded landing recovery.");
            yield return null;
            Assert.That(mine.transform.Find("Face/Tongue").gameObject.activeSelf, Is.False);
            Assert.That(mine.transform.Find("Face/Eye0").gameObject.activeSelf, Is.True);
            Assert.That(cream.GetColor("_BaseColor"), Is.EqualTo(original));
            Assert.That(theirs.DisplayedSlot, Is.EqualTo(3));
        }
    }
}
#endif
