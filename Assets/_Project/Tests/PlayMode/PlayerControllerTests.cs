#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Input;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class PlayerControllerTests : InputTestFixture
    {
        private Keyboard keyboard;
        private GameObject player;
        private GameObject floor;
        private CharacterController character;
        private float previousCaptureDeltaTime;

        public override void Setup()
        {
            base.Setup();
            previousCaptureDeltaTime = Time.captureDeltaTime;
            // Headless runs can render faster than CharacterController.minMoveDistance
            // supports. Use a stable game timestep for physical trajectory assertions.
            Time.captureDeltaTime = 1f / 60f;
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = InputSystem.AddDevice<Keyboard>();
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(1000f, -0.5f, 1000f);
            floor.transform.localScale = new Vector3(100f, 1f, 100f);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab");
            Assert.That(prefab, Is.Not.Null);
            player = OfflinePlayerFixture.Instantiate(prefab, new Vector3(1000f, 1f, 1000f), Quaternion.identity);
            character = player.GetComponent<CharacterController>();
            Assert.That(player.GetComponent<PlayerController>(), Is.Not.Null);
            Assert.That(player.GetComponent<PlayerInputHandler>().enabled, Is.True);
            Physics.SyncTransforms();
        }

        public override void TearDown()
        {
            try
            {
                if (player != null) Object.DestroyImmediate(player);
                if (floor != null) Object.DestroyImmediate(floor);
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDeltaTime;
                base.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator WasdAndDiagonal_MoveAtFiveMetresPerSecond_AndFaceMovement()
        {
            yield return WaitForGround();
            var keys = new[] { new[] { Key.W }, new[] { Key.S }, new[] { Key.A }, new[] { Key.D }, new[] { Key.W, Key.D } };
            var directions = new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right, new Vector3(1f, 0f, 1f).normalized };
            var visual = player.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            Assert.That(visual, Is.Not.Null);
            for (var index = 0; index < keys.Length; index++)
            {
                SetKeys(keys[index]);
                player.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                var start = player.transform.position;
                var elapsed = 0f;
                for (var frame = 0; frame < 12; frame++)
                {
                    yield return null;
                    elapsed += Time.deltaTime;
                }
                var displacement = player.transform.position - start;
                displacement.y = 0f;
                Assert.That(Vector3.Distance(displacement, directions[index] * (5f * elapsed)), Is.LessThan(0.025f));
                Assert.That(displacement.magnitude / elapsed, Is.LessThanOrEqualTo(5.05f));
                Assert.That(Vector3.Distance(player.transform.forward, directions[index]), Is.LessThan(0.0001f));
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(visual.transform.forward, Vector3.up), directions[index]), Is.LessThan(1.5f));
            }
            SetKeys();
        }

        [UnityTest]
        public IEnumerator Movement_UsesHorizontalCameraAxes_WithoutPitchOrDiagonalSpeedBoost()
        {
            var cameraOwner = new GameObject("movement camera", typeof(Camera));
            cameraOwner.tag = "MainCamera";
            cameraOwner.transform.rotation = Quaternion.Euler(55, 90, 0);
            var visual = player.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            Assert.That(visual, Is.Not.Null);
            try
            {
                yield return WaitForGround();
                SetKeys(Key.W, Key.D);
                var start = player.transform.position;
                var elapsed = 0f;
                for (var frame = 0; frame < 12; frame++) { yield return null; elapsed += Time.deltaTime; }
                var displacement = player.transform.position - start;
                displacement.y = 0;
                Assert.That(Vector3.Distance(displacement, new Vector3(1, 0, -1).normalized * 5 * elapsed), Is.LessThan(.025f));
                var diagonalForward = new Vector3(1, 0, -1).normalized;
                Assert.That(Vector3.Angle(player.transform.forward, diagonalForward), Is.LessThan(.01f));
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(visual.transform.forward, Vector3.up), diagonalForward), Is.LessThan(1.5f));
                // Rotating the orbit camera while idle must not turn the character away from its movement heading.
                SetKeys();
                cameraOwner.transform.rotation = Quaternion.Euler(45, -35f, 0);
                for (var frame = 0; frame < 10; frame++) yield return null;
                Assert.That(Vector3.Angle(player.transform.forward, diagonalForward), Is.LessThan(.01f), "Idle orbit must preserve heading");
                foreach (var (key, yaw, localMove) in new[] { (Key.S, -35f, Vector2.down), (Key.A, 145f, Vector2.left), (Key.D, -120f, Vector2.right) })
                {
                    SetKeys(key);
                    cameraOwner.transform.rotation = Quaternion.Euler(45, yaw, 0);
                    var move = CameraAim.Move(localMove, cameraOwner.GetComponent<Camera>());
                    var expectedForward = new Vector3(move.x, 0, move.y).normalized;
                    for (var frame = 0; frame < 14; frame++) yield return null;
                    Assert.That(Vector3.Angle(player.transform.forward, expectedForward), Is.LessThan(.01f), "Root heading for " + key);
                    Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(visual.transform.forward, Vector3.up), expectedForward), Is.LessThan(1.5f), "Visual heading for " + key);
                }
                // Attacking turns the character toward camera aim, then locomotion resumes movement facing after the pose ends.
                SetKeys();
                cameraOwner.transform.rotation = Quaternion.Euler(20, 30f, 0);
                var cameraForward = Quaternion.Euler(0, 30f, 0) * Vector3.forward;
                SetKeys(Key.J);
                yield return null;
                SetKeys();
                Assert.That(Vector3.Angle(player.transform.forward, cameraForward), Is.LessThan(.1f), "Attack must turn toward camera aim.");
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(visual.transform.forward, Vector3.up), cameraForward), Is.LessThan(.5f), "Attack visual must align with aim.");
                for (var frame = 0; frame < 30; frame++) yield return null;
                SetKeys(Key.A);
                var postAttackMove = CameraAim.Move(Vector2.left, cameraOwner.GetComponent<Camera>());
                var postAttackForward = new Vector3(postAttackMove.x, 0, postAttackMove.y).normalized;
                for (var frame = 0; frame < 14; frame++) yield return null;
                Assert.That(Vector3.Angle(player.transform.forward, postAttackForward), Is.LessThan(.01f), "Locomotion must resume movement facing after attack pose.");
                SetKeys();
            }
            finally { Object.DestroyImmediate(cameraOwner); }
        }

        [UnityTest]
        public IEnumerator OfflineMelee_PreservesHorizontalAimWhenCameraLooksDown()
        {
            yield return WaitForGround();
            var cameraOwner = new GameObject("melee pitch camera", typeof(Camera));
            var combat = player.GetComponent<SmallArena.Player.CombatController>();
            SmallArena.Protocol.AttackExecutedEvent? launch = null;
            System.Action<SmallArena.Protocol.AttackExecutedEvent> observe = action => launch = action;
            combat.AttackExecuted += observe;
            try
            {
                var camera = cameraOwner.GetComponent<Camera>();
                camera.transform.position = player.transform.position + new Vector3(.9f, 1.35f, -4);
                camera.transform.rotation = Quaternion.Euler(65, 90, 0);
                typeof(PlayerInputHandler).GetField("aimCamera", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .SetValue(player.GetComponent<PlayerInputHandler>(), camera);
                SetKeys(Key.J);
                yield return null;
                SetKeys();
                Assert.That(launch.HasValue, Is.True);
                Assert.That(launch.Value.ImpactY, Is.EqualTo(launch.Value.OriginY).Within(.0001f), "TPS convergence must not change the horizontal melee hit geometry.");
            }
            finally { combat.AttackExecuted -= observe; Object.DestroyImmediate(cameraOwner); }
        }

        [UnityTest]
        public IEnumerator OfflineFishGun_LastSweepUsesContactDistance([ValueSource(nameof(ContactDistances))] float distance)
            => CheckOfflineFishGun(distance, .07f);

        [UnityTest]
        public IEnumerator OfflineFishGun_DefaultStepUsesContactDistance([ValueSource(nameof(ContactDistances))] float distance)
            => CheckOfflineFishGun(distance, .02f);

        private IEnumerator CheckOfflineFishGun(float distance, float step)
        {
            var target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var previousStep = Time.fixedDeltaTime;
            try
            {
                // Place the muzzle at z=0 so world-coordinate rounding cannot dominate the boundary.
                player.GetComponent<PlayerController>().enabled = false;
                character.enabled = false;
                player.transform.position = new Vector3(1000.42f, 100, -.65f);
                var combat = player.GetComponent<SmallArena.Player.CombatController>();
                combat.ConfigureBotDriver(null);
                Assert.That(combat.TryApplyPickup(SmallArena.Domain.CombatPickupKind.RangedWeapon), Is.True);

                target.layer = 8;
                var health = target.AddComponent<SmallArena.Server.Combat.Health>();
                const float radius = .04f;
                target.transform.position = new Vector3(1000, 100.25f, distance + radius + .5f);
                Physics.SyncTransforms();
                var contact = target.GetComponent<BoxCollider>().bounds.min.z - radius;
                Assert.That(contact, Is.EqualTo(distance).Within(.00001f));

                var impacts = 0;
                combat.ImpactConfirmed += _ => impacts++;
                Time.fixedDeltaTime = step;
                yield return new WaitForFixedUpdate();
                combat.SubmitAim(0, 1);
                Assert.That(combat.RemainingUses, Is.EqualTo(11));
                var steps = Mathf.CeilToInt(30f / (24f * step));
                for (var i = 1; i < steps; i++) yield return new WaitForFixedUpdate();
                Assert.That(health.CurrentHealth, Is.EqualTo(10));
                Assert.That(impacts, Is.Zero);

                // Both .02 s and .07 s steps cross the 1.25 s lifetime on the last sweep.
                yield return new WaitForFixedUpdate();
                Assert.That(health.CurrentHealth, Is.EqualTo(distance <= 30f ? 9 : 10));
                Assert.That(impacts, Is.EqualTo(1));
                yield return new WaitForFixedUpdate();
                Assert.That(impacts, Is.EqualTo(1));
            }
            finally
            {
                Time.fixedDeltaTime = previousStep;
                Object.DestroyImmediate(target);
            }
        }

        private static readonly float[] ContactDistances = { 29.99f, 30f, 30.01f };

        [UnityTest]
        public IEnumerator OfflineViewportCentre_FishGunAndThrowsReachVisibleTargetAtAllRanges()
        {
            var cameraOwner = new GameObject("offline convergence camera", typeof(Camera));
            var dummy = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            dummy.layer = 8;
            var health = dummy.AddComponent<SmallArena.Server.Combat.Health>();
            var combat = player.GetComponent<SmallArena.Player.CombatController>();
            var input = player.GetComponent<PlayerInputHandler>();
            var camera = cameraOwner.GetComponent<Camera>();
            var mouse = InputSystem.AddDevice<Mouse>();
            player.GetComponent<PlayerController>().enabled = false;
            var heldFire = player.AddComponent<HeldFireInput>();
            heldFire.Configure(input, camera, player.transform.Find("ShotMuzzle"), combat);
            typeof(PlayerInputHandler).GetField("aimCamera", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(input, camera);
            SmallArena.Protocol.AttackExecutedEvent? launch = null;
            System.Action<SmallArena.Protocol.AttackExecutedEvent> observe = action => launch = action;
            combat.AttackExecuted += observe;
            try
            {
                foreach (var range in new[] { 3f, 10f, 24f })
                {
                    character.enabled = false;
                    player.transform.position = new Vector3(1500, 100, 1500);
                    character.enabled = true;
                    dummy.transform.position = player.transform.position + Vector3.forward * range + (range == 3 ? Vector3.up * 5 : Vector3.zero);
                    camera.transform.position = player.transform.position + new Vector3(.9f, 2, -3);
                    camera.transform.LookAt(dummy.transform.position + Vector3.up * .25f);
                    Physics.SyncTransforms();
                    Assert.That(dummy.GetComponent<Collider>().Raycast(camera.ViewportPointToRay(new Vector3(.5f, .5f)), out var hit, 40), Is.True);
                    foreach (var kind in new[] { SmallArena.Domain.CombatPickupKind.RangedWeapon, SmallArena.Domain.CombatPickupKind.DamageBuff })
                    {
                        combat.ClearFlights(); combat.ResetForLife();
                        Assert.That(combat.TryApplyPickup(kind), Is.True);
                        yield return null;
                        launch = null;
                        var hp = health.CurrentHealth;
                        if (kind == SmallArena.Domain.CombatPickupKind.RangedWeapon) Press(mouse.leftButton); else SetKeys(Key.G);
                        InputSystem.Update();
                        for (var frame = 0; frame < 10 && !launch.HasValue; frame++) yield return null;
                        Release(mouse.leftButton); SetKeys();
                        Assert.That(launch.HasValue, Is.True);
                        var action = launch.Value;
                        if (action.IsThrow)
                        {
                            var item = SmallArena.Pickups.WeaponPickup.ActivePickups.Single(i => i.IsFlying && !i.IsBullet);
                            var velocity = new Vector3(item.VelocityX, item.VelocityY, item.VelocityZ);
                            var time = new Vector2(hit.point.x - item.transform.position.x, hit.point.z - item.transform.position.z).magnitude
                                / new Vector2(velocity.x, velocity.z).magnitude;
                            var crossing = item.transform.position + velocity * time + Vector3.down * (9 * time * time);
                            Assert.That(Vector3.Distance(crossing, hit.point), Is.LessThan(.015f));
                        }
                        var deadline = Time.timeAsDouble + 3.5;
                        while (health.CurrentHealth == hp && Time.timeAsDouble < deadline) yield return new WaitForFixedUpdate();
                        Assert.That(health.CurrentHealth, Is.LessThan(hp), kind + " at " + range);
                    }
                }
            }
            finally
            {
                if (combat != null) { combat.AttackExecuted -= observe; combat.ClearFlights(); }
                Object.DestroyImmediate(cameraOwner); Object.DestroyImmediate(dummy);
            }
        }

        [UnityTest]
        public IEnumerator GroundedSpace_JumpsAboutOnePointTwoMetres_AndReturnsToGround()
        {
            yield return WaitForGround();
            var startY = player.transform.position.y;
            var peak = startY;
            SetKeys(Key.Space);
            yield return null;
            SetKeys();
            Assert.That(character.isGrounded, Is.False);
            var elapsed = 0f;
            while (!character.isGrounded && elapsed < 3f)
            {
                peak = Mathf.Max(peak, player.transform.position.y);
                yield return null;
                elapsed += Time.deltaTime;
            }
            Assert.That(peak - startY, Is.InRange(1.0f, 1.3f));
            Assert.That(character.isGrounded, Is.True);
            Assert.That(player.transform.position.y, Is.EqualTo(startY).Within(0.03f));
        }

        [UnityTest]
        public IEnumerator AirborneSpace_IsDiscarded_AndDoesNotJumpWhenLanding()
        {
            yield return WaitForGround();
            character.enabled = false;
            player.transform.position += Vector3.up * 2f;
            character.enabled = true;
            Physics.SyncTransforms();
            yield return null;
            Assert.That(character.isGrounded, Is.False);
            var startY = player.transform.position.y;
            SetKeys(Key.Space);
            yield return null;
            SetKeys();
            Assert.That(player.transform.position.y, Is.LessThan(startY), "Space must not reverse an airborne fall.");
            yield return WaitForGround();
            var landedY = player.transform.position.y;
            for (var frame = 0; frame < 12; frame++)
            {
                yield return null;
                Assert.That(character.isGrounded, Is.True, "An airborne press must not be buffered until landing.");
                Assert.That(player.transform.position.y, Is.EqualTo(landedY).Within(0.03f));
            }
        }

        [UnityTest]
        public IEnumerator ArenaScene_PlayerInheritsEnabledComponentsAndReferences()
        {
            var operation = SceneManager.LoadSceneAsync("Arena_MVP", LoadSceneMode.Additive);
            yield return operation;
            var scene = SceneManager.GetSceneByName("Arena_MVP");
            try
            {
                GameObject arenaPlayer = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.name == "Player") arenaPlayer = root;
                Assert.That(arenaPlayer, Is.Not.Null);
                var input = arenaPlayer.GetComponent<PlayerInputHandler>();
                var controller = arenaPlayer.GetComponent<PlayerController>();
                Assert.That(input, Is.Not.Null);
                Assert.That(controller, Is.Not.Null);
                Assert.That(input.enabled && controller.enabled, Is.True);
                var serialized = new SerializedObject(controller);
                Assert.That(serialized.FindProperty("characterController").objectReferenceValue, Is.SameAs(arenaPlayer.GetComponent<CharacterController>()));
                Assert.That(serialized.FindProperty("inputHandler").objectReferenceValue, Is.SameAs(input));
                Assert.That(new SerializedObject(input).FindProperty("inputActions").objectReferenceValue, Is.Not.Null);
            }
            finally { SceneManager.UnloadSceneAsync(scene); }
        }

        [UnityTest]
        public IEnumerator OfflineSprint_IncreasesSpeedJumpHeightAndDistance_AndIdleShiftDoesNotSprint()
        {
            yield return WaitForGround();
            var controller = player.GetComponent<PlayerController>();

            // Idle + Shift must not be sprinting.
            SetKeys(Key.LeftShift);
            yield return null;
            Assert.That(controller.IsSprinting, Is.False);

            // Moving + Shift moves at moveSpeed * SpeedMultiplier.
            SetKeys(Key.W, Key.LeftShift);
            var start = player.transform.position;
            var elapsed = 0f;
            for (var frame = 0; frame < 12; frame++) { yield return null; elapsed += Time.deltaTime; }
            Assert.That(controller.IsSprinting, Is.True);
            var sprintSpeed = (player.transform.position.z - start.z) / elapsed;
            Assert.That(sprintSpeed, Is.EqualTo(5f * (float)SmallArena.Domain.SprintRules.SpeedMultiplier).Within(0.15f));

            // Releasing Shift returns immediately to walk speed.
            SetKeys(Key.W);
            var walkStart = player.transform.position;
            var walkElapsed = 0f;
            for (var frame = 0; frame < 12; frame++) { yield return null; walkElapsed += Time.deltaTime; }
            Assert.That(controller.IsSprinting, Is.False);
            Assert.That((player.transform.position.z - walkStart.z) / walkElapsed, Is.EqualTo(5f).Within(0.15f));

            // Sprint + Jump jumps higher and farther than normal jump.
            var jumpStart = player.transform.position;
            var peak = jumpStart.y;
            SetKeys(Key.W, Key.RightShift, Key.Space);
            yield return null;
            SetKeys(Key.W, Key.RightShift);
            var airTime = 0f;
            while (!character.isGrounded && airTime < 3f)
            {
                peak = Mathf.Max(peak, player.transform.position.y);
                yield return null;
                airTime += Time.deltaTime;
            }
            var expectedHeight = 1.2f * (float)SmallArena.Domain.SprintRules.JumpHeightMultiplier;
            Assert.That(peak - jumpStart.y, Is.InRange(expectedHeight - 0.15f, expectedHeight + 0.1f));
            Assert.That(player.transform.position.z - jumpStart.z, Is.GreaterThan(4.5f));
            SetKeys();
        }

        private IEnumerator WaitForGround()
        {
            var elapsed = 0f;
            do
            {
                yield return null;
                elapsed += Time.deltaTime;
            } while (!character.isGrounded && elapsed < 3f);
            Assert.That(character.isGrounded, Is.True, "Player did not settle on the test floor.");
        }

        private void SetKeys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }
    }
}
#endif
