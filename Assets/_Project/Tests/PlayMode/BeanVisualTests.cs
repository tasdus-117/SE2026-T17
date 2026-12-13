#if UNITY_EDITOR
using NUnit.Framework;
using System.Collections;
using SmallArena.Client.Presentation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Rendering;

namespace SmallArena.Tests.PlayMode
{
    public sealed class BeanVisualTests
    {
        [UnityTest] public IEnumerator ReplicaAtControllerSkinHeight_DoesNotKeepAirLegsOnTheFloor()
        {
            var floor=GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer=6;
            floor.transform.position=new Vector3(0,-.5f,0);floor.transform.localScale=new Vector3(16,1,16);
            // The player trace measures the old probe just beyond 0.19m at an 8cm skin gap.
            var actor=new GameObject("Replica at real server skin height");actor.transform.position=new Vector3(-3.3f,1,-3.2f);
            var controller=actor.AddComponent<CharacterController>();controller.height=2;controller.radius=.5f;controller.enabled=false;
            var model=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"),actor.transform);
            var savedDelta=Time.captureDeltaTime;Time.captureDeltaTime=1f/60;
            try
            {
                Physics.SyncTransforms();for(var i=0;i<12;i++)yield return null;
                actor.transform.position+=Vector3.up*.5f;Physics.SyncTransforms();
                for(var i=0;i<12;i++)yield return null;
                actor.transform.position=new Vector3(-3.3f,1.0801f,-3.2f);Physics.SyncTransforms();
                var hit=Physics.SphereCast(actor.transform.position+Vector3.down*.77f,.12f,Vector3.down,out var support,1,1<<6,QueryTriggerInteraction.Ignore);
                Debug.Log($"REPLICA probe={hit} distance={support.distance:R} rootY={actor.transform.position.y:R} skin={controller.skinWidth:R}");
                for(var i=0;i<60;i++)yield return null;
                Assert.That(model.transform.Find("Foot0").localPosition.y,Is.EqualTo(-.87f).Within(.01f),"The replicated 8cm controller skin gap must not retain air legs.");
                Assert.That(controller.enabled,Is.False);
            }
            finally{Time.captureDeltaTime=savedDelta;Object.Destroy(actor);Object.Destroy(floor);}
        }

        [UnityTest] public IEnumerator EightHeadings_FollowObservedMotion_KeepOfficialPoseAndStopHeading()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(100, 1, 100);
            var actor = GameObject.CreatePrimitive(PrimitiveType.Capsule); actor.transform.position = new Vector3(1000, 1, 1000);
            actor.SetActive(false);
            actor.GetComponent<Collider>().enabled = false;
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            // Match the actual Player/Bot override, not the standalone preview orientation.
            model.transform.localRotation = Quaternion.Euler(0, 180, 0);
            actor.SetActive(true);
            var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            var directions = new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right,
                new Vector3(1,0,1).normalized, new Vector3(-1,0,-1).normalized,
                new Vector3(-1,0,1).normalized, new Vector3(1,0,-1).normalized };
            try
            {
                Physics.SyncTransforms(); yield return null;
                foreach (var direction in directions)
                {
                    var start = actor.transform.position;
                    for (var i = 0; i < 30; i++)
                    {
                        actor.transform.position += direction * (5f / 60); Physics.SyncTransforms(); yield return null;
                        if (i >= 11)
                            Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(model.transform.forward, Vector3.up), direction),
                                Is.LessThan(15), "Visual must turn promptly without rotating the official actor.");
                    }
                    Debug.Log($"BEAN direction={direction} displacement={actor.transform.position-start} actorForward={actor.transform.forward} visualForward={model.transform.forward}");
                    Assert.That(Vector3.Dot(actor.transform.position - start, direction), Is.GreaterThan(2.4f));
                    Assert.That(actor.transform.rotation, Is.EqualTo(Quaternion.identity));
                    for (var i = 0; i < 60; i++) yield return null;
                    Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(model.transform.forward, Vector3.up), direction), Is.LessThan(5));
                    Assert.That(actor.GetComponent<Collider>().enabled, Is.False);
                }
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest] public IEnumerator SlowMovement_StopJitterAndTeleport_KeepValidFacingAndRestHistory()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var actor = new GameObject("Slow observed actor"); actor.transform.position = new Vector3(1000, 1, 1000);
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms(); yield return null;
                for (var i = 0; i < 60; i++)
                { actor.transform.position += Vector3.left * (.3f / 60); Physics.SyncTransforms(); yield return null; }
                Assert.That(Vector3.Angle(model.transform.forward, Vector3.left), Is.LessThan(5));
                for (var i = 0; i < 90; i++)
                {
                    actor.transform.position += Vector3.right * (i % 2 == 0 ? .0003f : -.0003f);
                    Physics.SyncTransforms(); yield return null;
                    Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(model.transform.forward, Vector3.up), Vector3.left), Is.LessThan(5));
                }
                actor.transform.position += Vector3.right * 5; Physics.SyncTransforms(); yield return null;
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(model.transform.forward, Vector3.up), Vector3.left), Is.LessThan(5), "Teleport must preserve the last observed heading without a rest-yaw flash.");
                Assert.That(model.transform.Find("Foot0").localPosition, Is.EqualTo(new Vector3(-.22f, -.87f, .06f)), "Teleport cannot advance a step.");
                Assert.That(model.transform.localScale, Is.EqualTo(Vector3.one));
                yield return null;
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(model.transform.forward, Vector3.up), Vector3.left), Is.LessThan(5), "The frame following teleport cannot invent a turn either.");
                var visual = model.GetComponent<BeanVisual>(); visual.enabled = false; visual.enabled = true;
                yield return null; visual.enabled = false;
                Assert.That(model.transform.Find("Arm0").localPosition, Is.EqualTo(new Vector3(-.52f, -.16f, 0)));
                Assert.That(Vector3.Angle(model.transform.forward, Vector3.left), Is.LessThan(5));
                Assert.That(Vector3.Angle(model.transform.up, Vector3.up), Is.LessThan(.01f));
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest] public IEnumerator Slipper_FollowsGripButKeepsOfficialMeleeHeadingDuringFreeMovement()
        {
            var actor = new GameObject("Slipper-equipped offline actor"); actor.transform.position = new Vector3(1000, 1, 1000);
            var combat = actor.AddComponent<SmallArena.Player.CombatController>();
            combat.SetGameplayAllowed(true);
            Assert.That(combat.TryApplyPickup(SmallArena.Domain.CombatPickupKind.DamageBuff), Is.True);
            Assert.That(combat.EquippedKind, Is.EqualTo(SmallArena.Domain.WeaponKind.Slipper));
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            var muzzle = new GameObject("ShotMuzzle").transform; muzzle.SetParent(actor.transform, false); muzzle.localPosition = new Vector3(0, .25f, 0);
            var socket = model.transform.Find("WeaponSocket"); var arm = model.transform.Find("Arm0");
            var restGrip = socket.localPosition - (arm.localPosition - arm.localRotation * Vector3.up * arm.localScale.y * .5f);
            var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms(); yield return null;
                for (var i = 0; i < 90; i++)
                {
                    actor.transform.position += Vector3.left * (5f / 60); Physics.SyncTransforms(); yield return null;
                    Assert.That(model.GetComponent<BeanVisual>().WeaponVisible, Is.True);
                    Assert.That(Vector3.Angle(socket.forward, Vector3.forward), Is.LessThan(.1f));
                    var grip = socket.localPosition - (arm.localPosition - arm.localRotation * Vector3.up * arm.localScale.y * .5f);
                    Assert.That(Vector3.Distance(grip, restGrip), Is.LessThan(.001f));
                    Assert.That(muzzle.localPosition, Is.EqualTo(new Vector3(0, .25f, 0)));
                    Assert.That(muzzle.rotation, Is.EqualTo(Quaternion.identity));
                    Assert.That(actor.transform.rotation, Is.EqualTo(Quaternion.identity));
                }
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(model.transform.forward, Vector3.up), Vector3.left), Is.LessThan(5));
                actor.transform.position += Vector3.right * 5; Physics.SyncTransforms(); yield return null;
                Assert.That(Vector3.Angle(socket.forward, Vector3.forward), Is.LessThan(.1f), "A buffed teleport cannot flash the decorative weapon sideways.");
                yield return null;
                Assert.That(Vector3.Angle(socket.forward, Vector3.forward), Is.LessThan(.1f));
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest] public IEnumerator WalkingArms_RotateAtShoulders_AndOpposeSameSideFoot()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var actor = new GameObject("Observed gait"); actor.transform.position = new Vector3(1000, 1, 1000);
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            var arm = model.transform.Find("Arm0"); var foot = model.transform.Find("Foot0");
            var upper = Vector3.up * arm.localScale.y * .5f;
            var shoulder = arm.localPosition + arm.localRotation * upper;
            var restHandZ = (arm.localPosition - arm.localRotation * upper).z;
            var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms(); yield return null;
                var oppositeSamples = 0;
                for (var i = 0; i < 90; i++)
                {
                    actor.transform.position += Vector3.forward * (5f / 60); Physics.SyncTransforms(); yield return null;
                    if (i < 20) continue;
                    var attached = arm.localPosition + arm.localRotation * upper;
                    Assert.That(Vector3.Distance(attached, shoulder), Is.LessThan(.02f), "Arm must swing around its shoulder, not ellipsoid center.");
                    var handZ = (arm.localPosition - arm.localRotation * upper).z - restHandZ;
                    var footZ = foot.localPosition.z - .06f;
                    if (Mathf.Abs(footZ) > .03f) { Assert.That(handZ * footZ, Is.LessThan(0), "Same-side hand and foot must travel in opposite directions."); oppositeSamples++; }
                }
                Assert.That(oppositeSamples, Is.GreaterThan(20));
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest] public IEnumerator Feet_AlternateSwingAndKeepStanceFootNearItsWorldPlant()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var actor = new GameObject("Planted stride"); actor.transform.position = new Vector3(1000, 1, 1000);
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            var left = model.transform.Find("Foot0"); var right = model.transform.Find("Foot1");
            var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms(); yield return null;
                var leftRaised = false; var rightRaised = false; var plant = Vector3.zero;
                for (var i = 0; i < 90; i++)
                {
                    actor.transform.position += Vector3.forward * (.05f); Physics.SyncTransforms(); yield return null;
                    if (i > 20)
                    {
                        leftRaised |= left.localPosition.y > -.8f && right.localPosition.y < -.85f;
                        rightRaised |= right.localPosition.y > -.8f && left.localPosition.y < -.85f;
                    }
                    // Warmed up, left foot is in the middle of stance at 2.45–2.65m.
                    if (i == 48) plant = left.position;
                    if (i == 52)
                        Assert.That(new Vector2(left.position.x-plant.x,left.position.z-plant.z).magnitude, Is.LessThan(.07f), "Stance must cancel most of 20cm of root travel.");
                }
                Assert.That(leftRaised && rightRaised, Is.True, "Both feet must take turns lifting while their partner stays down.");
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest] public IEnumerator ActiveControllerLandingOnActorLayer_LeavesAirPose()
        {
            var support = GameObject.CreatePrimitive(PrimitiveType.Cube); support.layer = 6;
            support.transform.position = new Vector3(1000, -.5f, 1000); support.transform.localScale = new Vector3(20, 1, 20);
            var actor = new GameObject("Active character"); var controller = actor.AddComponent<CharacterController>();
            controller.height = 2; controller.radius = .5f; actor.transform.position = new Vector3(1000, 1.02f, 1000);
            var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
            var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms();
                for(var i=0;i<8;i++){controller.Move(Vector3.down * .04f);yield return null;}
                Assert.That(controller.isGrounded, Is.True);
                // Start on Environment, then land on Bot support as in the observed game trace.
                support.layer = 8; Physics.SyncTransforms();
                for(var i=0;i<18;i++){controller.Move(Vector3.up * .06f);yield return null;}
                for(var i=0;i<32;i++){controller.Move(Vector3.down * .06f);yield return null;}
                Assert.That(controller.isGrounded, Is.True);
                for(var i=0;i<40;i++){controller.Move(Vector3.down * .04f);yield return null;}
                Assert.That(model.transform.Find("Foot0").localPosition.y, Is.EqualTo(-.87f).Within(.01f), "A real grounded controller must not retain tucked air legs on Bot/player support.");
            }
            finally {Time.captureDeltaTime=savedDelta;Object.Destroy(actor);Object.Destroy(support);}
        }

        [Test] public void AuthoredMotionParameters_AreInitializedOnTheSpawnedVisualAsset()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
            var data = new SerializedObject(prefab.GetComponent<BeanVisual>());
            Assert.That(data.FindProperty("walkSway").floatValue, Is.InRange(5, 8), "Saved/imported prefab must carry its approved waddle settings.");
            Assert.That(data.FindProperty("strideLength").floatValue, Is.GreaterThan(.5f));
            Assert.That(data.FindProperty("idleSeconds").floatValue, Is.GreaterThanOrEqualTo(1));
        }

        [UnityTest] public IEnumerator JumpApexLandingAndTeleport_UseSupportWithDisabledReplicaCollider()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var actor = GameObject.CreatePrimitive(PrimitiveType.Capsule); actor.transform.position = new Vector3(1000, 1, 1000);
            actor.GetComponent<Collider>().enabled = false;
            var visual = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform).GetComponent<BeanVisual>();
            var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms(); for (var i = 0; i < 12; i++) yield return null;
                var stretched = false;
                for (var i = 1; i <= 21; i++)
                {
                    actor.transform.position = new Vector3(1000, 1 + 1.2f * Mathf.Sin(i / 42f * Mathf.PI), 1000);
                    Physics.SyncTransforms(); yield return null; stretched |= visual.transform.localScale.y > 1.025f;
                }
                Assert.That(stretched, Is.True, "Rising visual must stretch from observed motion.");
                for (var i = 0; i < 12; i++) { yield return null; Assert.That(visual.transform.localScale.y, Is.GreaterThanOrEqualTo(.99f), "Apex/packet plateau is not landing."); }
                for (var i = 22; i <= 42; i++)
                {
                    actor.transform.position = new Vector3(1000, 1 + 1.2f * Mathf.Sin(i / 42f * Mathf.PI), 1000);
                    Physics.SyncTransforms(); yield return null;
                }
                var minimumScale = 1f;
                for (var i = 0; i < 20; i++) { yield return null; minimumScale = Mathf.Min(minimumScale, visual.transform.localScale.y); }
                Assert.That(minimumScale, Is.InRange(.87f, .94f), "Real landing must briefly squash 8-12 percent.");
                for (var i = 0; i < 30; i++) yield return null;
                actor.transform.position += new Vector3(5, 2, 0); Physics.SyncTransforms(); yield return null; yield return null;
                Assert.That(visual.transform.localScale.y, Is.InRange(.99f, 1.01f), "Teleport must reset without false stretch/landing.");
                actor.transform.position = new Vector3(1005, 1, 1000); Physics.SyncTransforms();
                for (var i = 0; i < 18; i++) { yield return null; Assert.That(visual.transform.localScale.y, Is.GreaterThan(.97f), "Teleport arrival is not a landing."); }
                Assert.That(actor.GetComponent<Collider>().enabled, Is.False);
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest] public IEnumerator DistanceDrivenStride_IsComparableAtThirtyAndOneHundredTwentyFps()
        {
            var actor = new GameObject("Observed actor"); actor.transform.position = new Vector3(1000, 1, 1000);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var savedDelta = Time.captureDeltaTime; var samples = new Vector3[2];
            try
            {
                for (var rate = 0; rate < 2; rate++)
                {
                    var fps = rate == 0 ? 30 : 120; Time.captureDeltaTime = 1f / fps;
                    actor.transform.position = new Vector3(1000, 1, 1000);
                    var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform);
                    Physics.SyncTransforms(); yield return null;
                    for (var i = 0; i < fps; i++)
                    { actor.transform.position = new Vector3(1000 + (i + 1) * 1.8f / fps, 1, 1000); Physics.SyncTransforms(); yield return null; }
                    yield return null; samples[rate] = model.transform.Find("Foot0").localPosition;
                    Object.Destroy(model); yield return null;
                }
                Assert.That(Vector3.Distance(samples[0], samples[1]), Is.LessThan(.025f));
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest] public IEnumerator IdleWalkAndStop_AreVisibleFromObservedPose_AndNeverMoveActor()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube); floor.layer = 6;
            floor.transform.position = new Vector3(1000, -.5f, 1000); floor.transform.localScale = new Vector3(50, 1, 50);
            var actor = GameObject.CreatePrimitive(PrimitiveType.Capsule); actor.transform.position = new Vector3(1000, 1, 1000);
            var visual = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab"), actor.transform).GetComponent<BeanVisual>();
            var rest = visual.transform.localRotation; var savedDelta = Time.captureDeltaTime; Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms(); var initial = actor.transform.position;
                float idleAngle = 0, walkAngle = 0;
                for (var i = 0; i < 150; i++) { yield return null; idleAngle = Mathf.Max(idleAngle, Quaternion.Angle(rest, visual.transform.localRotation)); }
                Assert.That(idleAngle, Is.GreaterThan(1), "Idle must visibly sway, not only translate a few pixels.");
                Assert.That(actor.transform.position, Is.EqualTo(initial)); Assert.That(actor.transform.localScale, Is.EqualTo(Vector3.one));
                for (var i = 0; i < 90; i++)
                {
                    actor.transform.position += Vector3.right * (5f / 60); Physics.SyncTransforms(); yield return null;
                    walkAngle = Mathf.Max(walkAngle, Quaternion.Angle(rest, visual.transform.localRotation));
                }
                Assert.That(walkAngle, Is.GreaterThan(4), "Observed motion without a local input component must waddle.");
                var foot = visual.transform.Find("Foot0"); var footRest = new Vector3(-.22f, -.87f, .06f);
                for (var i = 0; i < 75; i++) yield return null;
                Assert.That(Vector3.Distance(foot.localPosition, footRest), Is.LessThan(.01f), "Stopped feet must blend out their step.");
                var stoppedHeading = Vector3.ProjectOnPlane(visual.transform.forward, Vector3.up);
                visual.enabled = false;
                Assert.That(Vector3.Angle(visual.transform.forward, stoppedHeading), Is.LessThan(.01f));
                Assert.That(visual.transform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(foot.localPosition, Is.EqualTo(footRest));
                visual.enabled = true; yield return null; visual.enabled = false;
                Assert.That(Vector3.Angle(visual.transform.forward, stoppedHeading), Is.LessThan(.01f), "Re-enable must retain heading without recapturing an animated rest pose.");
                Assert.That(Vector3.Angle(visual.transform.up, Vector3.up), Is.LessThan(.01f));
                Assert.That(actor.transform.rotation, Is.EqualTo(Quaternion.identity));
                Assert.That(actor.GetComponent<CapsuleCollider>().height, Is.EqualTo(2));
            }
            finally { Time.captureDeltaTime = savedDelta; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [TestCase("Characters/Player")]
        [TestCase("Characters/Bot")]
        public void AuthoredVisualRoot_IsDecorativeAndPreservesGameplayRoot(string path)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/" + path + ".prefab");
            var visual = prefab.transform.Find("VisualRoot");
            Assert.That(visual, Is.Not.Null, "Approved bean model must be authored into gameplay prefab.");
            Assert.That(visual.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(visual.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(visual.GetComponentsInChildren<Mirror.NetworkIdentity>(true), Is.Empty);
            Assert.That(prefab.transform.localScale, Is.EqualTo(Vector3.one));
            var capsule = prefab.GetComponent<CapsuleCollider>();
            if (capsule != null) { Assert.That(capsule.radius, Is.EqualTo(.5f)); Assert.That(capsule.height, Is.EqualTo(2)); }
            var controller = prefab.GetComponent<CharacterController>();
            if (controller != null) { Assert.That(controller.radius, Is.EqualTo(.5f)); Assert.That(controller.height, Is.EqualTo(2)); }
            Assert.That(visual.Find("WeaponSocket"), Is.Not.Null);
        }

        [UnityTest] public IEnumerator AuthoredPickupMovesOnlyVisual_AndCollectionHidesIt()
        {
            var root = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Combat/WeaponPickup.prefab"));
            try
            {
                var visual = root.transform.Find("VisualRoot"); Assert.That(visual, Is.Not.Null);
                var position = root.transform.position; var rotation = root.transform.rotation;
                yield return null; yield return null;
                Assert.That(root.GetComponent<Renderer>().forceRenderingOff, Is.True);
                Assert.That(root.transform.position, Is.EqualTo(position)); Assert.That(root.transform.rotation, Is.EqualTo(rotation));
                root.GetComponent<Renderer>().enabled = false;
                yield return null;
                Assert.That(visual.gameObject.activeSelf, Is.False);
                Assert.That(root.GetComponentsInChildren<Collider>().Length, Is.EqualTo(1));
            }
            finally { Object.Destroy(root); }
        }

        [UnityTest] public IEnumerator DecorativeExtentsOcclude_WhenReplicaColliderIsDisabled()
        {
            var actor = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            var wing = GameObject.CreatePrimitive(PrimitiveType.Cube); Object.DestroyImmediate(wing.GetComponent<Collider>());
            wing.transform.SetParent(actor.transform, false); wing.transform.localPosition = Vector3.right; wing.transform.localScale = Vector3.one * .5f;
            actor.GetComponent<Collider>().enabled = false;
            var camera = new GameObject("Visual bounds camera", typeof(Camera));
            var cover = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                camera.transform.position = new Vector3(0, 3, -5);
                var follow = camera.AddComponent<ThirdPersonCameraController>(); follow.SetTarget(actor.transform); follow.enabled = false;
                var occlusion = camera.AddComponent<CameraOcclusionController>();
                var data = new SerializedObject(occlusion); data.FindProperty("occlusionLayers").intValue = 1 << 6; data.ApplyModifiedPropertiesWithoutUndo();
                var bounds = actor.GetComponent<Renderer>().bounds; bounds.Encapsulate(wing.GetComponent<Renderer>().bounds);
                cover.layer = 6; cover.transform.localScale = Vector3.one * .035f;
                cover.transform.position = Vector3.Lerp(bounds.center + Vector3.right * bounds.extents.x * .95f, camera.transform.position, .5f);
                Physics.SyncTransforms(); yield return null; yield return null;
                Assert.That(cover.GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(ShadowCastingMode.ShadowsOnly));
                Assert.That(cover.GetComponent<Collider>().enabled, Is.True);
            }
            finally { Object.Destroy(actor); Object.Destroy(camera); Object.Destroy(cover); }
        }
    }
}
#endif
