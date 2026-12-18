using System.Collections;
using System.Linq;
using NUnit.Framework;
using SmallArena.Client;
using SmallArena.Client.Presentation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    // AC-005 / TC-007 / TC-008: follow, fixed heading and arena visibility.
    public sealed class ThirdPersonCameraTests
    {
        private static readonly Vector3 Offset = new Vector3(.9f, 1.35f, -4f);
        private GameObject cameraObject;
        private GameObject target;
        private ThirdPersonCameraController follow;
        private float previousCaptureDeltaTime;
        private Scene arena;

        [SetUp]
        public void SetUp()
        {
            previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            target = new GameObject("Camera target under test");
            cameraObject = new GameObject("Follow camera under test");
            cameraObject.transform.position = Offset;
            follow = cameraObject.AddComponent<ThirdPersonCameraController>();
            follow.SetTarget(target.transform);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.DestroyImmediate(cameraObject);
            Object.DestroyImmediate(target);
            if (arena.IsValid() && arena.isLoaded) yield return SceneManager.UnloadSceneAsync(arena);
            Time.captureDeltaTime = previousCaptureDeltaTime;
        }

        [UnityTest]
        public IEnumerator MovingTarget_SmoothlyTracksAllAxes_WithoutSnapping()
        {
            target.transform.position = new Vector3(4f, 1.2f, 5f);
            var desired = target.transform.position + Offset;
            var initialPosition = cameraObject.transform.position;
            var previousError = Vector3.Distance(initialPosition, desired);
            yield return null;
            Assert.That(Vector3.Distance(cameraObject.transform.position, initialPosition), Is.GreaterThan(0f));
            Assert.That(Vector3.Distance(cameraObject.transform.position, desired), Is.GreaterThan(0.1f), "Follow should damp, not snap.");
            for (var frame = 0; frame < 60; frame++)
            {
                yield return null;
                var error = Vector3.Distance(cameraObject.transform.position, desired);
                Assert.That(error, Is.LessThanOrEqualTo(previousError + 0.00001f), "Stationary-target damping must converge without overshoot.");
                previousError = error;
            }
            Assert.That(previousError, Is.LessThan(0.001f));
        }

        [UnityTest]
        public IEnumerator Tracking_KeepsInitialViewIndependentOfTargetHeading()
        {
            for (var frame = 0; frame < 20; frame++)
            {
                target.transform.position += new Vector3(0.05f, 0f, 0.1f);
                target.transform.rotation = Quaternion.Euler(0f, frame * 17f, 0f);
                cameraObject.transform.rotation = Quaternion.Euler(12f, 75f, 15f);
                yield return null;
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(cameraObject.transform.eulerAngles.y, 0f)), Is.LessThan(0.001f));
                Assert.That(Quaternion.Angle(cameraObject.transform.rotation, Quaternion.Euler(15f, 0f, 0f)), Is.LessThan(0.01f));
            }
        }

        [UnityTest]
        public IEnumerator CameraPitch_IsUsedDirectlyForAim()
        {
            foreach (var pitch in new[] { -50f, 10f, 65f })
            {
                cameraObject.transform.rotation = Quaternion.Euler(pitch, 35, 0);
                Assert.That(CameraAim.TryDirection3D(cameraObject.GetComponent<Camera>(), out var direction), Is.True);
                Assert.That(Vector3.Angle(direction, cameraObject.transform.forward), Is.LessThan(.01f));
            }
            yield break;
        }

        [TestCase(3f)]
        [TestCase(10f)]
        [TestCase(24f)]
        public void ViewportAim_IgnoresSelfAndConvergesAtVisibleTarget(float range)
        {
            follow.enabled = false;
            target.transform.position = new Vector3(200, 100, 200);
            var camera = cameraObject.GetComponent<Camera>();
            camera.transform.position = target.transform.position + new Vector3(.9f, 2, -3);
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var ownCollider = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                marker.layer = 8;
                marker.transform.position = target.transform.position + new Vector3(0, .25f, range);
                marker.transform.localScale = Vector3.one * .5f;
                camera.transform.LookAt(marker.transform.position);
                ownCollider.layer = 7;
                ownCollider.transform.SetParent(target.transform);
                ownCollider.transform.position = camera.transform.position + camera.transform.forward;
                Physics.SyncTransforms();
                var origin = target.transform.position + new Vector3(0, .25f, 0);
                Assert.That(CameraAim.TryAim(camera, origin, target.transform, out var aim, out var distance), Is.True);
                var point = origin + aim.normalized * distance;
                Assert.That(Vector3.Distance(point, marker.transform.position - camera.transform.forward * .25f), Is.LessThan(.002f));
                var viewport = camera.WorldToViewportPoint(point);
                Assert.That(viewport.x, Is.EqualTo(.5f).Within(.0001f));
                Assert.That(viewport.y, Is.EqualTo(.5f).Within(.0001f));
            }
            finally { Object.DestroyImmediate(marker); Object.DestroyImmediate(ownCollider); }
        }

        [Test]
        public void WallBehindMuzzle_UsesForwardMinimumConvergence()
        {
            follow.enabled = false;
            target.transform.position = new Vector3(1500, 100, 1500);
            var camera = cameraObject.GetComponent<Camera>();
            camera.transform.position = target.transform.position + new Vector3(.9f, 2, -3);
            camera.transform.rotation = Quaternion.Euler(10, 0, 0);
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                wall.layer = 6;
                wall.transform.position = camera.transform.position + camera.transform.forward;
                Physics.SyncTransforms();
                var chest = target.transform.position + new Vector3(0, .25f, 0);
                var muzzle = chest + new Vector3(-.42f, 0, .65f);
                Assert.That(CameraAim.TryTarget(camera, chest, target.transform, out var point), Is.True);
                Assert.That(Vector3.Dot(point - muzzle, camera.transform.forward), Is.GreaterThan(.5f));
            }
            finally { Object.DestroyImmediate(wall); }
        }

        [UnityTest]
        public IEnumerator NullOrDestroyedTarget_DoesNotMoveCamera_OrThrow()
        {
            follow.SetTarget(null);
            var position = cameraObject.transform.position;
            yield return null;
            Assert.That(cameraObject.transform.position, Is.EqualTo(position));
            follow.SetTarget(target.transform);
            Object.DestroyImmediate(target);
            yield return null;
            Assert.That(cameraObject.transform.position, Is.EqualTo(position));
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator ThinCoverAtCapsuleEdge_IsHiddenWithoutDisablingPhysics_AndRestored()
        {
            var capsule = target.AddComponent<CapsuleCollider>();
            var occlusion = cameraObject.AddComponent<CameraOcclusionController>();
            typeof(CameraOcclusionController).GetField("occlusionLayers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(occlusion, (LayerMask)(1 << LayerMask.NameToLayer("Environment")));
            Physics.SyncTransforms();
            var cover = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                cover.layer = LayerMask.NameToLayer("Environment");
                cover.transform.localScale = new Vector3(0.005f, 0.05f, 0.05f);
                foreach (var fraction in new[] { 0.9f, 0.95f })
                {
                    var edge = capsule.bounds.center + Vector3.right * capsule.bounds.extents.x * fraction;
                    cover.transform.position = Vector3.Lerp(edge, cameraObject.transform.position, 0.5f);
                    Physics.SyncTransforms();
                    yield return null;
                    Assert.That(cover.GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly), "capsule fraction " + fraction);
                }
                Assert.That(cover.GetComponent<Collider>().enabled, Is.True);
                occlusion.enabled = false;
                Assert.That(cover.GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
            }
            finally { Object.DestroyImmediate(cover); }
        }

        [UnityTest]
        public IEnumerator ObstacleWithColliderlessChildRenderers_HidesAndRestoresRootAndChildren()
        {
            var capsule = target.AddComponent<CapsuleCollider>();
            var occlusion = cameraObject.AddComponent<CameraOcclusionController>();
            typeof(CameraOcclusionController).GetField("occlusionLayers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(occlusion, (LayerMask)(1 << LayerMask.NameToLayer("Environment")));
            Physics.SyncTransforms();

            var obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                obstacle.name = "ObstacleRoot";
                obstacle.layer = LayerMask.NameToLayer("Environment");

                var canopy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                canopy.name = "TreeCanopy";
                Object.DestroyImmediate(canopy.GetComponent<Collider>());
                canopy.layer = 0;
                canopy.transform.SetParent(obstacle.transform, false);

                var buttress = GameObject.CreatePrimitive(PrimitiveType.Cube);
                buttress.name = "RockButtress";
                Object.DestroyImmediate(buttress.GetComponent<Collider>());
                buttress.layer = 0;
                buttress.transform.SetParent(obstacle.transform, false);

                var renderers = new[]
                {
                    obstacle.GetComponent<Renderer>(),
                    canopy.GetComponent<Renderer>(),
                    buttress.GetComponent<Renderer>()
                };
                var blockingPosition = Vector3.Lerp(capsule.bounds.center, cameraObject.transform.position, 0.5f);

                obstacle.transform.position = blockingPosition;
                Physics.SyncTransforms();
                yield return null;
                foreach (var renderer in renderers)
                    Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly), renderer.name);
                Assert.That(obstacle.GetComponent<Collider>().enabled, Is.True);

                obstacle.transform.position = new Vector3(20f, 0f, 0f);
                Physics.SyncTransforms();
                yield return null;
                foreach (var renderer in renderers)
                    Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On), renderer.name);

                obstacle.transform.position = blockingPosition;
                Physics.SyncTransforms();
                yield return null;
                foreach (var renderer in renderers)
                    Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly), renderer.name);

                occlusion.enabled = false;
                foreach (var renderer in renderers)
                    Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On), renderer.name);
            }
            finally { Object.DestroyImmediate(obstacle); }
        }

        [UnityTest]
        public IEnumerator UndulatingTerrainSurface_IsNeverHiddenByLowPitchOcclusionRay()
        {
            var crater = SmallArena.Domain.ArenaTerrain.Islands[2];
            var groundY = (float)crater.HeightAt(crater.CenterX, crater.CenterZ);
            var capsule = target.AddComponent<CapsuleCollider>();
            capsule.height = 2f;
            capsule.radius = 0.5f;
            target.transform.position = new Vector3((float)crater.CenterX, groundY + 1f, (float)crater.CenterZ);

            var terrainObject = new GameObject("TerrainUnderTest", typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider), typeof(SmallArena.Networking.ArenaTerrainSurface));
            try
            {
                terrainObject.layer = LayerMask.NameToLayer("Environment");
                var surface = terrainObject.GetComponent<SmallArena.Networking.ArenaTerrainSurface>();
                surface.EnsureBuilt();

                var occlusion = cameraObject.AddComponent<CameraOcclusionController>();
                typeof(CameraOcclusionController).GetField("occlusionLayers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .SetValue(occlusion, (LayerMask)(1 << LayerMask.NameToLayer("Environment")));
                // Place camera low behind the crater rim so the lower capsule ray genuinely intersects the terrain MeshCollider.
                follow.enabled = false;
                cameraObject.transform.position = new Vector3((float)crater.CenterX, groundY + 0.35f, (float)crater.CenterZ - 7f);
                Physics.SyncTransforms();

                var footSample = capsule.bounds.center - Vector3.up * capsule.bounds.extents.y * 0.95f;
                var toCam = cameraObject.transform.position - footSample;
                Assert.That(Physics.Raycast(footSample, toCam.normalized, out var hit, toCam.magnitude,
                    1 << LayerMask.NameToLayer("Environment"), QueryTriggerInteraction.Ignore), Is.True, "Expected low ray to intersect crater rim.");
                Assert.That(hit.collider, Is.SameAs(terrainObject.GetComponent<MeshCollider>()));

                yield return null;
                Assert.That(terrainObject.GetComponent<MeshRenderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
                var tufts = terrainObject.transform.Find("GrassTufts");
                Assert.That(tufts, Is.Not.Null);
                Assert.That(tufts.GetComponent<MeshRenderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off));
            }
            finally { Object.DestroyImmediate(terrainObject); }
        }

        [UnityTest]
        public IEnumerator ArenaCamera_IsWired_AndKeepsCapsuleVisibleAtEdgesAndJumpHeight()
        {
            yield return SceneManager.LoadSceneAsync("Arena_MVP", LoadSceneMode.Additive);
            arena = SceneManager.GetSceneByName("Arena_MVP");
            var roots = arena.GetRootGameObjects();
            var player = roots.Single(item => item.name == "Player");
            var sceneCamera = roots.Single(item => item.name == "Main Camera").GetComponent<Camera>();
            var sceneFollow = sceneCamera.GetComponent<ThirdPersonCameraController>();
            var occlusion = sceneCamera.GetComponent<CameraOcclusionController>();
            Assert.That(sceneFollow.Target, Is.SameAs(player.transform));
            Assert.That(sceneFollow.enabled && occlusion.enabled, Is.True);
            yield return null; // Let offline readiness run after checking the saved initial pose.
            // This fixture moves the camera target manually; combat must not kill it during framing checks.
            var coordinator = Object.FindObjectsByType<SmallArena.Server.Simulation.OfflineMatchCoordinator>()
                .Single(item => item.Combatants.Any(actor => actor.Root == player));
            foreach (var actor in coordinator.Combatants)
                if (actor.BotBrain != null) actor.BotBrain.enabled = false;
            player.GetComponent<PlayerController>().enabled = false;
            var character = player.GetComponent<CharacterController>();
            TestContext.WriteLine($"Camera framing: fov={sceneCamera.fieldOfView}, aspect={sceneCamera.aspect}, seed={roots.SelectMany(r => r.GetComponentsInChildren<SmallArena.Networking.ArenaObstacles>()).First().ObstacleSeed}, settingsFov={ClientSettingsService.Shared.FieldOfView}");
            for (var frame = 0; frame < 60; frame++) yield return null;
            Assert.That(Vector3.Distance(sceneCamera.transform.position, player.transform.position + Offset), Is.LessThan(.01f));

            foreach (var height in new[] { 1f, 2.2f })
            foreach (var x in new[] { -7.3f, 0f, 7.3f })
            foreach (var z in new[] { -7.3f, 0f, 7.3f })
            {
                character.enabled = false;
                player.transform.position = new Vector3(x, height, z);
                character.enabled = true;
                Physics.SyncTransforms();
                for (var frame = 0; frame < 60; frame++) yield return null;
                AssertCapsuleVisible(sceneCamera, character.bounds);
            }

            // Exercise a moving target at 5 m/s with a jump-height vertical arc.
            // Use the static-sample pose path: random cover must not depenetrate this scripted jump arc.
            for (var frame = 0; frame < 180; frame++)
            {
                Assert.That(character.enabled, Is.True, "Camera framing requires a live target.");
                var height = 1f + 1.2f * Mathf.Max(0f, Mathf.Sin(frame * Mathf.PI / 60f));
                var previousPosition = player.transform.position;
                character.enabled = false;
                player.transform.position += new Vector3(0f, height - player.transform.position.y, -5f / 60f);
                character.enabled = true;
                Physics.SyncTransforms();
                yield return null;
                Assert.That(player.transform.position.y, Is.EqualTo(height).Within(.0001f), "The fixture must follow its scripted jump arc.");
                Assert.That(player.transform.position.z, Is.EqualTo(previousPosition.z - 5f / 60f).Within(.0001f));
                AssertCapsuleVisible(sceneCamera, character.bounds);
            }

            Assert.That(roots.SelectMany(item => item.GetComponentsInChildren<Transform>()).Any(item => item.name.StartsWith("Wall")), Is.False);
            // An open arena still needs occlusion handling for randomly placed cover.
            var cover = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(cover, arena);
            cover.name = "Camera test cover";
            cover.layer = LayerMask.NameToLayer("Environment");
            cover.transform.position = character.bounds.center + Offset * 0.5f;
            cover.transform.localScale = Vector3.one * 2;
            Physics.SyncTransforms();
            yield return null;
            var coverRenderer = cover.GetComponent<Renderer>();
            Assert.That(coverRenderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
            Assert.That(cover.GetComponent<Collider>().enabled, Is.True);
            occlusion.enabled = false;
            Assert.That(coverRenderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
        }

        private static void AssertCapsuleVisible(Camera camera, Bounds bounds)
        {
            foreach (var sample in new[] { bounds.center, bounds.center + Vector3.up * bounds.extents.y * 0.95f,
                bounds.center - Vector3.up * bounds.extents.y * 0.95f,
                bounds.center + Vector3.right * bounds.extents.x * 0.95f,
                bounds.center - Vector3.right * bounds.extents.x * 0.95f })
            {
                var viewport = camera.WorldToViewportPoint(sample);
                if (viewport.z <= camera.nearClipPlane || viewport.x < 0 || viewport.x > 1 || viewport.y < 0 || viewport.y > 1)
                    TestContext.WriteLine($"Framing failure: viewport={viewport:F6}, sample={sample:F6}, bounds={bounds}, camera={camera.transform.position:F6}, rotation={camera.transform.eulerAngles:F6}, fov={camera.fieldOfView}, aspect={camera.aspect}");
                Assert.That(viewport.z, Is.GreaterThan(camera.nearClipPlane));
                Assert.That(viewport.x, Is.InRange(0f, 1f));
                Assert.That(viewport.y, Is.InRange(0f, 1f));
                foreach (var hit in Physics.RaycastAll(sample, camera.transform.position - sample,
                    Vector3.Distance(sample, camera.transform.position), 1 << LayerMask.NameToLayer("Environment"), QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider.TryGetComponent<SmallArena.Networking.ArenaTerrainSurface>(out _)) continue;
                    foreach (var renderer in hit.collider.GetComponentsInChildren<Renderer>())
                        Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly), hit.collider.name + "/" + renderer.name);
                }
            }
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(camera.transform.eulerAngles.y, 0f)), Is.LessThan(0.001f));
        }
    }

#if UNITY_EDITOR
    public sealed class ProductionCameraAimTests : UnityEngine.InputSystem.InputTestFixture
    {
        private GameObject player, dummy, cameraObject, floor;
        private Camera camera;
        private ThirdPersonCameraController orbit;
        private UnityEngine.InputSystem.Keyboard keyboard;
        private UnityEngine.InputSystem.Mouse mouse;
        private float previousCaptureDelta;
        private float savedLookSensitivity;

        public override void Setup()
        {
            base.Setup();
            savedLookSensitivity = ClientSettingsService.Shared.LookSensitivity;
            // The aim feedback loop is calibrated for the reference gain, not the user's saved setting.
            ClientSettingsService.Shared.SetFloat(ClientSetting.LookSensitivity, 1f);
            previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            UnityEngine.InputSystem.InputSystem.settings.updateMode = UnityEngine.InputSystem.InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            mouse = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.layer = 6;
            floor.transform.position = new Vector3(1200, -.5f, 1200);
            floor.transform.localScale = new Vector3(80, 1, 80);
        }

        public override void TearDown()
        {
            try
            {
                if (player != null) Object.DestroyImmediate(player);
                if (dummy != null) Object.DestroyImmediate(dummy);
                if (cameraObject != null) Object.DestroyImmediate(cameraObject);
                if (floor != null) Object.DestroyImmediate(floor);
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                ClientSettingsService.Shared.SetFloat(ClientSetting.LookSensitivity, savedLookSensitivity);
                ClientSettingsService.Shared.Flush();
                base.TearDown();
            }
        }

        [UnityTest]
        public IEnumerator ProductionOrbit_HitsNearMiddleAndFarTargetsWithMouseLook()
            => ExerciseTargets(false, new Vector2(24, 0), new Vector2(3, 0), new Vector2(10, 0));

        [UnityTest]
        public IEnumerator SerializedLegacyOrbit_HitsElevatedDistantTargetWithMouseLook()
        {
            yield return ExerciseTargets(true, new Vector2(24, 3));
            Set(mouse.delta, new Vector2(0, ClientSettingsService.Shared.InvertY ? -10000 : 10000));
            cameraObject.SendMessage("Update");
            Set(mouse.delta, Vector2.zero);
            for (var frame = 0; frame < 90; frame++) yield return null;
            Assert.That(camera.transform.forward.y, Is.GreaterThan(.1f), "The upper look limit must allow actual upward aim.");
            Assert.That(camera.transform.position.y, Is.GreaterThan(.15f), "The camera must stay above the level floor at the upper look limit.");
        }

        private IEnumerator ExerciseTargets(bool legacyProfile, params Vector2[] targets)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab");
            player = OfflinePlayerFixture.Instantiate(prefab, new Vector3(1200, 1.05f, 1200), Quaternion.identity);
            player.GetComponent<PlayerController>().enabled = false;
            cameraObject = new GameObject("Production orbit aim camera");
            cameraObject.SetActive(false);
            cameraObject.tag = "MainCamera";
            camera = cameraObject.AddComponent<Camera>();
            orbit = cameraObject.AddComponent<ThirdPersonCameraController>();
            if (legacyProfile)
            {
                // Exercise Awake migration of the existing scene's serialized camera profile.
                var serialized = new UnityEditor.SerializedObject(orbit);
                serialized.FindProperty("followOffset").vector3Value = new Vector3(0, 4.5f, -6);
                serialized.FindProperty("pitchAngle").floatValue = 30;
                serialized.FindProperty("minimumPitch").floatValue = 5;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            cameraObject.SetActive(true);
            orbit.SetTarget(player.transform);
            var input = player.GetComponent<SmallArena.Input.PlayerInputHandler>();
            var combat = player.GetComponent<SmallArena.Player.CombatController>();
            player.AddComponent<HeldFireInput>().Configure(input, camera, player.transform.Find("ShotMuzzle"), combat);
            dummy = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            dummy.layer = 8;
            var health = dummy.AddComponent<SmallArena.Server.Combat.Health>();
            for (var frame = 0; frame < 90; frame++) yield return null;

            foreach (var target in targets)
            {
                dummy.transform.position = player.transform.position + new Vector3(0, target.y, target.x);
                Physics.SyncTransforms();
                var point = dummy.transform.position + Vector3.up * .25f;
                for (var frame = 0; frame < 240; frame++)
                {
                    var delta = point - camera.transform.position;
                    var yaw = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
                    var pitch = -Mathf.Atan2(delta.y, new Vector2(delta.x, delta.z).magnitude) * Mathf.Rad2Deg;
                    var yawError = Mathf.DeltaAngle(camera.transform.eulerAngles.y, yaw);
                    var pitchError = Mathf.DeltaAngle(Mathf.DeltaAngle(0, camera.transform.eulerAngles.x), pitch);
                    Set(mouse.delta, new Vector2(yawError * 2, -pitchError * 2 * (ClientSettingsService.Shared.InvertY ? -1 : 1)));
                    cameraObject.SendMessage("Update");
                    yield return null;
                }
                Set(mouse.delta, Vector2.zero);
                var viewport = camera.WorldToViewportPoint(point);
                Assert.That(viewport.z, Is.GreaterThan(0));
                Assert.That(viewport.x, Is.EqualTo(.5f).Within(.003f), "Production camera must reach target at " + target);
                Assert.That(viewport.y, Is.EqualTo(.5f).Within(.003f), "Production pitch clamp must reach target at " + target);

                foreach (var kind in new[] { SmallArena.Domain.CombatPickupKind.RangedWeapon, SmallArena.Domain.CombatPickupKind.DamageBuff })
                {
                    combat.ClearFlights(); combat.ResetForLife();
                    Assert.That(combat.TryApplyPickup(kind), Is.True);
                    yield return null; // Arm held-fire only after a neutral frame following lifecycle invalidation.
                    Assert.That(input.CanCollectGameplayInput, Is.True);
                    var hp = health.CurrentHealth;
                    if (kind == SmallArena.Domain.CombatPickupKind.RangedWeapon) Press(mouse.leftButton); else Press(keyboard.gKey);
                    for (var frame = 0; frame < 10 && combat.HasEquippedWeapon && combat.RemainingUses == combat.MaximumUses; frame++) yield return null;
                    Release(mouse.leftButton); Release(keyboard.gKey);
                    Assert.That(combat.HasEquippedWeapon && combat.RemainingUses == combat.MaximumUses, Is.False, "The real input adapter must accept the attack.");
                    var deadline = Time.timeAsDouble + 3.5;
                    while (health.CurrentHealth == hp && Time.timeAsDouble < deadline) yield return null;
                    Assert.That(health.CurrentHealth, Is.LessThan(hp), kind + " must physically hit using production orbit at " + target);
                }
            }
        }
    }

    public sealed class SprintScreenFxTests : UnityEngine.InputSystem.InputTestFixture
    {
        private UnityEngine.InputSystem.Keyboard keyboard;
        private GameObject floor;
        private GameObject player;
        private GameObject cameraObject;
        private Camera cam;
        private ThirdPersonCameraController follow;
        private float previousCaptureDelta;

        public override void Setup()
        {
            base.Setup();
            previousCaptureDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            UnityEngine.InputSystem.InputSystem.settings.updateMode = UnityEngine.InputSystem.InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.layer = 6;
            floor.transform.position = new Vector3(1200f, -0.5f, 1200f);
            floor.transform.localScale = new Vector3(80f, 1f, 80f);
            cameraObject = new GameObject("Sprint FX test camera");
            cam = cameraObject.AddComponent<Camera>();
            cam.fieldOfView = 60f;
            follow = cameraObject.AddComponent<ThirdPersonCameraController>();
            Physics.SyncTransforms();
        }

        public override void TearDown()
        {
            try
            {
                if (player != null) Object.DestroyImmediate(player);
                if (cameraObject != null) Object.DestroyImmediate(cameraObject);
                if (floor != null) Object.DestroyImmediate(floor);
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
                base.TearDown();
            }
        }

        private void SetKeys(params UnityEngine.InputSystem.Key[] keys)
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(keys));
            UnityEngine.InputSystem.InputSystem.Update();
        }

        [UnityTest]
        public IEnumerator OfflineLocalSprint_RaisesFovAndSpeedLines_AndClearsOnIdlePauseStopAndDisable()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab");
            player = OfflinePlayerFixture.Instantiate(prefab, new Vector3(1200f, 1f, 1200f), Quaternion.identity);
            follow.SetTarget(player.transform);
            var fx = cameraObject.GetComponent<SmallArena.Client.UI.SprintSpeedFx>();
            Assert.That(fx, Is.Not.Null);
            Assert.That(fx.SortingOrder, Is.GreaterThanOrEqualTo(0).And.LessThan(30));
            Assert.That(fx.HasRaycastTarget, Is.False);

            // Allow one neutral frame after enable so PlayerInputHandler clears requireNeutral.
            SetKeys();
            yield return null;

            // Idle + Shift must NOT trigger speed-lines or FOV boost.
            SetKeys(UnityEngine.InputSystem.Key.LeftShift);
            for (var i = 0; i < 15; i++) yield return null;
            Assert.That(fx.IsVisible, Is.False);
            Assert.That(cam.fieldOfView, Is.EqualTo(60f).Within(0.05f));

            // Moving + Shift activates speed-lines and smooth FOV boost.
            SetKeys(UnityEngine.InputSystem.Key.W, UnityEngine.InputSystem.Key.LeftShift);
            for (var i = 0; i < 25; i++) yield return null;
            Assert.That(fx.IsVisible, Is.True);
            Assert.That(fx.Intensity, Is.GreaterThan(0.5f));
            Assert.That(cam.fieldOfView, Is.GreaterThan(63f));

            // Opening pause menu blocks gameplay input and smoothly clears FX + FOV.
            var input = player.GetComponent<SmallArena.Input.PlayerInputHandler>();
            input.SetMenuInputBlocked(true);
            for (var i = 0; i < 40; i++) yield return null;
            Assert.That(fx.IsVisible, Is.False);
            Assert.That(fx.Intensity, Is.LessThan(0.01f));
            Assert.That(cam.fieldOfView, Is.EqualTo(60f).Within(0.2f));

            // Resume + neutral release + sprint again, then stop sprinting by releasing Shift.
            input.SetMenuInputBlocked(false);
            SetKeys();
            yield return null;
            SetKeys(UnityEngine.InputSystem.Key.W, UnityEngine.InputSystem.Key.RightShift);
            for (var i = 0; i < 25; i++) yield return null;
            Assert.That(fx.IsVisible, Is.True);
            Assert.That(cam.fieldOfView, Is.GreaterThan(63f));

            SetKeys(UnityEngine.InputSystem.Key.W);
            for (var i = 0; i < 40; i++) yield return null;
            Assert.That(fx.IsVisible, Is.False);
            Assert.That(cam.fieldOfView, Is.EqualTo(60f).Within(0.2f));

            // Teardown / disable resets immediately.
            SetKeys(UnityEngine.InputSystem.Key.W, UnityEngine.InputSystem.Key.LeftShift);
            for (var i = 0; i < 20; i++) yield return null;
            Assert.That(fx.IsVisible, Is.True);
            follow.enabled = false;
            Assert.That(fx.IsVisible, Is.False);
            Assert.That(fx.Intensity, Is.Zero);
            Assert.That(cam.fieldOfView, Is.EqualTo(60f).Within(0.01f));
            SetKeys();
        }

        [UnityTest]
        public IEnumerator RemotePlayer_NeverActivatesLocalSprintFxOrFovBoost()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab");
            player = Object.Instantiate(prefab, new Vector3(1200f, 1f, 1200f), Quaternion.identity);
            var identity = player.GetComponent<Mirror.NetworkIdentity>();
            typeof(Mirror.NetworkIdentity).GetProperty("isLocalPlayer").SetValue(identity, false);
            follow.SetTarget(player.transform);
            var fx = cameraObject.GetComponent<SmallArena.Client.UI.SprintSpeedFx>();
            SetKeys(UnityEngine.InputSystem.Key.W, UnityEngine.InputSystem.Key.LeftShift);
            for (var i = 0; i < 20; i++) yield return null;
            Assert.That(follow.Target, Is.Null);
            Assert.That(fx.IsVisible, Is.False);
            Assert.That(cam.fieldOfView, Is.EqualTo(60f).Within(0.01f));
            SetKeys();
        }

        [UnityTest]
        public IEnumerator OnlineLocalPlayer_SprintActivatesFx_AndDeathClearsIt()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Characters/Player.prefab");
            player = Object.Instantiate(prefab, new Vector3(1200f, 1f, 1200f), Quaternion.identity);
            var identity = player.GetComponent<Mirror.NetworkIdentity>();
            typeof(Mirror.NetworkIdentity).GetProperty("isLocalPlayer").SetValue(identity, true);
            typeof(Mirror.NetworkIdentity).GetProperty("isClient").SetValue(identity, true);
            // Re-enable input handler now that isLocalPlayer is true.
            var input = player.GetComponent<SmallArena.Input.PlayerInputHandler>();
            input.enabled = false;
            input.enabled = true;
            follow.SetTarget(player.transform);
            var fx = cameraObject.GetComponent<SmallArena.Client.UI.SprintSpeedFx>();

            SetKeys();
            yield return null;
            SetKeys(UnityEngine.InputSystem.Key.W, UnityEngine.InputSystem.Key.LeftShift);
            yield return null;
            Assert.That(fx.IsVisible, Is.False, "Intent alone cannot activate online sprint.");
            var movement = player.GetComponent<SmallArena.Networking.NetworkMovement>();
            typeof(SmallArena.Networking.NetworkMovement).GetField("sprinting", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(movement, true);
            for (var i = 0; i < 25; i++) yield return null;
            Assert.That(fx.IsVisible, Is.True);
            Assert.That(cam.fieldOfView, Is.GreaterThan(63f));

            // Simulate death / inability to act on NetworkHealth.
            var health = player.GetComponent<SmallArena.Networking.NetworkHealth>();
            typeof(SmallArena.Networking.NetworkHealth).GetField("result", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(health, SmallArena.Networking.PlayerMatchResult.Defeat);
            for (var i = 0; i < 40; i++) yield return null;
            Assert.That(fx.IsVisible, Is.False);
            Assert.That(cam.fieldOfView, Is.EqualTo(60f).Within(0.2f));
            SetKeys();
        }
    }
#endif
}
