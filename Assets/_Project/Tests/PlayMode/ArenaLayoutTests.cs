using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using SmallArena.Core;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SmallArena.Tests.PlayMode
{
    // FR-002 / AC-002: structural portions of TC-001 and TC-004 only.
    public sealed class ArenaLayoutTests
    {
        private const string ScenePath = "Assets/_Project/Scenes/Arena_MVP.unity";
        private const float Tolerance = 0.002f;
        private Scene arena;

        [UnitySetUp]
        public IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync(ScenePath, LoadSceneMode.Single);
            arena = SceneManager.GetSceneByPath(ScenePath);
            yield return null; // Start() commits the real offline lifecycle after scene activation.
            Assert.That(arena.IsValid() && arena.isLoaded, Is.True);
            Physics.SyncTransforms();
        }

        [UnityTearDown]
        public IEnumerator UnloadArena()
        {
            if (arena.IsValid() && arena.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("ArenaLayoutTests Cleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(arena);
            }
        }

        [Test]
        public void Scene_LoadsWithNoMissingComponents()
        {
            Assert.That(arena.path, Is.EqualTo(ScenePath));
            foreach (var item in Objects())
            {
                Assert.That(item.GetComponents<Component>().All(component => component != null), Is.True, item.name);
            }
        }

        [UnityTest]
        public IEnumerator OfflineVisualsUseFixedColors_AndOnlyAcceptedPickupShowsStick()
        {
            var player = Entity("Player"); var bot = Entity("Bot");
            var visual = player.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            var botVisual = bot.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            yield return null;
            Assert.That(visual.DisplayedSlot, Is.EqualTo(0)); Assert.That(botVisual.DisplayedSlot, Is.EqualTo(1));
            Assert.That(visual.WeaponVisible, Is.False);
            var pickup = Entity("WeaponPickup").GetComponent<SmallArena.Pickups.WeaponPickup>();
            var combat = player.GetComponent<SmallArena.Player.CombatController>();
            player.transform.position = pickup.transform.position; Physics.SyncTransforms();
            Assert.That(pickup.TryCollect(combat, player.transform.position), Is.True);
            yield return null;
            Assert.That(visual.WeaponVisible, Is.True);
            Assert.That(botVisual.WeaponVisible, Is.False);
        }

        [Test]
        public void SceneCoordinator_IsWired_AndStartsReadyOfflineMatch()
        {
            var manager = Entity("_GameManager").GetComponent<GameManager>();
            Assert.That(manager, Is.Not.Null);
            Assert.That(manager.ValidateSceneReadiness().IsReady, Is.True);
            Assert.That(manager.ValidateMatchReadiness().IsReady, Is.True);
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Playing));
            Assert.That(manager.IsPlaying, Is.True);
        }

        [TestCase("Player", "Player")]
        [TestCase("Bot", "Bot")]
        [TestCase("WeaponPickup", "Pickup")]
        public void Entity_CountIsExactlyOne_AndUsesNamedLayer(string name, string layer)
        {
            var objects = Objects();
            Assert.That(objects.Count(item => item.name == name), Is.EqualTo(1));
            Assert.That(objects.Count(item => item.layer == Layer(layer)), Is.EqualTo(name == "WeaponPickup" ? 2 : 1));
            if (name == "WeaponPickup")
                Assert.That(objects.Where(item => item.layer == Layer(layer)).Select(item => item.GetComponent<SmallArena.Pickups.WeaponPickup>().Kind),
                    Is.EquivalentTo(new[] { CombatPickupKind.DamageBuff, CombatPickupKind.RangedWeapon }));
            Assert.That(Entity(name).layer, Is.EqualTo(Layer(layer)));
        }

        [Test]
        public void Floor_IsSolidFiveIslandMeshCollider_WithJumpGapsAndUndulatingSurface()
        {
            var floor = Entity("Floor").GetComponent<MeshCollider>();
            Assert.That(floor, Is.Not.Null);
            Assert.That(floor.sharedMesh, Is.Not.Null);
            Assert.That(Entity("Floor").GetComponent<BoxCollider>(), Is.Null);
            Assert.That(floor.enabled && !floor.isTrigger, Is.True);
            Assert.That(floor.gameObject.layer, Is.EqualTo(Layer("Environment")));
            Assert.That(floor.bounds.min.x, Is.EqualTo((float)ArenaTerrain.BoundsMinX).Within(0.02f));
            Assert.That(floor.bounds.max.x, Is.EqualTo((float)ArenaTerrain.BoundsMaxX).Within(0.02f));
            Assert.That(floor.bounds.min.z, Is.EqualTo((float)ArenaTerrain.BoundsMinZ).Within(0.02f));
            Assert.That(floor.bounds.max.z, Is.EqualTo((float)ArenaTerrain.BoundsMaxZ).Within(0.02f));
            Near(floor.bounds.min.y, (float)ArenaTerrain.IslandBottomY);
            Assert.That(floor.bounds.max.y, Is.EqualTo((float)ArenaTerrain.MaxSurfaceY).Within(0.02f));
            foreach (var island in ArenaTerrain.Islands)
            {
                var cx = (float)island.CenterX;
                var cz = (float)island.CenterZ;
                Assert.That(floor.Raycast(new Ray(new Vector3(cx, 5, cz), Vector3.down), out var islandHit, 10), Is.True, $"Island ({cx},{cz}) must be solid.");
                Assert.That(islandHit.collider, Is.SameAs(floor));
                Assert.That(islandHit.point.y, Is.EqualTo((float)ArenaTerrain.Height(cx, cz)).Within(0.03f));
                // Verify non-rectangular contour in real collider geometry: bounding corners outside the organic rim miss the floor.
                var cornerHits = 0;
                var corners = new[]
                {
                    new Vector2((float)island.MinX + 0.1f, (float)island.MinZ + 0.1f),
                    new Vector2((float)island.MaxX - 0.1f, (float)island.MinZ + 0.1f),
                    new Vector2((float)island.MinX + 0.1f, (float)island.MaxZ - 0.1f),
                    new Vector2((float)island.MaxX - 0.1f, (float)island.MaxZ - 0.1f)
                };
                foreach (var c in corners)
                    if (floor.Raycast(new Ray(new Vector3(c.x, 5, c.y), Vector3.down), out _, 10)) cornerHits++;
                Assert.That(cornerHits, Is.LessThanOrEqualTo(1), $"Island {island.Relief} must not be rectangular.");
            }
            foreach (var gap in ArenaTerrain.GapMidpoints)
                Assert.That(Physics.Raycast(new Vector3((float)gap.X, 5, (float)gap.Z), Vector3.down, 20, 1 << Layer("Environment")), Is.False, $"Jump gap ({gap.X},{gap.Z}) must be open void.");
            Assert.That(floor.Raycast(new Ray(new Vector3(0, 5, 2), Vector3.down), out var peakHit, 10), Is.True);
            Assert.That(peakHit.collider, Is.SameAs(floor));
            Assert.That(peakHit.point.y, Is.EqualTo((float)ArenaTerrain.Height(0, 2)).Within(0.03f));
            Assert.That(floor.Raycast(new Ray(new Vector3(0, 5, -2), Vector3.down), out var valleyHit, 10), Is.True);
            Assert.That(valleyHit.collider, Is.SameAs(floor));
            Assert.That(valleyHit.point.y, Is.EqualTo((float)ArenaTerrain.Height(0, -2)).Within(0.03f));
            Assert.That(peakHit.point.y - valleyHit.point.y, Is.GreaterThan(0.45f));
            // Verify distinct relief on outer islands (West plateau higher than South crater center).
            var south = ArenaTerrain.Islands[2];
            var west = ArenaTerrain.Islands[4];
            Assert.That(floor.Raycast(new Ray(new Vector3((float)south.CenterX, 5, (float)south.CenterZ), Vector3.down), out var southHit, 10), Is.True);
            Assert.That(floor.Raycast(new Ray(new Vector3((float)west.CenterX, 5, (float)west.CenterZ), Vector3.down), out var westHit, 10), Is.True);
            Assert.That(westHit.point.y - southHit.point.y, Is.GreaterThan(0.85f), "West stepped plateau must rise well above South crater basin.");
        }

        [Test]
        public void FloorAndObstacles_HaveGrassCliffAndTreeVisuals_WithoutExtraColliders()
        {
            var floor = Entity("Floor");
            var filter = floor.GetComponent<MeshFilter>();
            var renderer = floor.GetComponent<MeshRenderer>();
            Assert.That(filter.sharedMesh.subMeshCount, Is.EqualTo(2));
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(2));
            var grassMat = renderer.sharedMaterials[0];
            var cliffMat = renderer.sharedMaterials[1];
            Assert.That(grassMat, Is.Not.Null.And.Not.SameAs(cliffMat));
            Assert.That(grassMat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(cliffMat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            var grassColor = grassMat.GetColor("_BaseColor");
            Assert.That(grassColor.g, Is.GreaterThan(grassColor.r).And.GreaterThan(grassColor.b));
            Assert.That(grassMat.GetTexture("_BaseMap"), Is.Not.Null);

            var tufts = floor.transform.Find("GrassTufts");
            Assert.That(tufts, Is.Not.Null, "Decorative grass tufts child should be rendered on clients.");
            Assert.That(tufts.GetComponentsInChildren<Collider>(), Is.Empty, "Grass tufts must never add colliders.");
            var tuftsMesh = tufts.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(tuftsMesh.vertexCount, Is.GreaterThan(0));
            Assert.That(tuftsMesh.normals.Length, Is.EqualTo(tuftsMesh.vertexCount));
            foreach (var normal in tuftsMesh.normals)
                Assert.That(normal.y, Is.GreaterThan(0.5f), "Grass tuft normals must point upward so blades are lit instead of black.");
            foreach (var v in tuftsMesh.vertices)
                Assert.That(ArenaTerrain.ContainsHorizontal(v.x, v.z), Is.True, $"Grass tuft vertex ({v.x},{v.z}) must stay inside curved island contour.");
            Assert.That(tufts.GetComponent<MeshRenderer>().enabled, Is.True);

            var generator = Entity("ArenaObstacles").GetComponent<ArenaObstacles>();
            var colliders = ObstacleColliders();
            Assert.That(colliders.Length, Is.EqualTo(generator.Layout.Count), "Visual obstacle details must not add extra colliders.");
            foreach (var collider in colliders)
            {
                Assert.That(collider.GetComponent<MeshRenderer>().sharedMaterial.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                if (collider is CapsuleCollider)
                {
                    var trunkRenderer = collider.GetComponent<MeshRenderer>();
                    Assert.That(collider.bounds.size.x, Is.InRange(0.50f, 0.95f),
                        "Tree capsule collider should stay slender so trunks do not form wide barriers.");
                    Assert.That(trunkRenderer.bounds.size.x, Is.InRange(collider.bounds.size.x * 0.78f, collider.bounds.size.x * 1.02f),
                        "Tree trunk visual width should closely match its CapsuleCollider.");
                    var canopy = collider.transform.Find("TreeCanopy");
                    Assert.That(canopy, Is.Not.Null, "Tree obstacle must include a decorative canopy.");
                    Assert.That(canopy.GetComponentsInChildren<Collider>(), Is.Empty, "Tree canopy must not add colliders.");
                    Assert.That(Vector3.Distance(canopy.lossyScale, Vector3.one), Is.LessThan(0.02f),
                        "TreeCanopy must compensate parent non-uniform scale so foliage is not squashed.");
                    var canopyRenderers = canopy.GetComponentsInChildren<MeshRenderer>();
                    Assert.That(canopyRenderers.Length, Is.GreaterThanOrEqualTo(3));
                    var canopyMaxY = canopyRenderers.Max(r => r.bounds.max.y);
                    var canopyMinY = canopyRenderers.Min(r => r.bounds.min.y);
                    Assert.That(canopyMaxY, Is.GreaterThan(collider.bounds.max.y + 0.25f));
                    Assert.That(canopyMinY, Is.LessThan(collider.bounds.max.y));
                    foreach (var puff in canopyRenderers)
                    {
                        var ratio = puff.transform.lossyScale.x / Mathf.Max(0.001f, puff.transform.lossyScale.y);
                        Assert.That(ratio, Is.InRange(0.85f, 1.45f), "Tree foliage puffs must keep natural round proportions.");
                    }
                }
            }
            Assert.That(Objects().Any(o => o.name.StartsWith("Wall")), Is.False);
        }

        [Test]
        public void OpenArena_GeneratesSolidMixedObstaclesInsideTheFloor()
        {
            var floor = BoundsOf("Floor");
            var geometryColliders = Entity("ArenaGeometry").GetComponentsInChildren<Collider>();
            Assert.That(geometryColliders.Count(item => item.gameObject.layer == Layer("Environment")), Is.EqualTo(1));
            foreach (var collider in geometryColliders.Where(item => item.gameObject.layer != Layer("Environment")))
            {
                Assert.That(collider.GetComponentInParent<SmallArena.Pickups.WeaponPickup>()?.IsRuntimeSpawned, Is.True, "Only round-owned loot may be parented to the static floor.");
                if (collider.gameObject.layer != Layer("Pickup")) Assert.That(collider.enabled, Is.False, "Temporary prop colliders must never participate in gameplay.");
            }
            var obstacles = ObstacleColliders();
            Assert.That(obstacles.Length, Is.InRange(12, 15));
            Assert.That(obstacles.Select(item => item.GetType()).Distinct().Count(), Is.GreaterThanOrEqualTo(2));
            for (var index = 0; index < obstacles.Length; index++)
            {
                var obstacle = obstacles[index];
                var bounds = obstacle.bounds;
                Assert.That(obstacle.enabled && !obstacle.isTrigger, Is.True);
                Assert.That(obstacle.gameObject.layer, Is.EqualTo(Layer("Environment")));
                Assert.That(obstacle.GetComponent<MeshRenderer>().enabled, Is.True);
                var expectedBaseY = (float)ArenaTerrain.MinHeight(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z);
                Assert.That(bounds.min.y, Is.EqualTo(expectedBaseY).Within(Tolerance),
                    obstacle.name + " position=" + obstacle.transform.position + " size=" + bounds.size + " scale=" + obstacle.transform.localScale);
                Assert.That(bounds.min.y, Is.LessThanOrEqualTo((float)ArenaTerrain.Height(bounds.center.x, bounds.center.z) + Tolerance));
                Assert.That(bounds.max.y, Is.GreaterThan((float)ArenaTerrain.Height(bounds.center.x, bounds.center.z) + 0.35f));
                Assert.That(ArenaTerrain.Islands.Any(island =>
                    island.ContainsFootprint(bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z, 0.05)),
                    Is.True, obstacle.name + " must sit strictly inside one curved island contour.");
                for (var other = index + 1; other < obstacles.Length; other++)
                    Assert.That(bounds.Intersects(obstacles[other].bounds), Is.False);
            }
        }

        [UnityTest]
        public IEnumerator OfflineFall_EndsMatchInDefeatAndOffersReplay()
        {
            var player = Entity("Player");
            yield return MoveBelowFloorAndWaitForDefeat(player);

            Assert.That(Entity("_GameManager").GetComponent<GameManager>().CurrentState, Is.EqualTo(MatchState.Defeat));
            Assert.That(player.GetComponent<SmallArena.Server.Combat.Health>().CurrentHealth, Is.Zero);
            Assert.That(Entity("VictoryText").GetComponent<TMPro.TMP_Text>().text, Is.EqualTo("DEFEAT!"));
            Assert.That(Entity("PlayAgainButton").activeInHierarchy, Is.True);
        }

        [UnityTest]
        public IEnumerator FallingIntoJumpGap_TriggersFallDamageDefeat()
        {
            var player = Entity("Player");
            var controller = player.GetComponent<CharacterController>();
            var gap = ArenaTerrain.GapMidpoints[2];
            controller.enabled = false;
            player.transform.position = new Vector3((float)gap.X, 1.0f, (float)gap.Z);
            controller.enabled = true;
            Physics.SyncTransforms();
            var manager = Entity("_GameManager").GetComponent<GameManager>();
            var deadline = Time.realtimeSinceStartup + 5;
            while (manager.CurrentState != MatchState.Defeat && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Defeat), "Falling into a jump gap must drop past FallHeight and trigger defeat.");
            Assert.That(player.GetComponent<SmallArena.Server.Combat.Health>().CurrentHealth, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(100)]
        [TestCase(200)]
        [TestCase(300)]
        [TestCase(400)]
        [TestCase(500)]
        [TestCase(600)]
        [TestCase(700)]
        [TestCase(800)]
        [TestCase(900)]
        public void HundredSeeds_RespectActualColliderReservations_AndVaryLayouts(int start)
        {
            var generator = Entity("ArenaObstacles").GetComponent<ArenaObstacles>();
            var floor = BoundsOf("Floor");
            var counts = new System.Collections.Generic.HashSet<int>();
            var shapes = new System.Collections.Generic.HashSet<PrimitiveType>();
            var positions = new System.Collections.Generic.HashSet<Vector3>();
            for (var seed = start; seed < start + 100; seed++)
            {
                var layout = ArenaObstacles.CreateLayout(seed, floor, generator.ReservedBounds);
                Assert.That(layout.Count, Is.InRange(12, 15), "seed " + seed);
                Assert.That(layout.Select(item => item.Shape).Distinct().Count(), Is.GreaterThanOrEqualTo(2));
                counts.Add(layout.Count);
                foreach (var item in layout)
                {
                    shapes.Add(item.Shape); positions.Add(item.Position);
                    var primitive = GameObject.CreatePrimitive(item.Shape);
                    try
                    {
                        primitive.transform.position = item.Position;
                        primitive.transform.localScale = item.Shape == PrimitiveType.Capsule
                            ? new Vector3(item.Size.x, item.Size.y / 2, item.Size.z) : item.Size;
                        Physics.SyncTransforms();
                        var actual = primitive.GetComponent<Collider>().bounds;
                        Assert.That(Vector3.Distance(actual.size, item.Size), Is.LessThan(0.002f));
                        Near(actual.min.y, (float)ArenaTerrain.MinHeight(actual.min.x, actual.min.z, actual.max.x, actual.max.z));
                        Assert.That(ArenaTerrain.Islands.Any(island =>
                            island.ContainsFootprint(actual.min.x, actual.min.z, actual.max.x, actual.max.z, 0.05)),
                            Is.True, "seed " + seed);
                        actual.Expand(ArenaObstacles.Clearance * 2 - 0.002f);
                        foreach (var reserved in generator.ReservedBounds)
                            Assert.That(actual.Intersects(reserved), Is.False, "seed " + seed);
                        foreach (var other in layout.Where(other => other.Position != item.Position))
                            Assert.That(actual.Intersects(other.Bounds), Is.False, "seed " + seed);
                    }
                    finally { UnityEngine.Object.DestroyImmediate(primitive); }
                }
            }
            Assert.That(counts.Count, Is.EqualTo(4));
            Assert.That(shapes.Count, Is.EqualTo(3));
            Assert.That(positions.Count, Is.GreaterThan(100));
        }

        [UnityTest]
        public IEnumerator OfflineReplay_RegeneratesLayout_AndRestoresHealthAndPlaying()
        {
            var previous = Entity("ArenaObstacles").GetComponent<ArenaObstacles>().Layout.Select(item => item.Position).ToArray();
            var player = Entity("Player");
            yield return MoveBelowFloorAndWaitForDefeat(player);
            Assert.That(Entity("_GameManager").GetComponent<GameManager>().CurrentState, Is.EqualTo(MatchState.Defeat));
            Entity("PlayAgainButton").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            yield return null;
            var deadline = Time.realtimeSinceStartup + 10;
            while (SceneManager.GetSceneByPath(ScenePath) == arena && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(SceneManager.GetSceneByPath(ScenePath), Is.Not.EqualTo(arena));
            arena = SceneManager.GetSceneByPath(ScenePath);
            yield return null;
            Assert.That(Entity("_GameManager").GetComponent<GameManager>().CurrentState, Is.EqualTo(MatchState.Playing));
            Assert.That(Entity("Player").GetComponent<SmallArena.Server.Combat.Health>().CurrentHealth, Is.EqualTo(10));
            Assert.That(Entity("ArenaObstacles").GetComponent<ArenaObstacles>().Layout.Select(item => item.Position), Is.Not.EqualTo(previous));
        }

        private IEnumerator MoveBelowFloorAndWaitForDefeat(GameObject player)
        {
            // Teleport the CharacterController coherently, then observe the real
            // FallDamage FixedUpdate. A single fixed-yield is not a completion signal
            // when the test runner resumes before that component on a CI frame.
            var controller = player.GetComponent<CharacterController>();
            var gap = ArenaTerrain.GapMidpoints[2];
            controller.enabled = false;
            player.transform.position = new Vector3((float)gap.X, ArenaObstacles.FallHeight - 1, (float)gap.Z);
            controller.enabled = true;
            Physics.SyncTransforms();
            var manager = Entity("_GameManager").GetComponent<GameManager>();
            var deadline = Time.realtimeSinceStartup + 5;
            while (manager.CurrentState != MatchState.Defeat && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Defeat), "Real fall/death lifecycle must complete within 5 seconds.");
            Assert.That(player.GetComponent<SmallArena.Server.Combat.Health>().CurrentHealth, Is.Zero);
        }

        [Test]
        public void Player_HasOnlyCharacterControllerCollision_WithRequestedTuning()
        {
            var player = Entity("Player");
            var controller = player.GetComponent<CharacterController>();
            Assert.That(controller, Is.Not.Null);
            Assert.That(controller.enabled && !controller.isTrigger, Is.True);
            Assert.That(player.GetComponentsInChildren<Rigidbody>(), Is.Empty);
            Assert.That(player.GetComponentsInChildren<Collider>().Length, Is.EqualTo(1));
            Near(controller.height, 2);
            Near(controller.radius, 0.5f);
            Near(controller.slopeLimit, 45);
            Near(controller.stepOffset, 0.3f);
            Near(controller.skinWidth, 0.08f);
            Assert.That(controller.minMoveDistance, Is.EqualTo(0.001f).Within(0.00001f));
        }

        [Test]
        public void Bot_HasOneSolidCollisionAwareCapsuleAndImpulseMotor()
        {
            var bot = Entity("Bot");
            var collider = bot.GetComponent<CharacterController>();
            Assert.That(collider, Is.Not.Null);
            Assert.That(collider.enabled && !collider.isTrigger, Is.True);
            Assert.That(bot.GetComponentsInChildren<Rigidbody>(), Is.Empty);
            Assert.That(bot.GetComponents<Collider>().Length, Is.EqualTo(1));
            Assert.That(bot.GetComponent<SmallArena.Server.Combat.OfflineHitMovement>(), Is.Not.Null);
            Near(collider.height, 2);
            Near(collider.radius, 0.5f);
        }

        [Test]
        public void Pickup_HasTriggerAndKinematicBody_WithoutGravity()
        {
            var pickup = Entity("WeaponPickup");
            var colliders = pickup.GetComponentsInChildren<Collider>();
            var body = pickup.GetComponent<Rigidbody>();
            Assert.That(colliders.Length, Is.EqualTo(1));
            Assert.That(colliders[0].enabled && colliders[0].isTrigger, Is.True);
            Assert.That(body, Is.Not.Null);
            Assert.That(body.isKinematic, Is.True);
            Assert.That(body.useGravity, Is.False);
        }

        [TestCase("Player")]
        [TestCase("Bot")]
        [TestCase("WeaponPickup")]
        public void Entity_ContainsOnlyExpectedComponents(string name)
        {
            var allowed = new[] { typeof(Transform), typeof(MeshFilter), typeof(MeshRenderer), typeof(CharacterController), typeof(CapsuleCollider), typeof(BoxCollider), typeof(Rigidbody) }.ToList();
            if (name == "Player" || name == "Bot")
            {
                allowed.Add(typeof(SmallArena.Client.Presentation.BeanVisual));
                allowed.Add(typeof(SmallArena.Server.Combat.Health));
                allowed.Add(typeof(SmallArena.Server.Simulation.FallDamage));
            }
            if (name == "Player")
            {
                allowed.Add(typeof(SmallArena.Input.PlayerInputHandler));
                allowed.Add(typeof(SmallArena.Client.PlayerController));
                allowed.Add(typeof(SmallArena.Player.CombatController));
                allowed.Add(typeof(SmallArena.Client.HeldFireInput));
                allowed.Add(typeof(SmallArena.Server.Combat.OfflineLootRespawnController));
            }
            if (name == "Bot")
            {
                allowed.Add(typeof(SmallArena.Server.Combat.OfflineHitMovement));
                allowed.Add(typeof(SmallArena.Server.Combat.Health));
                allowed.Add(typeof(SmallArena.Client.UI.OfflineHealthPresenter));
                allowed.AddRange(new[] { typeof(RectTransform), typeof(Canvas), typeof(CanvasRenderer),
                    typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Slider), typeof(TMPro.TextMeshProUGUI),
                    typeof(SmallArena.Client.UI.NetworkHealthBarView), typeof(SmallArena.Client.UI.HealthBarBillboard) });
            }
            if (name == "WeaponPickup")
            {
                allowed.Add(typeof(SmallArena.Pickups.WeaponPickup));
                allowed.Add(typeof(SmallArena.Client.Presentation.PickupVisual));
                allowed.Add(typeof(SmallArena.Client.Presentation.NetworkLootPresentation));
            }
            foreach (var component in Entity(name).GetComponentsInChildren<Component>(true))
            {
                Assert.That(component, Is.Not.Null);
                var healthFrame = name == "Bot" && component is UnityEngine.UI.Outline
                    ? component.GetComponentInParent<SmallArena.Client.UI.NetworkHealthBarView>(true) : null;
                var isHealthBorder = healthFrame != null && component.gameObject == healthFrame.HealthBar.gameObject;
                Assert.That(allowed.Contains(component.GetType()) || isHealthBorder, Is.True, name + ": " + component.GetType().Name);
            }
        }

        [TestCase("Player", 0, 1, -4)]
        [TestCase("Bot", 0, 1, 4)]
        [TestCase("WeaponPickup", -3, 0.3f, 0)]
        public void Spawn_IsInsideBounds_AndFlushWithSupportingFloor(string name, float x, float y, float z)
        {
            var entity = Entity(name);
            Near(entity.transform.position.x, x);
            Near(entity.transform.position.z, z);
            var controller = entity.GetComponent<CharacterController>();
            var skin = controller != null ? controller.skinWidth : 0;
            Assert.That(entity.transform.position.y, Is.EqualTo(y).Within(skin + Tolerance));
            var bounds = BoundsOf(name);
            Assert.That(bounds.min.x, Is.GreaterThan(-8));
            Assert.That(bounds.max.x, Is.LessThan(8));
            Assert.That(bounds.min.z, Is.GreaterThan(-8));
            Assert.That(bounds.max.z, Is.LessThan(8));
            var expectedSurfaceY = (float)ArenaTerrain.Height(x, z);
            Assert.That(bounds.min.y, Is.EqualTo(expectedSurfaceY).Within(skin + Tolerance));
            Assert.That(Physics.Raycast(new Vector3(bounds.center.x, bounds.min.y + 0.1f, bounds.center.z),
                Vector3.down, out var hit, 0.2f, LayerMask.GetMask("Environment"), QueryTriggerInteraction.Ignore), Is.True);
            Assert.That(hit.collider.gameObject.name, Is.EqualTo("Floor"));
            Assert.That(hit.point.y, Is.EqualTo(expectedSurfaceY).Within(0.01f));
        }

        [Test]
        public void Spawns_DoNotOverlapEachOtherOrArenaGeometry()
        {
            var names = new[] { "Player", "Bot", "WeaponPickup" };
            var barriers = ObstacleColliders();
            for (var first = 0; first < names.Length; first++)
            {
                for (var second = first + 1; second < names.Length; second++)
                    Assert.That(BoundsOf(names[first]).Intersects(BoundsOf(names[second])), Is.False);
                foreach (var barrier in barriers)
                    Assert.That(BoundsOf(names[first]).Intersects(barrier.bounds), Is.False, barrier.name);
            }

            var playerBounds = BoundsOf("Player");
            var playerOffset = playerBounds.center - Entity("Player").transform.position;
            foreach (var marker in Objects().Where(item => item.GetComponent<Mirror.NetworkStartPosition>() != null))
            {
                var spawnBounds = new Bounds(marker.transform.position + playerOffset, playerBounds.size);
                foreach (var barrier in barriers)
                    Assert.That(spawnBounds.Intersects(barrier.bounds), Is.False, marker.name + " / " + barrier.name);
            }
        }

        [Test]
        public void EntityMaterials_AreDistinctUrpLit()
        {
            var materials = new[] { "Player", "Bot", "WeaponPickup" }.Select(name => Entity(name).GetComponent<MeshRenderer>().sharedMaterial).ToArray();
            Assert.That(materials.Distinct().Count(), Is.EqualTo(3));
            foreach (var material in materials)
            {
                Assert.That(material, Is.Not.Null);
                Assert.That(material.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            }
        }

        [Test]
        public void Scene_HasCameraAndDirectionalLight()
        {
            Assert.That(Objects().SelectMany(item => item.GetComponents<Camera>()).Count(), Is.EqualTo(1));
            Assert.That(Objects().SelectMany(item => item.GetComponents<Light>()).Count(light => light.type == LightType.Directional), Is.EqualTo(1));
        }

        private GameObject[] Objects() => arena.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true)).Select(item => item.gameObject).ToArray();
        private GameObject Entity(string name) => Objects().Single(item => item.name == name);
        private Bounds BoundsOf(string name) => Entity(name).GetComponent<Collider>().bounds;
        private static int Layer(string name)
        {
            var layer = LayerMask.NameToLayer(name);
            Assert.That(layer, Is.GreaterThan(0), name);
            return layer;
        }
        private static void Near(float actual, float expected) => Assert.That(actual, Is.EqualTo(expected).Within(Tolerance));
        private Collider[] ObstacleColliders() => Entity("ArenaObstacles").GetComponentsInChildren<Collider>();
    }
}
