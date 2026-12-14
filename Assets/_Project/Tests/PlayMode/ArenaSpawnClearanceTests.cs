using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class ArenaSpawnClearanceTests
    {
        private ArenaObstacles arena;
        private static readonly FieldInfo OfflineLayout=typeof(ArenaObstacles).GetField("offlineLayout",BindingFlags.Instance|BindingFlags.NonPublic);
        private static readonly MethodInfo Render=typeof(ArenaObstacles).GetMethod("RenderLayout",BindingFlags.Instance|BindingFlags.NonPublic);
        [UnitySetUp] public IEnumerator Load()
        {
            yield return SceneManager.LoadSceneAsync("Arena_MVP"); yield return null;
            arena=Object.FindAnyObjectByType<ArenaObstacles>();
        }
        [UnityTearDown] public IEnumerator Unload()
        {
            var cleanup=SceneManager.CreateScene("Spawn Clearance Cleanup"); SceneManager.SetActiveScene(cleanup);
            yield return SceneManager.UnloadSceneAsync("Arena_MVP");
        }
        private void Display(List<ArenaObstacle> layout)
        { OfflineLayout.SetValue(arena,layout); Render.Invoke(arena,null); }
        [TestCase(PrimitiveType.Capsule)]
        [TestCase(PrimitiveType.Sphere)]
        public void CapsuleQueryCanMissReservedBoxCorners_ButClearanceRejectsThem(PrimitiveType shape)
        {
            Display(new List<ArenaObstacle>{new ArenaObstacle{Shape=shape,Position=new Vector3(.9f,1,.9f),Size=shape==PrimitiveType.Capsule?new Vector3(1,2,1):Vector3.one}});
            var point=new Vector3(0,1.04f,0); var clearance=new Bounds(point,new Vector3(1,2,1));
            var collider=arena.GetComponentsInChildren<Collider>().Single();
            Assert.That(clearance.Intersects(collider.bounds),Is.True);
            Assert.That(Physics.OverlapCapsule(point+Vector3.up*.5f,point-Vector3.up*.5f,.5f,1<<6,QueryTriggerInteraction.Ignore).Any(c=>c==collider),Is.False);
            Assert.That(arena.BlocksSpawnClearance(clearance),Is.True,"Keep the reserved box, even when rounded physical shapes do not penetrate.");
        }
        [TestCase(PrimitiveType.Cube)] [TestCase(PrimitiveType.Sphere)] [TestCase(PrimitiveType.Capsule)]
        public void ClearanceUsesRealWorldBounds_AfterRotationAndNonUniformScale(PrimitiveType shape)
        {
            Display(new List<ArenaObstacle>{new ArenaObstacle{Shape=shape,Position=new Vector3(0,2,0),Size=new Vector3(2,4,2)}});
            var collider=arena.GetComponentsInChildren<Collider>().Single();
            collider.transform.rotation=Quaternion.Euler(15,35,20); collider.transform.localScale=Vector3.Scale(collider.transform.localScale,new Vector3(1.7f,.8f,1.2f));
            Physics.SyncTransforms();
            Assert.That(arena.BlocksSpawnClearance(new Bounds(collider.bounds.center,Vector3.one*.1f)),Is.True);
            Assert.That(arena.BlocksSpawnClearance(new Bounds(collider.bounds.max+Vector3.one*3,Vector3.one)),Is.False);
            var previousCenter=collider.bounds.center;
            Display(new List<ArenaObstacle>());
            Assert.That(arena.BlocksSpawnClearance(new Bounds(previousCenter,Vector3.one*.1f)),Is.False,"Retired colliders must not survive a layout rebuild.");
        }
        [Test] public void ExhaustedGenerationFailsBoundedly_WithoutReturningUnsafePartialLayout()
        {
            Assert.Throws<InvalidOperationException>(()=>ArenaObstacles.CreateLayout(42,arena.FloorCollider.bounds,
                new[]{new Bounds(Vector3.zero,new Vector3(1000,1000,1000))}));
        }
        [UnityTest] public IEnumerator ExplicitSeedsZeroThroughNinetyNine_ReserveAllConfiguredAndLiveSpawns()
        {
            var reservations=arena.ReservedBounds.Concat(Object.FindObjectsByType<CharacterController>().Select(c=>c.bounds)).ToArray();
            for(var seed=0;seed<100;seed++)
            {
                var layout=ArenaObstacles.CreateLayout(seed,arena.FloorCollider.bounds,reservations);
                var again=ArenaObstacles.CreateLayout(seed,arena.FloorCollider.bounds,reservations);
                Assert.That(again.Select(o=>o.Position),Is.EqualTo(layout.Select(o=>o.Position)),"deterministic seed "+seed);
                Display(layout);
                foreach(var obstacle in arena.GetComponentsInChildren<Collider>())
                    foreach(var spawn in reservations)
                        Assert.That(spawn.Intersects(obstacle.bounds),Is.False,$"seed={seed} shape={obstacle.name} spawn={spawn} actual={obstacle.bounds}");
                foreach(var spawn in reservations) Assert.That(arena.BlocksSpawnClearance(spawn),Is.False,"seed="+seed);
                Debug.Log($"SPAWN_SEED_SWEEP seed={seed} count={layout.Count} PASS");
                yield return null;
            }
        }
        [UnityTest] public IEnumerator ThirtyIndependentSceneLoads_KeepEveryActorAndMarkerClear()
        {
            for(var run=0;run<30;run++)
            {
                if(run>0) { yield return SceneManager.LoadSceneAsync("Arena_MVP"); yield return null; arena=Object.FindAnyObjectByType<ArenaObstacles>(); }
                Physics.SyncTransforms();
                var actors=Object.FindObjectsByType<CharacterController>();
                var obstacles=arena.GetComponentsInChildren<Collider>();
                Assert.That(actors.Length,Is.EqualTo(4)); Assert.That(obstacles.Length,Is.InRange(25,28));
                foreach(var actor in actors)
                {
                    Assert.That(arena.BlocksSpawnClearance(actor.bounds),Is.False,$"reload={run} seed={arena.ObstacleSeed} actor={actor.name}");
                    foreach(var obstacle in obstacles)
                        Assert.That(actor.bounds.Intersects(obstacle.bounds),Is.False,$"reload={run} seed={arena.ObstacleSeed} actor={actor.name} obstacle={obstacle.name}");
                }
                foreach(var reserved in arena.ReservedBounds)
                    foreach(var obstacle in obstacles) Assert.That(reserved.Intersects(obstacle.bounds),Is.False,$"reload={run} seed={arena.ObstacleSeed} reserved={reserved}");
                Debug.Log($"SPAWN_RELOAD run={run} obstacleSeed={arena.ObstacleSeed} PASS");
            }
        }
    }
}
