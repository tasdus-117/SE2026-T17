using System.Collections.Generic;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using SmallArena.Networking.Verification;
using UnityEngine;

namespace SmallArena.Tests.PlayMode
{
    // Injected into an isolated native verification run, never into production Assets or players.
    public sealed class FourPlayerTerrainFixtureTests
    {
        private GameObject ground, actor;
        private MeshCollider floor;
        private CharacterController shape;
        private Mesh mesh;
        [SetUp] public void SetUp()
        {
            ground = new GameObject("QA actual five-island floor"); ground.layer = 6;
            floor = ground.AddComponent<MeshCollider>(); mesh = ArenaTerrainSurface.BuildMesh(); floor.sharedMesh = mesh;
            actor = new GameObject("QA capsule"); actor.layer = 7; actor.transform.position = new Vector3(100, 20, 100);
            shape = actor.AddComponent<CharacterController>(); shape.height = 2; shape.radius = .5f; shape.center = Vector3.zero;
            Physics.SyncTransforms();
        }
        [TearDown] public void TearDown()
        { Object.DestroyImmediate(actor); Object.DestroyImmediate(ground); Object.DestroyImmediate(mesh); }

        [Test] public void LegacyAabbGridIncludesVoidAndUsesIncorrectFloorHeight()
        {
            var bounds = floor.bounds; var unsupported = 0; var floating = 0;
            for (var x = 0; x < 7; x++) for (var z = 0; z < 7; z++)
            {
                var p = new Vector3(bounds.min.x + 2 + x * (bounds.size.x - 4) / 6,
                    bounds.max.y + 1.04f, bounds.min.z + 2 + z * (bounds.size.z - 4) / 6);
                if (!floor.Raycast(new Ray(p, Vector3.down), out var hit, 20)) unsupported++;
                else if (p.y - 1.04f - hit.point.y > .15f) floating++;
            }
            TestContext.WriteLine($"Legacy49points: unsupported={unsupported}, floating={floating}, globalFloorTop={bounds.max.y}");
            Assert.That(unsupported, Is.GreaterThan(0)); Assert.That(floating, Is.GreaterThan(0));
        }
        private List<Vector3> Supported()
        {
            var points = new List<Vector3>();
            foreach (var island in ArenaTerrain.Islands)
            {
                var count = 0;
                for (var x = (float)island.MinX + 1; x < island.MaxX - 1; x += 1)
                    for (var z = (float)island.MinZ + 1; z < island.MaxZ - 1; z += 1)
                        if (FourPlayerHarnessBridge.TryGroundedPosition(floor, shape, new Vector3(x, 0, z), out var p))
                        { points.Add(p); count++; }
                TestContext.WriteLine($"{island.Relief}: supportedCapsules={count}");
                Assert.That(count, Is.GreaterThan(0), island.Relief.ToString());
            }
            return points;
        }
        [Test] public void EveryAcceptedCapsuleHasNineRealFloorSupportRays_OnAllFiveIslands()
        {
            foreach (var p in Supported())
                for (var x = -1; x <= 1; x++) for (var z = -1; z <= 1; z++)
                {
                    Assert.That(floor.Raycast(new Ray(new Vector3(p.x + x * .5f, 5, p.z + z * .5f), Vector3.down), out var hit, 15), Is.True);
                    Assert.That(hit.normal.y, Is.GreaterThanOrEqualTo(.9f));
                    Assert.That(p.y - 1 - hit.point.y, Is.InRange(.039f, .191f));
                }
        }
        [Test] public void OpenGapsAndOrganicBoundingCornersAreRejected()
        {
            foreach (var gap in ArenaTerrain.GapMidpoints)
                Assert.That(FourPlayerHarnessBridge.TryGroundedPosition(floor, shape, new Vector3((float)gap.X, 0, (float)gap.Z), out _), Is.False);
            foreach (var island in ArenaTerrain.Islands)
                Assert.That(FourPlayerHarnessBridge.TryGroundedPosition(floor, shape, new Vector3((float)island.MinX + .1f, 0, (float)island.MinZ + .1f), out _), Is.False);
        }
        [Test] public void ActualObstacleOrOtherPlayerBlocksCapsule_AndClearRestoresIt()
        {
            var point = Supported()[0]; var obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                obstacle.layer = 6; obstacle.transform.position = point; obstacle.transform.localScale = Vector3.one;
                Physics.SyncTransforms();
                Assert.That(FourPlayerHarnessBridge.TryGroundedPosition(floor, shape, point, out _), Is.False);
                obstacle.layer = 7; Physics.SyncTransforms();
                Assert.That(FourPlayerHarnessBridge.TryGroundedPosition(floor, shape, point, out _), Is.False);
                obstacle.SetActive(false); Physics.SyncTransforms();
                Assert.That(FourPlayerHarnessBridge.TryGroundedPosition(floor, shape, point, out _), Is.True);
            }
            finally { Object.DestroyImmediate(obstacle); }
        }
    }
}
