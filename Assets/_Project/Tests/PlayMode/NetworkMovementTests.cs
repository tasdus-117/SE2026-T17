#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Mirror;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using SmallArena.Input;
using SmallArena.Networking;
using SmallArena.Protocol;
using SmallArena.Server.Simulation;
using SmallArena.Server.Validation;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class NetworkMovementTests : InputTestFixture
    {
        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkIdentity> replicas = new List<NetworkIdentity>();
        private static readonly MethodInfo Command = typeof(NetworkMovement).GetMethod("CmdSubmitMovement", BindingFlags.Instance | BindingFlags.NonPublic);
        private ArenaNetworkManager manager;
        private GameObject player;
        private NetworkMovement bridge;
        private ServerPlayerMovement simulation;
        private Keyboard keyboard;
        private float previousCaptureDelta;
        private uint sequence;

        public override void Setup()
        {
            base.Setup();
            previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = Time.fixedDeltaTime;
            keyboard = InputSystem.AddDevice<Keyboard>();
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            sequence = 100;
        }

        public override void TearDown()
        {
            try
            {
                foreach (var replica in replicas)
                {
                    if (replica == null) continue;
                    SetFlag(replica, "isLocalPlayer", false);
                    SetFlag(replica, "isOwned", false);
                    SetFlag(replica, "isClient", false);
                }
                replicas.Clear();
                if (manager != null)
                {
                    manager.offlineScene = "";
                    if (NetworkClient.active && NetworkServer.active) manager.StopHost();
                    else if (NetworkServer.active) manager.StopServer();
                }
                foreach (var item in created) if (item != null) Object.DestroyImmediate(item);
                created.Clear();
                NetworkManager.ResetStatics();
                Transport.active = null;
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                base.TearDown();
            }
        }

        private GameObject Track(GameObject item) { created.Add(item); return item; }

        private IEnumerator StartHost(bool automaticInput = false)
        {
            var floor = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            floor.transform.position = new Vector3(1000, -0.5f, 1000);
            floor.transform.localScale = new Vector3(100, 1, 100);
            floor.layer = 6;
            var marker = Track(new GameObject("Movement start"));
            marker.transform.position = new Vector3(1000, 1, 1000);
            marker.AddComponent<NetworkStartPosition>();
            var owner = Track(new GameObject("Movement test manager"));
            owner.SetActive(false);
            var transport = owner.AddComponent<LifecycleTestTransport>();
            manager = owner.AddComponent<ArenaNetworkManager>();
            manager.transport = transport;
            manager.playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab");
            manager.offlineScene = manager.onlineScene = "";
            manager.autoCreatePlayer = true;
            manager.playerSpawnMethod = PlayerSpawnMethod.RoundRobin;
            manager.headlessStartMode = HeadlessStartOptions.DoNothing;
            owner.SetActive(true);
            Physics.SyncTransforms();
            manager.StartHost();
            var deadline = Time.realtimeSinceStartup + 15f;
            while (NetworkClient.localPlayer == null && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(NetworkClient.localPlayer, Is.Not.Null);
            player = Track(NetworkClient.localPlayer.gameObject);
            bridge = player.GetComponent<NetworkMovement>();
            simulation = player.GetComponent<ServerPlayerMovement>();
            player.GetComponent<PlayerController>().enabled = automaticInput;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
        }

        // Invoke the woven Command wrapper, not the server receiver: this exercises real Mirror serialization,
        // LocalConnection delivery and requiresAuthority checks with deliberately hostile client payloads.
        private uint Send(Vector2 move, uint jump = 0, bool sprint = false)
        {
            var sent = sequence++;
            Command.Invoke(bridge, new object[] { new MovementInput { Sequence = sent, MoveX = move.x, MoveZ = move.y, JumpSequence = jump, Sprint = sprint } });
            return sent;
        }

        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + 10f;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, "Timed out waiting for server command processing.");
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        [TestCase(3f, 4f)]
        [TestCase(-6f, -8f)]
        [TestCase(float.MaxValue, float.MaxValue)]
        [TestCase(float.MaxValue, -float.MaxValue)]
        [TestCase(float.MaxValue, 0f)]
        [TestCase(0f, -float.MaxValue)]
        public void OversizedFiniteVectors_ClampToUnitMagnitude(float x, float z)
        {
            Assert.That(MovementInputValidator.TryClamp(x, z, out var move), Is.True);
            Assert.That(move.magnitude, Is.EqualTo(1f).Within(0.000001f));
        }

        [TestCase(float.NaN, 0f)]
        [TestCase(float.PositiveInfinity, 0f)]
        [TestCase(float.NegativeInfinity, 0f)]
        [TestCase(0f, float.NaN)]
        [TestCase(0f, float.PositiveInfinity)]
        [TestCase(0f, float.NegativeInfinity)]
        public void NonFiniteVectors_AreRejected(float x, float z)
        {
            Assert.That(MovementInputValidator.TryClamp(x, z, out var move), Is.False);
            Assert.That(move, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void AnalogInputBelowOne_PreservesMagnitude()
        {
            Assert.That(MovementInputValidator.TryClamp(0.3f, 0.4f, out var move), Is.True);
            Assert.That(move, Is.EqualTo(new Vector2(0.3f, 0.4f)));
        }

        [TestCase(0u, uint.MaxValue, true)]
        [TestCase(10u, 10u, false)]
        [TestCase(9u, 10u, false)]
        [TestCase(11u, 10u, true)]
        [TestCase(0x80000000u, 0u, false)]
        [TestCase(uint.MaxValue, 0u, false)]
        public void SequenceOrdering_AllowsWrapButRejectsReplay(uint candidate, uint previous, bool expected)
            => Assert.That(MovementInputValidator.IsNewer(candidate, previous), Is.EqualTo(expected));

        [UnityTest]
        public IEnumerator OversizedCommand_CannotExceedFiveMetersPerSecond()
        {
            yield return StartHost();
            var sent = Send(new Vector2(30, 40));
            yield return Until(() => simulation.LastAcceptedSequence == sent);
            Assert.That(simulation.AcceptedMove.magnitude, Is.EqualTo(1f).Within(0.000001f));
            for (var frame = 0; frame < 20; frame++)
            {
                var position = player.transform.position;
                var tick = simulation.SimulationTick;
                Send(new Vector2(30, 40));
                yield return new WaitForFixedUpdate();
                var budget = ServerPlayerMovement.MoveSpeed * Time.fixedDeltaTime * (simulation.SimulationTick - tick);
                Assert.That(HorizontalDistance(position, player.transform.position), Is.LessThanOrEqualTo(budget + 0.0002f));
            }
        }

        [UnityTest]
        public IEnumerator HostAtHighRenderRate_KeepsFullWalkingStride()
        {
            yield return StartHost(true);
            Time.captureDeltaTime = 1f / 480;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W)); InputSystem.Update();
            yield return Until(() => simulation.AcceptedMove == Vector2.up);
            var foot = player.GetComponentInChildren<BeanVisual>().transform.Find("Foot0");
            var minimum = float.PositiveInfinity; var maximum = float.NegativeInfinity;
            var previousFootZ = foot.localPosition.z; var forwardCrossings = 0;
            var start = player.transform.position;
            for (var frame = 0; frame < 1440; frame++)
            {
                yield return null;
                if (frame >= 480)
                {
                    minimum = Mathf.Min(minimum, foot.localPosition.z);
                    maximum = Mathf.Max(maximum, foot.localPosition.z);
                    if (previousFootZ <= .06f && foot.localPosition.z > .06f) forwardCrossings++;
                }
                previousFootZ = foot.localPosition.z;
            }
            Assert.That(player.GetComponent<CharacterController>().enabled, Is.True);
            Assert.That(player.transform.position.z - start.z, Is.GreaterThan(14), "The real host motor must be walking at 5 m/s.");
            Assert.That(maximum - minimum, Is.GreaterThan(.6f), "Rendering between physics ticks must not shrink the host's walking stride into a slide.");
            // At 5m/s, a 1.5m stride completes about 6.67 cycles during the measured two seconds.
            Assert.That(forwardCrossings, Is.GreaterThanOrEqualTo(5), "A full-size but slow-motion stride still looks like sliding.");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.Update();
            for (var frame = 0; frame < 480; frame++) yield return null;
            Assert.That(foot.localPosition.z, Is.EqualTo(.06f).Within(.01f), "The retained physics sample must clear when the host stops moving.");
        }

        [UnityTest]
        public IEnumerator LocalWasd_CommandPipeline_MovesOnlyByServerFixedSteps()
        {
            yield return StartHost(true);
            // Client-side offline speed tuning is not part of the network payload or server speed budget.
            var serialized = new SerializedObject(player.GetComponent<PlayerController>());
            serialized.FindProperty("moveSpeed").floatValue = 999f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
            InputSystem.Update();
            yield return Until(() => simulation.AcceptedMove == Vector2.up);
            var position = player.transform.position;
            var tick = simulation.SimulationTick;
            for (var frame = 0; frame < 20; frame++) yield return new WaitForFixedUpdate();
            var expected = 5f * Time.fixedDeltaTime * (simulation.SimulationTick - tick);
            Assert.That(player.transform.position.z - position.z, Is.EqualTo(expected).Within(0.003f));
            Assert.That(player.transform.position.x, Is.EqualTo(position.x).Within(0.0002f));
            Assert.That(Quaternion.Angle(player.transform.rotation, Quaternion.identity), Is.LessThan(0.001f));
        }

        [UnityTest]
        public IEnumerator CommandFlood_DoesNotPurchaseAdditionalSimulationTime()
        {
            yield return StartHost();
            var position = player.transform.position;
            var tick = simulation.SimulationTick;
            uint last = 0;
            for (var request = 0; request < 200; request++) last = Send(new Vector2(999, 0));
            yield return Until(() => simulation.LastAcceptedSequence == last);
            var budget = 5f * Time.fixedDeltaTime * (simulation.SimulationTick - tick);
            Assert.That(HorizontalDistance(position, player.transform.position), Is.LessThanOrEqualTo(budget + 0.0002f));
        }

        [UnityTest]
        public IEnumerator InvalidOutOfOrderAndDuplicateCommands_DoNotReplaceAcceptedIntent()
        {
            yield return StartHost();
            var first = Send(Vector2.right * 0.25f);
            yield return Until(() => simulation.LastAcceptedSequence == first);
            var observed = new List<uint>();
            Action<MovementInput> record = input => { if (input.Sequence >= first - 1) observed.Add(simulation.LastAcceptedSequence); };
            bridge.ServerInputReceived += record;
            try
            {
                Command.Invoke(bridge, new object[] { new MovementInput { Sequence = first + 1, MoveX = float.NaN } });
                Command.Invoke(bridge, new object[] { new MovementInput { Sequence = first, MoveX = 1 } });
                Command.Invoke(bridge, new object[] { new MovementInput { Sequence = first - 1, MoveX = 1 } });
                Command.Invoke(bridge, new object[] { new MovementInput { Sequence = first + 2 } });
                yield return Until(() => observed.Count == 4);
                Assert.That(observed, Is.EqualTo(new[] { first, first, first, first + 2 }));
                Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero));
            }
            finally { bridge.ServerInputReceived -= record; }
        }

        [UnityTest]
        public IEnumerator MissingHeartbeat_StopsHorizontalMovement()
        {
            yield return StartHost();
            var sent = Send(Vector2.up);
            yield return Until(() => simulation.LastAcceptedSequence == sent);
            yield return new WaitForSecondsRealtime((float)ServerPlayerMovement.InputTimeout + 0.1f);
            var position = player.transform.position;
            for (var frame = 0; frame < 10; frame++) yield return new WaitForFixedUpdate();
            Assert.That(HorizontalDistance(position, player.transform.position), Is.LessThan(0.0002f));
        }

        // Drive the actual motor synchronously with controlled trusted server time. This avoids
        // frame scheduling deciding which side of the exact timeout boundary is exercised.
        private void ReceiveDirect(uint inputSequence, Vector2 intent, uint jump = 0, bool sprint = false)
            => typeof(ServerPlayerMovement).GetMethod("ReceiveInput", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(simulation, new object[] { new MovementInput
                    { Sequence = inputSequence, MoveX = intent.x, MoveZ = intent.y, JumpSequence = jump, Sprint = sprint } });

        private void StepAt(double now)
            => typeof(ServerPlayerMovement).GetMethod("Simulate", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(simulation, new object[] { now });

        private void SetMotorField(string name, object value)
            => typeof(ServerPlayerMovement).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(simulation, value);

        private object MotorField(string name)
            => typeof(ServerPlayerMovement).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(simulation);

        [UnityTest]
        public IEnumerator TimeoutBoundary_AndInvalidSpam_UseAcceptedServerTime()
        {
            yield return StartHost();
            foreach (var age in new[] { 0.249d, 0.25d, 0.251d })
            {
                ReceiveDirect(sequence++, Vector2.right);
                SetMotorField("lastInputTime", 10d);
                var acceptedSequence = simulation.LastAcceptedSequence;
                var tick = simulation.SimulationTick;
                foreach (var invalid in new[] { new Vector2(float.NaN, 0), new Vector2(0, float.PositiveInfinity),
                    new Vector2(float.NegativeInfinity, 0), new Vector2(0, float.NegativeInfinity) })
                    ReceiveDirect(sequence++, invalid);
                Assert.That(simulation.LastAcceptedSequence, Is.EqualTo(acceptedSequence));
                Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.right));
                Assert.That(MotorField("lastInputTime"), Is.EqualTo(10d));
                Assert.That(simulation.SimulationTick, Is.EqualTo(tick));
                var before = player.transform.position;
                StepAt(10d + age);
                var expected = age <= 0.25d ? 5f * Time.fixedDeltaTime : 0f;
                Assert.That(player.transform.position.x - before.x, Is.EqualTo(expected).Within(0.0002f));
                Assert.That(simulation.SimulationTick, Is.EqualTo(tick + 1));
            }
            // A stale heartbeat stops horizontal intent, while server gravity still advances.
            var character = player.GetComponent<CharacterController>();
            character.enabled = false;
            player.transform.position += Vector3.up * 10;
            character.enabled = true;
            SetMotorField("verticalVelocity", 0f);
            var airborne = player.transform.position;
            StepAt(11d);
            Assert.That(HorizontalDistance(airborne, player.transform.position), Is.LessThan(0.0002f));
            Assert.That(simulation.VerticalVelocity, Is.LessThan(0f));
            Assert.That(player.transform.position.y, Is.LessThan(airborne.y));
        }

        [UnityTest]
        public IEnumerator AnalogZeroCardinalDiagonalAndHugeIntent_ProduceBoundedDisplacement()
        {
            yield return StartHost();
            var vectors = new[] { Vector2.zero, new Vector2(0.3f, 0.4f), Vector2.right,
                Vector2.up, new Vector2(1, 1), new Vector2(float.MaxValue, -float.MaxValue) };
            var speeds = new[] { 0f, 2.5f, 5f, 5f, 5f, 5f };
            for (var i = 0; i < vectors.Length; i++)
            {
                ReceiveDirect(sequence++, vectors[i]);
                SetMotorField("lastInputTime", 10d);
                var position = player.transform.position;
                StepAt(10d);
                Assert.That(HorizontalDistance(position, player.transform.position),
                    Is.EqualTo(speeds[i] * Time.fixedDeltaTime).Within(0.0002f), vectors[i].ToString());
            }
        }

        [UnityTest]
        public IEnumerator RevokedControl_ClearsIntentAtIngressAndSimulation_PreservesReplayWatermarks()
        {
            yield return StartHost();
            var health = player.GetComponent<NetworkHealth>();
            var result = typeof(NetworkHealth).GetField("result", BindingFlags.Instance | BindingFlags.NonPublic);
            var jumpEdge = 1u;
            // Restoring this legacy flag is a test probe, not a runtime respawn/reconnect adapter.
            foreach (var viaIngress in new[] { false, true })
            {
                ReceiveDirect(sequence++, Vector2.right, jumpEdge);
                Assert.That(MotorField("pendingJump"), Is.EqualTo(true));
                var watermark = simulation.LastAcceptedSequence;
                result.SetValue(health, PlayerMatchResult.Defeat);
                var position = player.transform.position;
                if (viaIngress) ReceiveDirect(sequence++, Vector2.up, jumpEdge + 1);
                else StepAt(NetworkTime.localTime);
                Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero));
                Assert.That(MotorField("hasInput"), Is.EqualTo(false));
                Assert.That(MotorField("pendingJump"), Is.EqualTo(false));
                Assert.That(MotorField("lastInputTime"), Is.EqualTo(0d));
                Assert.That(HorizontalDistance(position, player.transform.position), Is.LessThan(0.0002f));
                result.SetValue(health, PlayerMatchResult.Playing);
                ReceiveDirect(watermark, Vector2.up, jumpEdge + 1);
                StepAt(NetworkTime.localTime);
                Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero), "Replay cannot reopen freshness after revocation.");
                Assert.That(HorizontalDistance(position, player.transform.position), Is.LessThan(0.0002f));
                Assert.That(simulation.VerticalVelocity, Is.LessThanOrEqualTo(0f));
                ReceiveDirect(sequence++, Vector2.right, jumpEdge);
                Assert.That(MotorField("pendingJump"), Is.EqualTo(false), "Repeated jump edge remains consumed.");
                StepAt(NetworkTime.localTime);
                Assert.That(HorizontalDistance(position, player.transform.position), Is.GreaterThan(0.09f));
                jumpEdge++;
            }
        }

        [UnityTest]
        public IEnumerator DisableEnable_CannotReactivateHeldDirectionOrJump()
        {
            yield return StartHost();
            ReceiveDirect(sequence++, Vector2.up, 1);
            Assert.That(MotorField("pendingJump"), Is.EqualTo(true));
            var watermark = simulation.LastAcceptedSequence;
            SetMotorField("verticalVelocity", 7f);
            simulation.enabled = false;
            Assert.That(simulation.VerticalVelocity, Is.Zero, "Revocation must not retain an upward impulse.");
            Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero));
            Assert.That(MotorField("hasInput"), Is.EqualTo(false));
            Assert.That(MotorField("lastInputTime"), Is.EqualTo(0d));
            Assert.That(MotorField("pendingJump"), Is.EqualTo(false));
            simulation.enabled = true;
            ReceiveDirect(watermark, Vector2.up, 1);
            var before = player.transform.position;
            StepAt(NetworkTime.localTime);
            Assert.That(HorizontalDistance(before, player.transform.position), Is.LessThan(0.0002f));
            Assert.That(simulation.VerticalVelocity, Is.LessThanOrEqualTo(0f));
            ReceiveDirect(sequence++, Vector2.up, 1);
            Assert.That(MotorField("pendingJump"), Is.EqualTo(false));
            StepAt(NetworkTime.localTime);
            Assert.That(player.transform.position.z - before.z, Is.EqualTo(5f * Time.fixedDeltaTime).Within(0.0002f));
        }

        [UnityTest]
        public IEnumerator DisabledCharacter_ClearsIntentAtIngressAndSimulation()
        {
            yield return StartHost();
            var character = player.GetComponent<CharacterController>();
            foreach (var viaIngress in new[] { false, true })
            {
                ReceiveDirect(sequence++, Vector2.right, 1);
                var watermark = simulation.LastAcceptedSequence;
                SetMotorField("verticalVelocity", 7f);
                character.enabled = false;
                if (viaIngress) ReceiveDirect(sequence++, Vector2.up, 2);
                else StepAt(NetworkTime.localTime);
                Assert.That(simulation.VerticalVelocity, Is.Zero, "Disabled collision must clear stored vertical state.");
                Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero));
                Assert.That(MotorField("hasInput"), Is.EqualTo(false));
                Assert.That(MotorField("pendingJump"), Is.EqualTo(false));
                Assert.That(MotorField("lastInputTime"), Is.EqualTo(0d));
                character.enabled = true;
                var before = player.transform.position;
                ReceiveDirect(watermark, Vector2.up, 2);
                StepAt(NetworkTime.localTime);
                Assert.That(HorizontalDistance(before, player.transform.position), Is.LessThan(0.0002f));
                ReceiveDirect(sequence++, Vector2.right, 1);
                Assert.That(MotorField("pendingJump"), Is.EqualTo(false));
                StepAt(NetworkTime.localTime);
                Assert.That(player.transform.position.x - before.x, Is.EqualTo(5f * Time.fixedDeltaTime).Within(0.0002f));
            }
        }

        [UnityTest]
        public IEnumerator ExpiredJumpEdge_CannotReappearWithFreshHeartbeat()
        {
            yield return StartHost();
            ReceiveDirect(sequence++, Vector2.zero, 1);
            Assert.That(MotorField("pendingJump"), Is.EqualTo(true));
            SetMotorField("lastInputTime", 10d);
            StepAt(10.251d);
            Assert.That(MotorField("pendingJump"), Is.EqualTo(false));
            Assert.That(simulation.VerticalVelocity, Is.LessThanOrEqualTo(0f));
            ReceiveDirect(sequence++, Vector2.zero, 1);
            StepAt(NetworkTime.localTime);
            Assert.That(simulation.VerticalVelocity, Is.LessThanOrEqualTo(0f));
        }

        [UnityTest]
        public IEnumerator ServerStopStart_ClearsIntentAndBeginsNewAvatarInputSession()
        {
            yield return StartHost();
            ReceiveDirect(sequence++, Vector2.right, 1);
            simulation.OnStopServer();
            Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero));
            Assert.That(MotorField("hasInput"), Is.EqualTo(false));
            Assert.That(MotorField("pendingJump"), Is.EqualTo(false));
            Assert.That(MotorField("lastInputTime"), Is.EqualTo(0d));
            simulation.OnStartServer();
            Assert.That(simulation.LastAcceptedSequence, Is.Zero);
            Assert.That(MotorField("lastJumpSequence"), Is.EqualTo(0u));
            ReceiveDirect(1, Vector2.up, 1);
            Assert.That(simulation.LastAcceptedSequence, Is.EqualTo(1u));
            Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.up));
        }

        [UnityTest]
        public IEnumerator CommandAfterControlRestored_RequiresFreshSequenceAndDropsRevokedJump()
        {
            yield return StartHost();
            var sent = Send(Vector2.right);
            yield return Until(() => simulation.LastAcceptedSequence == sent);
            // Probe temporary legacy control loss; production has no retained-life adapter yet.
            var result = typeof(NetworkHealth).GetField("result", BindingFlags.Instance | BindingFlags.NonPublic);
            var health = player.GetComponent<NetworkHealth>();
            result.SetValue(health, PlayerMatchResult.Defeat);
            Send(Vector2.up, 2);
            for (var i = 0; i < 3; i++) yield return new WaitForFixedUpdate();
            Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.zero));
            Assert.That(simulation.LastAcceptedSequence, Is.EqualTo(sent));
            result.SetValue(health, PlayerMatchResult.Playing);
            var before = player.transform.position;
            sequence = sent;
            Send(Vector2.up);
            for (var i = 0; i < 3; i++) yield return new WaitForFixedUpdate();
            Assert.That(HorizontalDistance(before, player.transform.position), Is.LessThan(0.0002f));
            var fresh = Send(Vector2.right);
            yield return Until(() => simulation.LastAcceptedSequence == fresh);
            yield return new WaitForFixedUpdate();
            Assert.That(player.transform.position.x, Is.GreaterThan(before.x));
            Assert.That(simulation.VerticalVelocity, Is.LessThanOrEqualTo(0f));
        }

        [UnityTest]
        public IEnumerator CommandSequenceWrap_RejectsOldPreWrapIntent()
        {
            yield return StartHost();
            // Host setup can send an initial heartbeat. Advance within the serial half-range
            // before crossing wrap, rather than assuming that the replay watermark is zero.
            sequence = 0x7fffffffu;
            var last = Send(Vector2.right);
            yield return Until(() => simulation.LastAcceptedSequence == last);
            sequence = uint.MaxValue - 1;
            last = Send(Vector2.right);
            yield return Until(() => simulation.LastAcceptedSequence == last);
            last = Send(Vector2.right);
            yield return Until(() => simulation.LastAcceptedSequence == last);
            last = Send(Vector2.up);
            yield return Until(() => simulation.LastAcceptedSequence == last);
            Assert.That(last, Is.Zero);
            ReceiveDirect(uint.MaxValue, Vector2.left);
            Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.up));
        }

        [UnityTest]
        public IEnumerator JumpCounter_ProducesGroundedJump_AndDropsAirborneOrRepeatedEdges()
        {
            yield return StartHost();
            var character = player.GetComponent<CharacterController>();
            Assert.That(character.isGrounded, Is.True);
            var initialHeight = player.transform.position.y;
            var sent = Send(Vector2.zero, 1);
            yield return Until(() => simulation.LastAcceptedSequence == sent && simulation.VerticalVelocity > 0);
            var peak = player.transform.position.y;
            Assert.That(character.isGrounded, Is.False);
            // Fresh edge 2 arrives in the air. Repeating it in heartbeats must not jump again on landing.
            for (var frame = 0; frame < 60; frame++)
            {
                Send(Vector2.zero, 2);
                yield return new WaitForFixedUpdate();
                peak = Mathf.Max(peak, player.transform.position.y);
            }
            Assert.That(peak - initialHeight, Is.InRange(1.05f, 1.25f));
            Assert.That(character.isGrounded, Is.True);
            // A landing can settle one skin width above the initial flush spawn pose.
            Assert.That(player.transform.position.y, Is.EqualTo(initialHeight).Within(character.skinWidth + 0.005f));
            Assert.That(simulation.VerticalVelocity, Is.LessThan(0));
        }

        private static void SetFlag(NetworkIdentity identity, string name, bool value)
            => typeof(NetworkIdentity).GetProperty(name).SetValue(identity, value);

        private GameObject CreateReplica(bool owner)
        {
            var replica = Track(Object.Instantiate(manager.playerPrefab, new Vector3(2000, 3, 2000), Quaternion.Euler(0, 45, 0)));
            replica.GetComponent<PlayerController>().enabled = false;
            var identity = replica.GetComponent<NetworkIdentity>();
            replicas.Add(identity);
            SetFlag(identity, "isClient", true);
            SetFlag(identity, "isOwned", owner);
            SetFlag(identity, "isLocalPlayer", owner);
            replica.GetComponent<ServerPlayerMovement>().OnStartClient();
            return replica;
        }

        [UnityTest]
        public IEnumerator RemoteReplica_IgnoresLocalKeys_AndRunsNoCharacterPhysics()
        {
            yield return StartHost();
            var replica = CreateReplica(false);
            replica.GetComponent<PlayerController>().enabled = true;
            var position = replica.transform.position;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.Space));
            InputSystem.Update();
            for (var frame = 0; frame < 5; frame++) yield return new WaitForFixedUpdate();
            Assert.That(replica.GetComponent<PlayerInputHandler>().MoveInput, Is.EqualTo(Vector2.zero));
            Assert.That(replica.GetComponent<CharacterController>().enabled, Is.False);
            Assert.That(replica.GetComponent<ServerPlayerMovement>().SimulationTick, Is.Zero);
            Assert.That(replica.transform.position, Is.EqualTo(position));
            Assert.That(Mathf.DeltaAngle(replica.transform.eulerAngles.y, 45), Is.EqualTo(0).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator ReliableSnapshots_ReachOwnerAndObservers_WithInterpolation()
        {
            yield return StartHost();
            var authoritative = player.GetComponent<NetworkTransformReliable>();
            Assert.That(authoritative.syncDirection, Is.EqualTo(SyncDirection.ServerToClient));
            Assert.That(authoritative.syncMode, Is.EqualTo(SyncMode.Observers));
            Assert.That(authoritative.syncPosition && authoritative.syncRotation && authoritative.interpolatePosition, Is.True);
            foreach (var owner in new[] { false, true })
            {
                // Standalone replica flags isolate Mirror's deserialize/interpolate path within the host test process.
                var replica = CreateReplica(owner);
                var transformSync = replica.GetComponent<NetworkTransformReliable>();
                Assert.That(transformSync.authority, Is.False, "Even the owning client cannot upload official transforms.");
                using (var writer = NetworkWriterPool.Get())
                {
                    authoritative.OnSerialize(writer, true);
                    using (var reader = NetworkReaderPool.Get(writer.ToArraySegment())) transformSync.OnDeserialize(reader, true);
                }
                Assert.That(transformSync.clientSnapshots.Count, Is.GreaterThan(0));
                var received = transformSync.clientSnapshots.Values[transformSync.clientSnapshots.Count - 1];
                Assert.That(received.position, Is.EqualTo(player.transform.position));
                var now = NetworkTime.time;
                var from = received.position - Vector3.right * 2;
                transformSync.clientSnapshots.Clear();
                transformSync.clientSnapshots.Add(now - 1, new TransformSnapshot(now - 1, now - 1, from, Quaternion.identity, Vector3.one));
                transformSync.clientSnapshots.Add(now + 1, new TransformSnapshot(now + 1, now + 1, received.position, Quaternion.identity, Vector3.one));
                typeof(NetworkTransformReliable).GetMethod("UpdateClient", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(transformSync, null);
                Assert.That(replica.transform.position.x, Is.GreaterThan(from.x + 0.1f).And.LessThan(received.position.x - 0.1f));
                Assert.That(replica.GetComponent<CharacterController>().enabled, Is.False);
            }
        }

        [UnityTest]
        public IEnumerator ServerToClientTransform_RejectsForgedClientPositionUpload()
        {
            yield return StartHost();
            var sync = player.GetComponent<NetworkTransformReliable>();
            var position = player.transform.position;
            using (var writer = NetworkWriterPool.Get())
            {
                writer.WriteVector3(position + Vector3.right * 1000);
                writer.WriteQuaternion(Quaternion.Euler(0, 90, 0));
                using (var reader = NetworkReaderPool.Get(writer.ToArraySegment())) sync.OnDeserialize(reader, true);
            }
            Assert.That(player.transform.position, Is.EqualTo(position));
            Assert.That(player.transform.rotation, Is.EqualTo(Quaternion.identity));
            Assert.That(sync.serverSnapshots, Is.Empty);
        }

        [UnityTest]
        public IEnumerator CameraAim_TargetsDisabledReplicaCapsuleWithoutEnablingPhysics()
        {
            yield return StartHost();
            var replica = CreateReplica(false);
            var camera = Track(new GameObject("Replica aim camera")).AddComponent<Camera>();
            var centre = replica.transform.TransformPoint(replica.GetComponent<CharacterController>().center);
            camera.transform.position = centre + new Vector3(.9f, 1.5f, -6);
            camera.transform.LookAt(centre);
            var identity = replica.GetComponent<NetworkIdentity>();
            const uint replicaId = uint.MaxValue;
            NetworkClient.spawned.Add(replicaId, identity);
            try
            {
                var capsule = replica.GetComponent<CharacterController>();
                Assert.That(capsule.enabled, Is.False);
                Assert.That(CameraAim.TryTarget(camera, centre - Vector3.forward * 3, player.transform, out var point), Is.True);
                Assert.That(Vector3.Distance(point, centre), Is.LessThan(1));
                Assert.That(Vector3.Distance(point, centre), Is.GreaterThan(.1f));
                Assert.That(capsule.enabled, Is.False);
                var viewport = camera.WorldToViewportPoint(point);
                Assert.That(viewport.x, Is.EqualTo(.5f).Within(.001f));
                Assert.That(viewport.y, Is.EqualTo(.5f).Within(.001f));
            }
            finally { NetworkClient.spawned.Remove(replicaId); }
        }

        [UnityTest]
        public IEnumerator OwnerCameraOcclusion_UsesVisualBounds_WhenReplicaColliderIsDisabled()
        {
            yield return StartHost();
            var replica = CreateReplica(true);
            var camera = Track(new GameObject("Replica camera")).AddComponent<ThirdPersonCameraController>();
            camera.SetTarget(replica.transform);
            camera.transform.position = replica.transform.position + new Vector3(0, 4.5f, -6);
            var occlusion = camera.gameObject.AddComponent<CameraOcclusionController>();
            var settings = new SerializedObject(occlusion);
            settings.FindProperty("occlusionLayers").intValue = 1 << 6;
            settings.ApplyModifiedPropertiesWithoutUndo();
            var wall = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            wall.layer = 6;
            wall.transform.position = replica.transform.position + new Vector3(0, 1.5f, -3);
            wall.transform.localScale = new Vector3(8, 4, 0.5f);
            Physics.SyncTransforms();
            yield return null;
            yield return null;
            Assert.That(replica.GetComponent<CharacterController>().enabled, Is.False);
            Assert.That(wall.GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
            Assert.That(wall.GetComponent<Collider>().enabled, Is.True);
        }

        [UnityTest]
        public IEnumerator SprintIntent_IncreasesServerSpeedJumpHeightAndDistance_WhileIdleNeverSprints()
        {
            yield return StartHost();
            var character = player.GetComponent<CharacterController>();
            Assert.That(character.isGrounded, Is.True);

            // Idle + Sprint must not count as sprinting or jump higher.
            ReceiveDirect(sequence++, Vector2.zero, 1, sprint: true);
            SetMotorField("lastInputTime", 10d);
            StepAt(10d);
            Assert.That(simulation.IsSprinting, Is.False);
            var idleJumpSpeed = Mathf.Sqrt(2f * ServerPlayerMovement.JumpHeight * Mathf.Abs(ServerPlayerMovement.Gravity)) + ServerPlayerMovement.Gravity * Time.fixedDeltaTime;
            Assert.That(simulation.VerticalVelocity, Is.EqualTo(idleJumpSpeed).Within(0.01f));

            // Let character settle back on ground.
            for (var frame = 0; frame < 60; frame++) yield return new WaitForFixedUpdate();
            Assert.That(character.isGrounded, Is.True);

            // Moving + Sprint advances at server MoveSpeed * SpeedMultiplier.
            var startPos = player.transform.position;
            ReceiveDirect(sequence++, Vector2.up, 1, sprint: true);
            SetMotorField("lastInputTime", 20d);
            StepAt(20d);
            Assert.That(simulation.IsSprinting, Is.True);
            var expectedStep = ServerPlayerMovement.MoveSpeed * (float)SmallArena.Domain.SprintRules.SpeedMultiplier * Time.fixedDeltaTime;
            Assert.That(player.transform.position.z - startPos.z, Is.EqualTo(expectedStep).Within(0.002f));

            // Sprint + Jump reaches higher peak and greater horizontal distance than walk jump.
            var jumpStart = player.transform.position;
            var sent = Send(Vector2.up, 2, sprint: true);
            yield return Until(() => simulation.LastAcceptedSequence == sent && simulation.VerticalVelocity > 0);
            var peak = player.transform.position.y;
            for (var frame = 0; frame < 65; frame++)
            {
                Send(Vector2.up, 2, sprint: true);
                yield return new WaitForFixedUpdate();
                peak = Mathf.Max(peak, player.transform.position.y);
            }
            var expectedHeight = ServerPlayerMovement.JumpHeight * (float)SmallArena.Domain.SprintRules.JumpHeightMultiplier;
            Assert.That(peak - jumpStart.y, Is.InRange(expectedHeight - 0.15f, expectedHeight + 0.1f));
            Assert.That(player.transform.position.z - jumpStart.z, Is.GreaterThan(5f));
        }

        [UnityTest]
        public IEnumerator SprintIntent_ResetsOnTimeoutAndClearRuntimeInput()
        {
            yield return StartHost();
            ReceiveDirect(sequence++, Vector2.right, 0, sprint: true);
            SetMotorField("lastInputTime", 10d);
            StepAt(10d);
            Assert.That(simulation.IsSprinting, Is.True);

            StepAt(10d + ServerPlayerMovement.InputTimeout + 0.01d);
            Assert.That(simulation.IsSprinting, Is.False);

            ReceiveDirect(sequence++, Vector2.right, 0, sprint: true);
            SetMotorField("lastInputTime", 20d);
            StepAt(20d);
            Assert.That(simulation.IsSprinting, Is.True);

            simulation.ClearRuntimeInput();
            Assert.That(simulation.IsSprinting, Is.False);
        }

        [UnityTest]
        public IEnumerator OwnerStamina_SurvivesRebindingAndRejectsStaleIntent()
        {
            yield return StartHost();
            Assert.That(bridge.syncMode, Is.EqualTo(SyncMode.Owner));
            Assert.That(bridge.syncInterval, Is.GreaterThanOrEqualTo(.1f));
            for (int i = 0; i < Mathf.RoundToInt(2.5f / Time.fixedDeltaTime); i++)
            {
                ReceiveDirect(sequence++, i % 2 == 0 ? Vector2.right : Vector2.left, sprint: true);
                StepAt(NetworkTime.localTime);
            }
            Assert.That(simulation.IsSprinting, Is.False);
            Assert.That(bridge.Stamina, Is.Zero);
            Assert.That(bridge.IsExhausted, Is.True);
            simulation.ResetForBinding();
            Assert.That(bridge.Stamina, Is.Zero);
            Assert.That(bridge.IsExhausted, Is.True);
            ReceiveDirect(sequence++, Vector2.right, sprint: true);
            ReceiveDirect(sequence - 2, Vector2.left, sprint: true);
            StepAt(NetworkTime.localTime);
            Assert.That(simulation.AcceptedMove, Is.EqualTo(Vector2.right));
            Assert.That(simulation.IsSprinting, Is.False);
            Assert.That(bridge.IsSprinting, Is.False);
        }

        [Test]
        public void WireChanges_BumpReconnectProtocolForOwnerStamina()
            => Assert.That(ReconnectProtocol.Version, Is.EqualTo(13));

        [UnityTest]
        public IEnumerator SprintIntent_NearZeroMoveInput_NeverActivatesSprintOrBoostsJumpHeight()
        {
            yield return StartHost();
            var character = player.GetComponent<CharacterController>();
            Assert.That(character.isGrounded, Is.True);

            ReceiveDirect(sequence++, new Vector2(0.002f, 0f), 1, sprint: true);
            SetMotorField("lastInputTime", 10d);
            StepAt(10d);

            Assert.That(simulation.IsSprinting, Is.False);
            var walkJumpSpeed = Mathf.Sqrt(2f * ServerPlayerMovement.JumpHeight * Mathf.Abs(ServerPlayerMovement.Gravity)) + ServerPlayerMovement.Gravity * Time.fixedDeltaTime;
            var sprintJumpSpeed = Mathf.Sqrt(2f * ServerPlayerMovement.JumpHeight * (float)SmallArena.Domain.SprintRules.JumpHeightMultiplier * Mathf.Abs(ServerPlayerMovement.Gravity)) + ServerPlayerMovement.Gravity * Time.fixedDeltaTime;
            Assert.That(simulation.VerticalVelocity, Is.EqualTo(walkJumpSpeed).Within(0.01f));
            Assert.That(simulation.VerticalVelocity, Is.LessThan(sprintJumpSpeed - 0.5f));
        }

        [UnityTest]
        public IEnumerator MovementFacing_RotatesAuthoritativeHeadingToTravelDirection_IndependentOfCameraOrbit()
        {
            yield return StartHost(true);
            var cameraObj = Track(new GameObject("Online orbit camera", typeof(Camera)));
            cameraObj.tag = "MainCamera";
            cameraObj.transform.rotation = Quaternion.Euler(20f, 90f, 0f);
            var combat = player.GetComponent<NetworkCombat>();
            // Moving right relative to camera (yaw 90 -> camera right is world -Z) must face world -Z, not camera +X.
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
            InputSystem.Update();
            yield return Until(() => Vector2.Distance(simulation.AcceptedMove, Vector2.down) < 0.01f);
            for (var i = 0; i < 6; i++) yield return new WaitForFixedUpdate();
            Assert.That(Vector3.Angle(player.transform.forward, Vector3.back), Is.LessThan(0.5f));
            Assert.That(Vector3.Angle(combat.FacingDirection, Vector3.back), Is.LessThan(0.5f));
            // Stopping and orbiting the camera must preserve the last movement heading.
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            cameraObj.transform.rotation = Quaternion.Euler(20f, -45f, 0f);
            for (var i = 0; i < 6; i++) yield return new WaitForFixedUpdate();
            Assert.That(Vector3.Angle(combat.FacingDirection, Vector3.back), Is.LessThan(0.5f));
        }
    }
}
#endif
