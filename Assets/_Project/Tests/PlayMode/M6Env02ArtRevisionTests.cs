#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mirror;
using NUnit.Framework;
using SmallArena.Client.Presentation;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SmallArena.Tests.PlayMode
{
    public sealed class M6Env02ArtRevisionTests
    {
        private const string ArenaScenePath = "Assets/_Project/Scenes/Arena_MVP.unity";
        private Scene loadedArena;

        [UnityTearDown]
        public IEnumerator CleanupScene()
        {
            if (loadedArena.IsValid() && loadedArena.isLoaded)
            {
                var cleanup = SceneManager.CreateScene("M6Env02ArtRevision_Cleanup");
                SceneManager.SetActiveScene(cleanup);
                yield return SceneManager.UnloadSceneAsync(loadedArena);
                loadedArena = default;
            }
        }

        [UnityTest]
        public IEnumerator UpgradedSubsystems_SpawnWithValidCustomShadersAndPalette()
        {
            yield return LoadArena();

            var palette = ArenaEnvironmentPalette.LoadOrNull();
            Assert.That(palette, Is.Not.Null, "ArenaEnvironmentPalette.asset must exist in Resources/Environment.");
            Assert.That(palette.StylizedSkyShader, Is.Not.Null);
            Assert.That(palette.SoftCloudShader, Is.Not.Null);
            Assert.That(palette.CloudOceanShader, Is.Not.Null);
            Assert.That(palette.DistantMountainShader, Is.Not.Null);
            Assert.That(palette.WaterfallRibbonShader, Is.Not.Null);

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);
            Assert.That(env.gameObject.name, Is.EqualTo("WorldEnvironment"));
            Assert.That(env.Atmosphere, Is.Not.Null);

            Assert.That(env.transform.Find("CloudOcean/UpperBillows"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudOcean/DeepAbyss"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudSystem/CumulusInner"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudSystem/CumulusOuter"), Is.Not.Null);
            Assert.That(env.transform.Find("CloudSystem/CirrusStreaks"), Is.Not.Null);
            Assert.That(env.transform.Find("HorizonMountains/MidRange"), Is.Not.Null);
            Assert.That(env.transform.Find("HorizonMountains/FarRange"), Is.Not.Null);
            Assert.That(env.transform.Find("DistantIslands/FloatingIslands"), Is.Not.Null);
            Assert.That(env.transform.Find("DistantIslands/DistantWaterfalls"), Is.Not.Null);

            Assert.That(RenderSettings.skybox, Is.Not.Null);
            Assert.That(RenderSettings.skybox.shader, Is.Not.Null);
            Assert.That(RenderSettings.skybox.shader.name, Is.EqualTo(ArenaEnvironmentPalette.StylizedSkyShaderName));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Trilight));
            Assert.That(RenderSettings.fog, Is.True);
            Assert.That(RenderSettings.fogMode, Is.EqualTo(FogMode.Linear));
            Assert.That(RenderSettings.fogStartDistance, Is.EqualTo(ArenaGlobalAtmosphere.FogStartDistance).Within(0.01f));
            Assert.That(RenderSettings.fogEndDistance, Is.EqualTo(ArenaGlobalAtmosphere.FogEndDistance).Within(0.01f));

            var renderers = env.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var r in renderers)
            {
                Assert.That(r.sharedMaterials, Is.Not.Empty, r.name);
                foreach (var mat in r.sharedMaterials)
                {
                    Assert.That(mat, Is.Not.Null, r.name);
                    Assert.That(mat.shader, Is.Not.Null, r.name);
                    Assert.That(mat.shader.name, Is.Not.EqualTo("Hidden/InternalErrorShader"), $"Pink error shader on {r.name}");
                }
            }
        }

        [UnityTest]
        public IEnumerator WorldEnvironment_EnforcesZeroPhysicsZeroNetworkIdentityLayerZeroAndLayer6Isolation()
        {
            yield return LoadArena();

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);

            Assert.That(env.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<NetworkIdentity>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Light>(true), Is.Empty);
            Assert.That(env.GetComponentsInChildren<Camera>(true), Is.Empty);

            var envLayer = LayerMask.NameToLayer("Environment");
            Assert.That(envLayer, Is.EqualTo(6));
            foreach (var t in env.GetComponentsInChildren<Transform>(true))
            {
                Assert.That(t.gameObject.layer, Is.EqualTo(0), t.name);
                Assert.That(t.gameObject.layer, Is.Not.EqualTo(envLayer), t.name);
            }

            var arenaGeometry = loadedArena.GetRootGameObjects().Single(o => o.name == "ArenaGeometry");
            Assert.That(arenaGeometry.GetComponentsInChildren<Collider>(true).Count(c => c.gameObject.layer == envLayer), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator WorldEnvironment_MeetsTriangleDrawCallVramAndDistantClearanceBudgets()
        {
            yield return LoadArena();

            var env = ArenaWorldEnvironment.TryCreateForScene(loadedArena, hasGraphicsDevice: true);
            var renderers = env.GetComponentsInChildren<MeshRenderer>(true);
            var totalTris = 0;
            var totalDrawCalls = 0;

            foreach (var r in renderers)
            {
                var mf = r.GetComponent<MeshFilter>();
                Assert.That(mf, Is.Not.Null, r.name);
                Assert.That(mf.sharedMesh, Is.Not.Null, r.name);
                Assert.That(r.shadowCastingMode, Is.EqualTo(ShadowCastingMode.Off), r.name);
                Assert.That(r.receiveShadows, Is.False, r.name);
                totalTris += mf.sharedMesh.triangles.Length / 3;
                totalDrawCalls += mf.sharedMesh.subMeshCount;
            }

            // Verify distant islands and horizon mountains stay well outside >= 100m from origin.
            foreach (var path in new[] { "DistantIslands/FloatingIslands", "DistantIslands/DistantWaterfalls", "HorizonMountains/MidRange", "HorizonMountains/FarRange" })
            {
                var mesh = env.transform.Find(path).GetComponent<MeshFilter>().sharedMesh;
                foreach (var v in mesh.vertices)
                {
                    var dist = Mathf.Sqrt(v.x * v.x + v.z * v.z);
                    Assert.That(dist, Is.GreaterThanOrEqualTo(100f), $"{path} vertex at R={dist:F1}m must be >= 100m.");
                }
            }

            // Verify CloudOcean stays well below FallHeight (-5.0m).
            foreach (var path in new[] { "CloudOcean/UpperBillows", "CloudOcean/DeepAbyss" })
            {
                var mesh = env.transform.Find(path).GetComponent<MeshFilter>().sharedMesh;
                Assert.That(mesh.vertices.Max(v => v.y), Is.LessThan(-10f), $"{path} must stay below FallHeight.");
            }

            var vramBytes = 0L;
            foreach (var tex in env.Atmosphere.OwnedTextures)
                if (tex is Texture2D t2d)
                    vramBytes += (long)(t2d.width * t2d.height * 4 * 1.3333f); // RGBA32 + mipmap chain

            Debug.Log($"[ENV-02 ArtRevision Budget] TotalTris={totalTris}, Renderers={renderers.Length}, DrawCalls={totalDrawCalls}, TextureVRAM={vramBytes / (1024f * 1024f):F2}MB");
            Assert.That(totalTris, Is.GreaterThan(2000).And.LessThanOrEqualTo(ArenaGlobalAtmosphere.TriangleBudget));
            Assert.That(renderers.Length, Is.LessThanOrEqualTo(ArenaGlobalAtmosphere.RendererBudget));
            Assert.That(totalDrawCalls, Is.LessThanOrEqualTo(ArenaGlobalAtmosphere.RendererBudget));
            Assert.That(vramBytes, Is.LessThanOrEqualTo(4L * 1024L * 1024L));
        }

        [UnityTest]
        public IEnumerator RenderSettingsIncludingSun_RestoresCleanlyOnUnloadAndSceneTransition()
        {
            var testScene = SceneManager.CreateScene("M6Env02_RestoreTestScene");
            SceneManager.SetActiveScene(testScene);
            yield return null;

            var originalSkybox = RenderSettings.skybox;
            var originalSun = RenderSettings.sun;
            var originalFog = RenderSettings.fog;
            var originalAmbient = RenderSettings.ambientMode;

            var tempSunGo = new GameObject("TempSun");
            SceneManager.MoveGameObjectToScene(tempSunGo, testScene);
            var tempSun = tempSunGo.AddComponent<Light>();
            tempSun.type = LightType.Directional;

            var env = ArenaWorldEnvironment.TryCreateForScene(testScene, hasGraphicsDevice: true);
            Assert.That(env, Is.Not.Null);
            Assert.That(RenderSettings.sun, Is.SameAs(tempSun));
            Assert.That(RenderSettings.skybox, Is.Not.SameAs(originalSkybox));

            var nextScene = SceneManager.CreateScene("M6Env02_MainMenuSim");
            SceneManager.SetActiveScene(nextScene);
            yield return SceneManager.UnloadSceneAsync(testScene);
            yield return null;

            Assert.That(RenderSettings.skybox, Is.SameAs(originalSkybox));
            Assert.That(RenderSettings.sun, Is.SameAs(originalSun));
            Assert.That(RenderSettings.fog, Is.EqualTo(originalFog));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(originalAmbient));
        }

        [UnityTest]
        public IEnumerator HeadlessMode_SpawnsZeroVisualsAndLeavesRenderSettingsUntouched()
        {
            var headlessScene = SceneManager.CreateScene("M6Env02_HeadlessTest");
            SceneManager.SetActiveScene(headlessScene);
            yield return null;

            var prevSky = RenderSettings.skybox;
            var prevSun = RenderSettings.sun;
            var prevFog = RenderSettings.fog;

            var env = ArenaWorldEnvironment.TryCreateForScene(headlessScene, hasGraphicsDevice: false);
            Assert.That(env, Is.Null);
            Assert.That(headlessScene.GetRootGameObjects(), Is.Empty);
            Assert.That(RenderSettings.skybox, Is.SameAs(prevSky));
            Assert.That(RenderSettings.sun, Is.SameAs(prevSun));
            Assert.That(RenderSettings.fog, Is.EqualTo(prevFog));

            var cleanup = SceneManager.CreateScene("M6Env02_HeadlessAfter");
            SceneManager.SetActiveScene(cleanup);
            yield return SceneManager.UnloadSceneAsync(headlessScene);
        }

        private IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync(ArenaScenePath, LoadSceneMode.Single);
            loadedArena = SceneManager.GetSceneByPath(ArenaScenePath);
            yield return null;
            Assert.That(loadedArena.IsValid() && loadedArena.isLoaded, Is.True);
        }

        [UnityTest]
        public IEnumerator UpgradedBeanPrefab_HasSculptedHierarchyAccessories_AndZeroPhysics()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
            Assert.That(prefab, Is.Not.Null);
            AssertPlushHierarchy(prefab);
            yield return CheckSlotMotionAndReset(prefab);
            yield return CheckSprintJumpAndLanding(prefab);
            yield return CheckWarmLateUpdateAllocations(prefab);
        }

        [UnityTest]
        public IEnumerator PlushWeapons_FollowAnimatedLeftHandAcrossSlotsAndKeepAim()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
            var actor = new GameObject("Plush grip");
            actor.transform.SetPositionAndRotation(new Vector3(3, 1, -5), Quaternion.Euler(0, 57, 0));
            var source = actor.AddComponent<PresentationCombatSource>();
            var model = Object.Instantiate(prefab, actor.transform);
            var data = new UnityEditor.SerializedObject(model.GetComponent<BeanVisual>());
            var socket = model.transform.Find("WeaponSocket");
            var fishGrip = socket.Find("Bean gun/Grip");
            var dt = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            try
            {
                for (var slot = 0; slot < 4; slot++)
                {
                    data.FindProperty("offlineSlot").intValue = slot;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    var hand = (Transform)data.FindProperty("animalRigs").GetArrayElementAtIndex(slot)
                        .FindPropertyRelative("LeftHand").objectReferenceValue;
                    foreach (var kind in new[] { WeaponKind.FishGun, WeaponKind.Broom, WeaponKind.Slipper })
                    {
                        source.EquippedKind = kind;
                        source.EquippedWeapon = kind == WeaponKind.FishGun ? WeaponMode.Ranged : WeaponMode.Melee;
                        source.CanPresentCombat = false;
                        yield return null;
                        source.CanPresentCombat = true;
                        var grip = kind == WeaponKind.FishGun ? fishGrip : socket;
                        Assert.That(hand.gameObject.activeInHierarchy, Is.True);
                        Assert.That(Vector3.Angle(socket.forward, actor.transform.forward), Is.LessThan(.1f));
                        Assert.That(Vector3.Distance(grip.position, hand.position), Is.LessThan(.001f), $"{slot} {kind} idle");
                        var start = hand.position;
                        var maxTravel = 0f;
                        source.Attack();
                        for (var frame = 0; frame < 12; frame++)
                        {
                            yield return null;
                            maxTravel = Mathf.Max(maxTravel, Vector3.Distance(hand.position, start));
                            Assert.That(Vector3.Distance(grip.position, hand.position), Is.LessThan(.001f), $"{slot} {kind} attack");
                        }
                        Assert.That(maxTravel, Is.GreaterThan(.005f), $"{slot} {kind}");
                    }
                }
            }
            finally { Time.captureDeltaTime = dt; Object.Destroy(actor); }
        }

        [UnityTest]
        public IEnumerator PlushSlapGloves_FollowBothWristsThroughMotionAndComboOnEverySlot()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.layer = 6;
            floor.transform.position = new Vector3(100, -.5f, 100);
            floor.transform.localScale = new Vector3(80, 1, 80);
            var actor = new GameObject("Plush slap sample");
            actor.transform.SetPositionAndRotation(new Vector3(100, 1, 100), Quaternion.Euler(0, 35, 0));
            var source = actor.AddComponent<PresentationCombatSource>();
            source.EquippedKind = WeaponKind.Unarmed;
            source.EquippedWeapon = WeaponMode.Melee;
            source.HasEquippedWeapon = false;
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
            var visual = Object.Instantiate(prefab, actor.transform).GetComponent<BeanVisual>();
            var data = new UnityEditor.SerializedObject(visual);
            var left = visual.transform.Find("LeftSlapHand");
            var right = visual.transform.Find("RightSlapHand");
            var leftCuff = left.Find("WristCuff");
            var rightCuff = right.Find("WristCuff");
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var observe = typeof(BeanVisual).GetMethod("ObserveAction", flags);
            var dt = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms();
                foreach (var stage in new[] { 0, 4 })
                for (var slot = 0; slot < 4; slot++)
                {
                    source.StageIndex = stage;
                    data.FindProperty("offlineSlot").intValue = slot;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    var rig = data.FindProperty("animalRigs").GetArrayElementAtIndex(slot);
                    var leftWrist = (Transform)rig.FindPropertyRelative("LeftHand").objectReferenceValue;
                    var rightWrist = (Transform)rig.FindPropertyRelative("RightHand").objectReferenceValue;
                    void CheckGloves()
                    {
                        Assert.That(visual.SlapHandsVisible && leftWrist.gameObject.activeInHierarchy, Is.True);
                        Assert.That(Vector3.Distance(left.position, leftWrist.position), Is.LessThan(.05f), $"Left slot {slot}");
                        Assert.That(Vector3.Distance(right.position, rightWrist.position), Is.LessThan(.05f), $"Right slot {slot}");
                        Assert.That(Vector3.Distance(leftCuff.position, leftWrist.position), Is.LessThan(.001f));
                        Assert.That(Vector3.Distance(rightCuff.position, rightWrist.position), Is.LessThan(.001f));
                    }

                    for (var frame = 0; frame < 72; frame++)
                    {
                        if (frame >= 6 && frame < 48)
                            actor.transform.position += actor.transform.forward * ((frame < 24 ? 3f : 8f) / 60f);
                        if (frame == 48) actor.transform.position += Vector3.up;
                        if (frame == 62) actor.transform.position -= Vector3.up;
                        yield return null;
                        CheckGloves();
                    }

                    foreach (var step in new[] { SlapComboStep.LeftSlap, SlapComboStep.RightSlap, SlapComboStep.DoubleClap })
                    {
                        observe.Invoke(visual, new object[] { new AttackExecutedEvent {
                            Kind = WeaponKind.Unarmed, Weapon = WeaponMode.Melee, ComboStep = step, ServerTime = Time.timeAsDouble
                        } });
                        var wrist = step == SlapComboStep.RightSlap ? rightWrist : leftWrist;
                        var start = wrist.position;
                        var travel = 0f;
                        for (var frame = 0; frame < SlapComboRules.PoseSeconds(step) * 60; frame++)
                        {
                            yield return null;
                            CheckGloves();
                            travel = Mathf.Max(travel, Vector3.Distance(start, wrist.position));
                            if (step == SlapComboStep.DoubleClap && frame == Mathf.RoundToInt((float)SlapComboRules.DoubleClapWindupSeconds * 60))
                            {
                                Assert.That(Vector3.Distance(left.localPosition, right.localPosition), Is.LessThan(.3f), $"Clap slot {slot}");
                                Assert.That(left.localScale.x, Is.GreaterThan(1f));
                                Assert.That(Vector3.Dot(left.forward, right.forward), Is.LessThan(-.99f));
                                AssertWarmLateUpdateAllocations(visual);
                            }
                        }
                        Assert.That(travel, Is.GreaterThan(.1f), $"{step} slot {slot}");
                    }
                }
            }
            finally { Time.captureDeltaTime = dt; Object.Destroy(actor); Object.Destroy(floor); }
        }

        [UnityTest]
        public IEnumerator PlushThrow_RaisesLeftArmAfterWeaponIsReleased()
        {
            var actor = new GameObject("Plush throw");
            var source = actor.AddComponent<PresentationCombatSource>();
            source.HasEquippedWeapon = false;
            source.EquippedKind = WeaponKind.Unarmed;
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
            var visual = Object.Instantiate(prefab, actor.transform).GetComponent<BeanVisual>();
            var arm = (Transform)new UnityEditor.SerializedObject(visual).FindProperty("animalRigs")
                .GetArrayElementAtIndex(0).FindPropertyRelative("LeftArm").objectReferenceValue;
            var dt = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            try
            {
                yield return null;
                var idle = arm.localRotation;
                var observe = typeof(BeanVisual).GetMethod("ObserveAction",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                observe.Invoke(visual, new object[] { new AttackExecutedEvent {
                    Kind = WeaponKind.Slipper, Weapon = WeaponMode.Melee, IsThrow = true, ServerTime = Time.timeAsDouble - .25
                } });
                yield return null;
                Assert.That(visual.CombatPoseActive, Is.True);
                Assert.That(visual.WeaponVisible, Is.False);
                Assert.That(Quaternion.Angle(arm.localRotation, idle), Is.GreaterThan(90f));
            }
            finally { Time.captureDeltaTime = dt; Object.Destroy(actor); }
        }

        private static void AssertPlushHierarchy(GameObject prefab)
        {
            Assert.That(prefab.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<NetworkIdentity>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<Camera>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<Light>(true), Is.Empty);

            foreach (var path in new[]
            {
                "Body", "BellyPatch", "Face/Eye0", "Face/Eye1", "Face/Pupil0", "Face/Pupil1",
                "Face/Muzzle", "Face/Nose", "Face/Mouth", "Face/Cheek0", "Face/Cheek1",
                "Face/DeathEyes", "Face/Tongue", "Arm0", "Arm1", "Foot0", "Foot1", "WeaponSocket/BuffStick"
            })
            {
                Assert.That(prefab.transform.Find(path), Is.Not.Null, "Missing Bean contract visual part: " + path);
            }

            var removed = new[] { "Curl", "CurlTip", "MiniPack", "EyeRim", "Brow0", "Brow1", "SmileMesh",
                "InnerTongue", "OneTooth", "WristBand", "ShoeToeCap", "ShoeSoleTrim" };
            foreach (var part in prefab.GetComponentsInChildren<Transform>(true))
                Assert.That(removed, Does.Not.Contain(part.name));
            var data = new UnityEditor.SerializedObject(prefab.GetComponent<BeanVisual>());
            var limbs = data.FindProperty("limbs");
            Assert.That(limbs.arraySize, Is.EqualTo(4));
            var index = 0;
            foreach (var name in new[] { "Arm0", "Arm1", "Foot0", "Foot1" })
                Assert.That(limbs.GetArrayElementAtIndex(index++).objectReferenceValue, Is.SameAs(prefab.transform.Find(name)));
            var variants = data.FindProperty("speciesVariants");
            Assert.That(variants.arraySize, Is.EqualTo(4));
            var animalRigs = data.FindProperty("animalRigs");
            Assert.That(animalRigs.arraySize, Is.EqualTo(4));

            var expectedSpecies = new[] { "Corgi", "Cat", "Dino", "Otter" };
            var slotColors = new System.Collections.Generic.HashSet<Color>();
            var slot = 0;
            foreach (var slotName in new[] { "Mint", "Peach", "Cream", "Lavender" })
            {
                var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>($"Assets/_Project/Art/Bean/{slotName}.mat");
                Assert.That(mat, Is.Not.Null, slotName);
                Assert.That(mat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                Assert.That(mat.GetFloat("_Metallic"), Is.Zero);
                Assert.That(mat.GetFloat("_Smoothness"), Is.InRange(.12f, .16f));
                slotColors.Add(mat.GetColor("_BaseColor"));

                var variant = (GameObject)variants.GetArrayElementAtIndex(slot).objectReferenceValue;
                Assert.That(variant, Is.Not.Null);
                Assert.That(variant.name, Is.EqualTo(expectedSpecies[slot]));
                var smr = variant.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.That(smr, Is.Not.Null, $"{variant.name} must contain a SkinnedMeshRenderer.");
                Assert.That(smr.sharedMesh, Is.Not.Null, variant.name);
                Assert.That(smr.sharedMesh.vertexCount, Is.GreaterThan(1000), variant.name);
                Assert.That(smr.bones.Length, Is.GreaterThanOrEqualTo(15), variant.name);
                Assert.That(smr.sharedMaterial, Is.Not.Null, variant.name);
                Assert.That(smr.sharedMaterial.shader, Is.Not.Null, variant.name);
                Assert.That(smr.sharedMaterial.shader.name, Is.EqualTo("SmallArena/Characters/PlushFur"), variant.name);
                Assert.That(smr.sharedMaterial.shader.name, Is.Not.EqualTo("Hidden/InternalErrorShader"), variant.name);
                Assert.That(smr.sharedMaterial.GetTexture("_BaseMap"), Is.Not.Null, $"{variant.name} PlushFur material must bind _BaseMap.");
                Assert.That(smr.sharedMaterial.GetTexture("_BumpMap"), Is.Not.Null, $"{variant.name} PlushFur material must bind _BumpMap.");

                var rigProp = animalRigs.GetArrayElementAtIndex(slot);
                foreach (var boneField in new[]
                {
                    "Root", "MeshRenderer", "Hips", "Spine", "Chest", "Head",
                    "LeftArm", "LeftForeArm", "RightArm", "RightForeArm",
                    "LeftUpLeg", "LeftLeg", "LeftFoot", "RightUpLeg", "RightLeg", "RightFoot"
                })
                {
                    Assert.That(rigProp.FindPropertyRelative(boneField).objectReferenceValue, Is.Not.Null,
                        $"{variant.name} missing serialized rig binding: {boneField}");
                }
                slot++;
            }
            Assert.That(slotColors.Count, Is.EqualTo(4), "All 4 Bean slot materials must stay visually distinct.");

            var muzzle = prefab.transform.Find("Face/Muzzle");
            Assert.That(prefab.transform.Find("Face/Nose").localPosition.z, Is.GreaterThan(muzzle.localPosition.z));
            Assert.That(prefab.transform.Find("Face/Eye0").GetComponent<Renderer>().sharedMaterial.name, Is.EqualTo("Ink"));
            Assert.That(prefab.transform.Find("Face/Pupil0").GetComponent<Renderer>().sharedMaterial.name, Is.EqualTo("EyeWhite"));
        }

        private static IEnumerator CheckSlotMotionAndReset(GameObject prefab)
        {
            var model = Object.Instantiate(prefab);
            var visual = model.GetComponent<BeanVisual>();
            var data = new UnityEditor.SerializedObject(visual);
            var variants = data.FindProperty("speciesVariants");
            var rigs = data.FindProperty("animalRigs");
            var prefabRigs = new UnityEditor.SerializedObject(prefab.GetComponent<BeanVisual>()).FindProperty("animalRigs");
            var dt = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            try
            {
                for (var slot = 0; slot < 4; slot++)
                {
                    data.FindProperty("offlineSlot").intValue = slot;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    visual.enabled = true;
                    yield return null;
                    for (var i = 0; i < 4; i++)
                    {
                        var variant = (GameObject)variants.GetArrayElementAtIndex(i).objectReferenceValue;
                        Assert.That(variant.activeSelf, Is.EqualTo(i == slot));
                    }
                    var expectedMat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
                        $"Assets/_Project/Art/Bean/{new[] { "Mint", "Peach", "Cream", "Lavender" }[slot]}.mat");
                    Assert.That(model.transform.Find("Body").GetComponent<Renderer>().sharedMaterial, Is.SameAs(expectedMat));

                    var rigProp = rigs.GetArrayElementAtIndex(slot);
                    var prefabRigProp = prefabRigs.GetArrayElementAtIndex(slot);
                    var boneFields = new[] { "Chest", "Head", "LeftArm", "RightArm" };
                    var joints = boneFields.Select(f => (Transform)rigProp.FindPropertyRelative(f).objectReferenceValue).ToArray();
                    var restJoints = boneFields.Select(f => (Transform)prefabRigProp.FindPropertyRelative(f).objectReferenceValue).ToArray();
                    var initialRotations = joints.Select(j => j.localRotation).ToArray();
                    for (var frame = 0; frame < 24; frame++) yield return null;
                    var movedAny = false;
                    for (var i = 0; i < joints.Length; i++)
                    {
                        var deltaFromRest = Quaternion.Angle(joints[i].localRotation, restJoints[i].localRotation);
                        var deltaFromInitial = Quaternion.Angle(joints[i].localRotation, initialRotations[i]);
                        if (deltaFromRest > 0.25f || deltaFromInitial > 0.1f) movedAny = true;
                    }
                    Assert.That(movedAny, Is.True, $"Slot {slot} real rig bones must animate.");
                    visual.enabled = false;
                    for (var i = 0; i < joints.Length; i++)
                        Assert.That(Quaternion.Angle(joints[i].localRotation, restJoints[i].localRotation), Is.LessThan(.05f),
                            $"Slot {slot} bone {boneFields[i]} must restore exact rest pose on disable.");
                }
            }
            finally { Time.captureDeltaTime = dt; Object.Destroy(model); }
        }

        private static IEnumerator CheckSprintJumpAndLanding(GameObject prefab)
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.layer = 6;
            floor.transform.position = new Vector3(500, -.5f, 500);
            floor.transform.localScale = new Vector3(40, 1, 40);
            var actor = new GameObject("Plush motion sample");
            actor.transform.position = new Vector3(500, 1, 500);
            var model = Object.Instantiate(prefab, actor.transform);
            var visual = model.GetComponent<BeanVisual>();
            var arm = model.transform.Find("Arm0");
            var foot = model.transform.Find("Foot0");
            var restArm = arm.localPosition;
            var restFoot = foot.localPosition;
            var dt = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
            try
            {
                Physics.SyncTransforms();
                yield return null;
                for (var i = 0; i < 45; i++)
                {
                    actor.transform.position += Vector3.forward * (8f / 60);
                    yield return null;
                }
                Assert.That(model.transform.forward.y, Is.LessThan(-.15f));
                actor.transform.position += Vector3.up;
                for (var i = 0; i < 18; i++) yield return null;
                var raised = arm.localRotation;
                var footMin = float.PositiveInfinity;
                var footMax = float.NegativeInfinity;
                var flail = 0f;
                for (var i = 0; i < 24; i++)
                {
                    yield return null;
                    flail = Mathf.Max(flail, Quaternion.Angle(arm.localRotation, raised));
                    footMin = Mathf.Min(footMin, foot.localPosition.z);
                    footMax = Mathf.Max(footMax, foot.localPosition.z);
                    Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(model.transform.forward, Vector3.up),
                        Vector3.forward), Is.LessThan(10));
                }
                Assert.That(flail, Is.GreaterThan(25));
                Assert.That(footMax - footMin, Is.GreaterThan(.25f));
                actor.transform.position -= Vector3.up;
                var compressed = false;
                var rebounded = false;
                for (var i = 0; i < 20; i++)
                {
                    yield return null;
                    compressed |= model.transform.localScale.y < .94f;
                    rebounded |= compressed && model.transform.localScale.y > 1.03f;
                }
                Assert.That(rebounded, Is.True);
                visual.enabled = false;
                Assert.That(arm.localPosition, Is.EqualTo(restArm));
                Assert.That(foot.localPosition, Is.EqualTo(restFoot));
                Assert.That(model.transform.localScale, Is.EqualTo(Vector3.one));
            }
            finally { Time.captureDeltaTime = dt; Object.Destroy(actor); Object.Destroy(floor); }
        }

        private static IEnumerator CheckWarmLateUpdateAllocations(GameObject prefab)
        {
            var actor = new GameObject("Plush allocation sample");
            actor.AddComponent<SmallArena.Player.CombatController>();
            var model = Object.Instantiate(prefab, actor.transform);
            try
            {
                yield return null;
                AssertWarmLateUpdateAllocations(model.GetComponent<BeanVisual>());
            }
            finally { Object.Destroy(actor); }
        }

        private static void AssertWarmLateUpdateAllocations(BeanVisual visual)
        {
            var tick = (System.Action)System.Delegate.CreateDelegate(typeof(System.Action), visual, "LateUpdate");
            tick();
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 60; i++) tick();
            var bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(bytes, Is.Zero, "60 cached presentation updates");
        }

        [UnityTest]
        public IEnumerator UpgradedFiveIslands_HaveDistinctBiomeMapsNormalMapsAndZeroColliderRimDecor()
        {
            yield return LoadArena();

            var arenaGeometry = loadedArena.GetRootGameObjects().Single(o => o.name == "ArenaGeometry");
            var floor = arenaGeometry.transform.Find("Floor");
            Assert.That(floor, Is.Not.Null);

            var renderer = floor.GetComponent<MeshRenderer>();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(6));
            var baseMaps = new System.Collections.Generic.HashSet<Texture>();
            for (var i = 0; i < 5; i++)
            {
                var mat = renderer.sharedMaterials[i];
                Assert.That(mat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
                var map = mat.GetTexture("_BaseMap");
                Assert.That(map, Is.Not.Null, $"Island {i} must have a _BaseMap.");
                baseMaps.Add(map);
                if (i == 0)
                    AssertMeadowGroundMaterial(mat);
                else
                    Assert.That(mat.GetTexture("_DetailNormalMap"), Is.Not.Null, $"Island {i} must bind a detail normal map.");
            }
            Assert.That(baseMaps.Count, Is.EqualTo(5), "Each island must receive its own biome/rim texture.");

            var cliffMat = renderer.sharedMaterials[5];
            Assert.That(cliffMat.GetTexture("_BaseMap"), Is.Not.Null);
            Assert.That(cliffMat.GetTexture("_BumpMap"), Is.Not.Null);

            var rimDecor = floor.Find("IslandRimDecor");
            Assert.That(rimDecor, Is.Not.Null, "Client islands must spawn decorative IslandRimDecor.");
            Assert.That(rimDecor.gameObject.layer, Is.EqualTo(0));
            Assert.That(rimDecor.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(rimDecor.GetComponent<MeshFilter>().sharedMesh.subMeshCount, Is.EqualTo(2));
        }

#if !UNITY_SERVER
        [UnityTest]
        public IEnumerator TerrainTemplateMaterials_ExistInResourcesWithUrpLitKeywords_AndPreserveSharedTemplates()
        {
            var islandTemplate = Resources.Load<Material>(SmallArena.Networking.ArenaTerrainSurface.IslandTemplateResourcePath);
            var cliffTemplate = Resources.Load<Material>(SmallArena.Networking.ArenaTerrainSurface.CliffTemplateResourcePath);
            var meadowTemplate = Resources.Load<Material>("Environment/MeadowAI/Ground");

            Assert.That(islandTemplate, Is.Not.Null, "ArenaTerrainIslandTemplate.mat must exist in Resources/Environment for standalone builds.");
            Assert.That(cliffTemplate, Is.Not.Null, "ArenaTerrainCliffTemplate.mat must exist in Resources/Environment for standalone builds.");

            Assert.That(islandTemplate.shader, Is.Not.Null);
            Assert.That(islandTemplate.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(islandTemplate.IsKeywordEnabled("_DETAIL_MULX2"), Is.True, "Island template must serialize _DETAIL_MULX2 so standalone builds keep detail variants.");
            Assert.That(islandTemplate.GetTexture("_DetailAlbedoMap"), Is.Not.Null);
            Assert.That(islandTemplate.GetTexture("_DetailNormalMap"), Is.Not.Null);
            Assert.That(islandTemplate.GetFloat("_DetailAlbedoMapScale"), Is.EqualTo(1f).Within(0.001f));

            Assert.That(cliffTemplate.shader, Is.Not.Null);
            Assert.That(cliffTemplate.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(cliffTemplate.IsKeywordEnabled("_NORMALMAP"), Is.True, "Cliff template must serialize _NORMALMAP so standalone builds keep normal-map variants.");
            Assert.That(cliffTemplate.GetTexture("_BumpMap"), Is.Not.Null);

            // The Resources material carries the normal-map variant into standalone before any runtime clone exists.
            AssertMeadowGroundMaterial(meadowTemplate);
            var meadowKeywordsBefore = meadowTemplate.shaderKeywords;
            var meadowColorBefore = meadowTemplate.GetColor("_BaseColor");
            var meadowBumpScaleBefore = meadowTemplate.GetFloat("_BumpScale");
            var islandDetailBefore = islandTemplate.GetTexture("_DetailAlbedoMap");
            var cliffBumpBefore = cliffTemplate.GetTexture("_BumpMap");

            yield return LoadArena();

            var arenaGeometry = loadedArena.GetRootGameObjects().Single(o => o.name == "ArenaGeometry");
            var floorRenderer = arenaGeometry.transform.Find("Floor").GetComponent<MeshRenderer>();
            var meadowMat = floorRenderer.sharedMaterials[0];
            Assert.That(meadowMat, Is.Not.SameAs(meadowTemplate), "Runtime meadow material must clone its baked template.");
            Assert.That(meadowMat, Is.Not.SameAs(islandTemplate));
            AssertMeadowGroundMaterial(meadowMat);
            Assert.That(meadowMat.shaderKeywords, Is.EquivalentTo(meadowKeywordsBefore));
            Assert.That(meadowMat.GetColor("_BaseColor"), Is.EqualTo(meadowColorBefore));
            Assert.That(meadowMat.GetFloat("_BumpScale"), Is.EqualTo(meadowBumpScaleBefore));

            for (var i = 1; i < 5; i++)
            {
                var mat = floorRenderer.sharedMaterials[i];
                Assert.That(mat, Is.Not.SameAs(islandTemplate), "Runtime island material must clone template rather than mutate shared asset.");
                Assert.That(mat.IsKeywordEnabled("_DETAIL_MULX2"), Is.True);
            }
            var cliffMat = floorRenderer.sharedMaterials[5];
            Assert.That(cliffMat, Is.Not.SameAs(cliffTemplate), "Runtime cliff material must clone template rather than mutate shared asset.");
            Assert.That(cliffMat.IsKeywordEnabled("_NORMALMAP"), Is.True);

            Assert.That(islandTemplate.GetTexture("_DetailAlbedoMap"), Is.SameAs(islandDetailBefore));
            Assert.That(cliffTemplate.GetTexture("_BumpMap"), Is.SameAs(cliffBumpBefore));
            AssertMeadowGroundMaterial(meadowTemplate);
            Assert.That(meadowTemplate.shaderKeywords, Is.EquivalentTo(meadowKeywordsBefore));
            Assert.That(meadowTemplate.GetColor("_BaseColor"), Is.EqualTo(meadowColorBefore));
            Assert.That(meadowTemplate.GetFloat("_BumpScale"), Is.EqualTo(meadowBumpScaleBefore));
        }
#endif

        private static void AssertMeadowGroundMaterial(Material mat)
        {
            var albedo = Resources.Load<Texture2D>("Environment/MeadowAI/Ground_Albedo");
            var normal = Resources.Load<Texture2D>("Environment/MeadowAI/Ground_Normal");
            Assert.That(mat, Is.Not.Null);
            Assert.That(mat.shader.name, Is.EqualTo("Universal Render Pipeline/Lit"));
            Assert.That(albedo, Is.Not.Null);
            Assert.That(normal, Is.Not.Null);
            Assert.That(normal, Is.Not.SameAs(albedo));
            Assert.That(mat.GetTexture("_BaseMap"), Is.SameAs(albedo));
            Assert.That(mat.GetTexture("_BumpMap"), Is.SameAs(normal));
            Assert.That(mat.IsKeywordEnabled("_NORMALMAP"), Is.True);
            Assert.That(mat.GetFloat("_BumpScale"), Is.GreaterThan(0f));
            Assert.That(mat.GetTag("RenderType", false), Is.EqualTo("Opaque"));
            Assert.That(mat.GetFloat("_Surface"), Is.Zero);
            Assert.That(mat.GetFloat("_ZWrite"), Is.EqualTo(1f));
            // MeadowAI already contains baked grass and paving detail in its two maps.
            Assert.That(mat.GetTexture("_DetailAlbedoMap"), Is.Null);
            Assert.That(mat.GetTexture("_DetailNormalMap"), Is.Null);
            Assert.That(mat.IsKeywordEnabled("_DETAIL_MULX2"), Is.False);
            Assert.That(mat.IsKeywordEnabled("_DETAIL_SCALED"), Is.False);
        }
    }
}
#endif
