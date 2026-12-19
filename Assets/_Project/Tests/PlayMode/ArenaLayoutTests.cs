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
            var coordinator = Entity("_GameManager").GetComponent<GameManager>().OfflineCoordinator;
            Assert.That(coordinator, Is.Not.Null);
            coordinator.AdvanceClockForTesting(10.5);
            var player = Entity("Player"); var bot = Entity("Bot");
            var bot2 = Entity("Bot 2"); var bot3 = Entity("Bot 3");
            var visual = player.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            var botVisual = bot.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            var bot2Visual = bot2.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            var bot3Visual = bot3.GetComponentInChildren<SmallArena.Client.Presentation.BeanVisual>();
            yield return null;
            Assert.That(visual.DisplayedSlot, Is.EqualTo(0)); Assert.That(botVisual.DisplayedSlot, Is.EqualTo(1));
            Assert.That(bot2Visual.DisplayedSlot, Is.EqualTo(2)); Assert.That(bot3Visual.DisplayedSlot, Is.EqualTo(3));
            Assert.That(visual.WeaponVisible, Is.False);
            coordinator.AdvanceClockForTesting(181);
            coordinator.AdvanceClockForTesting(10.5);
            yield return null;
            var pickup = SmallArena.Pickups.WeaponPickup.Create(null, player.transform.position, CombatPickupKind.DamageBuff);
            var combat = player.GetComponent<SmallArena.Player.CombatController>();
            Physics.SyncTransforms();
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
            Assert.That(manager.CurrentState, Is.EqualTo(MatchState.Playing));
            Assert.That(manager.IsPlaying, Is.True);
            Assert.That(manager.OfflineCoordinator, Is.Not.Null);
            Assert.That(manager.OfflineCoordinator.Combatants.Count, Is.EqualTo(4));
            Assert.That(manager.OfflineCoordinator.StageIndex, Is.EqualTo(0));
            Assert.That(manager.OfflineCoordinator.Phase, Is.EqualTo(MatchLifecyclePhase.Countdown));
        }

        [TestCase("Player", "Player")]
        [TestCase("Bot", "Bot")]
        [TestCase("WeaponPickup", "Pickup")]
        public void Entity_CountIsExactlyOne_AndUsesNamedLayer(string name, string layer)
        {
            var objects = Objects();
            Assert.That(objects.Count(item => item.name == name), Is.EqualTo(1));
            var expectedLayerCount = name == "Bot" ? 3 : 1;
            Assert.That(objects.Count(item => item.layer == Layer(layer)), Is.EqualTo(expectedLayerCount));
            if (name == "WeaponPickup")
                Assert.That(objects.Where(item => item.layer == Layer(layer) && item.activeInHierarchy).Count(), Is.EqualTo(0),
                    "Stage 1 (Đảo Tát) must have zero active weapons on the island.");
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
            Assert.That(peakHit.point.y, Is.EqualTo(valleyHit.point.y).Within(.01f), "Central melee paving is level.");
            // Verify distinct relief on outer islands (West plateau higher than South crater center).
            var south = ArenaTerrain.Islands[2];
            var west = ArenaTerrain.Islands[4];
            Assert.That(floor.Raycast(new Ray(new Vector3((float)south.CenterX, 5, (float)south.CenterZ), Vector3.down), out var southHit, 10), Is.True);
            Assert.That(floor.Raycast(new Ray(new Vector3((float)west.CenterX, 5, (float)west.CenterZ), Vector3.down), out var westHit, 10), Is.True);
            Assert.That(westHit.point.y - southHit.point.y, Is.GreaterThan(0.85f), "West stepped plateau must rise well above South crater basin.");
        }

        [UnityTest]
        public IEnumerator StarterMeadow_ExpandedFootprintMatchesDeterministicCollider()
        {
            var baseline = ArenaTerrain.BaselineMeadow;
            var meadow = ArenaTerrain.Islands[0];
            var floor = Entity("Floor").GetComponent<MeshCollider>();
            var mesh = floor.sharedMesh;
            var vertices = mesh.vertices;
            var triangles = mesh.GetTriangles(0);
            double area = 0;
            for (int i = 0; i < triangles.Length; i += 3)
                area += Mathf.Abs(Vector3.Cross(vertices[triangles[i + 1]] - vertices[triangles[i]],
                    vertices[triangles[i + 2]] - vertices[triangles[i]]).y) * .5;
            double oldArea = 0;
            double step = 2 * Math.PI / baseline.AngularSegments;
            for (int i = 0; i < baseline.AngularSegments; i++)
                oldArea += baseline.RadiusAt(i * step) * baseline.RadiusAt((i + 1) * step) * Math.Sin(step) * .5;
            Assert.That(area / oldArea, Is.InRange(1.25, 1.30));
            Assert.That(meadow.CenterX, Is.EqualTo(baseline.CenterX));
            Assert.That(meadow.CenterZ, Is.EqualTo(baseline.CenterZ));
            Assert.That(meadow.HeightAt(0, 0), Is.EqualTo(baseline.HeightAt(0, 0)));
            var generator = Entity("ArenaObstacles").GetComponent<ArenaObstacles>();
            var layout = ArenaObstacles.CreateLayout(42, floor.bounds, generator.ReservedBounds);
            var authored = layout.Where(x => meadow.Contains(x.Position.x, x.Position.z)).ToArray();
            Assert.That(authored.Length, Is.EqualTo(4));
            Assert.That(authored.Count(item => item.Shape == PrimitiveType.Capsule), Is.EqualTo(2));
            Assert.That(authored.Count(item => item.Shape == PrimitiveType.Cube), Is.EqualTo(1));
            Assert.That(authored.Count(item => item.Shape == PrimitiveType.Sphere), Is.EqualTo(1));
            double net = area - authored.Sum(item => item.Shape == PrimitiveType.Cube
                ? item.Size.x * item.Size.z : Math.PI * item.Size.x * item.Size.z * .25);
            Assert.That(net / 390.929, Is.InRange(1.25, 1.30));
            Debug.Log($"ENV04 net area={net:F3}");
            foreach (var obstacle in authored)
            {
                Assert.That(new Vector2(obstacle.Position.x, obstacle.Position.z).magnitude - obstacle.Bounds.extents.magnitude, Is.GreaterThan(8));
                Assert.That(generator.ReservedBounds.Any(spawn => spawn.Intersects(obstacle.Bounds)), Is.False);
            }

            var bot = Entity("Bot").transform;
            var previousPosition = bot.position;
            try
            {
                bot.position = authored[0].Position;
                var repeated = ArenaObstacles.CreateLayout(42, floor.bounds, generator.ReservedBounds);
                CollectionAssert.AreEqual(layout, repeated, "Moving an actor must not move its authored spawn reservation or change any island layout.");
            }
            finally
            {
                bot.position = previousPosition;
                Physics.SyncTransforms();
            }
            var rebuilt = ArenaTerrainSurface.BuildMesh();
            try
            {
                CollectionAssert.AreEqual(vertices, rebuilt.vertices);
                CollectionAssert.AreEqual(mesh.triangles, rebuilt.triangles);
            }
            finally { UnityEngine.Object.DestroyImmediate(rebuilt); }
            Debug.Log($"ENV01 footprint baseline={oldArea:F3} current={area:F3} size={meadow.SizeX:F3}x{meadow.SizeZ:F3}");
            var decor = floor.transform.Find("StarterMeadowDecor");
            Assert.That(decor, Is.Not.Null);
            Assert.That(decor.GetComponentsInChildren<Collider>(true), Is.Empty);
            var cliffBounds = decor.Find("MeadowCliff_LOD0").GetComponent<MeshFilter>().sharedMesh.bounds;
            var topVertices = mesh.GetTriangles(0).Select(index => vertices[index]).ToArray();
            Assert.That(cliffBounds.min.z, Is.EqualTo(topVertices.Min(v => v.z)).Within(.12f));
            Assert.That(cliffBounds.max.z, Is.EqualTo(topVertices.Max(v => v.z)).Within(.12f),
                "Imported cliff must use the authoritative Z direction.");
            Assert.That(decor.Find("MeadowEdge").GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(0));

            Assert.That(decor.Find("MeadowWaterfall").GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(10));
            var waterfall = decor.Find("MeadowWaterfall").GetComponent<MeshRenderer>();
            Assert.That(decor.Find("MeadowCascade").GetComponent<MeshRenderer>().sharedMaterial, Is.SameAs(waterfall.sharedMaterial));
            var capturedMaterial = Resources.Load<Material>("Environment/StarterMeadowWater");
            Assert.That(capturedMaterial, Is.Not.Null);
            Assert.That(waterfall.sharedMaterial.shader, Is.SameAs(capturedMaterial.shader));
            Assert.That(capturedMaterial.IsKeywordEnabled("_MEADOW_EFFECTS"), Is.True);
            var lods = decor.GetComponent<LODGroup>().GetLODs();
            Assert.That(lods.Length, Is.EqualTo(3));
            Assert.That(lods[2].screenRelativeTransitionHeight, Is.Zero, "Far silhouettes remain visible.");
            var cliffClearance = new System.Collections.Generic.List<float>();
            var previousCliffTriangles = int.MaxValue;
            for (int level = 0; level < lods.Length; level++)
            {
                var cliff = decor.Find("MeadowCliff_LOD" + level).GetComponent<MeshRenderer>();
                Assert.That(lods[level].renderers, Does.Contain(cliff));
                Assert.That(cliff.sharedMaterial.GetTag("RenderType", false), Is.EqualTo("Opaque"));
                Assert.That(cliff.sharedMaterial.GetFloat("_Surface"), Is.Zero);
                Assert.That(cliff.sharedMaterial.GetFloat("_ZWrite"), Is.EqualTo(1f));
                Assert.That(cliff.sharedMaterial.GetFloat("_Cull"), Is.EqualTo((float)UnityEngine.Rendering.CullMode.Back));
                var cliffFilter = cliff.GetComponent<MeshFilter>();
                var cliffMesh = cliffFilter.sharedMesh;
                Assert.That(cliffMesh.triangles.Length, Is.LessThan(previousCliffTriangles));
                previousCliffTriangles = cliffMesh.triangles.Length;
                AssertCliffExterior(cliffMesh, level, meadow);
                cliffClearance.Add(MeasureCliffSurfacePenetration(cliffFilter, floor, meadow, "Cliff LOD" + level));
            }
            var edgeFilter = decor.Find("MeadowEdge").GetComponent<MeshFilter>();
            cliffClearance.Add(MeasureCliffSurfacePenetration(edgeFilter, floor, meadow, "Cliff perimeter seam"));
            Assert.That(cliffClearance, Has.All.LessThanOrEqualTo(-Tolerance), "Cliff geometry must stay below the playable surface.");
            AssertCliffPerimeter(decor, edgeFilter.sharedMesh, meadow, lods.Length);
            foreach (var name in new[] { "MeadowWaterfall", "MeadowCascade" })
            {
                var near = decor.Find(name).GetComponent<MeshFilter>();
                var mid = decor.Find(name + "_Medium").GetComponent<MeshFilter>();
                var far = decor.Find(name + "_Far").GetComponent<MeshFilter>();
                Assert.That(lods[0].renderers, Does.Contain(near.GetComponent<MeshRenderer>()));
                Assert.That(lods[1].renderers, Does.Contain(mid.GetComponent<MeshRenderer>()));
                Assert.That(lods[2].renderers, Does.Contain(far.GetComponent<MeshRenderer>()));
                Assert.That(near.sharedMesh.uv2.Any(uv => uv.x == 2), Is.True, "Near mist");
                Assert.That(mid.sharedMesh.uv2.Any(uv => uv.x == 1), Is.True, "Medium foam");
                Assert.That(mid.sharedMesh.uv2.All(uv => uv.x < 2), Is.True, "No mist in medium LOD");
                Assert.That(far.sharedMesh.uv2.All(uv => uv.x == 0), Is.True, "Far ribbon only");
                Assert.That(mid.sharedMesh.vertexCount, Is.LessThan(near.sharedMesh.vertexCount));
                Assert.That(far.sharedMesh.vertexCount, Is.LessThan(mid.sharedMesh.vertexCount));
            }
            Assert.That(decor.Find("MeadowWaterfall_Far").GetComponent<MeshFilter>().sharedMesh.vertexCount,
                Is.LessThan(decor.Find("MeadowWaterfall").GetComponent<MeshFilter>().sharedMesh.vertexCount));
            var duplicate = new GameObject("Meadow Rebuild", typeof(MeshRenderer), typeof(MeshFilter), typeof(ArenaTerrainSurface));
            var regenerated = duplicate.transform.Find("StarterMeadowDecor");
            Assert.That(regenerated, Is.Not.Null);
            var regeneratedWater = regenerated.Find("MeadowWaterfall").GetComponent<MeshRenderer>().sharedMaterial;
            var regeneratedMesh = regenerated.Find("MeadowWaterfall").GetComponent<MeshFilter>().sharedMesh;
            var ownedMeshes = regenerated.GetComponentsInChildren<MeshFilter>()
                .Where(m => !m.name.StartsWith("MeadowCliff_LOD") && m.name != "MeadowEdge").Select(m => m.sharedMesh).ToArray();
            try
            {
                foreach (var filter in decor.GetComponentsInChildren<MeshFilter>())
                {
                    Assert.That(filter.sharedMesh.bounds.size.sqrMagnitude, Is.GreaterThan(0));
                    Assert.That(filter.sharedMesh.uv.Length, Is.EqualTo(filter.sharedMesh.vertexCount));
                    var copy = regenerated.Find(filter.name).GetComponent<MeshFilter>().sharedMesh;
                    CollectionAssert.AreEqual(filter.sharedMesh.vertices, copy.vertices);
                    CollectionAssert.AreEqual(filter.sharedMesh.triangles, copy.triangles);
                }
            }
            finally { UnityEngine.Object.Destroy(duplicate); }
            yield return null;
            Assert.That(regeneratedWater == null && regeneratedMesh == null, Is.True, "Removing terrain releases waterfall resources.");
            Assert.That(ownedMeshes.All(meshPart => meshPart == null), Is.True, "Owned waterfall LOD meshes are released.");
            Assert.That(decor.Find("MeadowCliff_LOD0").GetComponent<MeshFilter>().sharedMesh, Is.Not.Null, "Imported mesh stays valid.");
        }

        private static void AssertCliffExterior(Mesh mesh, int level, ArenaTerrain.IslandShape meadow)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            Assert.That(mesh.uv.Length, Is.EqualTo(vertices.Length));
            Assert.That(mesh.normals.Length, Is.EqualTo(vertices.Length));
            foreach (float fraction in new[] { .20f, .40f, .60f, .80f, .92f })
            {
                float height = Mathf.Lerp(mesh.bounds.min.y, mesh.bounds.max.y, fraction);
                for (int sample = 0; sample < 48; sample++)
                {
                    float angle = sample * 2f * Mathf.PI / 48f;
                    var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    var origin = outward * 18f + Vector3.up * height;
                    Assert.That(HasCliffFrontFace(vertices, triangles, origin, -outward), Is.True,
                        $"Cliff LOD{level} is open at height {height:F2}, direction {sample}/48.");
                }
            }
            foreach (float fraction in new[] { .35f, .70f })
            {
                for (int sample = 0; sample < 48; sample++)
                {
                    float angle = sample * 2f * Mathf.PI / 48f;
                    float radius = (float)meadow.RadiusAt(angle) * fraction;
                    var origin = new Vector3(Mathf.Cos(angle) * radius, -18f, Mathf.Sin(angle) * radius);
                    Assert.That(HasCliffFrontFace(vertices, triangles, origin, Vector3.up), Is.True,
                        $"Cliff LOD{level} underside is open at radius {fraction:F2}, direction {sample}/48.");
                }
            }
        }

        private static float MeasureCliffSurfacePenetration(MeshFilter filter, MeshCollider terrain,
            ArenaTerrain.IslandShape meadow, string label)
        {
            var mesh = filter.sharedMesh;
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = filter.transform.TransformPoint(vertices[i]);
            var triangles = mesh.triangles;
            float maximum = float.NegativeInfinity;
            var worst = Vector3.zero;
            int violations = 0;
            int samples = 0;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = vertices[triangles[i]];
                var b = vertices[triangles[i + 1]];
                var c = vertices[triangles[i + 2]];
                // The meadow wave has an absolute amplitude bound.
                if (Mathf.Max(a.y, Mathf.Max(b.y, c.y)) < -ArenaTerrain.Amplitude - Tolerance) continue;
                float span = Mathf.Max(Vector3.Distance(a, b), Mathf.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                int steps = Mathf.Max(1, Mathf.CeilToInt(span / .20f));
                for (int j = 0; j <= steps; j++)
                for (int k = 0; k <= steps - j; k++)
                {
                    var point = a + (b - a) * (j / (float)steps) + (c - a) * (k / (float)steps);
                    if (!meadow.Contains(point.x, point.z)) continue;
                    float surface = (float)meadow.HeightAt(point.x, point.z);
                    if (terrain.Raycast(new Ray(new Vector3(point.x, 3f, point.z), Vector3.down), out var hit, 4f))
                        surface = Mathf.Min(surface, hit.point.y);
                    float penetration = point.y - surface;
                    samples++;
                    if (penetration > -Tolerance) violations++;
                    if (penetration > maximum) { maximum = penetration; worst = point; }
                }
            }
            Debug.Log($"{label}: {violations}/{samples} surface violations, max {maximum:F5}m at {worst}.");
            return maximum;
        }

        private static void AssertCliffPerimeter(Transform decor, Mesh edge, ArenaTerrain.IslandShape meadow, int levels)
        {
            var edgeVertices = edge.vertices;
            var edgeTriangles = edge.triangles;
            for (int level = 0; level < levels; level++)
            {
                var cliff = decor.Find("MeadowCliff_LOD" + level).GetComponent<MeshFilter>().sharedMesh;
                var vertices = cliff.vertices;
                var triangles = cliff.triangles;
                for (int sample = 0; sample < meadow.AngularSegments; sample++)
                {
                    float angle = sample * 2f * Mathf.PI / meadow.AngularSegments;
                    float radius = (float)meadow.RadiusAt(angle);
                    var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    var boundary = outward * radius;
                    float height = (float)meadow.HeightAt(boundary.x, boundary.z) - .08f;
                    var origin = outward * 18f + Vector3.up * height;
                    float distance = 18f - radius + .40f;
                    Assert.That(HasCliffFrontFace(edgeVertices, edgeTriangles, origin, -outward, distance)
                        || HasCliffFrontFace(vertices, triangles, origin, -outward, distance), Is.True,
                        $"Cliff LOD{level} perimeter is open at direction {sample}/{meadow.AngularSegments}.");
                }
            }
        }

        private static bool HasCliffFrontFace(Vector3[] vertices, int[] triangles, Vector3 origin, Vector3 direction,
            float maxDistance = 18f)
        {
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = vertices[triangles[i]];
                var edge1 = vertices[triangles[i + 1]] - a;
                var edge2 = vertices[triangles[i + 2]] - a;
                var p = Vector3.Cross(direction, edge2);
                float det = Vector3.Dot(edge1, p);
                // Cull back faces and require an intersection before reaching the island center.
                if (det <= 1e-7f) continue;
                var t = origin - a;
                float u = Vector3.Dot(t, p) / det;
                if (u < 0f || u > 1f) continue;
                var q = Vector3.Cross(t, edge1);
                float v = Vector3.Dot(direction, q) / det;
                if (v < 0f || u + v > 1f) continue;
                float distance = Vector3.Dot(edge2, q) / det;
                if (distance > 0f && distance < maxDistance) return true;
            }
            return false;
        }

        [Test]
        public void StarterMeadow_MaxSprintJumpFallsShortInBothDirections()
        {
            var probe = new GameObject("Sprint jump clearance probe");
            var controller = probe.AddComponent<CharacterController>();
            controller.radius = .5f;
            controller.height = 2f;
            controller.skinWidth = .08f;
            controller.stepOffset = .3f;
            const float dt = .02f;
            const float gravity = SmallArena.Server.Simulation.ServerPlayerMovement.Gravity;
            var speed = SmallArena.Server.Simulation.ServerPlayerMovement.MoveSpeed * (float)SprintRules.SpeedMultiplier;
            var jumpHeight = SmallArena.Server.Simulation.ServerPlayerMovement.JumpHeight * (float)SprintRules.JumpHeightMultiplier;
            var takeoffVelocity = Mathf.Sqrt(2 * jumpHeight * -gravity);

            try
            {
                var meadow = ArenaTerrain.Islands[0];
                for (int i = 1; i < ArenaTerrain.Islands.Count; i++)
                {
                    var other = ArenaTerrain.Islands[i];
                    var gap = ArenaTerrain.MinimumMeshBoundaryDistance(meadow, other);
                    ArenaTerrain.MinimumBoundaryDistance(meadow, other, out var from, out var to);
                    Jump(meadow, other, from, to, gap);
                    Jump(other, meadow, to, from, gap);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(probe); }

            void Jump(ArenaTerrain.IslandShape source, ArenaTerrain.IslandShape target,
                ArenaTerrain.Point2D from, ArenaTerrain.Point2D to, double gap)
            {
                float edge = controller.radius + controller.skinWidth;
                double drop = Math.Max(0, source.MaxHeight - target.MinHeight);
                double allowed = speed * (takeoffVelocity + Math.Sqrt(takeoffVelocity*takeoffVelocity - 2*gravity*drop)) / -gravity + 2*edge;
                Assert.That(gap, Is.GreaterThan(allowed), $"{source.Relief} to {target.Relief}");
                var direction = new Vector3((float)(to.X - from.X), 0, (float)(to.Z - from.Z)).normalized;
                // Start as far out and as high as the hull can legally reach at this lip.
                var start = new Vector3((float)from.X, (float)source.HeightAt(from.X, from.Z) + 1 + .03f, (float)from.Z);
                controller.enabled = false;
                probe.transform.position = start + direction * edge;
                controller.enabled = true;
                Physics.SyncTransforms();
                float vertical = takeoffVelocity;
                bool hitDestination = false;
                for (int tick = 0; tick < 160 && probe.transform.position.y >= ArenaObstacles.FallHeight; tick++)
                {
                    vertical += gravity * dt;
                    controller.Move((direction * speed + Vector3.up * vertical) * dt);
                    var position = probe.transform.position;
                    hitDestination |= (controller.collisionFlags & CollisionFlags.Below) != 0 &&
                        target.Contains(position.x, position.z, -edge);
                }
                Assert.That(hitDestination, Is.False);
                Assert.That(probe.transform.position.y, Is.LessThan(ArenaObstacles.FallHeight));
                Debug.Log($"ENV01 jump {source.Relief} -> {target.Relief} gap={gap:F4} reach={allowed:F4} margin={gap-allowed:F4}");
            }
        }

        [Test]
        public void FloorAndObstacles_HaveGrassCliffAndTreeVisuals_WithoutExtraColliders()
        {
            var floor = Entity("Floor");
            var filter = floor.GetComponent<MeshFilter>();
            var renderer = floor.GetComponent<MeshRenderer>();
            Assert.That(filter.sharedMesh.subMeshCount, Is.EqualTo(6));
            var collisionMesh = floor.GetComponent<MeshCollider>().sharedMesh;
            Assert.That(filter.sharedMesh, Is.Not.SameAs(collisionMesh));
            CollectionAssert.AreEqual(collisionMesh.GetTriangles(0), filter.sharedMesh.GetTriangles(0),
                "The original Starter Meadow top must remain exact.");
            Assert.That(collisionMesh.GetTriangles(5).Length - filter.sharedMesh.GetTriangles(5).Length,
                Is.EqualTo(ArenaTerrain.Islands[0].AngularSegments * 9), "Only the obsolete meadow cliff is hidden.");

            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(6));
            var grassMat = renderer.sharedMaterials[0];
            var cliffMat = renderer.sharedMaterials[5];
            Assert.That(grassMat, Is.Not.Null.And.Not.SameAs(cliffMat));
            var islandColors = new System.Collections.Generic.HashSet<Color>();
            for (var i = 0; i < 5; i++)
            {
                var mat = renderer.sharedMaterials[i];
                Assert.That(mat, Is.Not.Null);
                Assert.That(mat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                Assert.That(mat.GetTexture("_BaseMap"), Is.Not.Null);
                islandColors.Add(mat.GetColor("_BaseColor"));
            }
            Assert.That(islandColors.Count, Is.EqualTo(5), "Each of the 5 islands must have a distinct visual terrain tint.");
            Assert.That(cliffMat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(grassMat.GetColor("_BaseColor"), Is.EqualTo(Color.white), "The meadow palette is baked into the paving and grass map.");
            var meadowTexture = grassMat.GetTexture("_BaseMap") as Texture2D;
            Assert.That(meadowTexture, Is.Not.Null);
            Assert.That(meadowTexture.width, Is.EqualTo(2048));
            Assert.That(meadowTexture.mipmapCount, Is.GreaterThan(1));
            Assert.That(meadowTexture.anisoLevel, Is.EqualTo(4));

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
            var vegetation = generator.transform.Find("MeadowVegetation");
            Assert.That(vegetation, Is.Not.Null);
            Assert.That(vegetation.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(vegetation.GetComponentsInChildren<MeshRenderer>().Length, Is.GreaterThan(0));

            foreach (var collider in colliders)
            {
                if (ArenaTerrain.Islands[0].Contains(collider.bounds.center.x, collider.bounds.center.z))
                {
                    var visual = collider.transform.Find("MeadowPropAI");
                    Assert.That(visual, Is.Not.Null);
                    Assert.That(visual.GetComponentsInChildren<Collider>(), Is.Empty);
                    Assert.That(collider.GetComponent<MeshRenderer>().enabled, Is.False);
                    const float uniform = 1f; // Imported meshes already have their final approved world dimensions.
                    Assert.That(Vector3.Distance(visual.lossyScale, Vector3.one * uniform), Is.LessThan(.001f));
                    var lods = visual.GetComponent<LODGroup>().GetLODs();
                    Assert.That(lods.Length, Is.EqualTo(3));
                    Assert.That(lods[2].screenRelativeTransitionHeight, Is.Zero);
                    int previousCount = int.MaxValue;
                    foreach (var lod in lods)
                    {
                        Assert.That(lod.renderers.Length, Is.EqualTo(1));
                        var part = lod.renderers[0];
                        Assert.That(part.enabled, Is.True);
                        Assert.That(part.sharedMaterials.Length, Is.EqualTo(1));
                        Assert.That(part.sharedMaterials.All(m => m.shader.name == "Universal Render Pipeline/Lit"), Is.True);
                        if (!(collider is CapsuleCollider))
                        {
                            var texture = part.sharedMaterial.GetTexture("_BaseMap") as Texture2D;
                            Assert.That(texture, Is.Not.Null);
                            Assert.That(texture.width, Is.EqualTo(2048));
                            Assert.That(texture.mipmapCount, Is.GreaterThan(1));
                            Assert.That(texture.anisoLevel, Is.EqualTo(4));
                            Assert.That(part.sharedMaterial.GetTexture("_BumpMap"), Is.Not.Null);
                        }
                        var mesh = part.GetComponent<MeshFilter>().sharedMesh;
                        Assert.That(mesh.normals.Length, Is.EqualTo(mesh.vertexCount));
                        Assert.That(mesh.uv.Length, Is.EqualTo(mesh.vertexCount));
                        Assert.That(mesh.triangles.Length, Is.LessThan(previousCount));
                        previousCount = mesh.triangles.Length;
                        Assert.That(part.bounds.min.y, Is.EqualTo(collider.bounds.min.y).Within(.08f));
                        Assert.That(part.bounds.max.y, Is.GreaterThanOrEqualTo(collider.bounds.max.y - .03f));
                    }
                    continue;
                }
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
                    var canopyRenderers = canopy.GetComponentsInChildren<MeshRenderer>().Where(puff => puff.name.StartsWith("Crown", StringComparison.Ordinal)).ToArray();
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
            Assert.That(obstacles.Length, Is.EqualTo(25));
            Assert.That(obstacles.Select(item => item.GetType()).Distinct().Count(), Is.GreaterThanOrEqualTo(2));
            // Verify dense rock cover on Island 2 (Islands[1], Đảo Dép) and Island 4 (Islands[3], Đảo Súng).
            foreach (var rockIslandIdx in new[] { 1, 3 })
            {
                var rockIsland = ArenaTerrain.Islands[rockIslandIdx];
                var onIsland = obstacles.Where(o => rockIsland.Contains(o.bounds.center.x, o.bounds.center.z)).ToArray();
                Assert.That(onIsland.Length, Is.EqualTo(7), $"Island {rockIslandIdx + 1} must have 7 dense rock cover obstacles.");
                Assert.That(onIsland.All(o => o is BoxCollider || o is SphereCollider), Is.True, $"Island {rockIslandIdx + 1} cover must be rocks (Cube/Sphere).");
            }
            for (var index = 0; index < obstacles.Length; index++)
            {
                var obstacle = obstacles[index];
                var bounds = obstacle.bounds;
                Assert.That(obstacle.enabled && !obstacle.isTrigger, Is.True);
                Assert.That(obstacle.gameObject.layer, Is.EqualTo(Layer("Environment")));
                if (ArenaTerrain.Islands[0].Contains(bounds.center.x, bounds.center.z))
                    Assert.That(obstacle.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled && r.GetComponent<MeshFilter>().sharedMesh != null), Is.True);
                else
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
        public IEnumerator OfflineFall_KillsPlayerAndRespawnsAfterFourSeconds()
        {
            var coordinator = Entity("_GameManager").GetComponent<GameManager>().OfflineCoordinator;
            coordinator.AdvanceClockForTesting(10.5);
            var player = Entity("Player");
            yield return MoveBelowFloorAndWaitForFallDeath(player);

            Assert.That(player.GetComponent<SmallArena.Server.Combat.Health>().CurrentHealth, Is.Zero);
            Assert.That(coordinator.LocalLifeState, Is.EqualTo(ParticipantLifeState.Respawning));
            Assert.That(Entity("_GameManager").GetComponent<GameManager>().CurrentState, Is.EqualTo(MatchState.Playing));
            coordinator.AdvanceClockForTesting(4.1);
            yield return null;
            Assert.That(coordinator.LocalLifeState, Is.EqualTo(ParticipantLifeState.Alive));
            Assert.That(player.GetComponent<SmallArena.Server.Combat.Health>().CurrentHealth, Is.EqualTo(10));
        }

        [UnityTest]
        public IEnumerator FallingIntoJumpGap_TriggersFallDamageAndRespawn()
        {
            var coordinator = Entity("_GameManager").GetComponent<GameManager>().OfflineCoordinator;
            coordinator.AdvanceClockForTesting(10.5);
            var player = Entity("Player");
            var controller = player.GetComponent<CharacterController>();
            var gap = ArenaTerrain.GapMidpoints[2];
            controller.enabled = false;
            player.transform.position = new Vector3((float)gap.X, 1.0f, (float)gap.Z);
            controller.enabled = true;
            Physics.SyncTransforms();
            var health = player.GetComponent<SmallArena.Server.Combat.Health>();
            var deadline = Time.realtimeSinceStartup + 5;
            while (!health.IsDead && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(health.IsDead, Is.True, "Falling into a jump gap must drop past FallHeight and kill the player.");
            Assert.That(coordinator.LocalLifeState, Is.EqualTo(ParticipantLifeState.Respawning));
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
                Assert.That(layout.Count, Is.EqualTo(25), "seed " + seed);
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
            Assert.That(counts.Count, Is.EqualTo(1));
            Assert.That(shapes.Count, Is.EqualTo(3));
            Assert.That(positions.Count, Is.GreaterThan(100));
        }

        [UnityTest]
        public IEnumerator OfflineReplay_RegeneratesLayout_AndRestoresHealthAndPlaying()
        {
            var obstacleRoot = Entity("ArenaObstacles");
            var previous = obstacleRoot.GetComponent<ArenaObstacles>().Layout.Select(item => item.Position).ToArray();
            var previousFilters = obstacleRoot.GetComponentsInChildren<MeshFilter>()
                .Where(f => f.transform.parent != null && f.transform.parent.name == "MeadowPropAI").ToArray();
            var previousModels = obstacleRoot.GetComponentsInChildren<MeshFilter>()
                .Where(f => f.transform.parent != null && f.transform.parent.name == "MeadowPropAI")
                .Select(f => f.sharedMesh).ToArray();
            Assert.That(previousModels.Length, Is.EqualTo(12));
            var referenceVertices = previousModels.ToDictionary(mesh => mesh.name, mesh => mesh.vertices);
            var referenceIndices = previousModels.ToDictionary(mesh => mesh.name, mesh => mesh.triangles);
            var coordinator = Entity("_GameManager").GetComponent<GameManager>().OfflineCoordinator;
            // Advance through all 5 stages (10s prep + stage duration each) to reach End screen.
            for (var stage = 0; stage < MatchStageRules.TotalStages; stage++)
            {
                coordinator.AdvanceClockForTesting(10.5);
                coordinator.AdvanceClockForTesting(MatchStageRules.ForStage(stage).DurationSeconds + 1.0);
            }
            yield return null;
            Assert.That(coordinator.Phase, Is.EqualTo(MatchLifecyclePhase.Ended));
            var resultHud = UnityEngine.Object.FindAnyObjectByType<SmallArena.Client.UI.MatchResultHudView>();
            Assert.That(resultHud.IsVisible, Is.True);
            resultHud.ReturnButton.onClick.Invoke();
            yield return null;
            var deadline = Time.realtimeSinceStartup + 10;
            while (SceneManager.GetSceneByPath(ScenePath) == arena && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(SceneManager.GetSceneByPath(ScenePath), Is.Not.EqualTo(arena));
            arena = SceneManager.GetSceneByPath(ScenePath);
            yield return null;
            Assert.That(Entity("_GameManager").GetComponent<GameManager>().CurrentState, Is.EqualTo(MatchState.Playing));
            Assert.That(Entity("Player").GetComponent<SmallArena.Server.Combat.Health>().CurrentHealth, Is.EqualTo(10));
            Assert.That(Entity("ArenaObstacles").GetComponent<ArenaObstacles>().Layout.Select(item => item.Position), Is.Not.EqualTo(previous));
            Assert.That(previousFilters.All(filter => filter == null), Is.True, "Scene teardown releases the old renderer objects.");
            Assert.That(previousModels.All(mesh => mesh != null), Is.True, "Imported shared meshes remain valid.");
            var replayModels = Entity("ArenaObstacles").GetComponentsInChildren<MeshFilter>()
                .Where(f => f.transform.parent != null && f.transform.parent.name == "MeadowPropAI").ToArray();
            Assert.That(replayModels.Length, Is.EqualTo(12));
            foreach (var filter in replayModels)
            {
                CollectionAssert.AreEqual(referenceVertices[filter.sharedMesh.name], filter.sharedMesh.vertices);
                CollectionAssert.AreEqual(referenceIndices[filter.sharedMesh.name], filter.sharedMesh.triangles);
            }
        }

        private IEnumerator MoveBelowFloorAndWaitForFallDeath(GameObject player)
        {
            var controller = player.GetComponent<CharacterController>();
            var gap = ArenaTerrain.GapMidpoints[2];
            controller.enabled = false;
            player.transform.position = new Vector3((float)gap.X, ArenaObstacles.FallHeight - 1, (float)gap.Z);
            controller.enabled = true;
            Physics.SyncTransforms();
            var health = player.GetComponent<SmallArena.Server.Combat.Health>();
            var deadline = Time.realtimeSinceStartup + 5;
            while (!health.IsDead && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(health.IsDead, Is.True, "Real fall/death lifecycle must complete within 5 seconds.");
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
                allowed.Add(typeof(SkinnedMeshRenderer));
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
                allowed.Add(typeof(SmallArena.Server.Combat.OfflineBotBrain));
                allowed.Add(typeof(SmallArena.Player.CombatController));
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

        [TestCase("Player")]
        [TestCase("Bot")]
        [TestCase("Bot 2")]
        [TestCase("Bot 3")]
        public void Spawn_IsInsideActiveIsland_AndSupportedByFloor(string name)
        {
            var entity = Entity(name);
            var pos = entity.transform.position;
            Assert.That(ArenaTerrain.Islands[0].Contains(pos.x, pos.z, 0.5), Is.True,
                $"{name} spawned at ({pos.x:F2},{pos.z:F2}) outside Island 1.");
            var bounds = BoundsOf(name);
            var expectedSurfaceY = (float)ArenaTerrain.Height(pos.x, pos.z);
            Assert.That(bounds.min.y, Is.EqualTo(expectedSurfaceY).Within(0.25f));
            Assert.That(Physics.Raycast(new Vector3(bounds.center.x, bounds.min.y + 0.35f, bounds.center.z),
                Vector3.down, out var hit, 0.7f, LayerMask.GetMask("Environment"), QueryTriggerInteraction.Ignore), Is.True);
            Assert.That(hit.collider.gameObject.name, Is.EqualTo("Floor"));
        }

        [Test]
        public void Spawns_DoNotOverlapEachOtherOrArenaGeometry()
        {
            var names = new[] { "Player", "Bot", "Bot 2", "Bot 3" };
            var barriers = ObstacleColliders();
            var seed = Entity("ArenaObstacles").GetComponent<ArenaObstacles>().ObstacleSeed;
            Debug.Log($"SPAWN_LAYOUT obstacleSeed={seed}");
            for (var first = 0; first < names.Length; first++)
            {
                for (var second = first + 1; second < names.Length; second++)
                    Assert.That(BoundsOf(names[first]).Intersects(BoundsOf(names[second])), Is.False,
                        $"{names[first]} and {names[second]} must not overlap.");
                foreach (var barrier in barriers)
                    Assert.That(BoundsOf(names[first]).Intersects(barrier.bounds), Is.False, $"{names[first]} / {barrier.name}; obstacleSeed={seed}; spawn={BoundsOf(names[first])}; obstacle={barrier.bounds}");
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
