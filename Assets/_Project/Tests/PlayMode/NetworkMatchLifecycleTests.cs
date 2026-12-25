#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.UI;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Sessions;
using SmallArena.Server.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkMatchLifecycleTests : NetworkGameplayFixture
    {
        private ServerMatchLifecycleController lifecycle;
        private NetworkHealth ServerOwner => ownerServer.GetComponent<NetworkHealth>();
        private NetworkHealth ServerOther => otherServer.GetComponent<NetworkHealth>();
        private IEnumerator StartSession(int lives = 0, double duration = 8, double countdown = .5,
            double speed = 5, double timeout = .25, double respawn = .3, double protection = .01, double separation = 1, int stages = 1)
        {
            yield return StartWorld();
            NetworkClient.localPlayer.GetComponent<NetworkMovement>().SubmitInput(Vector2.zero, false);
            yield return Until(() => transport.MovementTemplate.HasValue);
            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(20, 1, 20);
            var markers = NetworkManager.startPositions.Where(t => t.name == "Combat start").ToArray();
            markers[0].position = new Vector3(997, 1, 997); markers[1].position = new Vector3(1003, 1, 1003);
            Physics.SyncTransforms();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/MatchState.prefab");
            Assert.That(prefab, Is.Not.Null); NetworkClient.RegisterPrefab(prefab);
            lifecycle = manager.gameObject.AddComponent<ServerMatchLifecycleController>();
            lifecycle.Configure(new GameplayConfiguration(maxHealth: 10, shotDamage: 1, shotCooldownSeconds: 1,
                matchDurationSeconds: duration, respawnDelaySeconds: respawn, minimumSafeSpawnDistanceMetres: separation,
                maxHorizontalSpeedMetresPerSecond: speed, validInputTimeoutSeconds: timeout,
                spawnProtectionSeconds: protection, countdownDurationSeconds: countdown, maximumLives: lives, stageCount: stages), prefab, floor.GetComponent<BoxCollider>());
            lifecycle.BeginSession("native-session", new[] { new LobbyMember { ConnectionId = 1, SlotIndex = 0 }, new LobbyMember { ConnectionId = 2, SlotIndex = 1 } });
            yield return Until(() => owner.IsLifecycleBound && other.IsLifecycleBound && owner.MatchPhase == MatchLifecyclePhase.Countdown);
        }
        private IEnumerator Live() => Until(() => lifecycle.Session.Phase == MatchLifecyclePhase.InProgress && owner.CanAct && other.CanAct);

        private IEnumerator EnterWeaponStage(int stage, bool waitForCombat = true)
        {
            yield return Live();
            while (lifecycle.Session.StageIndex < stage)
            {
                typeof(MatchSessionRuntime).GetMethod("AdvanceOrEndStage", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(lifecycle.Session, new object[] { NetworkTime.localTime });
                if (lifecycle.Session.StageIndex == stage && !waitForCombat) yield break;
                yield return Live();
            }
            Arrange(false);
        }

        // Drive the production Update at deterministic monotonic times, without a frame
        // between the before/at/after assertions. Reflection is confined to the test clock.
        private void RespawnTick(double now)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ServerMatchLifecycleController).GetField("lastServerTime", flags).SetValue(lifecycle, now);
            typeof(ServerMatchLifecycleController).GetMethod("Update", flags).Invoke(lifecycle, null);
        }

        [UnityTest] public IEnumerator TV2008_DeadlineCommitsOnce_ProtectionHasInclusiveExpiry()
        {
            yield return StartSession(duration: 30, respawn: 3, protection: 1, separation: 1.5);
            yield return Live();
            yield return Until(() => lifecycle.Session.ByConnection(2).Character.CanReceiveDamage(NetworkTime.localTime));
            var participant = lifecycle.Session.ByConnection(2);
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            var deadline = participant.Character.RespawnAtSeconds.Value;
            var corpse = otherServer.transform.position;
            RespawnTick(deadline - .000001);
            Assert.That(ServerOther.LifeId, Is.EqualTo(1));
            Assert.That(ServerOther.CurrentHealth, Is.Zero);
            Assert.That(ServerOther.CanAct, Is.False);
            Assert.That(otherServer.transform.position, Is.EqualTo(corpse));
            var publishedAtSpawn = 0;
            System.Action observe = () => {
                if (ServerOther.LifeId != 2) return;
                publishedAtSpawn++;
                Assert.That(otherServer.transform.position, Is.EqualTo(new Vector3(1003, 1.04f, 1003)));
            };
            ServerOther.OnLifecycleChanged += observe;
            RespawnTick(deadline);
            ServerOther.OnLifecycleChanged -= observe;
            Assert.That(publishedAtSpawn, Is.GreaterThan(0), "Pose must precede new-life publication.");
            Assert.That(ServerOther.LifeId, Is.EqualTo(2));
            Assert.That(ServerOther.CurrentHealth, Is.EqualTo(10));
            Assert.That(ServerOther.CanAct, Is.True, "Protection permits movement.");
            Assert.That(participant.Deaths, Is.EqualTo(1));
            Assert.That(participant.Character.Loadout, Is.EqualTo(CombatLoadout.Empty));
            Assert.That(participant.Character.ProtectionUntilSeconds, Is.EqualTo(deadline + 1));
            RespawnTick(deadline + .000001);
            Assert.That(ServerOther.LifeId, Is.EqualTo(2));
            RespawnTick(deadline + 1 - .000001);
            Assert.That(ServerOther.TryBeginRuntimeAttack(), Is.False);
            Assert.That(ServerOther.TakeDamage(1), Is.False);
            RespawnTick(deadline + 1);
            Assert.That(ServerOther.TryBeginRuntimeAttack(), Is.True);
            Assert.That(ServerOther.TakeDamage(1), Is.True);
            yield return Until(() => other.LifeId == 2 && other.CurrentHealth == 9);
        }

        [UnityTest] public IEnumerator TV2008_AllBlockedWaitsUntilExactRetry_ThenPublishesOneLife()
        {
            yield return StartSession(duration: 30, respawn: 3, separation: 1.5);
            yield return Live();
            var markers = NetworkManager.startPositions.Where(t => t.name == "Combat start").ToArray();
            var blockers = markers.Select(marker => {
                var cube = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); cube.layer = 6;
                cube.transform.position = marker.position; cube.transform.localScale = Vector3.one * 2;
                return cube.GetComponent<Collider>();
            }).ToArray();
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            var deadline = lifecycle.Session.ByConnection(2).Character.RespawnAtSeconds.Value;
            var corpse = otherServer.transform.position;
            RespawnTick(deadline);
            Assert.That(ServerOther.LifeId, Is.EqualTo(1));
            Assert.That(ServerOther.CurrentHealth, Is.Zero);
            Assert.That(otherServer.transform.position, Is.EqualTo(corpse));
            Assert.That(otherServer.GetComponent<CharacterController>().enabled, Is.False);
            blockers[1].enabled = false;
            RespawnTick(deadline + .5 - .000001);
            Assert.That(ServerOther.LifeId, Is.EqualTo(1));
            RespawnTick(deadline + .5);
            Assert.That(ServerOther.LifeId, Is.EqualTo(2));
            Assert.That(otherServer.transform.position, Is.EqualTo(new Vector3(1003, 1.04f, 1003)));
            RespawnTick(deadline + 1);
            Assert.That(ServerOther.LifeId, Is.EqualTo(2));
            yield return Until(() => other.LifeId == 2 && other.CurrentHealth == 10
                && Vector3.Distance(other.transform.position, otherServer.transform.position) < .05f);
        }

        [UnityTest]
        public IEnumerator TV2008_SpawnKeepsCapsuleAboveWalkableSlopes_AndRejectsSteepGround()
        {
            yield return StartSession(duration: 30, separation: 1.5);
            yield return Live();
            var floor = lifecycle.ArenaFloor;
            var rotation = floor.transform.rotation;
            var choose = typeof(ServerMatchLifecycleController).GetMethod("TrySpawnPosition", BindingFlags.Instance | BindingFlags.NonPublic);
            var controller = ServerOther.GetComponent<CharacterController>();
            var scale = controller.transform.lossyScale;
            var radius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            var halfHeight = Mathf.Max(radius, controller.height * Mathf.Abs(scale.y) / 2);
            foreach (var marker in NetworkManager.startPositions.Where(t => t.name == "Combat start"))
                marker.position = new Vector3(1003, 500, 1003);

            try
            {
                foreach (var degrees in new[] { 0f, 30f, 45f, 46f, 55f })
                {
                    floor.transform.rotation = Quaternion.Euler(0, 0, degrees);
                    Physics.SyncTransforms();
                    var origin = new Vector3(1003, floor.bounds.max.y + 2, 1003);
                    Assert.That(floor.Raycast(new Ray(origin, Vector3.down), out var hit, 100), Is.True);
                    var args = new object[] { ServerOther, 1, Vector3.zero };
                    var accepted = (bool)choose.Invoke(lifecycle, args);
                    Assert.That(accepted, Is.EqualTo(degrees <= 45), $"Ground angle {degrees} degrees");
                    if (!accepted) continue;

                    var centre = (Vector3)args[2] + Vector3.Scale(controller.center, scale);
                    var bottomSphere = centre - Vector3.up * (halfHeight - radius);
                    var clearance = Vector3.Dot(bottomSphere - hit.point, hit.normal) - radius;
                    Assert.That(clearance, Is.EqualTo(.04f * hit.normal.y).Within(.0002f),
                        $"Capsule must retain the 4 cm vertical allowance at {degrees} degrees.");
                }
            }
            finally
            {
                floor.transform.rotation = rotation;
                Physics.SyncTransforms();
            }
        }

        [UnityTest] public IEnumerator TV2008_GeometryRejectsFootprintCoverCapsule_AndAcceptsDistanceBoundary()
        {
            yield return StartSession(duration: 30, separation: 1.5); yield return Live();
            var markers = NetworkManager.startPositions.Where(t => t.name == "Combat start").ToArray();
            var method = typeof(ServerMatchLifecycleController).GetMethod("TrySpawnPosition", BindingFlags.Instance | BindingFlags.NonPublic);
            System.Func<bool> choose = () => (bool)method.Invoke(lifecycle, new object[] { ServerOther, 1, Vector3.zero });
            System.Action<Vector3> place = point => { foreach (var marker in markers) marker.position = point; Physics.SyncTransforms(); };
            place(new Vector3(1003, 500, 1003));
            Assert.That(choose(), Is.True, "Marker height does not replace designated ground.");
            lifecycle.ArenaFloor.enabled = false;
            Assert.That(choose(), Is.False); lifecycle.ArenaFloor.enabled = true;
            place(new Vector3(1009.75f, 1, 1003));
            Assert.That(choose(), Is.False, "Center inside floor is insufficient for full capsule footprint.");
            place(new Vector3(1003, 500, 1003));
            var blocker = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); blocker.layer = 6;
            blocker.transform.position = new Vector3(1003, 1, 1003); Physics.SyncTransforms();
            Assert.That(choose(), Is.False, "Cover top is not the designated floor.");
            blocker.layer = 7; Physics.SyncTransforms();
            Assert.That(choose(), Is.False, "Player-layer capsule overlap also blocks placement.");
            blocker.SetActive(false);
            foreach (var distance in new[] { 1.499f, 1.5f, 1.501f })
            {
                ownerServer.transform.position = new Vector3(1003 - distance, 1.04f, 1003);
                Physics.SyncTransforms();
                Assert.That(choose(), Is.EqualTo(distance >= 1.5f), "Live-player separation " + distance);
            }
        }

        [UnityTest] public IEnumerator TV2008_StaleCallbackDuringNextDeathCannotReviveOrTeleport()
        {
            yield return StartSession(duration: 30); yield return Live();
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            var participant = lifecycle.Session.ByConnection(2);
            var firstDeadline = participant.Character.RespawnAtSeconds.Value;
            RespawnTick(firstDeadline);
            RespawnTick(firstDeadline + .02);
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            var secondDeadline = participant.Character.RespawnAtSeconds.Value;
            var corpse = otherServer.transform.position;
            Assert.That(lifecycle.Session.TryRespawn(participant.ParticipantId, 1, secondDeadline, true), Is.False);
            lifecycle.PublishNow();
            Assert.That(ServerOther.LifeId, Is.EqualTo(2)); Assert.That(ServerOther.CurrentHealth, Is.Zero);
            Assert.That(otherServer.transform.position, Is.EqualTo(corpse));
            RespawnTick(secondDeadline);
            Assert.That(ServerOther.LifeId, Is.EqualTo(3));
            Assert.That(ServerOther.CurrentHealth, Is.EqualTo(10));
            Assert.That(lifecycle.Session.TryRespawn(participant.ParticipantId, 2, secondDeadline, true), Is.False);
            lifecycle.PublishNow(); Assert.That(ServerOther.LifeId, Is.EqualTo(3));
        }

        [UnityTest] public IEnumerator TV2008_RetainedPendingLifeCannotSpawnBeforeAck_OrAfterReset()
        {
            yield return StartSession(duration: 30); yield return Live();
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            var session = lifecycle.Session; var participant = session.ByConnection(2);
            var deadline = participant.Character.RespawnAtSeconds.Value;
            var connection = NetworkServer.connections[2];
            lifecycle.Retain(connection, deadline + 10);
            RespawnTick(deadline);
            Assert.That(ServerOther.LifeId, Is.EqualTo(1)); Assert.That(ServerOther.CanAct, Is.False);
            Assert.That(lifecycle.Rebind(connection, ServerOther, 2), Is.True);
            lifecycle.CommitReconnect(participant.ParticipantId, 1);
            RespawnTick(deadline);
            Assert.That(ServerOther.LifeId, Is.EqualTo(1));
            Assert.That(ServerOther.IsBindingReady, Is.False);
            lifecycle.CommitReconnect(participant.ParticipantId, 2);
            RespawnTick(deadline);
            Assert.That(ServerOther.LifeId, Is.EqualTo(2));
            RespawnTick(deadline + .02);
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            var corpse = otherServer.transform.position;
            lifecycle.ResetForLobby();
            Assert.That(session.TryRespawn(participant.ParticipantId, 2, deadline + 1, true), Is.False);
            RespawnTick(deadline + 1);
            Assert.That(lifecycle.Session, Is.Null);
            Assert.That(ServerOther.LifeId, Is.EqualTo(2));
            Assert.That(otherServer.transform.position, Is.EqualTo(corpse));
        }

        [UnityTest] public IEnumerator RuntimeDeathRespawnBetweenObservations_ClearsFreshIntentAndRetainsWatermarks()
        {
            yield return StartSession(respawn: .01);
            yield return Live();
            var motor = otherServer.GetComponent<ServerPlayerMovement>();
            var body = otherServer.GetComponent<CharacterController>();
            motor.enabled = true;
            yield return Until(() => body.isGrounded);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var receive = typeof(ServerPlayerMovement).GetMethod("ReceiveInput", flags);
            var step = typeof(ServerPlayerMovement).GetMethod("Simulate", flags);
            System.Func<string, object> field = name => typeof(ServerPlayerMovement).GetField(name, flags).GetValue(motor);
            var oldLife = ServerOther.LifeId;
            receive.Invoke(motor, new object[] { new MovementInput { Sequence = 100, MoveX = 1, JumpSequence = 7, LifeId = oldLife } });
            Assert.That(field("pendingJump"), Is.True);
            var receivedAt = (double)field("lastInputTime");
            var tick = motor.SimulationTick;

            // The real damage callback publishes revocation immediately. Advance the trusted
            // controller clock to its respawn deadline and run its production Update without
            // yielding to ingress/physics. No legacy health/result flag is restored by this test.
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            Assert.That(ServerOther.CanAct, Is.False);
            Assert.That(body.enabled, Is.False);
            Assert.That(field("lastInputTime"), Is.EqualTo(0d));
            typeof(ServerMatchLifecycleController).GetField("lastServerTime", flags).SetValue(lifecycle,
                lifecycle.Session.ByConnection(2).Character.RespawnAtSeconds.Value);
            typeof(ServerMatchLifecycleController).GetMethod("Update", flags).Invoke(lifecycle, null);
            Assert.That(ServerOther.LifeId, Is.EqualTo(oldLife + 1));
            Assert.That(ServerOther.CanAct, Is.True);
            Assert.That(body.enabled, Is.True);
            Assert.That(motor.SimulationTick, Is.EqualTo(tick));
            Assert.That(NetworkTime.localTime - receivedAt, Is.LessThan(ServerOther.InputTimeoutSeconds));
            Assert.That(motor.AcceptedMove, Is.EqualTo(Vector2.zero));
            Assert.That(field("hasInput"), Is.False);
            Assert.That(field("pendingJump"), Is.False);
            Assert.That(field("lastJumpSequence"), Is.EqualTo(7u));
            var before = otherServer.transform.position;
            step.Invoke(motor, new object[] { NetworkTime.localTime });
            Assert.That(otherServer.transform.position.x, Is.EqualTo(before.x).Within(.0002f));
            Assert.That(motor.VerticalVelocity, Is.LessThanOrEqualTo(0));

            // Duplicate, older and old-life packets cannot reopen freshness, even with a new jump.
            foreach (var input in new[] {
                new MovementInput { Sequence = 100, MoveX = 1, JumpSequence = 8, LifeId = ServerOther.LifeId },
                new MovementInput { Sequence = 99, MoveX = 1, JumpSequence = 8, LifeId = ServerOther.LifeId },
                new MovementInput { Sequence = 101, MoveX = 1, JumpSequence = 8, LifeId = oldLife } })
                receive.Invoke(motor, new object[] { input });
            Assert.That(motor.LastAcceptedSequence, Is.EqualTo(100u));
            Assert.That(field("hasInput"), Is.False);
            receive.Invoke(motor, new object[] { new MovementInput { Sequence = 101, MoveX = 1, JumpSequence = 7, LifeId = ServerOther.LifeId } });
            Assert.That(motor.AcceptedMove, Is.EqualTo(Vector2.right));
            Assert.That(field("pendingJump"), Is.False);
            step.Invoke(motor, new object[] { NetworkTime.localTime });
            Assert.That(otherServer.transform.position.x - before.x, Is.EqualTo(5 * Time.fixedDeltaTime).Within(.0002f));
            Assert.That(lifecycle.Session.ByConnection(2).Character.CanFire(NetworkTime.localTime), Is.False,
                "Spawn protection permits movement while preventing attacks.");
        }

        [UnityTest] public IEnumerator ConfiguredMovement_UsesZeroSpeedAndInclusiveCustomTimeout()
        {
            yield return StartSession(speed: 0, timeout: .125);
            yield return Live();
            var motor = otherServer.GetComponent<ServerPlayerMovement>(); motor.enabled = true;
            Assert.That(ServerOther.MovementSpeed, Is.Zero);
            Assert.That(ServerOther.InputTimeoutSeconds, Is.EqualTo(.125));
            Move(100, ServerOther.LifeId);
            yield return Until(() => motor.LastAcceptedSequence == 100);
            var before = otherServer.transform.position;
            yield return new WaitForFixedUpdate();
            Assert.That(otherServer.transform.position.x, Is.EqualTo(before.x).Within(.0002f));
            // A second bound runtime snapshot supplies a nonzero configured speed. It shares
            // the same authoritative participant and callbacks; no client tuning is trusted.
            var config = new GameplayConfiguration(maxHealth: 10, maxHorizontalSpeedMetresPerSecond: 2,
                validInputTimeoutSeconds: .125);
            ServerOther.PublishRuntime(lifecycle.Session.ByConnection(2), config, MatchLifecyclePhase.InProgress);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ServerPlayerMovement).GetField("lastInputTime", flags).SetValue(motor, 10d);
            var step = typeof(ServerPlayerMovement).GetMethod("Simulate", flags);
            foreach (var age in new[] { .124, .125, .126 })
            {
                before = otherServer.transform.position;
                step.Invoke(motor, new object[] { 10 + age });
                Assert.That(otherServer.transform.position.x - before.x,
                    Is.EqualTo(age <= .125 ? 2 * Time.fixedDeltaTime : 0).Within(.0002f));
            }
        }
        private void Move(uint sequence, long life, Vector2? direction = null)
        {
            using (var writer = NetworkWriterPool.Get())
            {
                var intent = direction ?? Vector2.right;
                writer.Write(new MovementInput { Sequence = sequence, MoveX = intent.x, MoveZ = intent.y, LifeId = life });
                var message = transport.MovementTemplate.Value;
                message.netId = otherServer.netId; message.payload = writer.ToArraySegment(); transport.SendFromVirtual(2, message, Channels.Unreliable);
            }
        }
        [UnityTest] public IEnumerator CountdownRejectsAttack_ThenLiveAcceptsAttack()
        {
            yield return StartSession(); Assert.That(ServerOwner.CanAct, Is.False);
            AttackOwner(Vector3.forward); yield return null; yield return null;
            Assert.That(ServerOther.CurrentHealth, Is.EqualTo(10)); yield return Live();
            AttackOwner(Vector3.forward); yield return Until(() => other.CurrentHealth == 9);
        }
        [UnityTest] public IEnumerator RuntimeRejectedAim_DoesNotConsumeAttackCooldown()
        {
            yield return StartSession();
            yield return Live();
            AttackOwner(Vector3.zero);
            yield return null;
            yield return null;
            Assert.That(ServerOther.CurrentHealth, Is.EqualTo(10));
            AttackOwner(Vector3.forward);
            yield return Until(() => other.CurrentHealth == 9);
        }

        [UnityTest] public IEnumerator CountdownRejectsPickupCommand_AndLiveAcceptsSameItem()
        {
            yield return StartSession(countdown: 1, stages: 5);
            yield return EnterWeaponStage(1, false);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab");
            NetworkClient.RegisterPrefab(prefab);
            var item = Track(Object.Instantiate(prefab, ownerServer.transform.position, Quaternion.identity)); NetworkServer.Spawn(item);
            var id = item.GetComponent<NetworkIdentity>().netId;
            NetworkClient.localPlayer.GetComponent<NetworkPlayer>().RequestPickup(id);
            yield return null; yield return null;
            Assert.That(item != null && !item.GetComponent<NetworkLootItem>().IsCollected, Is.True);
            Assert.That(ServerOwner.GetComponent<NetworkCombat>().CurrentDamage, Is.EqualTo(1));
            yield return Live(); NetworkClient.localPlayer.GetComponent<NetworkPlayer>().RequestPickup(id);
            yield return Until(() => !NetworkServer.spawned.ContainsKey(id));
            Assert.That(ServerOwner.GetComponent<NetworkCombat>().CurrentDamage, Is.EqualTo(2));
        }
        [UnityTest] public IEnumerator CountdownFreezesPhysics_AndLiveMovementReplicates()
        {
            yield return StartSession(countdown: 1);
            var movement = otherServer.GetComponent<ServerPlayerMovement>(); movement.enabled = true;
            var frozen = otherServer.transform.position;
            Move(1, ServerOther.LifeId); yield return new WaitForSeconds(.15f);
            Assert.That(otherServer.transform.position, Is.EqualTo(frozen));
            yield return Live();
            var before = otherServer.transform.position; Move(2, ServerOther.LifeId);
            yield return Until(() => otherServer.transform.position.x > before.x + .1f);
            yield return Until(() => other.transform.position.x > before.x + .05f);
            Assert.That(ownerServer.transform.position.x, Is.EqualTo(1000).Within(.01));
        }
        [UnityTest] public IEnumerator ClockReplicatesToSeparateNativeClientAndEndsFrozen()
        {
            const double duration = 4, respawnDelay = 6;
            yield return StartSession(duration: duration, respawn: respawnDelay); yield return Live();
            yield return Until(() => NetworkClient.spawned.Values.Any(i => i.GetComponent<NetworkMatchController>() != null));
            var proxy = NetworkClient.spawned.Values.Select(i => i.GetComponent<NetworkMatchController>()).First(s => s != null);
            Assert.That(proxy, Is.Not.SameAs(lifecycle.ReplicatedState));
            yield return Until(() => proxy.Phase == MatchLifecyclePhase.InProgress && proxy.MatchClock < duration - .25);
            Assert.That(proxy.MatchClock, Is.EqualTo(lifecycle.Session.ClockRemaining(NetworkTime.localTime)).Within(.25));
            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.InProgress));
            Assert.That(lifecycle.Session.ClockRemaining(NetworkTime.localTime), Is.GreaterThan(duration / 2), "Damage requires ample live match time.");
            var life = ServerOwner.LifeId;
            Assert.That(ServerOwner.TakeDamage(10), Is.True);
            var respawnAt = lifecycle.Session.ByConnection(1).Character.RespawnAtSeconds.Value;
            Assert.That(respawnAt, Is.GreaterThan(lifecycle.Session.Match.DeadlineSeconds.Value));
            yield return Until(() => proxy.Phase == MatchLifecyclePhase.Ended && owner.Result == PlayerMatchResult.Defeat);
            yield return null;
            Assert.That(proxy.MatchClock, Is.Zero);
            Assert.That(hud.GetComponent<MatchLifecycleHudView>().RespawnText, Is.Empty);
            // Observe beyond the scheduled respawn, rather than only checking immediately at expiry.
            yield return Until(() => NetworkTime.localTime > respawnAt + .1);
            Assert.That(proxy.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            Assert.That(proxy.MatchClock, Is.Zero);
            Assert.That(lifecycle.Session.ClockRemaining(NetworkTime.localTime), Is.Zero);
            Assert.That(ServerOwner.LifeId, Is.EqualTo(life));
            Assert.That(ServerOwner.CurrentHealth, Is.Zero, "No resurrection after the match deadline.");
            Assert.That(ServerOwner.CanAct, Is.False); Assert.That(ServerOwner.TakeDamage(1), Is.False);
            Assert.That(hud.GetComponent<MatchResultHudView>().HeaderText, Is.EqualTo("DEFEAT — Rank #2"));
        }
        [UnityTest] public IEnumerator LethalHitRespawnsWithFullHealthNewLifeAndResetBuff()
        {
            yield return StartSession(stages: 5); yield return EnterWeaponStage(4);
            var oldLife = other.LifeId;
            var lootPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Network/NetworkLootItem.prefab");
            NetworkClient.RegisterPrefab(lootPrefab);
            var loot = Track(Object.Instantiate(lootPrefab, otherServer.transform.position, Quaternion.identity)); NetworkServer.Spawn(loot);
            Assert.That(loot.GetComponent<NetworkLootItem>().TryCollectServer(otherServer.GetComponent<NetworkPlayer>()), Is.True);
            Assert.That(ServerOther.GetComponent<NetworkCombat>().CurrentDamage, Is.EqualTo(2));
            ServerOther.TakeDamage(9); AttackOwner(Vector3.forward);
            yield return Until(() => other.LifeState == ParticipantLifeState.Respawning);
            Assert.That(other.Result, Is.EqualTo(PlayerMatchResult.Playing)); Assert.That(ServerOther.CanAct, Is.False);
            Assert.That(otherServer.GetComponent<CharacterController>().enabled, Is.False);
            Assert.That(ServerOther.GetComponent<NetworkCombat>().CurrentDamage, Is.EqualTo(1));
            AttackVirtual(Vector3.forward); Assert.That(ServerOwner.CurrentHealth, Is.EqualTo(10));
            yield return Until(() => other.LifeId == oldLife + 1 && other.CanAct);
            Assert.That(other.CurrentHealth, Is.EqualTo(10)); Assert.That(otherServer.GetComponent<CharacterController>().enabled, Is.True);
            Assert.That(Vector3.Distance(otherServer.transform.position, new Vector3(1003, 1.04f, 1003)), Is.LessThan(.1f));
        }
        [UnityTest] public IEnumerator OldLifeCommandCannotAttackAfterRespawn()
        {
            yield return StartSession(); yield return Live(); var previous = ServerOther.LifeId;
            ServerOther.TakeDamage(10); yield return Until(() => ServerOther.LifeId > previous);
            Arrange(true); yield return new WaitForSeconds(.03f);
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteVector3(Vector3.forward); writer.WriteVarLong(previous);
                var cmd = transport.AttackTemplate.Value; cmd.netId = otherServer.netId; cmd.payload = writer.ToArraySegment(); transport.SendFromVirtual(2, cmd);
            }
            yield return null; yield return null; Assert.That(ServerOwner.CurrentHealth, Is.EqualTo(10));
            AttackVirtual(Vector3.forward); yield return Until(() => owner.CurrentHealth == 9);
        }
        [UnityTest] public IEnumerator FiniteLifeEliminationBroadcastsVictoryAndFreezesWinner()
        {
            yield return StartSession(lives: 1); yield return Live(); ServerOther.TakeDamage(10);
            yield return Until(() => owner.Result == PlayerMatchResult.Victory && other.Result == PlayerMatchResult.Defeat);
            Assert.That(lifecycle.Session.Phase, Is.EqualTo(MatchLifecyclePhase.Ended)); Assert.That(ServerOwner.CanAct, Is.False);
            Assert.That(ServerOther.RemainingLives, Is.Zero);
        }
        [UnityTest] public IEnumerator DisconnectClearsBindingWithoutStoppingRemainingClock()
        {
            yield return StartSession(); yield return Live(); var session = lifecycle.Session;
            var connection = NetworkServer.connections[2]; var id = otherServer.netId; transport.DisconnectVirtual(2);
            yield return Until(() => !NetworkClient.spawned.ContainsKey(id));
            Assert.That(session.ByConnection(2), Is.Null); Assert.That(session.ByParticipant("native-session/1").LifeState, Is.EqualTo(ParticipantLifeState.Disconnected));
            var before = session.ClockRemaining(NetworkTime.localTime); yield return new WaitForSeconds(.1f);
            Assert.That(session.ClockRemaining(NetworkTime.localTime), Is.LessThan(before)); Assert.That(ServerOwner.CanAct, Is.True);
            manager.OnServerDisconnect(connection); Assert.That(session.ActiveBindingCount, Is.EqualTo(1));
        }
        [UnityTest] public IEnumerator LifecycleHudShowsClockPhaseAndRespawnCountdown()
        {
            yield return StartSession(countdown: 1); var view = hud.GetComponent<MatchLifecycleHudView>();
            yield return Until(() => view.PhaseText.StartsWith("STARTING IN")); Assert.That(view.ClockText, Is.EqualTo("00:08"));
            yield return Live(); ServerOwner.TakeDamage(10);
            yield return Until(() => view.RespawnText.StartsWith("Respawning in")); Assert.That(menu.IsPaused, Is.False);
            yield return Until(() => owner.LifeId == 2 && view.RespawnText == "");
        }
        [UnityTest] public IEnumerator StopServerClearsSessionBindingsAndStateIdentity()
        {
            yield return StartSession(); var session = lifecycle.Session; manager.StopClient(); transport.Pump(); manager.StopServer();
            yield return null; Assert.That(lifecycle.Session, Is.Null); Assert.That(session.ActiveBindingCount, Is.Zero);
            Assert.That(NetworkServer.spawned.Count, Is.Zero);
        }
        [UnityTest] public IEnumerator FiveMovingDeaths_RespawnGroundedInsideFloor_WithMatchingClientPoses()
        {
            yield return StartSession(duration: 30); yield return Live();
            var simulation = otherServer.GetComponent<ServerPlayerMovement>(); simulation.enabled = true;
            var body = otherServer.GetComponent<CharacterController>();
            uint sequence = 0;
            for (var cycle = 0; cycle < 5; cycle++)
            {
                yield return Until(() => lifecycle.Session.ByConnection(2).Character.CanReceiveDamage(NetworkTime.localTime));
                var oldLife = ServerOther.LifeId; Move(++sequence, oldLife); yield return new WaitForFixedUpdate();
                Assert.That(ServerOther.TakeDamage(10), Is.True);
                Assert.That(body.enabled, Is.False); Assert.That(simulation.VerticalVelocity, Is.Zero);
                Assert.That(otherServer.GetComponent<NetworkTransformReliable>().enabled, Is.True);
                // An out-of-bounds corpse supplies old interpolation snapshots before the discontinuity.
                otherServer.transform.position = new Vector3(1015, -6, 1015); Physics.SyncTransforms();
                Move(++sequence, oldLife); yield return null; yield return null;
                yield return Until(() => ServerOther.LifeId == oldLife + 1 && body.isGrounded
                    && other.LifeId == ServerOther.LifeId && Vector3.Distance(other.transform.position, otherServer.transform.position) < .05f);
                Assert.That(body.enabled, Is.True);
                Assert.That(otherServer.transform.position.x, Is.InRange(990.5f, 1009.5f));
                Assert.That(otherServer.transform.position.z, Is.InRange(990.5f, 1009.5f));
                Assert.That(otherServer.transform.position.y, Is.InRange(.85f, 1.1f));
                Assert.That(other.GetComponent<CharacterController>().enabled, Is.False, "Clients never simulate collision, including their own avatar.");
                Assert.That(Vector3.Distance(owner.transform.position, ownerServer.transform.position), Is.LessThan(.05f));
                Move(++sequence, oldLife); yield return null; yield return null;
                Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero), "Old-life packets cannot reactivate movement.");
            }
        }
        [UnityTest] public IEnumerator RespawnThenForwardMovement_IsBlockedByEnvironmentWall()
        {
            yield return StartSession(duration: 20); yield return Live();
            var wall = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); wall.layer = 6;
            wall.transform.position = new Vector3(1003, 1.5f, 1005); wall.transform.localScale = new Vector3(6, 3, 1);
            Physics.SyncTransforms();
            var simulation = otherServer.GetComponent<ServerPlayerMovement>(); simulation.enabled = true;
            Assert.That(ServerOther.TakeDamage(10), Is.True);
            yield return Until(() => other.LifeId == 2 && otherServer.GetComponent<CharacterController>().isGrounded);
            var start = otherServer.transform.position;
            for (uint step = 1; step <= 80; step++) { Move(step, 2, Vector2.up); yield return new WaitForFixedUpdate(); }
            yield return Until(() => Vector3.Distance(other.transform.position, otherServer.transform.position) < .05f);
            Assert.That(otherServer.transform.position.z, Is.GreaterThan(start.z + .2f).And.LessThanOrEqualTo(1004.05f));
            Assert.That(otherServer.transform.position.y, Is.InRange(.85f, 1.1f));
            Assert.That(otherServer.GetComponent<CharacterController>().isGrounded, Is.True);
            Assert.That(ServerOther.LifeId, Is.EqualTo(2), "No second void death after hitting the wall.");
        }
        [UnityTest] public IEnumerator UnsafeMarkersWait_AndHighMarkerSnapsOnlyToDesignatedArenaFloor()
        {
            yield return StartSession(duration: 20); yield return Live();
            var markers = NetworkManager.startPositions.Where(t => t.name == "Combat start").ToArray();
            markers[1].position = new Vector3(1012, 1, 1012);
            var outside = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); outside.layer = 6;
            outside.transform.position = new Vector3(1012, -.5f, 1012); outside.transform.localScale = new Vector3(4, 1, 4);
            var cover = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); cover.layer = 6;
            cover.transform.position = new Vector3(997, 1, 997); cover.transform.localScale = Vector3.one * 2;
            Physics.SyncTransforms(); Assert.That(ServerOther.TakeDamage(10), Is.True);
            var deadAt = NetworkTime.localTime;
            yield return Until(() => NetworkTime.localTime >= deadAt + 1);
            Assert.That(ServerOther.LifeId, Is.EqualTo(1)); Assert.That(ServerOther.LifeState, Is.EqualTo(ParticipantLifeState.Respawning));
            Assert.That(otherServer.GetComponent<CharacterController>().enabled, Is.False);
            markers[1].position = new Vector3(1003, 500, 1003); Physics.SyncTransforms();
            yield return Until(() => other.LifeId == 2 && Vector3.Distance(other.transform.position, otherServer.transform.position) < .05f);
            Assert.That(otherServer.transform.position.y, Is.InRange(1, 1.1f));
            Assert.That(otherServer.transform.position.x, Is.EqualTo(1003).Within(.01f));
            Assert.That(otherServer.transform.position.z, Is.EqualTo(1003).Within(.01f));
        }
        [UnityTest] public IEnumerator ReliableTeleport_PreservesDecodedPoseAcrossQueuedStateAndTeleportOrder()
        {
            yield return StartSession(); yield return Live();
            var type = ownerServer.GetComponent<NetworkTransformReliable>().GetType();
            var a = Track(new GameObject("Isolated authoritative serializer")); a.SetActive(false); a.AddComponent<NetworkIdentity>();
            var b = Track(new GameObject("Isolated observing decoder")); b.SetActive(false); b.AddComponent<NetworkIdentity>();
            var sender = (NetworkTransformReliable)a.AddComponent(type); sender.target = a.transform;
            var receiver = (NetworkTransformReliable)b.AddComponent(type); receiver.target = b.transform;
            a.SetActive(true); b.SetActive(true);
            receiver.syncDirection = SyncDirection.ServerToClient;
            typeof(NetworkIdentity).GetProperty("isClient").SetValue(b.GetComponent<NetworkIdentity>(), true);
            var teleport = type.GetMethod("OnTeleport", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(Vector3), typeof(Quaternion) }, null);
            var origin = new Vector3(1000, 1, 1000); var destination = new Vector3(997, 1, 997);
            a.transform.position = origin;
            CopySnapshot(sender, receiver, true); yield return null;
            teleport.Invoke(sender, new object[] { destination, Quaternion.identity });
            // A queued state can be decoded while the receiver still has its pre-teleport baseline.
            CopySnapshot(sender, receiver, false); yield return null;
            teleport.Invoke(receiver, new object[] { destination, Quaternion.identity });
            a.transform.position = destination + Vector3.right * .2f;
            CopySnapshot(sender, receiver, false);
            var decoded = receiver.clientSnapshots.Values.Last().position;
            Assert.That(Vector3.Distance(decoded, a.transform.position), Is.LessThan(.002f), "Teleport must not change the wire delta origin.");
        }
        private static void CopySnapshot(NetworkTransformReliable sender, NetworkTransformReliable receiver, bool initial)
        {
            using (var writer = NetworkWriterPool.Get())
            {
                sender.OnSerialize(writer, initial);
                using (var reader = NetworkReaderPool.Get(writer.ToArraySegment())) receiver.OnDeserialize(reader, initial);
            }
        }
    }
}
#endif
