using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SmallArena.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    // Input portions of AC-006/007/008/012 and TC-002/003/006/010.
    // Actual movement, grounding, attack cooldown and collection are later responsibilities.
    public sealed class PlayerInputHandlerTests : InputTestFixture
    {
        private Keyboard keyboard;
        private InputActionAsset source;
        private GameObject owner;
        private PlayerInputHandler handler;
        private string assetJson;
        private float savedLookSensitivity;

        public override void Setup()
        {
            base.Setup();
            savedLookSensitivity = SmallArena.Client.ClientSettingsService.Shared.LookSensitivity;
            // Orbit assertions use a reference gain, independent of persisted player preferences.
            SmallArena.Client.ClientSettingsService.Shared.SetFloat(SmallArena.Client.ClientSetting.LookSensitivity, 1f);
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = InputSystem.AddDevice<Keyboard>();
            assetJson = File.ReadAllText(Path.Combine(Application.dataPath, "_Project/Input/SmallArena.inputactions"));
            ReplaceSource(assetJson);
        }

        public override void TearDown()
        {
            try
            {
                if (owner != null) Object.DestroyImmediate(owner);
                if (source != null) Object.DestroyImmediate(source);
            }
            finally
            {
                SmallArena.Client.ClientSettingsService.Shared.SetFloat(SmallArena.Client.ClientSetting.LookSensitivity, savedLookSensitivity);
                SmallArena.Client.ClientSettingsService.Shared.Flush();
                base.TearDown();
            }
        }

        [TestCase(Key.W, 0, 1)]
        [TestCase(Key.A, -1, 0)]
        [TestCase(Key.S, 0, -1)]
        [TestCase(Key.D, 1, 0)]
        public void CardinalMovement_ProducesExpectedUnitVector(Key key, float x, float y)
        {
            SetKeys(key);
            AssertMove(x, y);
        }

        [TestCase(Key.W, Key.S)]
        [TestCase(Key.A, Key.D)]
        public void OpposingKeys_CancelPreviouslyActiveMovement(Key first, Key opposite)
        {
            SetKeys(first);
            Assert.That(handler.MoveInput.magnitude, Is.EqualTo(1).Within(0.0001f));
            SetKeys(first, opposite);
            AssertMove(0, 0);
            SetKeys(opposite);
            Assert.That(handler.MoveInput.magnitude, Is.EqualTo(1).Within(0.0001f));
        }

        [TestCase(Key.W, Key.D, 1, 1)]
        [TestCase(Key.W, Key.A, -1, 1)]
        [TestCase(Key.S, Key.D, 1, -1)]
        [TestCase(Key.S, Key.A, -1, -1)]
        public void DiagonalMovement_IsNormalized(Key first, Key second, float x, float y)
        {
            SetKeys(first, second);
            AssertMove(x / Mathf.Sqrt(2), y / Mathf.Sqrt(2));
            // Normalized float vectors can round one ULP above unit length.
            Assert.That(handler.MoveInput.magnitude, Is.LessThanOrEqualTo(1f + 0.000001f));
        }

        [Test]
        public void AllFourDirections_CancelToZero()
        {
            SetKeys(Key.W, Key.A, Key.S, Key.D);
            AssertMove(0, 0);
        }

        [Test]
        public void ReleasingMovement_ClearsIntent()
        {
            SetKeys(Key.W);
            SetKeys();
            AssertMove(0, 0);
        }

        [Test]
        public void Adapter_ClampsEvenWhenCompositeIsNotNormalized()
        {
            ReplaceSource(assetJson.Replace("2DVector(mode=0)", "2DVector(mode=1)"));
            SetKeys(Key.W, Key.D);
            AssertMove(1 / Mathf.Sqrt(2), 1 / Mathf.Sqrt(2));
            Assert.That(handler.MoveInput.magnitude, Is.LessThanOrEqualTo(1f));
        }

        [TestCase(Key.Space, "Jump")]
        [TestCase(Key.J, "Punch")]
        [TestCase(Key.E, "Interact")]
        [TestCase(Key.G, "Throw")]
        public void FreshPress_IsConsumedExactlyOnce(Key key, string action)
        {
            Assert.That(Consume(action), Is.False);
            SetKeys(key);
            Assert.That(Consume(action), Is.True);
            Assert.That(Consume(action), Is.False);
            Assert.That(Consume(action), Is.False);
        }

        [TestCase(Key.Space, "Jump")]
        [TestCase(Key.J, "Punch")]
        [TestCase(Key.E, "Interact")]
        [TestCase(Key.G, "Throw")]
        public void HeldButton_DoesNotRepeatAcrossUpdatesOrKeyboardStateEvents(Key key, string action)
        {
            SetKeys(key);
            Assert.That(Consume(action), Is.True);
            for (var update = 0; update < 5; update++)
            {
                InputSystem.Update();
                Assert.That(Consume(action), Is.False);
                SetKeys(key, update % 2 == 0 ? Key.W : Key.A);
                Assert.That(Consume(action), Is.False);
            }
        }

        [TestCase(Key.Space, "Jump")]
        [TestCase(Key.J, "Punch")]
        [TestCase(Key.E, "Interact")]
        [TestCase(Key.G, "Throw")]
        public void ReleaseAndRepress_ProducesOneNewIntent(Key key, string action)
        {
            SetKeys(key);
            Assert.That(Consume(action), Is.True);
            SetKeys();
            Assert.That(Consume(action), Is.False);
            SetKeys(key);
            Assert.That(Consume(action), Is.True);
            Assert.That(Consume(action), Is.False);
        }

        [Test]
        public void ButtonIntents_AreIndependent()
        {
            SetKeys(Key.Space, Key.J, Key.E);
            Assert.That(handler.ConsumeJumpPressed(), Is.True);
            Assert.That(handler.ConsumeJumpPressed(), Is.False);
            Assert.That(handler.ConsumePunchPressed(), Is.True);
            Assert.That(handler.ConsumePunchPressed(), Is.False);
            Assert.That(handler.ConsumeInteractPressed(), Is.True);
            Assert.That(handler.ConsumeInteractPressed(), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Disabling_ClearsMovementPendingButtonsAndEnabledActions(bool disableObject)
        {
            SetKeys(Key.W, Key.Space, Key.J, Key.E, Key.G);
            AssertMove(0, 1);
            Assert.That(EnabledGameplayActions(), Is.EqualTo(7));

            if (disableObject) owner.SetActive(false);
            else handler.enabled = false;

            AssertMove(0, 0);
            AssertNoButtons();
            Assert.That(EnabledGameplayActions(), Is.EqualTo(0));
        }

        [Test]
        public void DisabledComponent_ReceivesNoNewInput()
        {
            handler.enabled = false;
            SetKeys(Key.W, Key.Space, Key.J, Key.E, Key.G);
            AssertMove(0, 0);
            AssertNoButtons();
        }

        [Test]
        public void ReenableWhileHeld_WaitsForRelease_AndDoesNotReplayButtons()
        {
            SetKeys(Key.W, Key.Space, Key.J, Key.E, Key.G);
            handler.enabled = false;
            handler.enabled = true;
            InputSystem.Update();
            AssertMove(0, 0);
            AssertNoButtons();

            SetKeys(Key.W, Key.A, Key.Space, Key.J, Key.E);
            AssertNoButtons();
            SetKeys();
            owner.SendMessage("Update");
            SetKeys(Key.Space, Key.J, Key.E);
            Assert.That(handler.ConsumeJumpPressed(), Is.True);
            Assert.That(handler.ConsumePunchPressed(), Is.True);
            Assert.That(handler.ConsumeInteractPressed(), Is.True);
        }

        [Test]
        public void RepeatedEnableDisable_KeepsExactlyFiveOwnedActions()
        {
            for (var cycle = 0; cycle < 3; cycle++)
            {
                SetKeys();
                handler.enabled = false;
                Assert.That(EnabledGameplayActions(), Is.EqualTo(0));
                handler.enabled = true;
                Assert.That(EnabledGameplayActions(), Is.EqualTo(7));
                owner.SendMessage("Update"); // Observe neutral input before accepting a fresh press.
                SetKeys(Key.J);
                Assert.That(handler.ConsumePunchPressed(), Is.True);
                Assert.That(handler.ConsumePunchPressed(), Is.False);
            }
        }

        [Test]
        public void SharedSourceAsset_IsNotEnabledOrMutated()
        {
            SetKeys(Key.W, Key.J);
            AssertMove(0, 1);
            Assert.That(source.FindActionMap("Gameplay").enabled, Is.False);
            Assert.That(source.actionMaps.SelectMany(map => map.actions).All(action => !action.enabled), Is.True);
        }

        [Test]
        public void DisablingOneAdapter_DoesNotDisableAnotherOwnersActions()
        {
            var otherOwner = new GameObject("Independent input adapter");
            otherOwner.SetActive(false);
            var other = otherOwner.AddComponent<PlayerInputHandler>();
            other.Configure(source);
            otherOwner.SetActive(true);
            try
            {
                SetKeys(Key.Space);
                Assert.That(handler.ConsumeJumpPressed(), Is.True);
                Assert.That(other.ConsumeJumpPressed(), Is.True);
                handler.enabled = false;
                SetKeys();
                SetKeys(Key.W, Key.J);
                AssertMove(0, 0);
                AssertNoButtons();
                Assert.That(other.MoveInput, Is.EqualTo(Vector2.up));
                Assert.That(other.ConsumePunchPressed(), Is.True);
                Assert.That(EnabledGameplayActions(), Is.EqualTo(7));
            }
            finally { Object.DestroyImmediate(otherOwner); }
        }

        [Test]
        public void RemovingKeyboard_ClearsMovement()
        {
            SetKeys(Key.W);
            InputSystem.RemoveDevice(keyboard);
            InputSystem.Update();
            AssertMove(0, 0);
        }

        [Test]
        public void ConfigureAfterEnabling_IsRejected()
        {
            Assert.Throws<InvalidOperationException>(() => handler.Configure(source));
            handler.enabled = false;
            Assert.Throws<InvalidOperationException>(() => handler.Configure(source));
        }

        [Test]
        public void MissingSource_DisablesWithDiagnostic()
        {
            Object.DestroyImmediate(owner);
            owner = new GameObject("Unconfigured input adapter");
            owner.SetActive(false);
            handler = owner.AddComponent<PlayerInputHandler>();
            LogAssert.Expect(LogType.Error, "PlayerInputHandler requires an InputActionAsset before enabling.");
            owner.SetActive(true);
            Assert.That(handler.enabled, Is.False);
            Assert.That(EnabledGameplayActions(), Is.EqualTo(0));
        }

        [Test]
        public void MissingGameplayMap_DisablesWithoutPartiallyEnabledActions()
        {
            ReplaceSource("{\"name\":\"Invalid\",\"maps\":[],\"controlSchemes\":[]}", false);
            LogAssert.Expect(LogType.Error, "PlayerInputHandler requires Gameplay/Move (Vector2 Value), Jump, Punch and Interact (Button).");
            owner.SetActive(true);
            Assert.That(handler.enabled, Is.False);
            Assert.That(EnabledGameplayActions(), Is.EqualTo(0));
        }

        [Test]
        public void FocusLoss_ConsumesPendingButtonsAndMovement()
        {
            SetKeys(Key.W, Key.Space, Key.J, Key.E, Key.G);
            owner.SendMessage("OnApplicationFocus", false, SendMessageOptions.DontRequireReceiver);
            AssertMove(0, 0);
            AssertNoButtons();
            Assert.That(handler.CanCollectGameplayInput, Is.False);
            Assert.That(handler.CanLookCamera, Is.False);
            Assert.That(handler.IsInputReady, Is.True);
            owner.SendMessage("OnApplicationFocus", true, SendMessageOptions.DontRequireReceiver);
            AssertNoButtons();
        }
        [Test]
        public void MenuBlocked_CannotCollectGameplayInput()
        {
            handler.SetMenuInputBlocked(true);
            Assert.That(handler.CanCollectGameplayInput, Is.False);
            Assert.That(handler.CanLookCamera, Is.False);
            Assert.That(handler.IsInputReady, Is.True);
        }

        [Test]
        public void OfflineReadiness_BlocksGameplayWhileKeepingTechnicalInputReady()
        {
            Assert.That(handler, Is.InstanceOf<SmallArena.Domain.IMatchGameplayParticipant>());
            var participant = (SmallArena.Domain.IMatchGameplayParticipant)(object)handler;
            participant.SetGameplayAllowed(false);
            SetKeys(Key.W, Key.Space, Key.J, Key.E, Key.G);
            Assert.That(handler.IsInputReady, Is.True);
            Assert.That(handler.CanCollectGameplayInput, Is.False);
            Assert.That(handler.CanLookCamera, Is.True);
            AssertMove(0, 0);
            AssertNoButtons();
            participant.SetGameplayAllowed(true);
            AssertMove(0, 0);
            SetKeys();
            owner.SendMessage("Update");
            SetKeys(Key.W);
            AssertMove(0, 1);
        }

        [Test]
        public void MenuResume_WithOpposingMovementHeld_StillRequiresAllKeysReleased()
        {
            SetKeys(Key.W, Key.S);
            handler.SetMenuInputBlocked(true);
            handler.SetMenuInputBlocked(false);
            InputSystem.Update();
            owner.SendMessage("Update");
            SetKeys(Key.W);
            AssertMove(0, 0);
            SetKeys();
            owner.SendMessage("Update");
            SetKeys(Key.W);
            AssertMove(0, 1);
        }

        [UnityTest]
        public System.Collections.IEnumerator OrbitLook_RemainsAvailableDuringGameplayAndLifecycleLocks()
        {
            var previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            var mouse = InputSystem.AddDevice<Mouse>();
            var cameraObject = new GameObject("locked gameplay orbit camera");
            var healthOwner = new GameObject("blocked lifecycle", typeof(Mirror.NetworkIdentity), typeof(SmallArena.Networking.NetworkHealth));
            try
            {
                var orbit = cameraObject.AddComponent<SmallArena.Client.Presentation.ThirdPersonCameraController>();
                orbit.SetTarget(owner.transform);
                yield return null;
                for (var phase = 0; phase < 2; phase++)
                {
                    handler.SetGameplayAllowed(phase != 0);
                    if (phase == 1)
                    {
                        var health = healthOwner.GetComponent<SmallArena.Networking.NetworkHealth>();
                        typeof(SmallArena.Networking.NetworkHealth).GetField("sessionId", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(health, "bound");
                        typeof(PlayerInputHandler).GetField("lifecycle", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(handler, health);
                    }
                    var start = cameraObject.transform.rotation;
                    SetKeys(Key.W, Key.Space, Key.J, Key.G);
                    for (var frame = 0; frame < 80; frame++)
                    {
                        Set(mouse.delta, new Vector2(100, 0));
                        InputSystem.Update();
                        cameraObject.SendMessage("Update");
                    }
                    Assert.That(Quaternion.Angle(cameraObject.transform.rotation, start), Is.GreaterThan(10));
                    Assert.That(handler.CanCollectGameplayInput, Is.False);
                    Assert.That(handler.MoveInput, Is.EqualTo(Vector2.zero));
                    Assert.That(handler.ConsumeJumpPressed(), Is.False);
                    Assert.That(handler.ConsumePunchPressed(), Is.False);
                    Assert.That(handler.ConsumeThrowPressed(), Is.False);
                    Assert.That(handler.TryReadHeldFire(out _), Is.False);
                    var beforeTeleport = cameraObject.transform.rotation;
                    owner.transform.position += Vector3.right * 20;
                    orbit.SetTarget(owner.transform);
                    Assert.That(Quaternion.Angle(cameraObject.transform.rotation, beforeTeleport), Is.LessThan(.001f));
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCapture;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(healthOwner);
            }
        }

        [UnityTest]
        public System.Collections.IEnumerator OrbitLook_ChangesCameraOnly_AndMenuBlocksLook()
        {
            var previousCapture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            var mouse = InputSystem.AddDevice<Mouse>();
            var cameraObject = new GameObject("orbit camera");
            try
            {
                var orbit = cameraObject.AddComponent<SmallArena.Client.Presentation.ThirdPersonCameraController>();
                orbit.SetTarget(owner.transform);
                yield return null;
                Set(mouse.delta, new Vector2(120, 0));
                InputSystem.Update();
                Assert.That(handler.CanCollectGameplayInput, Is.True, "Orbit input must be available.");
                Assert.That(mouse.delta.ReadValue().x, Is.GreaterThan(0), "Fixture must supply relative mouse motion.");
                Assert.That(handler.LookInput.x, Is.GreaterThan(0), "Gameplay must expose relative mouse motion.");
                cameraObject.SendMessage("Update");
                Assert.That(Vector3.Angle(cameraObject.transform.forward, Quaternion.Euler(30, 0, 0) * Vector3.forward), Is.GreaterThan(.1f));
                Assert.That(owner.transform.rotation, Is.EqualTo(Quaternion.identity), "Standing look must leave actor heading alone.");
                handler.SetMenuInputBlocked(true);
                var rotation = cameraObject.transform.rotation;
                Set(mouse.delta, new Vector2(120, 0));
                InputSystem.Update();
                cameraObject.SendMessage("Update");
                Assert.That(Quaternion.Angle(cameraObject.transform.rotation, rotation), Is.LessThan(.001f));
            }
            finally { Time.captureDeltaTime = previousCapture; Object.DestroyImmediate(cameraObject); }
        }

        [UnityTest]
        public System.Collections.IEnumerator FocusAndMenuInvalidation_RequireMovementReleaseBeforeResume()
        {
            foreach (var menu in new[] { false, true })
            {
                SetKeys(Key.W);
                if (menu) handler.SetMenuInputBlocked(true);
                else owner.SendMessage("OnApplicationFocus", false);
                if (menu) handler.SetMenuInputBlocked(false);
                else owner.SendMessage("OnApplicationFocus", true);
                yield return null;
                AssertMove(0, 0);
                SetKeys();
                yield return null;
                SetKeys(Key.W);
                AssertMove(0, 1);
                SetKeys();
                yield return null;
            }
        }
        private sealed class ShotSink : SmallArena.Protocol.IShotIntentSink
        {
            public bool CanSubmit { get; set; } = true;
            public double RequestIntervalSeconds => .000001;
            public event Action Invalidated;
            public int Shots;
            public Vector2 Aim;
            public void SubmitAim(float x, float z) { Shots++; Aim = new Vector2(x, z); }
            public void Invalidate() => Invalidated?.Invoke();
        }
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator HeldFireAdapter_ReadsFreshAimAndClearsOnContextMenuAndDestroyedMuzzle()
        {
            var mouse = InputSystem.AddDevice<Mouse>();
            var cameraOwner = new GameObject("aim camera", typeof(Camera));
            var muzzle = new GameObject("explicit muzzle");
            try
            {
                var camera = cameraOwner.GetComponent<Camera>();
                camera.transform.position = new Vector3(3, 10, 4);
                camera.transform.rotation = Quaternion.Euler(30, 90, 0);
                Set(mouse.position, new Vector2(Screen.width / 2f, Screen.height / 2f));
                var sink = new ShotSink();
                var adapter = owner.AddComponent<SmallArena.Client.HeldFireInput>();
                adapter.Configure(handler, camera, muzzle.transform, sink);
                yield return null; // observe release
                Press(mouse.leftButton);
                yield return null;
                Assert.That(sink.Shots, Is.GreaterThan(0));
                Assert.That(Vector2.Distance(sink.Aim, Vector2.right), Is.LessThan(.001));
                sink.Invalidate();
                var before = sink.Shots;
                yield return null;
                Assert.That(sink.Shots, Is.EqualTo(before));
                Release(mouse.leftButton);
                yield return null;
                camera.transform.rotation = Quaternion.Euler(-20, -90, 0);
                Press(mouse.leftButton);
                yield return null;
                Assert.That(sink.Shots, Is.GreaterThan(before));
                Assert.That(sink.Aim.x, Is.LessThan(0));
                adapter.enabled = false;
                adapter.enabled = true;
                before = sink.Shots;
                yield return null;
                Assert.That(sink.Shots, Is.EqualTo(before));
                Release(mouse.leftButton);
                yield return null;
                Press(mouse.leftButton);
                yield return null;
                sink.CanSubmit = false;
                yield return null;
                sink.CanSubmit = true;
                before = sink.Shots;
                yield return null;
                Assert.That(sink.Shots, Is.EqualTo(before));
                Release(mouse.leftButton);
                yield return null;
                Press(mouse.leftButton);
                yield return null;
                owner.SendMessage("OnApplicationFocus", false);
                owner.SendMessage("OnApplicationFocus", true);
                before = sink.Shots;
                yield return null;
                Assert.That(sink.Shots, Is.EqualTo(before));
                Time.timeScale = 0;
                yield return null;
                Time.timeScale = 1;
                yield return null;
                Assert.That(sink.Shots, Is.EqualTo(before));
                var replacement = new ShotSink();
                adapter.Configure(handler, camera, muzzle.transform, replacement);
                yield return null;
                Assert.That(replacement.Shots, Is.Zero);
                Release(mouse.leftButton);
                yield return null;
                Press(mouse.leftButton);
                yield return null;
                before = replacement.Shots;
                sink.Invalidate(); // old source must no longer reset the new collector
                yield return null;
                Assert.That(replacement.Shots, Is.GreaterThan(before));
                sink = replacement;
                handler.SetMenuInputBlocked(true);
                handler.SetMenuInputBlocked(false);
                before = sink.Shots;
                yield return null;
                Assert.That(sink.Shots, Is.EqualTo(before));
                Release(mouse.leftButton);
                yield return null;
                Object.DestroyImmediate(muzzle);
                Press(mouse.leftButton);
                yield return null;
                Assert.That(sink.Shots, Is.EqualTo(before));
            }
            finally
            {
                Time.timeScale = 1;
                Object.DestroyImmediate(cameraOwner);
                if (muzzle != null) Object.DestroyImmediate(muzzle);
            }
        }

        [Test]
        public void LifecycleBlocked_CannotCollectHeldFire()
        {
            var healthOwner = new GameObject("replicated lifecycle");
            healthOwner.SetActive(false);
            healthOwner.AddComponent<Mirror.NetworkIdentity>();
            healthOwner.AddComponent<SmallArena.Networking.NetworkHealth>();
            healthOwner.SetActive(true);
            try
            {
                var health = healthOwner.GetComponent<SmallArena.Networking.NetworkHealth>();
                typeof(SmallArena.Networking.NetworkHealth).GetField("sessionId",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(health, "bound-session");
                typeof(PlayerInputHandler).GetField("lifecycle",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(handler, health);
                Assert.That(health.CanAct, Is.False);
                Assert.That(handler.CanLookCamera, Is.True);
                Assert.That(handler.CanCollectGameplayInput, Is.False);
                Assert.That(handler.TryReadHeldFire(out _), Is.False);
            }
            finally { Object.DestroyImmediate(healthOwner); }
        }

        [Test]
        public void LifecycleNotification_ClearsPendingInputAndInvalidatesCollector()
        {
            var healthOwner = new GameObject("replicated lifecycle");
            healthOwner.SetActive(false);
            healthOwner.AddComponent<Mirror.NetworkIdentity>();
            healthOwner.AddComponent<SmallArena.Networking.NetworkHealth>();
            healthOwner.SetActive(true);
            try
            {
                handler.enabled = false;
                var health = healthOwner.GetComponent<SmallArena.Networking.NetworkHealth>();
                typeof(PlayerInputHandler).GetField("lifecycle",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(handler, health);
                handler.enabled = true;
                var invalidations = 0;
                handler.GameplayInvalidated += () => invalidations++;
                SetKeys(Key.W, Key.Space, Key.J, Key.E, Key.G);
                var changed = (Action)typeof(SmallArena.Networking.NetworkHealth).GetField("OnLifecycleChanged",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(health);
                changed();
                AssertMove(0, 0);
                AssertNoButtons();
                Assert.That(invalidations, Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(healthOwner); }
        }

        [TestCase(Key.LeftShift)]
        [TestCase(Key.RightShift)]
        public void ShiftKeys_ReportSprintHeld_AndReleaseClearsIt(Key shiftKey)
        {
            Assert.That(handler.SprintHeld, Is.False);
            SetKeys(shiftKey);
            Assert.That(handler.SprintHeld, Is.True);
            SetKeys(shiftKey, Key.W);
            Assert.That(handler.SprintHeld, Is.True);
            SetKeys(Key.W);
            Assert.That(handler.SprintHeld, Is.False);
        }

        [Test]
        public void SprintHeld_ClearsOnFocusLossMenuAndGameplayBlock_AndWaitsForNeutral()
        {
            SetKeys(Key.LeftShift, Key.W);
            Assert.That(handler.SprintHeld, Is.True);
            owner.SendMessage("OnApplicationFocus", false, SendMessageOptions.DontRequireReceiver);
            Assert.That(handler.SprintHeld, Is.False);
            owner.SendMessage("OnApplicationFocus", true, SendMessageOptions.DontRequireReceiver);
            owner.SendMessage("Update");
            Assert.That(handler.SprintHeld, Is.False, "Held Shift across focus loss must wait for neutral release.");
            SetKeys();
            owner.SendMessage("Update");
            SetKeys(Key.RightShift);
            Assert.That(handler.SprintHeld, Is.True);
            handler.SetMenuInputBlocked(true);
            Assert.That(handler.SprintHeld, Is.False);
            handler.SetMenuInputBlocked(false);
            SetKeys();
            owner.SendMessage("Update");
            SetKeys(Key.LeftShift);
            Assert.That(handler.SprintHeld, Is.True);
            ((SmallArena.Domain.IMatchGameplayParticipant)(object)handler).SetGameplayAllowed(false);
            Assert.That(handler.SprintHeld, Is.False);
        }

        private void ReplaceSource(string json, bool activate = true)
        {
            if (owner != null) Object.DestroyImmediate(owner);
            if (source != null) Object.DestroyImmediate(source);
            source = InputActionAsset.FromJson(json);
            owner = new GameObject("Input adapter under test");
            owner.SetActive(false);
            handler = owner.AddComponent<PlayerInputHandler>();
            handler.Configure(source);
            if (activate) owner.SetActive(true);
        }

        private void SetKeys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }

        [Test]
        public void AttackOverride_UsesHeldConfiguredKey_AndNeverFallsBackToMouse()
        {
            var mouse = InputSystem.AddDevice<Mouse>();
            var keys = SmallArena.Client.ClientKeybindService.Shared;
            var attack = SmallArena.Client.ClientKeybindService.Entries.Single(e => e.Id == "attack");
            var previous = keys.GetEffectivePath(attack);
            try
            {
                Assert.That(keys.TrySetBinding(attack, "<Keyboard>/k", out var error), Is.True, error);
                SetKeys(); owner.SendMessage("Update");
                Press(mouse.leftButton); Assert.That(handler.TryReadHeldFire(out var mouseHeld), Is.True); Assert.That(mouseHeld, Is.False);
                Release(mouse.leftButton); SetKeys(Key.K);
                Assert.That(handler.TryReadHeldFire(out var keyHeld), Is.True); Assert.That(keyHeld, Is.True);
            }
            finally { keys.TrySetBinding(attack, previous, out _); }
        }

        [Test]
        public void ChargeOverride_UsesConfiguredHoldAndRequiresReleaseAfterMenu()
        {
            var mouse = InputSystem.AddDevice<Mouse>();
            var keys = SmallArena.Client.ClientKeybindService.Shared;
            Assert.That(SmallArena.Client.ClientKeybindService.Entries.Any(e => e.Id == "charge"), Is.True,
                "Charged throws must be configurable through the same persisted keybind service.");
            var charge = SmallArena.Client.ClientKeybindService.Entries.Single(e => e.Id == "charge");
            var previous = keys.GetEffectivePath(charge);
            try
            {
                Assert.That(keys.TrySetBinding(charge, "<Keyboard>/k", out var error), Is.True, error);
                SetKeys(); owner.SendMessage("Update");
                Press(mouse.rightButton);
                Assert.That(handler.TryReadSecondaryHeld(out var mouseHeld), Is.True); Assert.That(mouseHeld, Is.False);
                Release(mouse.rightButton); SetKeys(Key.K);
                Assert.That(handler.TryReadSecondaryHeld(out var keyHeld), Is.True); Assert.That(keyHeld, Is.True);
                handler.SetMenuInputBlocked(true); handler.SetMenuInputBlocked(false); owner.SendMessage("Update");
                Assert.That(handler.TryReadSecondaryHeld(out _), Is.False, "A charge key held across a menu must wait for release.");
                SetKeys(); owner.SendMessage("Update"); SetKeys(Key.K);
                Assert.That(handler.TryReadSecondaryHeld(out keyHeld), Is.True); Assert.That(keyHeld, Is.True);
            }
            finally { keys.TrySetBinding(charge, previous, out _); }
        }

        private bool Consume(string action)
        {
            switch (action)
            {
                case "Jump": return handler.ConsumeJumpPressed();
                case "Punch": return handler.ConsumePunchPressed();
                case "Interact": return handler.ConsumeInteractPressed();
                case "Throw": return handler.ConsumeThrowPressed();
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
        }

        private void AssertMove(float x, float y) => Assert.That(Vector2.Distance(handler.MoveInput, new Vector2(x, y)), Is.LessThan(0.0001f));
        private void AssertNoButtons()
        {
            Assert.That(handler.ConsumeJumpPressed(), Is.False);
            Assert.That(handler.ConsumePunchPressed(), Is.False);
            Assert.That(handler.ConsumeInteractPressed(), Is.False);
            Assert.That(handler.ConsumeThrowPressed(), Is.False);
        }
        private static int EnabledGameplayActions() => InputSystem.ListEnabledActions().Count(action => action.actionMap.name == "Gameplay");
    }
}
