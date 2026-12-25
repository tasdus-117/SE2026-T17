#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Mirror;
using Mirror.RemoteCalls;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using SmallArena.Server.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public struct CheatFixtureFence : NetworkMessage { public int Value; }

    /// <summary>
    /// Dedicated PlayMode anti-cheat fixture covering all 9 attack categories in docs/testing/test-plan.md.
    /// Every test exercises real Mirror command/message deserialization and asserts authoritative server state.
    /// </summary>
    public sealed class NetworkCheatResistanceTests : LobbyTestFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private ServerReconnectController reconnect;
        private NetworkHealth hostActor;
        private NetworkHealth peerActor;
        private readonly Dictionary<int, SessionCredentialAssignedMessage> credentials = new Dictionary<int, SessionCredentialAssignedMessage>();
        private readonly Dictionary<int, MatchBaselineSnapshot> baselines = new Dictionary<int, MatchBaselineSnapshot>();
        private readonly Dictionary<int, ReconnectRejectedReason> reconnectRejections = new Dictionary<int, ReconnectRejectedReason>();
        private int fenceObserved;
        private int fenceCounter;
        private ulong shotSeq;
        private uint moveSeq;

        private void ObserveVirtual(int connection, ushort type, NetworkReader reader)
        {
            if (type == NetworkMessages.GetId<SessionCredentialMessage>())
                credentials[connection] = reader.Read<SessionCredentialMessage>().Value;
            else if (type == NetworkMessages.GetId<ReconnectBaselineMessage>())
                baselines[connection] = reader.Read<ReconnectBaselineMessage>().Value;
            else if (type == NetworkMessages.GetId<ReconnectRejectedMessage>())
                reconnectRejections[connection] = reader.Read<ReconnectRejectedMessage>().Reason;
        }

        [UnityTearDown]
        public IEnumerator DetachCheatObservers()
        {
            if (transport != null) transport.MessageToVirtual -= ObserveVirtual;
            credentials.Clear();
            baselines.Clear();
            reconnectRejections.Clear();
            yield break;
        }

        private IEnumerator StartLiveMatch(
            int stage = 4,
            double countdown = 0.1,
            double respawn = 3.0,
            double protection = 0.01,
            double grace = 15.0,
            int targetKills = 0,
            int maximumLives = 0,
            double matchDuration = 60.0,
            int stageCount = MatchStageRules.TotalStages,
            bool waitInProgress = true)
        {
            credentials.Clear();
            baselines.Clear();
            reconnectRejections.Clear();
            fenceObserved = 0;
            fenceCounter = 0;
            shotSeq = 0;
            moveSeq = 100;
            transport.MessageToVirtual += ObserveVirtual;

            yield return Host();
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            reconnect = manager.GetComponent<ServerReconnectController>();
            lifecycle.Configure(new GameplayConfiguration(
                maxHealth: 10,
                shotDamage: 1,
                shotCooldownSeconds: 1.0,
                shotRangeMetres: 1.8,
                countdownDurationSeconds: countdown,
                spawnProtectionSeconds: protection,
                respawnDelaySeconds: respawn,
                matchDurationSeconds: matchDuration,
                reconnectGraceSeconds: grace,
                postMatchDurationSeconds: 30.0,
                targetKills: targetKills,
                maximumLives: maximumLives,
                enableRangedWeapons: true,
                weaponRespawnDelaySeconds: 30.0,
                stageCount: stageCount),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));

            Connect(2);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(2));
            ReadyRemote(2, true);
            view.ReadyButton.onClick.Invoke();
            yield return Until(() => view.StartButton.interactable);
            manager.RequestRoomStart();
            yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage());
            transport.SendFromVirtual(2, new AddPlayerMessage());
            NetworkServer.RegisterHandler<CheatFixtureFence>((_, message) => fenceObserved = message.Value);

            if (!waitInProgress)
            {
                yield return Until(() => lifecycle.Session != null
                    && lifecycle.Session.Phase == MatchLifecyclePhase.Countdown
                    && NetworkServer.connections.ContainsKey(2)
                    && NetworkServer.connections[2].identity != null);
                hostActor = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
                peerActor = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
                ClearIslandCenterCover(lifecycle.Session.StageIndex);
                yield break;
            }

            yield return Until(() => lifecycle.Session != null && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            hostActor = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            peerActor = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();

            if (stage > 0) yield return AdvanceToStage(stage);
            yield return Until(() => hostActor.CanBeDamaged && peerActor.CanBeDamaged);
            ClearIslandCenterCover(lifecycle.Session.StageIndex);
        }

        private IEnumerator AdvanceToStage(int targetStage, bool waitForInProgress = true)
        {
            var transition = typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", BindingFlags.NonPublic | BindingFlags.Instance);
            while (lifecycle.Session.StageIndex < targetStage)
            {
                transition.Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
                lifecycle.PublishNow();
                if (lifecycle.Session.StageIndex == targetStage && !waitForInProgress) yield break;
                yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            }
            Assert.That(lifecycle.Session.StageIndex, Is.EqualTo(targetStage));
        }

        private static void ClearIslandCenterCover(int stage)
        {
            var island = ArenaTerrain.Islands[Mathf.Clamp(stage, 0, ArenaTerrain.Islands.Count - 1)];
            var lane = new Bounds(new Vector3((float)island.CenterX, 1.5f, (float)island.CenterZ), new Vector3(12f, 6f, 12f));
            foreach (var arena in Object.FindObjectsByType<ArenaObstacles>())
                foreach (var col in arena.GetComponentsInChildren<Collider>())
                    if (col.enabled && col != arena.FloorCollider && col.bounds.Intersects(lane))
                        col.enabled = false;
            Physics.SyncTransforms();
        }

        private static Vector3 IslandPoint(int stage, float dx, float dz)
        {
            var island = ArenaTerrain.Islands[Mathf.Clamp(stage, 0, ArenaTerrain.Islands.Count - 1)];
            var x = island.CenterX + dx;
            var z = island.CenterZ + dz;
            return new Vector3((float)x, (float)ArenaTerrain.Height(x, z) + 1.05f, (float)z);
        }

        private static void Place(NetworkHealth actor, Vector3 pos)
        {
            actor.GetComponent<NetworkTransformReliable>().ServerTeleport(pos, Quaternion.identity);
            Physics.SyncTransforms();
        }

        private void ArrangeOnCurrentIsland(float separation = 1.2f)
        {
            var stage = lifecycle.Session.StageIndex;
            Place(hostActor, IslandPoint(stage, 0f, -separation * 0.5f));
            Place(peerActor, IslandPoint(stage, 0f, separation * 0.5f));
        }

        private NetworkLootItem SpawnLoot(CombatPickupKind kind, Vector3 position)
        {
            var prefab = manager.GetComponent<ArenaLootSpawner>().LootPrefab;
            var item = Object.Instantiate(prefab, position, Quaternion.identity).GetComponent<NetworkLootItem>();
            item.ConfigureKind(kind);
            NetworkServer.Spawn(item.gameObject);
            return item;
        }

        private static ushort ResolveCommandHash(string methodSubstring)
        {
            for (var n = 0; n <= ushort.MaxValue; n++)
            {
                var del = RemoteProcedureCalls.GetDelegate((ushort)n);
                if (del != null && del.Method.Name.Contains(methodSubstring))
                    return (ushort)n;
            }
            Assert.Fail("Could not resolve woven Command hash containing: " + methodSubstring);
            return 0;
        }

        private IEnumerator FlushVirtual(int connectionId = 2)
        {
            var expected = ++fenceCounter;
            transport.SendFromVirtual(connectionId, new CheatFixtureFence { Value = expected });
            yield return Until(() => fenceObserved == expected);
        }

        private void SendVirtualMovement(int connectionId, NetworkIdentity target, MovementInput input)
        {
            var hash = ResolveCommandHash("CmdSubmitMovement");
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(input);
                transport.SendFromVirtual(connectionId, new CommandMessage
                {
                    netId = target.netId,
                    componentIndex = target.GetComponent<NetworkMovement>().ComponentIndex,
                    functionHash = hash,
                    payload = writer.ToArraySegment()
                }, Channels.Unreliable);
            }
        }

        private void SendVirtualShot(int connectionId, NetworkIdentity target, ShotIntent intent)
        {
            var hash = ResolveCommandHash("CmdSubmitShot");
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(intent);
                transport.SendFromVirtual(connectionId, new CommandMessage
                {
                    netId = target.netId,
                    componentIndex = target.GetComponent<NetworkShotIntentAdapter>().ComponentIndex,
                    functionHash = hash,
                    payload = writer.ToArraySegment()
                });
            }
        }

        private void SendVirtualCombat(int connectionId, NetworkIdentity target, string methodSubstring, ShotIntent intent)
        {
            var hash = ResolveCommandHash(methodSubstring);
            using (var writer = NetworkWriterPool.Get())
            {
                writer.Write(intent);
                transport.SendFromVirtual(connectionId, new CommandMessage
                {
                    netId = target.netId,
                    componentIndex = target.GetComponent<NetworkCombat>().ComponentIndex,
                    functionHash = hash,
                    payload = writer.ToArraySegment()
                });
            }
        }

        private void SendVirtualPickupBound(int connectionId, NetworkIdentity target, uint itemNetId, long lifeId, uint bindingGeneration)
        {
            var hash = ResolveCommandHash("CmdRequestPickupBound");
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteVarUInt(itemNetId);
                writer.WriteVarLong(lifeId);
                writer.WriteVarUInt(bindingGeneration);
                transport.SendFromVirtual(connectionId, new CommandMessage
                {
                    netId = target.netId,
                    componentIndex = target.GetComponent<NetworkPlayer>().ComponentIndex,
                    functionHash = hash,
                    payload = writer.ToArraySegment()
                });
            }
        }

        private void SendVirtualAttackBound(int connectionId, NetworkIdentity target, Vector3 direction, long lifeId, uint bindingGeneration)
        {
            var hash = ResolveCommandHash("CmdPerformAttackBound");
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteVector3(direction);
                writer.WriteVarLong(lifeId);
                writer.WriteVarUInt(bindingGeneration);
                transport.SendFromVirtual(connectionId, new CommandMessage
                {
                    netId = target.netId,
                    componentIndex = target.GetComponent<NetworkPlayer>().ComponentIndex,
                    functionHash = hash,
                    payload = writer.ToArraySegment()
                });
            }
        }

        private void SendVirtualSwitchWeapon(int connectionId, NetworkIdentity target, long lifeId, uint bindingGeneration)
        {
            var hash = ResolveCommandHash("CmdSwitchWeapon");
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteVarLong(lifeId);
                writer.WriteVarUInt(bindingGeneration);
                transport.SendFromVirtual(connectionId, new CommandMessage
                {
                    netId = target.netId,
                    componentIndex = target.GetComponent<NetworkPlayer>().ComponentIndex,
                    functionHash = hash,
                    payload = writer.ToArraySegment()
                });
            }
        }

        private ShotIntent NextIntent(NetworkHealth actor, float aimX = 0f, float aimY = 0f, float aimZ = -1f, float aimDistance = 0f, bool secondarySlap = false, double? timestampOverride = null)
        {
            return new ShotIntent
            {
                AimX = aimX,
                AimY = aimY,
                AimZ = aimZ,
                AimDistance = aimDistance,
                LifeId = actor.LifeId,
                BindingGeneration = actor.BindingGeneration,
                Sequence = ++shotSeq,
                Timestamp = timestampOverride ?? NetworkTime.localTime,
                IsSecondarySlap = secondarySlap
            };
        }

        private static bool IsFiniteVector(Vector3 v)
            => !float.IsNaN(v.x) && !float.IsInfinity(v.x)
            && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
            && !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        private static float HorizontalDistance(Vector3 a, Vector3 b)
            => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static int CountSpawnedBullets()
            => NetworkServer.spawned.Values.Count(i => i != null && i.TryGetComponent<NetworkLootItem>(out var l) && l.IsBullet);

        private static int CountDroppedWeapons()
            => NetworkServer.spawned.Values.Count(i => i != null && i.TryGetComponent<NetworkLootItem>(out var l) && l.IsDroppedWeapon);

        // -------------------------------------------------------------------------
        // Category 1: Out-of-range inputs
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator OutOfRangeInputs_MovementAimDistancePitchAndPickup_AreRejectedOrClamped()
        {
            yield return StartLiveMatch(stage: 4);
            ArrangeOnCurrentIsland(4.0f);

            var peerMotor = peerActor.GetComponent<ServerPlayerMovement>();
            var peerCombat = peerActor.GetComponent<NetworkCombat>();

            // 1a. Oversized movement vectors clamp to unit magnitude and server MoveSpeed budget.
            foreach (var oversized in new[] { new Vector2(9999f, -9999f), new Vector2(float.MaxValue, float.MaxValue) })
            {
                var beforePos = peerActor.transform.position;
                var beforeTick = peerMotor.SimulationTick;
                var sent = ++moveSeq;
                SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
                {
                    Sequence = sent, MoveX = oversized.x, MoveZ = oversized.y,
                    LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
                });
                yield return Until(() => peerMotor.LastAcceptedSequence == sent);
                yield return new WaitForFixedUpdate();
                Assert.That(peerMotor.AcceptedMove.magnitude, Is.EqualTo(1f).Within(0.0001f));
                var budget = ServerPlayerMovement.MoveSpeed * Time.fixedDeltaTime * Math.Max(1u, peerMotor.SimulationTick - beforeTick);
                Assert.That(HorizontalDistance(beforePos, peerActor.transform.position), Is.LessThanOrEqualTo(budget + 0.005f));
            }

            // Stop movement for deterministic combat checks.
            SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
            {
                Sequence = ++moveSeq, MoveX = 0f, MoveZ = 0f,
                LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
            });
            yield return FlushVirtual();
            ArrangeOnCurrentIsland(4.0f);

            // 1b. Out-of-range pickup (> 1.5m) and non-existent netId are rejected cleanly.
            var farLoot = SpawnLoot(CombatPickupKind.RangedWeapon, peerActor.transform.position + Vector3.right * 4.5f);
            SendVirtualPickupBound(2, peerActor.netIdentity, farLoot.netId, peerActor.LifeId, peerActor.BindingGeneration);
            SendVirtualPickupBound(2, peerActor.netIdentity, 999999u, peerActor.LifeId, peerActor.BindingGeneration);
            yield return FlushVirtual();
            Assert.That(farLoot != null && !farLoot.IsCollected, Is.True, "Out-of-range loot must not be collected.");
            Assert.That(peerActor.HasEquippedWeapon, Is.False);
            NetworkServer.Destroy(farLoot.gameObject);

            // 1c. Negative/excessive AimDistance on Shot & Throw rejected; secondary slap rejected while armed.
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            foreach (var badDistance in new[] { -5f, -0.01f, 30.01f, 9999f, float.MaxValue })
            {
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, badDistance));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 0f, 0f, -1f, badDistance));
            }
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, secondarySlap: true));
            yield return FlushVirtual();
            Assert.That(peerActor.OwnsRangedWeapon, Is.True, "Out-of-range throw distances must not drop the equipped weapon.");
            Assert.That(peerActor.Ammunition, Is.EqualTo(12), "Out-of-range shot distances and armed secondary slap must not spend ammo.");
            Assert.That(CountSpawnedBullets(), Is.Zero);
            Assert.That(CountDroppedWeapons(), Is.Zero);

            // 1d. Extreme pitch AimY (+9999 / -9999) is clamped server-side with finite rays & flights.
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 9999f, -1f, 6f));
            yield return Until(() => peerActor.Ammunition == 11);
            var lastExec = peerCombat.LastExecution;
            Assert.That(IsFiniteVector(new Vector3(lastExec.ImpactX, lastExec.ImpactY, lastExec.ImpactZ)), Is.True);
            Assert.That(IsFiniteVector(peerActor.transform.position), Is.True);

            yield return Until(() => peerCombat.CooldownRemaining == 0);
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 0f, -9999f, -1f, 0f));
            yield return Until(() => !peerActor.OwnsRangedWeapon && CountDroppedWeapons() == 1);
            var thrown = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).First(i => i != null && i.IsDroppedWeapon);
            Assert.That(IsFiniteVector(thrown.FlightVelocity), Is.True);
        }

        [UnityTest]
        public IEnumerator OutOfRangeInputs_StageRestrictedWeaponCommands_AreRejected()
        {
            yield return StartLiveMatch(stage: 1);
            ArrangeOnCurrentIsland(1.2f);
            var peerCombat = peerActor.GetComponent<NetworkCombat>();
            var hpBefore = hostActor.CurrentHealth;
            var prevSeq = peerCombat.LastExecution.Sequence;

            // On Stage 1 (SlipperOnly), unarmed LMB, RMB secondary slap, and wrong-stage pickups must be rejected.
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, secondarySlap: false));
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, secondarySlap: true));
            var wrongBroom = SpawnLoot(CombatPickupKind.Broom, peerActor.transform.position);
            SendVirtualPickupBound(2, peerActor.netIdentity, wrongBroom.netId, peerActor.LifeId, peerActor.BindingGeneration);
            yield return FlushVirtual();

            Assert.That(peerCombat.LastExecution.Sequence, Is.EqualTo(prevSeq));
            Assert.That(hostActor.CurrentHealth, Is.EqualTo(hpBefore));
            Assert.That(wrongBroom != null && !wrongBroom.IsCollected, Is.True);
            Assert.That(peerActor.HasEquippedWeapon, Is.False);
            NetworkServer.Destroy(wrongBroom.gameObject);
        }

        // -------------------------------------------------------------------------
        // Category 2: NaN / Infinity payloads
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator NonFinitePayloads_NaNAndInfinity_AreRejectedAcrossMovementCombatAndThrow()
        {
            yield return StartLiveMatch(stage: 4);
            ArrangeOnCurrentIsland(4.0f);

            var peerMotor = peerActor.GetComponent<ServerPlayerMovement>();
            var peerCombat = peerActor.GetComponent<NetworkCombat>();
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.DamageBuff), Is.True); // Slipper (durability 4)
            var initialFacing = peerCombat.FacingDirection;
            var initialPos = peerActor.transform.position;
            var acceptedBefore = peerMotor.LastAcceptedSequence;

            // 2a. Non-finite movement vectors.
            var badMoves = new[]
            {
                new Vector2(float.NaN, 0f),
                new Vector2(0f, float.NaN),
                new Vector2(float.PositiveInfinity, 1f),
                new Vector2(1f, float.NegativeInfinity),
                new Vector2(float.NaN, float.PositiveInfinity)
            };
            foreach (var bad in badMoves)
            {
                SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
                {
                    Sequence = ++moveSeq, MoveX = bad.x, MoveZ = bad.y, Sprint = true,
                    LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
                });
            }

            // 2b. Non-finite CmdFacing, CmdBeginThrowCharge, CmdCancelThrowCharge, CmdThrow.
            var badFloats = new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (var f in badFloats)
            {
                SendVirtualCombat(2, peerActor.netIdentity, "CmdFacing", NextIntent(peerActor, f, 0f, 1f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdFacing", NextIntent(peerActor, 1f, 0f, f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdFacing", NextIntent(peerActor, 1f, 0f, 0f, 0f, false, double.NaN));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdBeginThrowCharge", NextIntent(peerActor, 0f, 0f, -1f, 0f, false, (double)f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdCancelThrowCharge", NextIntent(peerActor, 0f, 0f, -1f, 0f, false, (double)f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 0f, 0f, -1f, f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, f, 0f, -1f, 6f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 0f, f, -1f, 6f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 0f, 0f, f, 6f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 0f, 0f, -1f, 6f, false, (double)f));
            }
            yield return FlushVirtual();

            Assert.That(peerMotor.LastAcceptedSequence, Is.EqualTo(acceptedBefore), "Non-finite movement must not advance sequence.");
            Assert.That(IsFiniteVector(peerActor.transform.position), Is.True);
            Assert.That(HorizontalDistance(initialPos, peerActor.transform.position), Is.LessThan(0.05f));
            Assert.That(IsFiniteVector(peerCombat.FacingDirection), Is.True);
            Assert.That(peerCombat.FacingDirection.magnitude, Is.EqualTo(1f).Within(0.001f));
            Assert.That(peerCombat.FacingDirection, Is.EqualTo(initialFacing));
            Assert.That(peerActor.WeaponKind, Is.EqualTo(WeaponKind.Slipper), "Non-finite throw payloads must not drop equipped Slipper.");
            Assert.That(peerActor.Durability, Is.EqualTo(4));
            Assert.That(CountDroppedWeapons(), Is.Zero);

            // 2c. Non-finite CmdSubmitShot on FishGun (AimX, AimZ, AimDistance, Timestamp).
            peerActor.RemoveCombatBuff();
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            foreach (var f in badFloats)
            {
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, f, 0f, -1f, 6f));
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, f, 6f));
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, f));
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 6f, false, (double)f));
            }
            yield return FlushVirtual();
            Assert.That(peerActor.Ammunition, Is.EqualTo(12), "Non-finite shot payloads must not spend ammo.");
            Assert.That(CountSpawnedBullets(), Is.Zero);
            Assert.That(hostActor.CurrentHealth, Is.EqualTo(10));

            // 2d. AimY = NaN clamps safely to 0f without creating NaN projectiles, and valid movement still works.
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, float.NaN, -1f, 6f));
            yield return Until(() => peerActor.Ammunition == 11);
            var bullet = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).First(i => i != null && i.IsBullet);
            Assert.That(IsFiniteVector(bullet.FlightVelocity), Is.True);

            var validSeq = ++moveSeq;
            SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
            {
                Sequence = validSeq, MoveX = 1f, MoveZ = 0f,
                LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
            });
            yield return Until(() => peerMotor.LastAcceptedSequence == validSeq);
            Assert.That(peerMotor.AcceptedMove, Is.EqualTo(Vector2.right));
        }

        // -------------------------------------------------------------------------
        // Category 3: Command spam / flooding
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator CommandFlooding_MovementShotThrowChargePickupBurst_PreservesServerBudgets()
        {
            yield return StartLiveMatch(stage: 4);
            ArrangeOnCurrentIsland(5.0f);
            var peerMotor = peerActor.GetComponent<ServerPlayerMovement>();
            var peerCombat = peerActor.GetComponent<NetworkCombat>();
            var peerController = peerActor.GetComponent<CharacterController>();
            yield return Until(() => peerController.isGrounded);

            // 3a. Movement flood: 200 oversized commands with jump toggles in a single burst.
            var startPos = peerActor.transform.position;
            var startTick = peerMotor.SimulationTick;
            uint lastMove = 0;
            for (var i = 0; i < 200; i++)
            {
                lastMove = ++moveSeq;
                SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
                {
                    Sequence = lastMove, MoveX = 500f, MoveZ = 0f, JumpSequence = (uint)(i + 1), Sprint = false,
                    LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
                });
            }
            yield return Until(() => peerMotor.LastAcceptedSequence == lastMove);
            yield return new WaitForFixedUpdate();
            var maxAllowed = ServerPlayerMovement.MoveSpeed * Time.fixedDeltaTime * Math.Max(1u, peerMotor.SimulationTick - startTick);
            Assert.That(HorizontalDistance(startPos, peerActor.transform.position), Is.LessThanOrEqualTo(maxAllowed + 0.005f));

            // Stop horizontal motion.
            SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
            {
                Sequence = ++moveSeq, MoveX = 0f, MoveZ = 0f,
                LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
            });
            yield return FlushVirtual();
            ArrangeOnCurrentIsland(5.0f);

            // 3b. Rapid CmdSubmitShot burst (50 shots in one frame with FishGun).
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            for (var i = 0; i < 50; i++)
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 5f));
            yield return FlushVirtual();
            Assert.That(peerActor.Ammunition, Is.EqualTo(11), "50-shot flood must execute at most 1 shot per cooldown window.");
            Assert.That(CountSpawnedBullets(), Is.LessThanOrEqualTo(1));

            // 3c. Rapid charge + cancel + throw flood (50 bursts with Slipper).
            yield return Until(() => peerCombat.CooldownRemaining == 0);
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 1f, 0f, 0f, 0f));
            yield return Until(() => !peerActor.OwnsRangedWeapon);
            foreach (var d in NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).Where(i => i != null && i.IsDroppedWeapon).ToArray())
                NetworkServer.Destroy(d.gameObject);
            yield return Until(() => peerCombat.CooldownRemaining == 0);

            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.DamageBuff), Is.True);
            for (var i = 0; i < 50; i++)
            {
                SendVirtualCombat(2, peerActor.netIdentity, "CmdBeginThrowCharge", NextIntent(peerActor));
                if (i % 3 == 0) SendVirtualCombat(2, peerActor.netIdentity, "CmdCancelThrowCharge", NextIntent(peerActor));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 0f, 0f, -1f, 0f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdFacing", NextIntent(peerActor, 0f, 0f, -1f));
                SendVirtualCombat(2, peerActor.netIdentity, "CmdResetSlapCombo", NextIntent(peerActor));
            }
            yield return FlushVirtual();
            Assert.That(CountDroppedWeapons(), Is.EqualTo(1), "50-command throw/charge flood must spawn exactly 1 dropped Slipper.");
            Assert.That(peerActor.HasEquippedWeapon, Is.False);
            Assert.That(peerActor.Durability, Is.Zero);
            var drop = NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).Single(i => i != null && i.IsDroppedWeapon);
            Assert.That(drop.StoredDurability, Is.EqualTo(4));
            NetworkServer.Destroy(drop.gameObject);

            // 3d. Rapid CmdRequestPickupBound flood (50 commands on one item + post-destroy netId).
            var loot = SpawnLoot(CombatPickupKind.Broom, peerActor.transform.position);
            var lootNetId = loot.netId;
            for (var i = 0; i < 50; i++)
                SendVirtualPickupBound(2, peerActor.netIdentity, lootNetId, peerActor.LifeId, peerActor.BindingGeneration);
            yield return FlushVirtual();
            Assert.That(NetworkServer.spawned.ContainsKey(lootNetId), Is.False, "Loot item should be collected and destroyed once.");
            Assert.That(peerActor.WeaponKind, Is.EqualTo(WeaponKind.Broom));
            Assert.That(peerActor.Durability, Is.EqualTo(CombatLoadout.ClubDurability));
        }

        // -------------------------------------------------------------------------
        // Category 4: Replay & stale-epoch attacks
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator ReplayAndStaleEpoch_DuplicateSequencesStaleLifeAndBinding_DoNotExecuteOrPoisonState()
        {
            yield return StartLiveMatch(stage: 4, respawn: 0.05, protection: 0.01);
            ArrangeOnCurrentIsland(4.0f);
            var peerMotor = peerActor.GetComponent<ServerPlayerMovement>();
            var peerCombat = peerActor.GetComponent<NetworkCombat>();
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);

            // 4a. Stale timestamps, duplicate sequences, and out-of-order sequences across Shot/Throw.
            var firstShotSeq = ++shotSeq;
            var staleTimestamp = NetworkTime.localTime - 1.0;
            SendVirtualShot(2, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration,
                Sequence = firstShotSeq, Timestamp = staleTimestamp
            });
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", new ShotIntent
            {
                AimZ = -1f, LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration,
                Sequence = 1, Timestamp = staleTimestamp
            });
            yield return FlushVirtual();
            Assert.That(peerActor.Ammunition, Is.EqualTo(12), "Expired timestamp shot must be rejected.");
            Assert.That(peerActor.OwnsRangedWeapon, Is.True, "Expired timestamp throw must be rejected.");

            // Duplicate / older sequence replay on CmdSubmitShot after one valid shot.
            var validShotSeq = ++shotSeq;
            SendVirtualShot(2, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration,
                Sequence = validShotSeq, Timestamp = NetworkTime.localTime
            });
            yield return Until(() => peerActor.Ammunition == 11);
            yield return Until(() => peerCombat.CooldownRemaining == 0);

            SendVirtualShot(2, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration,
                Sequence = validShotSeq, Timestamp = NetworkTime.localTime
            });
            SendVirtualShot(2, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration,
                Sequence = validShotSeq - 1, Timestamp = NetworkTime.localTime
            });
            yield return FlushVirtual();
            Assert.That(peerActor.Ammunition, Is.EqualTo(11), "Duplicate and out-of-order shot sequences must be rejected even after cooldown.");

            // 4b. Stale LifeId after respawn across Movement, Shot, Throw, Pickup.
            var oldLife = peerActor.LifeId;
            Assert.That(peerActor.TakeDamage(10), Is.True);
            yield return Until(() => peerActor.LifeId == oldLife + 1 && peerActor.CanBeDamaged);
            ArrangeOnCurrentIsland(4.0f);
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            var staleLoot = SpawnLoot(CombatPickupKind.DamageBuff, peerActor.transform.position);
            var ammoBeforeStale = peerActor.Ammunition;
            var moveAcceptedBefore = peerMotor.LastAcceptedSequence;

            SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
            {
                Sequence = ++moveSeq, MoveX = 1f, MoveZ = 0f,
                LifeId = oldLife, BindingGeneration = peerActor.BindingGeneration
            });
            SendVirtualShot(2, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = oldLife, BindingGeneration = peerActor.BindingGeneration,
                Sequence = ++shotSeq, Timestamp = NetworkTime.localTime
            });
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", new ShotIntent
            {
                AimZ = -1f, LifeId = oldLife, BindingGeneration = peerActor.BindingGeneration,
                Sequence = ++shotSeq, Timestamp = NetworkTime.localTime
            });
            SendVirtualPickupBound(2, peerActor.netIdentity, staleLoot.netId, oldLife, peerActor.BindingGeneration);
            yield return FlushVirtual();

            Assert.That(peerMotor.LastAcceptedSequence, Is.EqualTo(moveAcceptedBefore), "Stale LifeId movement must be rejected.");
            Assert.That(peerActor.Ammunition, Is.EqualTo(ammoBeforeStale), "Stale LifeId shot must be rejected.");
            Assert.That(peerActor.OwnsRangedWeapon, Is.True, "Stale LifeId throw must be rejected.");
            Assert.That(staleLoot != null && !staleLoot.IsCollected, Is.True, "Stale LifeId pickup must be rejected.");
            NetworkServer.Destroy(staleLoot.gameObject);

            // 4c. Stale & unacked BindingGeneration across disconnect/reconnect must not execute or poison sequence watermarks.
            var proof = credentials[2];
            var oldGeneration = peerActor.BindingGeneration;
            transport.DisconnectVirtual(2);
            yield return Until(() => !NetworkServer.connections.ContainsKey(2));

            transport.ConnectResumeVirtual(5);
            yield return Until(() => NetworkServer.connections.ContainsKey(5));
            transport.SendFromVirtual(5, new ReconnectAttemptMessage
            {
                Value = new ReconnectAttemptRequest
                {
                    Version = ReconnectProtocol.Version,
                    RoomCode = proof.RoomCode,
                    RoomInstanceId = proof.RoomInstanceId,
                    PlayerSessionId = proof.PlayerSessionId,
                    UserId = proof.UserId,
                    ReconnectToken = proof.ReconnectToken,
                    RequestId = Guid.NewGuid().ToString("N")
                }
            });
            transport.SendFromVirtual(5, new ReadyMessage());
            yield return Until(() => baselines.ContainsKey(5));
            var snapshot = baselines[5];
            Assert.That(peerActor.CanAct, Is.False, "Rebound body must remain input-locked until baseline ACK.");

            SendVirtualMovement(5, peerActor.netIdentity, new MovementInput
            {
                Sequence = uint.MaxValue, MoveX = 1f, MoveZ = 0f,
                LifeId = peerActor.LifeId, BindingGeneration = snapshot.BindingGeneration
            });
            SendVirtualShot(5, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = peerActor.LifeId, BindingGeneration = snapshot.BindingGeneration,
                Sequence = ulong.MaxValue - 1, Timestamp = NetworkTime.localTime
            });
            SendVirtualCombat(5, peerActor.netIdentity, "CmdThrow", new ShotIntent
            {
                AimZ = -1f, LifeId = peerActor.LifeId, BindingGeneration = snapshot.BindingGeneration,
                Sequence = ulong.MaxValue - 1, Timestamp = NetworkTime.localTime
            });
            yield return FlushVirtual(5);
            Assert.That(peerMotor.AcceptedMove, Is.EqualTo(Vector2.zero));
            Assert.That(peerActor.Ammunition, Is.EqualTo(12));
            Assert.That(peerActor.OwnsRangedWeapon, Is.True);

            transport.SendFromVirtual(5, new ReconnectAckMessage
            {
                Value = new MatchBaselineAckMessage
                {
                    PlayerSessionId = snapshot.PlayerSessionId,
                    SnapshotId = snapshot.SnapshotId,
                    MatchSessionId = snapshot.MatchSessionId,
                    StateRevision = snapshot.StateRevision,
                    BindingGeneration = snapshot.BindingGeneration
                }
            });
            yield return Until(() => peerActor.CanAct);

            SendVirtualMovement(5, peerActor.netIdentity, new MovementInput
            {
                Sequence = 999999u, MoveX = 1f, MoveZ = 0f,
                LifeId = peerActor.LifeId, BindingGeneration = oldGeneration
            });
            SendVirtualShot(5, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = peerActor.LifeId, BindingGeneration = oldGeneration,
                Sequence = 999999ul, Timestamp = NetworkTime.localTime
            });
            SendVirtualCombat(5, peerActor.netIdentity, "CmdThrow", new ShotIntent
            {
                AimZ = -1f, LifeId = peerActor.LifeId, BindingGeneration = oldGeneration,
                Sequence = 999999ul, Timestamp = NetworkTime.localTime
            });
            yield return FlushVirtual(5);
            Assert.That(peerMotor.AcceptedMove, Is.EqualTo(Vector2.zero), "Stale BindingGeneration movement must be rejected.");
            Assert.That(peerActor.Ammunition, Is.EqualTo(12), "Stale BindingGeneration shot must be rejected.");
            Assert.That(peerActor.OwnsRangedWeapon, Is.True, "Stale BindingGeneration throw must be rejected.");

            // Fresh sequence 1 on current generation must succeed (proving watermarks were not poisoned).
            SendVirtualMovement(5, peerActor.netIdentity, new MovementInput
            {
                Sequence = 1u, MoveX = 1f, MoveZ = 0f,
                LifeId = peerActor.LifeId, BindingGeneration = snapshot.BindingGeneration
            });
            SendVirtualShot(5, peerActor.netIdentity, new ShotIntent
            {
                AimZ = -1f, AimDistance = 4f, LifeId = peerActor.LifeId, BindingGeneration = snapshot.BindingGeneration,
                Sequence = 1ul, Timestamp = NetworkTime.localTime
            });
            yield return FlushVirtual(5);
            Assert.That(peerMotor.AcceptedMove, Is.EqualTo(Vector2.right));
            Assert.That(peerActor.Ammunition, Is.EqualTo(11));
        }

        // -------------------------------------------------------------------------
        // Category 5: Acting while dead / wrong phase
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator ActingInWrongPhase_CountdownAndPostMatchEnded_RejectAllCommands()
        {
            // 5a. Prep Countdown phase rejects Movement, Shot (LMB + RMB slap), Legacy Attack, Throw, Charge, Pickup.
            yield return StartLiveMatch(stage: 0, countdown: 1.0, respawn: 3.0, protection: 0.01, targetKills: 1, stageCount: 5, waitInProgress: false);
            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            ArrangeOnCurrentIsland(1.2f);
            var countdownLoot = SpawnLoot(CombatPickupKind.DamageBuff, peerActor.transform.position);
            var countdownPos = peerActor.transform.position;

            SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
            {
                Sequence = ++moveSeq, MoveX = 1f, MoveZ = 0f, JumpSequence = 1, Sprint = true,
                LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
            });
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, false));
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, true));
            SendVirtualAttackBound(2, peerActor.netIdentity, Vector3.forward, peerActor.LifeId, peerActor.BindingGeneration);
            SendVirtualCombat(2, peerActor.netIdentity, "CmdBeginThrowCharge", NextIntent(peerActor));
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor));
            SendVirtualPickupBound(2, peerActor.netIdentity, countdownLoot.netId, peerActor.LifeId, peerActor.BindingGeneration);
            yield return FlushVirtual();
            yield return new WaitForFixedUpdate();

            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
            Assert.That(hostActor.CurrentHealth, Is.EqualTo(10), "Countdown must reject all attacks.");
            Assert.That(HorizontalDistance(countdownPos, peerActor.transform.position), Is.LessThan(0.01f), "Countdown must freeze movement.");
            Assert.That(countdownLoot != null && !countdownLoot.IsCollected, Is.True, "Countdown must reject pickup commands.");
            NetworkServer.Destroy(countdownLoot.gameObject);

            // Transition cleanly into InProgress -> Stage 4 -> Ended via targetKills=1.
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            yield return AdvanceToStage(4);
            yield return Until(() => hostActor.CanBeDamaged && peerActor.CanBeDamaged);
            ClearIslandCenterCover(4);
            ArrangeOnCurrentIsland(1.2f);
            Assert.That(hostActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            var endLoot = SpawnLoot(CombatPickupKind.Broom, peerActor.transform.position);
            Assert.That(peerActor.TakeDamageFrom(hostActor, 10), Is.True);
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.Ended);
            Assert.That(hostActor.Result, Is.EqualTo(PlayerMatchResult.Victory));
            var endedPos = hostActor.transform.position;

            // 5b. Post-match Ended phase rejects all gameplay commands from both loser and winner.
            SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
            {
                Sequence = ++moveSeq, MoveX = 1f, MoveZ = 0f,
                LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
            });
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, false));
            SendVirtualAttackBound(2, peerActor.netIdentity, Vector3.forward, peerActor.LifeId, peerActor.BindingGeneration);
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor));
            SendVirtualPickupBound(2, peerActor.netIdentity, endLoot.netId, peerActor.LifeId, peerActor.BindingGeneration);
            hostActor.GetComponent<NetworkShotIntentAdapter>().SubmitAim(0f, 1f);
            hostActor.GetComponent<NetworkCombat>().RequestThrow();
            yield return FlushVirtual();
            yield return new WaitForFixedUpdate();

            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(hostActor.CurrentHealth, Is.EqualTo(10));
            Assert.That(hostActor.Ammunition, Is.EqualTo(12), "Winner cannot spend ammo after Ended.");
            Assert.That(hostActor.OwnsRangedWeapon, Is.True, "Winner cannot throw weapon after Ended.");
            Assert.That(HorizontalDistance(endedPos, hostActor.transform.position), Is.LessThan(0.01f));
            Assert.That(endLoot != null && !endLoot.IsCollected, Is.True);
            NetworkServer.Destroy(endLoot.gameObject);
        }

        [UnityTest]
        public IEnumerator ActingWhileDead_DuringRespawnDelay_RejectsAllCommands()
        {
            yield return StartLiveMatch(stage: 4, countdown: 0.05, respawn: 5.0, protection: 0.01, targetKills: 5);
            ArrangeOnCurrentIsland(1.2f);
            Assert.That(hostActor.ApplyCombatPickup(CombatPickupKind.Broom), Is.True);
            var deadLoot = SpawnLoot(CombatPickupKind.RangedWeapon, peerActor.transform.position);
            Assert.That(peerActor.TakeDamageFrom(hostActor, 10), Is.True);
            Assert.That(peerActor.LifeState, Is.EqualTo(ParticipantLifeState.Respawning));
            Assert.That(peerActor.CanAct, Is.False);
            var corpsePos = peerActor.transform.position;

            SendVirtualMovement(2, peerActor.netIdentity, new MovementInput
            {
                Sequence = ++moveSeq, MoveX = 1f, MoveZ = 0f, JumpSequence = 2, Sprint = true,
                LifeId = peerActor.LifeId, BindingGeneration = peerActor.BindingGeneration
            });
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, false));
            SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, true));
            SendVirtualAttackBound(2, peerActor.netIdentity, Vector3.forward, peerActor.LifeId, peerActor.BindingGeneration);
            SendVirtualCombat(2, peerActor.netIdentity, "CmdBeginThrowCharge", NextIntent(peerActor));
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor));
            SendVirtualPickupBound(2, peerActor.netIdentity, deadLoot.netId, peerActor.LifeId, peerActor.BindingGeneration);
            yield return FlushVirtual();
            yield return new WaitForFixedUpdate();

            Assert.That(peerActor.LifeState, Is.EqualTo(ParticipantLifeState.Respawning));
            Assert.That(hostActor.CurrentHealth, Is.EqualTo(10), "Dead/respawning player cannot deal damage.");
            Assert.That(HorizontalDistance(corpsePos, peerActor.transform.position), Is.LessThan(0.01f), "Dead/respawning player cannot move.");
            Assert.That(deadLoot != null && !deadLoot.IsCollected, Is.True, "Dead/respawning player cannot collect loot.");
            NetworkServer.Destroy(deadLoot.gameObject);
        }

        // -------------------------------------------------------------------------
        // Category 6: Rapid-fire / cooldown bypass (Unarmed, Slipper, Broom, FishGun)
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator RapidFireCooldownBypass_AllWeapons_EnforcesServerCooldownAndNonNegativeResources()
        {
            yield return StartLiveMatch(stage: 4, countdown: 0.05, protection: 0.01);
            var peerCombat = peerActor.GetComponent<NetworkCombat>();
            var peerRuntime = lifecycle.Session.ByParticipant(peerActor.ParticipantId);
            var futureTime = NetworkTime.localTime + 999.0;

            // 6a. Unarmed burst inside 1.0s cooldown with forged future timestamps.
            ArrangeOnCurrentIsland(1.2f);
            var hpBefore = hostActor.CurrentHealth;
            var dmgBefore = peerRuntime.DamageDealt;
            for (var i = 0; i < 10; i++)
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, false, futureTime + i));
            yield return FlushVirtual();
            var unarmedDelta = hpBefore - hostActor.CurrentHealth;
            Assert.That(unarmedDelta, Is.InRange(1, 2), "Unarmed burst inside cooldown must deal exactly one slap hit (1 body or 2 face).");
            Assert.That(peerRuntime.DamageDealt - dmgBefore, Is.EqualTo(unarmedDelta));
            Assert.That(peerCombat.CooldownRemaining, Is.GreaterThan(0.2));

            // 6b. Slipper (throw-only, durability 4): melee burst rejected, throw burst spawns at most 1 drop, durability never negative.
            yield return Until(() => peerCombat.CooldownRemaining == 0);
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.DamageBuff), Is.True);
            Assert.That(peerActor.Durability, Is.EqualTo(4));
            var hpSlipper = hostActor.CurrentHealth;
            for (var i = 0; i < 8; i++)
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, false, NetworkTime.localTime + 500 + i));
            yield return FlushVirtual();
            Assert.That(hostActor.CurrentHealth, Is.EqualTo(hpSlipper), "Slipper melee attacks must be rejected.");
            Assert.That(peerActor.Durability, Is.EqualTo(4));
            for (var i = 0; i < 8; i++)
                SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 1f, 0f, 0f, 0f, false, NetworkTime.localTime + 600 + i));
            yield return FlushVirtual();
            Assert.That(CountDroppedWeapons(), Is.EqualTo(1));
            Assert.That(peerActor.Durability, Is.GreaterThanOrEqualTo(0));
            foreach (var d in NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).Where(i => i != null && i.IsDroppedWeapon).ToArray())
                NetworkServer.Destroy(d.gameObject);

            // 6c. Broom (0.95s cooldown, durability 12): burst 10 attacks -> durability 12 -> 11; last durability 1 -> 0 never negative.
            yield return Until(() => peerCombat.CooldownRemaining == 0);
            ArrangeOnCurrentIsland(5.0f);
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.Broom), Is.True);
            Assert.That(peerActor.Durability, Is.EqualTo(12));
            for (var i = 0; i < 10; i++)
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, false, NetworkTime.localTime + 700 + i));
            yield return FlushVirtual();
            Assert.That(peerActor.Durability, Is.EqualTo(11), "Broom rapid-fire burst inside 0.95s cooldown must consume exactly 1 durability.");
            Assert.That(peerCombat.CooldownRemaining, Is.GreaterThan(0.2));

            yield return Until(() => peerCombat.CooldownRemaining == 0);
            peerActor.RemoveCombatBuff();
            Assert.That(peerActor.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.Broom, 0, 1, 0)), Is.True);
            Assert.That(peerActor.Durability, Is.EqualTo(1));
            for (var i = 0; i < 10; i++)
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 0f, false, NetworkTime.localTime + 800 + i));
            yield return FlushVirtual();
            Assert.That(peerActor.Durability, Is.EqualTo(0), "Last-durability broom burst must never underflow below 0.");
            Assert.That(peerActor.HasEquippedWeapon, Is.False);

            // 6d. FishGun (1.0s cooldown, magazine 12): burst 15 shots -> ammo 12 -> 11, 1 bullet; 0-ammo burst stays 0.
            yield return Until(() => peerCombat.CooldownRemaining == 0);
            Assert.That(peerActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            Assert.That(peerActor.Ammunition, Is.EqualTo(12));
            for (var i = 0; i < 15; i++)
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 5f, false, NetworkTime.localTime + 900 + i));
            yield return FlushVirtual();
            Assert.That(peerActor.Ammunition, Is.EqualTo(11), "FishGun rapid-fire burst inside 1.0s cooldown must spend exactly 1 round.");
            Assert.That(CountSpawnedBullets(), Is.LessThanOrEqualTo(1));
            Assert.That(peerCombat.CooldownRemaining, Is.GreaterThan(0.2));

            yield return Until(() => peerCombat.CooldownRemaining == 0);
            SendVirtualCombat(2, peerActor.netIdentity, "CmdThrow", NextIntent(peerActor, 1f, 0f, 0f, 0f));
            yield return Until(() => !peerActor.OwnsRangedWeapon);
            foreach (var item in NetworkServer.spawned.Values.Select(i => i.GetComponent<NetworkLootItem>()).Where(i => i != null).ToArray())
                NetworkServer.Destroy(item.gameObject);
            yield return Until(() => peerCombat.CooldownRemaining == 0);

            Assert.That(peerActor.RecoverCombatWeapon(new CombatWeaponDrop(CombatPickupKind.RangedWeapon, 0, 0)), Is.True);
            Assert.That(peerActor.Ammunition, Is.Zero);
            for (var i = 0; i < 10; i++)
                SendVirtualShot(2, peerActor.netIdentity, NextIntent(peerActor, 0f, 0f, -1f, 5f, false, NetworkTime.localTime + 1000 + i));
            yield return FlushVirtual();
            Assert.That(peerActor.Ammunition, Is.Zero, "Empty FishGun burst must never underflow ammo below 0.");
            Assert.That(CountSpawnedBullets(), Is.Zero);
        }

        // -------------------------------------------------------------------------
        // Category 7: Local speed / position / stamina tampering
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator LocalSpeedPositionAndStaminaTampering_ServerAuthorityHolds()
        {
            // 7a. Separate Server + Native Client: local Transform.position tamper & forged transform upload cannot teleport server.
            credentials.Clear();
            baselines.Clear();
            reconnectRejections.Clear();
            fenceObserved = 0;
            fenceCounter = 0;
            shotSeq = 0;
            transport.MessageToVirtual += ObserveVirtual;
            manager.onlineScene = "";
            manager.autoCreatePlayer = false;
            Object.DontDestroyOnLoad(manager.gameObject);
            manager.StartServer();
            Connect(2);
            yield return Until(() => credentials.ContainsKey(2));
            server.Room.Remove(2);
            Assert.That(server.Room.TryJoin(2, true), Is.True);
            server.Room.AssignSession(2, credentials[2].PlayerSessionId);
            manager.StartClient();
            yield return Until(() => manager.CurrentRoom.Members?.Length == 2);

            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(
                maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1.0, shotRangeMetres: 1.8,
                countdownDurationSeconds: 0.1, matchDurationSeconds: 60.0, respawnDelaySeconds: 1.0,
                spawnProtectionSeconds: 0.01, enableRangedWeapons: true, stageCount: 5),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));
            NetworkClient.Send(new LobbyReadyRequest { IsReady = true });
            ReadyRemote(2, true);
            yield return Until(() => server.Room.CanStart);
            transport.SendFromVirtual(2, new LobbyStartRequest());
            yield return Until(() => SceneManager.GetActiveScene().name == "Arena_MVP" && !NetworkServer.isLoadingScene);

            NetworkServer.SpawnObjects();
            foreach (var sceneIdentity in NetworkServer.spawned.Values.Where(i => i.sceneId != 0).ToArray())
            {
                var proxy = new GameObject("Cheat native scene replica");
                proxy.SetActive(false);
                proxy.transform.SetPositionAndRotation(sceneIdentity.transform.position, sceneIdentity.transform.rotation);
                proxy.AddComponent<NetworkIdentity>().sceneId = sceneIdentity.sceneId;
                foreach (var behaviour in sceneIdentity.NetworkBehaviours)
                    EditorUtility.CopySerialized(behaviour, proxy.AddComponent(behaviour.GetType()));
                proxy.SetActive(true);
            }
            NetworkClient.PrepareToSpawnSceneObjects();
            manager.OnServerSceneChanged("Arena_MVP");
            if (!NetworkClient.ready) NetworkClient.Ready();
            if (NetworkClient.localPlayer == null) NetworkClient.AddPlayer();
            transport.SendFromVirtual(2, new ReadyMessage());
            transport.SendFromVirtual(2, new AddPlayerMessage());
            yield return Until(() => NetworkClient.localPlayer != null
                && NetworkServer.connections.ContainsKey(1) && NetworkServer.connections[1].identity != null
                && NetworkServer.connections.ContainsKey(2) && NetworkServer.connections[2].identity != null
                && lifecycle.Session != null && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);

            var serverAvatar = NetworkServer.connections[1].identity;
            var clientProxy = NetworkClient.localPlayer;
            Assert.That(clientProxy, Is.Not.SameAs(serverAvatar), "Client proxy must be distinct from server avatar.");
            var serverHealth = serverAvatar.GetComponent<NetworkHealth>();
            var peerServerHealth = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
            yield return Until(() => serverHealth.CanBeDamaged && peerServerHealth.CanBeDamaged);
            ClearIslandCenterCover(0);
            Place(serverHealth, IslandPoint(0, 0f, 0f));
            Place(peerServerHealth, IslandPoint(0, 0f, 1.2f));
            yield return new WaitForFixedUpdate();

            var authoritativePos = serverAvatar.transform.position;
            var serverSync = serverAvatar.GetComponent<NetworkTransformReliable>();
            var clientSync = clientProxy.GetComponent<NetworkTransformReliable>();
            Assert.That(serverSync.syncDirection, Is.EqualTo(SyncDirection.ServerToClient));
            Assert.That(clientSync.authority, Is.False);

            // Tamper local client proxy position AND attempt forged NetworkTransformReliable payload into server.
            clientProxy.transform.position = new Vector3(999f, 50f, 999f);
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteVector3(new Vector3(999f, 50f, 999f));
                writer.WriteQuaternion(Quaternion.Euler(0f, 180f, 0f));
                using (var reader = NetworkReaderPool.Get(writer.ToArraySegment()))
                    serverSync.OnDeserialize(reader, true);
            }
            for (var i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            Assert.That(HorizontalDistance(authoritativePos, serverAvatar.transform.position), Is.LessThan(0.05f),
                "Client-side position tamper and forged transform upload must never move server avatar.");
            Assert.That(serverSync.serverSnapshots, Is.Empty);

            // 7b. Oversized velocity + Sprint spoof while idle and after stamina exhaustion.
            var motor = peerServerHealth.GetComponent<ServerPlayerMovement>();
            var netMove = peerServerHealth.GetComponent<NetworkMovement>();
            var receiveDirect = typeof(ServerPlayerMovement).GetMethod("ReceiveInput", BindingFlags.Instance | BindingFlags.NonPublic);
            var stepAt = typeof(ServerPlayerMovement).GetMethod("Simulate", BindingFlags.Instance | BindingFlags.NonPublic);
            uint localMoveSeq = 500;

            // Idle (0,0) + Sprint=true never activates sprint.
            receiveDirect.Invoke(motor, new object[]
            {
                new MovementInput { Sequence = ++localMoveSeq, MoveX = 0f, MoveZ = 0f, Sprint = true, LifeId = peerServerHealth.LifeId, BindingGeneration = peerServerHealth.BindingGeneration }
            });
            stepAt.Invoke(motor, new object[] { NetworkTime.localTime });
            Assert.That(motor.IsSprinting, Is.False, "Idle sprint spoof must not activate sprint.");

            // Drain full SprintStamina budget (50 stamina @ 20/sec = 2.5s) using oversized vectors.
            var drainSteps = Mathf.RoundToInt(2.6f / Time.fixedDeltaTime);
            for (var step = 0; step < drainSteps; step++)
            {
                var before = peerServerHealth.transform.position;
                receiveDirect.Invoke(motor, new object[]
                {
                    new MovementInput
                    {
                        Sequence = ++localMoveSeq,
                        MoveX = step % 2 == 0 ? 1e6f : -1e6f,
                        MoveZ = 0f,
                        Sprint = true,
                        LifeId = peerServerHealth.LifeId,
                        BindingGeneration = peerServerHealth.BindingGeneration
                    }
                });
                stepAt.Invoke(motor, new object[] { NetworkTime.localTime });
                var sprintMaxStep = ServerPlayerMovement.MoveSpeed * (float)SprintRules.SpeedMultiplier * Time.fixedDeltaTime;
                Assert.That(HorizontalDistance(before, peerServerHealth.transform.position), Is.LessThanOrEqualTo(sprintMaxStep + 0.005f));
            }
            Assert.That(netMove.IsExhausted, Is.True, "Sustained sprint must exhaust server SprintStamina.");
            Assert.That(netMove.Stamina, Is.Zero);
            Assert.That(motor.IsSprinting, Is.False);

            // Exhausted player holding Sprint=true with oversized vector stays clamped to walk speed (5 m/s).
            var exhaustedBefore = peerServerHealth.transform.position;
            receiveDirect.Invoke(motor, new object[]
            {
                new MovementInput
                {
                    Sequence = ++localMoveSeq, MoveX = 1e6f, MoveZ = 0f, Sprint = true,
                    LifeId = peerServerHealth.LifeId, BindingGeneration = peerServerHealth.BindingGeneration
                }
            });
            stepAt.Invoke(motor, new object[] { NetworkTime.localTime });
            var walkMaxStep = ServerPlayerMovement.MoveSpeed * Time.fixedDeltaTime;
            Assert.That(motor.IsSprinting, Is.False, "Exhausted player cannot sprint.");
            Assert.That(HorizontalDistance(exhaustedBefore, peerServerHealth.transform.position), Is.LessThanOrEqualTo(walkMaxStep + 0.005f));

            // ResetForBinding cannot reset stamina exhaustion, and exhausted RMB slap combo is rejected.
            motor.ResetForBinding();
            Assert.That(netMove.IsExhausted, Is.True);
            Assert.That(netMove.Stamina, Is.Zero);
            Place(peerServerHealth, IslandPoint(0, 0f, 1.2f));
            var hpBeforeExhaustedSlap = serverHealth.CurrentHealth;
            NetworkServer.RegisterHandler<CheatFixtureFence>((_, message) => fenceObserved = message.Value);
            SendVirtualShot(2, peerServerHealth.netIdentity, NextIntent(peerServerHealth, 0f, 0f, -1f, 0f, secondarySlap: true));
            yield return FlushVirtual(2);
            Assert.That(serverHealth.CurrentHealth, Is.EqualTo(hpBeforeExhaustedSlap), "Exhausted player cannot bypass stamina via RMB slap combo.");
        }

        // -------------------------------------------------------------------------
        // Category 8: Identity / ownership spoofing
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator IdentityAndOwnershipSpoofing_CrossPlayerCommandsAndNonHostLobbyActionsRejected()
        {
            credentials.Clear();
            baselines.Clear();
            reconnectRejections.Clear();
            fenceObserved = 0;
            fenceCounter = 0;
            shotSeq = 0;
            moveSeq = 100;
            transport.MessageToVirtual += ObserveVirtual;

            // 8a. Lobby phase: non-host LobbyStartRequest & unadmitted peer lobby messages are rejected.
            yield return Host();
            lifecycle = manager.GetComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(
                maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1.0, shotRangeMetres: 1.8,
                countdownDurationSeconds: 0.05, spawnProtectionSeconds: 0.01, respawnDelaySeconds: 3.0,
                matchDurationSeconds: 60.0, postMatchDurationSeconds: 30.0, targetKills: 1,
                enableRangedWeapons: true, stageCount: MatchStageRules.TotalStages),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab"));

            Connect(2);
            yield return Until(() => server.Room.Count == 2 && credentials.ContainsKey(2));
            ReadyRemote(2, true);
            view.ReadyButton.onClick.Invoke();
            yield return Until(() => server.Room.CanStart && view.StartButton.interactable);

            transport.SendFromVirtual(2, new LobbyStartRequest());
            transport.ConnectResumeVirtual(77);
            yield return Until(() => NetworkServer.connections.ContainsKey(77));
            transport.SendFromVirtual(77, new LobbyReadyRequest { IsReady = true });
            transport.SendFromVirtual(77, new LobbyStartRequest());
            transport.SendFromVirtual(77, new LobbyReturnRequest());
            yield return null;
            yield return null;
            Assert.That(server.Room.Phase, Is.EqualTo(LobbyPhase.Waiting), "Non-host and unadmitted peers cannot start the match.");
            Assert.That(server.Room.Count, Is.EqualTo(2));
            transport.DisconnectVirtual(77);
            yield return Until(() => !NetworkServer.connections.ContainsKey(77));

            // 8b. Start match on same room, enter Stage 4, then Client B (conn 2) forges ALL gameplay Commands targeting hostActor.
            manager.RequestRoomStart();
            yield return Until(() => NetworkClient.localPlayer != null);
            transport.SendFromVirtual(2, new ReadyMessage());
            transport.SendFromVirtual(2, new AddPlayerMessage());
            NetworkServer.RegisterHandler<CheatFixtureFence>((_, message) => fenceObserved = message.Value);
            yield return Until(() => lifecycle.Session != null && lifecycle.Session.Phase == MatchLifecyclePhase.InProgress);
            hostActor = NetworkClient.localPlayer.GetComponent<NetworkHealth>();
            peerActor = NetworkServer.connections[2].identity.GetComponent<NetworkHealth>();
            yield return AdvanceToStage(4);
            yield return Until(() => hostActor.CanBeDamaged && peerActor.CanBeDamaged);
            ClearIslandCenterCover(4);
            ArrangeOnCurrentIsland(1.2f);

            Assert.That(hostActor.ApplyCombatPickup(CombatPickupKind.RangedWeapon), Is.True);
            // Place loot within host's 1.5m reach but outside peer's 1.5m auto-pickup radius.
            var lootNearHost = SpawnLoot(CombatPickupKind.Broom, hostActor.transform.position - Vector3.forward * 0.8f);
            var hostPosBefore = hostActor.transform.position;
            var hostFacingBefore = hostActor.GetComponent<NetworkCombat>().FacingDirection;
            var peerHpBefore = peerActor.CurrentHealth;

            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdSubmitMovement.*without authority"));
            SendVirtualMovement(2, hostActor.netIdentity, new MovementInput
            {
                Sequence = ++moveSeq, MoveX = 1f, MoveZ = 0f, JumpSequence = 1, Sprint = true,
                LifeId = hostActor.LifeId, BindingGeneration = hostActor.BindingGeneration
            });
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdSubmitShot.*without authority"));
            SendVirtualShot(2, hostActor.netIdentity, NextIntent(hostActor, 0f, 0f, 1f, 2f));
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdThrow.*without authority"));
            SendVirtualCombat(2, hostActor.netIdentity, "CmdThrow", NextIntent(hostActor, 0f, 0f, 1f));
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdBeginThrowCharge.*without authority"));
            SendVirtualCombat(2, hostActor.netIdentity, "CmdBeginThrowCharge", NextIntent(hostActor));
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdFacing.*without authority"));
            SendVirtualCombat(2, hostActor.netIdentity, "CmdFacing", NextIntent(hostActor, 1f, 0f, 0f));
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdResetSlapCombo.*without authority"));
            SendVirtualCombat(2, hostActor.netIdentity, "CmdResetSlapCombo", NextIntent(hostActor));
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdRequestPickupBound.*without authority"));
            SendVirtualPickupBound(2, hostActor.netIdentity, lootNearHost.netId, hostActor.LifeId, hostActor.BindingGeneration);
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdSwitchWeapon.*without authority"));
            SendVirtualSwitchWeapon(2, hostActor.netIdentity, hostActor.LifeId, hostActor.BindingGeneration);
            LogAssert.Expect(LogType.Warning, new Regex("Command .*CmdPerformAttackBound.*without authority"));
            SendVirtualAttackBound(2, hostActor.netIdentity, Vector3.forward, hostActor.LifeId, hostActor.BindingGeneration);

            yield return FlushVirtual(2);
            yield return new WaitForFixedUpdate();

            Assert.That(HorizontalDistance(hostPosBefore, hostActor.transform.position), Is.LessThan(0.01f), "Forged movement targeting host must be rejected.");
            Assert.That(hostActor.Ammunition, Is.EqualTo(12), "Forged shot targeting host must not spend host ammo.");
            Assert.That(hostActor.OwnsRangedWeapon, Is.True, "Forged throw targeting host must not drop host weapon.");
            Assert.That(hostActor.GetComponent<NetworkCombat>().FacingDirection, Is.EqualTo(hostFacingBefore));
            Assert.That(peerActor.CurrentHealth, Is.EqualTo(peerHpBefore));
            Assert.That(lootNearHost != null && !lootNearHost.IsCollected, Is.True);
            NetworkServer.Destroy(lootNearHost.gameObject);

            // 8c. Post-match Ended: non-host LobbyReturnRequest is rejected; match stays Ended in Arena_MVP.
            Assert.That(peerActor.TakeDamageFrom(hostActor, 10), Is.True);
            yield return Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.Ended);
            transport.SendFromVirtual(2, new LobbyReturnRequest());
            yield return FlushVirtual(2);
            yield return null;
            Assert.That(lifecycle.Session, Is.Not.Null, "Non-host LobbyReturnRequest must not end post-match or return room to lobby.");
            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Arena_MVP"));
        }

        // -------------------------------------------------------------------------
        // Category 9: Session hijack / bad reconnect proof & cross-room/expired tickets
        // -------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator SessionHijack_BadReconnectProofsForgedAcksAndGraceExpiry_AreRejected()
        {
            // 9a. Reconnect hijack matrix on retained match session (grace = 3.5s).
            yield return StartLiveMatch(stage: 4, countdown: 0.05, grace: 3.5, protection: 0.01);
            var proof = credentials[2];
            var victimActor = peerActor.netIdentity;
            var victimNetId = victimActor.netId;
            var victimParticipant = lifecycle.Session.ByConnection(2);

            transport.DisconnectVirtual(2);
            yield return Until(() => !NetworkServer.connections.ContainsKey(2));
            Assert.That(victimParticipant.ConnectionState, Is.EqualTo(SessionConnectionState.DisconnectedGrace));

            var forgedAttempts = new[]
            {
                new ReconnectAttemptRequest { Version = ReconnectProtocol.Version, RoomCode = proof.RoomCode, RoomInstanceId = proof.RoomInstanceId, PlayerSessionId = proof.PlayerSessionId, UserId = proof.UserId, ReconnectToken = ReconnectTokenGenerator.Generate(), RequestId = Guid.NewGuid().ToString("N") },
                new ReconnectAttemptRequest { Version = ReconnectProtocol.Version, RoomCode = proof.RoomCode, RoomInstanceId = proof.RoomInstanceId, PlayerSessionId = proof.PlayerSessionId, UserId = proof.UserId, ReconnectToken = "short-bad-token", RequestId = Guid.NewGuid().ToString("N") },
                new ReconnectAttemptRequest { Version = ReconnectProtocol.Version, RoomCode = proof.RoomCode, RoomInstanceId = proof.RoomInstanceId, PlayerSessionId = Guid.NewGuid().ToString("N"), UserId = proof.UserId, ReconnectToken = proof.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") },
                new ReconnectAttemptRequest { Version = ReconnectProtocol.Version, RoomCode = proof.RoomCode, RoomInstanceId = Guid.NewGuid().ToString("N"), PlayerSessionId = proof.PlayerSessionId, UserId = proof.UserId, ReconnectToken = proof.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") },
                new ReconnectAttemptRequest { Version = ReconnectProtocol.Version, RoomCode = "ZZZ999", RoomInstanceId = proof.RoomInstanceId, PlayerSessionId = proof.PlayerSessionId, UserId = proof.UserId, ReconnectToken = proof.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") },
                new ReconnectAttemptRequest { Version = ReconnectProtocol.Version, RoomCode = proof.RoomCode, RoomInstanceId = proof.RoomInstanceId, PlayerSessionId = proof.PlayerSessionId, UserId = new string('x', 43), ReconnectToken = proof.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") },
                new ReconnectAttemptRequest { Version = ReconnectProtocol.Version - 1, RoomCode = proof.RoomCode, RoomInstanceId = proof.RoomInstanceId, PlayerSessionId = proof.PlayerSessionId, UserId = proof.UserId, ReconnectToken = proof.ReconnectToken, RequestId = Guid.NewGuid().ToString("N") }
            };

            for (var i = 0; i < forgedAttempts.Length; i++)
            {
                var attackerConn = 30 + i;
                transport.ConnectResumeVirtual(attackerConn);
                yield return Until(() => NetworkServer.connections.ContainsKey(attackerConn));
                transport.SendFromVirtual(attackerConn, new ReconnectAttemptMessage { Value = forgedAttempts[i] });
                transport.SendFromVirtual(attackerConn, new ReadyMessage());
                yield return Until(() => reconnectRejections.ContainsKey(attackerConn));
                var expectedReason = forgedAttempts[i].Version != ReconnectProtocol.Version
                    ? ReconnectRejectedReason.ProtocolMismatch
                    : ReconnectRejectedReason.InvalidToken;
                Assert.That(reconnectRejections[attackerConn], Is.EqualTo(expectedReason), "Attempt index " + i);
                Assert.That(victimParticipant.ConnectionState, Is.EqualTo(SessionConnectionState.DisconnectedGrace));
                transport.DisconnectVirtual(attackerConn);
                yield return Until(() => !NetworkServer.connections.ContainsKey(attackerConn));
            }

            // 9b. Valid resume with forged MatchBaselineAckMessage fields keeps avatar input-locked; failed claim never extends grace.
            transport.ConnectResumeVirtual(60);
            yield return Until(() => NetworkServer.connections.ContainsKey(60));
            transport.SendFromVirtual(60, new ReconnectAttemptMessage
            {
                Value = new ReconnectAttemptRequest
                {
                    Version = ReconnectProtocol.Version,
                    RoomCode = proof.RoomCode,
                    RoomInstanceId = proof.RoomInstanceId,
                    PlayerSessionId = proof.PlayerSessionId,
                    UserId = proof.UserId,
                    ReconnectToken = proof.ReconnectToken,
                    RequestId = Guid.NewGuid().ToString("N")
                }
            });
            transport.SendFromVirtual(60, new ReadyMessage());
            yield return Until(() => baselines.ContainsKey(60));
            var snap = baselines[60];
            Assert.That(peerActor.CanAct, Is.False);

            var badAcks = new[]
            {
                new MatchBaselineAckMessage { PlayerSessionId = Guid.NewGuid().ToString("N"), SnapshotId = snap.SnapshotId, MatchSessionId = snap.MatchSessionId, StateRevision = snap.StateRevision, BindingGeneration = snap.BindingGeneration },
                new MatchBaselineAckMessage { PlayerSessionId = snap.PlayerSessionId, SnapshotId = Guid.NewGuid().ToString("N"), MatchSessionId = snap.MatchSessionId, StateRevision = snap.StateRevision, BindingGeneration = snap.BindingGeneration },
                new MatchBaselineAckMessage { PlayerSessionId = snap.PlayerSessionId, SnapshotId = snap.SnapshotId, MatchSessionId = "wrong-match", StateRevision = snap.StateRevision, BindingGeneration = snap.BindingGeneration },
                new MatchBaselineAckMessage { PlayerSessionId = snap.PlayerSessionId, SnapshotId = snap.SnapshotId, MatchSessionId = snap.MatchSessionId, StateRevision = snap.StateRevision + 1, BindingGeneration = snap.BindingGeneration },
                new MatchBaselineAckMessage { PlayerSessionId = snap.PlayerSessionId, SnapshotId = snap.SnapshotId, MatchSessionId = snap.MatchSessionId, StateRevision = snap.StateRevision, BindingGeneration = snap.BindingGeneration - 1 }
            };
            foreach (var badAck in badAcks)
                transport.SendFromVirtual(60, new ReconnectAckMessage { Value = badAck });
            yield return FlushVirtual(60);
            Assert.That(peerActor.CanAct, Is.False, "Forged baseline ACKs must never unlock gameplay input.");

            // 9c. Grace expiry destroys retained body, releases slot, and rejects post-expiry reconnect even with valid proof.
            yield return Until(() => !NetworkServer.spawned.ContainsKey(victimNetId));
            Assert.That(victimParticipant.ConnectionState, Is.EqualTo(SessionConnectionState.Expired));
            Assert.That(server.Room.Count, Is.EqualTo(1));
            Assert.That(reconnect.Tracker.ReservedCount, Is.EqualTo(1));

            transport.ConnectResumeVirtual(65);
            yield return Until(() => NetworkServer.connections.ContainsKey(65));
            transport.SendFromVirtual(65, new ReconnectAttemptMessage
            {
                Value = new ReconnectAttemptRequest
                {
                    Version = ReconnectProtocol.Version,
                    RoomCode = proof.RoomCode,
                    RoomInstanceId = proof.RoomInstanceId,
                    PlayerSessionId = proof.PlayerSessionId,
                    UserId = proof.UserId,
                    ReconnectToken = proof.ReconnectToken,
                    RequestId = Guid.NewGuid().ToString("N")
                }
            });
            transport.SendFromVirtual(65, new ReadyMessage());
            yield return Until(() => reconnectRejections.ContainsKey(65));
            Assert.That(reconnectRejections[65], Is.EqualTo(ReconnectRejectedReason.InvalidToken).Or.EqualTo(ReconnectRejectedReason.GraceExpired));
        }

        [UnityTest]
        public IEnumerator SessionHijack_DedicatedAdmissionCrossRoomExpiredAndReplayedTickets_FailClosed()
        {
            var validTicket = new string('t', 43);
            var crossRoomTicket = new string('c', 43);
            var expiredTicket = new string('e', 43);
            var consumedTickets = new HashSet<string>();
            var directoryCalls = 0;

            manager.ConfigureOnlineDirectory("https://api.smallarena.example.com", (method, path, body, done) =>
            {
                if (path == "/v1/internal/tickets/consume")
                {
                    directoryCalls++;
                    var req = JsonUtility.FromJson<TicketConsumptionRequest>(body);
                    if (req.ticket == crossRoomTicket) { done(409, "{}"); }
                    else if (req.ticket == expiredTicket) { done(401, "{}"); }
                    else if (req.ticket == validTicket && req.roomId == manager.RoomInstanceId && req.allocationGeneration == 9 && consumedTickets.Add(req.ticket))
                    {
                        done(200, JsonUtility.ToJson(new TicketConsumptionResponse
                        {
                            userId = new string('u', 43),
                            username = "verified_owner",
                            displayName = "Verified Owner",
                            authSessionId = new string('s', 43)
                        }));
                    }
                    else { done(401, "{}"); }
                }
                else
                {
                    done(200, path.EndsWith("/heartbeat", StringComparison.Ordinal) ? "{\"allocated\":false,\"allocationGeneration\":9}" : "{}");
                }
                return () => { };
            });

            manager.FixtureAdmission = null;
            manager.StartDedicatedServer(DedicatedServerOptions.Read(new[]
            {
                "--dedicated-server", "--directory-url", "https://api.smallarena.example.com", "--directory-token", "cheat-fixture-secret"
            }));
            yield return Until(() => SceneManager.GetActiveScene().name == "MainMenu" && !NetworkServer.isLoadingScene && manager.ServerAllocationGeneration == 9);

            // 1) Wrong allocation generation (rejected before directory call)
            transport.ConnectResumeVirtual(70);
            yield return Until(() => NetworkServer.connections.ContainsKey(70));
            transport.SendFromVirtual(70, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId, AdmissionTicket = validTicket, AllocationGeneration = 8 });
            yield return Until(() => transport.RejectionTo(70) != null);
            Assert.That(server.Room.Count, Is.Zero);

            // 2) Cross-room ticket (409)
            transport.ConnectResumeVirtual(71);
            yield return Until(() => NetworkServer.connections.ContainsKey(71));
            transport.SendFromVirtual(71, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId, AdmissionTicket = crossRoomTicket, AllocationGeneration = 9 });
            yield return Until(() => transport.RejectionTo(71) != null);
            Assert.That(server.Room.Count, Is.Zero);

            // 3) Expired ticket (401)
            transport.ConnectResumeVirtual(72);
            yield return Until(() => NetworkServer.connections.ContainsKey(72));
            transport.SendFromVirtual(72, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId, AdmissionTicket = expiredTicket, AllocationGeneration = 9 });
            yield return Until(() => transport.RejectionTo(72) != null);
            Assert.That(server.Room.Count, Is.Zero);

            // 4) Valid ticket admitted once, then replayed ticket rejected (401)
            transport.ConnectResumeVirtual(73);
            yield return Until(() => NetworkServer.connections.ContainsKey(73));
            transport.SendFromVirtual(73, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId, AdmissionTicket = validTicket, AllocationGeneration = 9 });
            yield return Until(() => server.Room.Members.Any(m => m.ConnectionId == 73));
            Assert.That(server.Room.Count, Is.EqualTo(1));

            transport.ConnectResumeVirtual(74);
            yield return Until(() => NetworkServer.connections.ContainsKey(74));
            transport.SendFromVirtual(74, new LobbyAdmissionRequest { Version = LobbyAdmissionRequest.CurrentVersion, RoomCode = manager.CurrentRoomCode, RoomInstanceId = manager.RoomInstanceId, AdmissionTicket = validTicket, AllocationGeneration = 9 });
            yield return Until(() => transport.RejectionTo(74) != null);
            Assert.That(server.Room.Count, Is.EqualTo(1));
            Assert.That(directoryCalls, Is.EqualTo(4));
            Assert.That(NetworkServer.active, Is.True);
        }
    }
}
#endif
