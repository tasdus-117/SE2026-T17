using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.Presentation
{
    /// <summary>Visual-only real-time 3D MainMenu backdrop (transferred verbatim from original M6-UI-01 AuthMenu 3D composition).</summary>
    [DisallowMultipleComponent]
    public sealed class MainMenuBackgroundStage : MonoBehaviour
    {
        public const string RootObjectName = "MainMenuBackgroundStage";

        public static readonly Vector3 DefaultCameraPosition = new Vector3(0.4f, 3.4f, -6.8f);
        public static readonly Vector3 DefaultCameraLookTarget = new Vector3(0.6f, 1.45f, 3.2f);
        public const float DefaultCameraFov = 42f;

        private readonly List<Mesh> ownedMeshes = new List<Mesh>(4);
        private readonly List<Material> ownedMaterials = new List<Material>(10);
        private readonly List<Texture> ownedTextures = new List<Texture>(2);

        public IReadOnlyList<Mesh> OwnedMeshes => ownedMeshes;
        public IReadOnlyList<Material> OwnedMaterials => ownedMaterials;
        public IReadOnlyList<Texture> OwnedTextures => ownedTextures;
        public ArenaWorldEnvironment SharedAtmosphere { get; private set; }
        public Camera StageCamera { get; private set; }
        public bool IsStageVisible => gameObject.activeSelf;

#if !UNITY_SERVER
        private struct IdleActor
        {
            public Transform Target;
            public Vector3 BasePosition;
            public Quaternion BaseRotation;
            public Vector3 BaseScale;
            public float Phase;
            public float SwayDegrees;
            public float BobAmplitude;
        }

        private readonly List<IdleActor> idleActors = new List<IdleActor>(2);
        private bool built;
        private Camera modifiedSceneCamera;
        private Light createdKeyLight;
        private Light prevSun;
        private bool hasSavedSun;
        private CameraClearFlags prevClearFlags;
        private bool prevOrthographic;
        private float prevFov;
        private int prevCullingMask;
        private Vector3 prevCamPos;
        private Quaternion prevCamRot;

        public static bool ShouldCreateForCurrentRuntime()
            => ClientAccountRuntime.CanCreateAccountView;

        public static MainMenuBackgroundStage TryCreateForScene(Scene scene, bool hasGraphicsDevice)
        {
            if (!hasGraphicsDevice || !scene.IsValid() || !scene.isLoaded) return null;

            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                var existing = roots[i].GetComponent<MainMenuBackgroundStage>();
                if (existing != null) return existing;
            }

            var root = new GameObject(RootObjectName) { layer = 0 };
            if (root.scene != scene) SceneManager.MoveGameObjectToScene(root, scene);
            var stage = root.AddComponent<MainMenuBackgroundStage>();
            stage.Build(scene);
            return stage;
        }

        public void SetStageActive(bool active)
        {
            if (gameObject.activeSelf != active) gameObject.SetActive(active);
            if (SharedAtmosphere != null && SharedAtmosphere.gameObject.activeSelf != active)
                SharedAtmosphere.gameObject.SetActive(active);
            if (modifiedSceneCamera != null)
                modifiedSceneCamera.cullingMask = active ? (1 << 0) : 0;
        }

        private void Build(Scene scene)
        {
            if (built) return;
            built = true;

            var assets = AuthMenuStageAssets.LoadOrNull();
            BuildKeyLight();
            SharedAtmosphere = ArenaWorldEnvironment.TryCreateForScene(scene, hasGraphicsDevice: true);
            BuildIslandTerrain(assets);
            BuildScenicProps(assets);
            BuildBeanShowcase(assets);
            ConfigureCinematicCamera(scene);
        }

        private void BuildKeyLight()
        {
            var lightGo = new GameObject("MainMenuKeyLight", typeof(Light)) { layer = 0 };
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 18f, 0f);
            lightGo.transform.localRotation = Quaternion.Euler(44f, -32f, 0f);

            var light = lightGo.GetComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color32(255, 246, 229, 255);
            light.intensity = 1.9f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.72f;

            prevSun = RenderSettings.sun;
            hasSavedSun = true;
            createdKeyLight = light;
            RenderSettings.sun = light;
        }

        private void BuildIslandTerrain(AuthMenuStageAssets assets)
        {
            // Transferred verbatim from original AuthMenu 3D composition: foreground green meadow Island 0 + cliff only.
            var mesh = ArenaTerrainSurface.BuildSingleIslandMesh(0);
            ownedMeshes.Add(mesh);

            var grassTex = CreateGrassTexture();
            var cliffTex = CreateCliffTexture();
            ownedTextures.Add(grassTex);
            ownedTextures.Add(cliffTex);

            var template = assets != null ? assets.FloorTemplate : null;
            var mats = new[]
            {
                CreateLitMaterial(template, "MainMenuIsland0_Meadow", new Color(0.40f, 0.68f, 0.30f, 1f), 0.08f, grassTex),
                CreateLitMaterial(template, "MainMenuCliffSurface", new Color(0.47f, 0.45f, 0.41f, 1f), 0.06f, cliffTex)
            };
            ownedMaterials.Add(mats[0]);
            ownedMaterials.Add(mats[1]);

            var terrainGo = new GameObject("MainMenuIslandTerrain", typeof(MeshFilter), typeof(MeshRenderer)) { layer = 0 };
            terrainGo.transform.SetParent(transform, false);
            terrainGo.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = terrainGo.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = mats;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        private void BuildScenicProps(AuthMenuStageAssets assets)
        {
            var template = assets != null ? assets.FloorTemplate : null;
            var barkMat = CreateLitMaterial(template, "MainMenuTreeBark", new Color(0.42f, 0.27f, 0.15f, 1f), 0.06f, null);
            var foliageMat = CreateLitMaterial(template, "MainMenuTreeFoliage", new Color(0.18f, 0.50f, 0.20f, 1f), 0.12f, null);
            var foliageLightMat = CreateLitMaterial(template, "MainMenuTreeFoliageLight", new Color(0.28f, 0.62f, 0.25f, 1f), 0.14f, null);
            var rockMat = CreateLitMaterial(template, "MainMenuRockSurface", new Color(0.50f, 0.49f, 0.45f, 1f), 0.08f, null);
            var rockAccentMat = CreateLitMaterial(template, "MainMenuRockAccent", new Color(0.38f, 0.39f, 0.36f, 1f), 0.06f, null);
            ownedMaterials.Add(barkMat);
            ownedMaterials.Add(foliageMat);
            ownedMaterials.Add(foliageLightMat);
            ownedMaterials.Add(rockMat);
            ownedMaterials.Add(rockAccentMat);

            var trunkMesh = ArenaObstacles.BuildTrunkMesh();
            var boulderMesh = ArenaObstacles.BuildFacetedRockMesh(isPillar: false);
            ownedMeshes.Add(trunkMesh);
            ownedMeshes.Add(boulderMesh);

            var tempSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var sphereMesh = tempSphere.GetComponent<MeshFilter>().sharedMesh;
            DestroyImmediate(tempSphere);

            const float treeX = 0.05f;
            const float treeZ = 5.35f;
            const float treeDiameter = 0.72f;
            const float treeHeight = 2.65f;
            var treeGroundY = (float)ArenaTerrain.Height(treeX, treeZ);
            var treeRoot = new GameObject("MainMenuPropTree") { layer = 0 };
            treeRoot.transform.SetParent(transform, false);
            treeRoot.transform.localPosition = new Vector3(treeX, treeGroundY + treeHeight * 0.5f - 0.08f, treeZ);
            treeRoot.transform.localRotation = Quaternion.Euler(0f, 18f, 0f);

            AddPropPart(treeRoot.transform, "Trunk", trunkMesh, barkMat,
                Vector3.zero, new Vector3(treeDiameter, treeHeight * 0.5f, treeDiameter));
            var crownY = treeHeight * 0.44f;
            var r = Mathf.Clamp(treeDiameter * 1.45f, 0.95f, 1.35f);
            AddPropPart(treeRoot.transform, "CrownMain", sphereMesh, foliageMat,
                new Vector3(0f, crownY + r * 0.28f, 0f), new Vector3(r * 1.25f, r * 1.05f, r * 1.25f));
            for (var b = 0; b < 3; b++)
            {
                var ang = b * Mathf.PI * 2f / 3f + 0.4f;
                AddPropPart(treeRoot.transform, "CrownSide" + b, sphereMesh, foliageMat,
                    new Vector3(Mathf.Cos(ang) * r * 0.46f, crownY + r * 0.14f, Mathf.Sin(ang) * r * 0.46f),
                    new Vector3(r * 0.90f, r * 0.78f, r * 0.90f));
            }
            AddPropPart(treeRoot.transform, "CrownTop", sphereMesh, foliageLightMat,
                new Vector3(r * 0.06f, crownY + r * 0.62f, -r * 0.05f), new Vector3(r * 0.86f, r * 0.76f, r * 0.86f));

            const float rockX = 6.15f;
            const float rockZ = 4.75f;
            var rockSize = new Vector3(1.55f, 1.30f, 1.45f);
            var rockGroundY = (float)ArenaTerrain.Height(rockX, rockZ);
            var rockRoot = new GameObject("MainMenuPropRock") { layer = 0 };
            rockRoot.transform.SetParent(transform, false);
            rockRoot.transform.localPosition = new Vector3(rockX, rockGroundY + rockSize.y * 0.42f, rockZ);
            rockRoot.transform.localRotation = Quaternion.Euler(0f, -24f, 0f);

            AddPropPart(rockRoot.transform, "BoulderMain", boulderMesh, rockMat, Vector3.zero, rockSize);
            var sideScale = Mathf.Min(rockSize.x, rockSize.z) * 0.55f;
            AddPropPart(rockRoot.transform, "RockButtress", boulderMesh, rockAccentMat,
                new Vector3(-rockSize.x * 0.30f, -rockSize.y * 0.5f + sideScale * 0.42f, -rockSize.z * 0.22f),
                new Vector3(sideScale, sideScale * 0.85f, sideScale * 0.9f));
        }

        private static void AddPropPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = 0 };
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        private void BuildBeanShowcase(AuthMenuStageAssets assets)
        {
            var prefab = assets != null ? assets.BeanPrefab : null;
            if (prefab == null) return;

            var slots = assets.BeanSlotMaterials;
            SpawnActor(prefab, slots, slotIndex: 0, name: "MainMenuHeroBean",
                x: 2.35f, z: 0.65f, yawDeg: 196f, scale: 1.32f, phase: 0.0f, swayDeg: 2.2f, bobAmp: 0.03f);
            SpawnActor(prefab, slots, slotIndex: 1, name: "MainMenuCompanionBean",
                x: 4.55f, z: 2.55f, yawDeg: 214f, scale: 1.08f, phase: 1.7f, swayDeg: 2.6f, bobAmp: 0.025f);
        }

        private static GameObject SpawnVisualBeanClone(GameObject prefab, Transform parent, Material[] slots, int slotIndex, string name)
        {
            // Instantiate under an inactive holder so prefab MonoBehaviours never execute Awake/OnEnable before stripping.
            var holder = new GameObject("BeanStripHolder");
            holder.SetActive(false);
            var bean = Instantiate(prefab, holder.transform);
            bean.name = name;

            if (bean.TryGetComponent<BeanVisual>(out var visual))
                visual.ApplyStaticSlotVariant(slotIndex);
            else if (slots != null && slotIndex < slots.Length && slots[slotIndex] != null)
            {
                foreach (var r in bean.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.sharedMaterial != null && (r.sharedMaterial.name.StartsWith("Mint") || r.sharedMaterial.name.StartsWith("Peach")
                        || r.sharedMaterial.name.StartsWith("Lavender") || r.sharedMaterial.name.StartsWith("Cream")))
                    {
                        r.sharedMaterial = slots[slotIndex];
                    }
                }
            }

            foreach (var mb in bean.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
            foreach (var col in bean.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
            foreach (var rb in bean.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);
            foreach (var t in bean.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;

            var stick = bean.transform.Find("WeaponSocket");
            if (stick != null) stick.gameObject.SetActive(false);

            bean.transform.SetParent(parent, false);
            DestroyImmediate(holder);
            return bean;
        }

        private void SpawnActor(GameObject prefab, Material[] slots, int slotIndex, string name,
            float x, float z, float yawDeg, float scale, float phase, float swayDeg, float bobAmp)
        {
            var bean = SpawnVisualBeanClone(prefab, transform, slots, slotIndex, name);
            var groundY = (float)ArenaTerrain.Height(x, z);
            var pos = new Vector3(x, groundY + 0.94f * scale, z);
            var rot = Quaternion.Euler(0f, yawDeg, 0f);
            var scl = Vector3.one * scale;
            bean.transform.localPosition = pos;
            bean.transform.localRotation = rot;
            bean.transform.localScale = scl;

            idleActors.Add(new IdleActor
            {
                Target = bean.transform,
                BasePosition = pos,
                BaseRotation = rot,
                BaseScale = scl,
                Phase = phase,
                SwayDegrees = swayDeg,
                BobAmplitude = bobAmp
            });
        }

        private void ConfigureCinematicCamera(Scene scene)
        {
            Camera cam = null;
            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length && cam == null; i++)
            {
                if (roots[i].name == "MenuCharacterStage") continue;
                var candidate = roots[i].GetComponentInChildren<Camera>(true);
                if (candidate != null && candidate.targetTexture == null) cam = candidate;
            }

            if (cam != null)
            {
                modifiedSceneCamera = cam;
                prevClearFlags = cam.clearFlags;
                prevOrthographic = cam.orthographic;
                prevFov = cam.fieldOfView;
                prevCullingMask = cam.cullingMask;
                prevCamPos = cam.transform.position;
                prevCamRot = cam.transform.rotation;
            }
            else
            {
                var camGo = new GameObject("MainMenuStageCamera", typeof(Camera)) { layer = 0 };
                camGo.transform.SetParent(transform, false);
                cam = camGo.GetComponent<Camera>();
            }

            StageCamera = cam;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.orthographic = false;
            cam.fieldOfView = DefaultCameraFov;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 1000f;
            cam.cullingMask = 1 << 0; // Layer 0 only

            cam.transform.position = DefaultCameraPosition;
            cam.transform.LookAt(DefaultCameraLookTarget, Vector3.up);
        }

        private void Update()
        {
            var t = Time.unscaledTime;
            for (var i = 0; i < idleActors.Count; i++)
            {
                var a = idleActors[i];
                if (a.Target == null) continue;
                var wave = Mathf.Sin(t * 2.1f + a.Phase);
                var breath = Mathf.Sin(t * 1.6f + a.Phase * 0.7f);
                a.Target.localPosition = new Vector3(a.BasePosition.x, a.BasePosition.y + wave * a.BobAmplitude, a.BasePosition.z);
                a.Target.localRotation = a.BaseRotation * Quaternion.Euler(0f, wave * a.SwayDegrees, breath * (a.SwayDegrees * 0.5f));
                a.Target.localScale = new Vector3(
                    a.BaseScale.x * (1f - breath * 0.012f),
                    a.BaseScale.y * (1f + breath * 0.015f),
                    a.BaseScale.z * (1f - breath * 0.012f));
            }
        }

        private static Material CreateLitMaterial(Material template, string matName, Color color, float smoothness, Texture2D map)
        {
            var mat = template != null
                ? new Material(template)
                : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.name = matName;
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (map != null)
            {
                mat.SetTexture("_BaseMap", map);
                mat.SetTexture("_MainTex", map);
            }
            return mat;
        }

        private static Texture2D CreateGrassTexture()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "MainMenuGrassTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var v = y / (float)size;
                for (var x = 0; x < size; x++)
                {
                    var u = x / (float)size;
                    var n = TileableNoise(u, v, 4, 11) * 0.5f + TileableNoise(u, v, 8, 29) * 0.3f + TileableNoise(u, v, 24, 53) * 0.2f;
                    var shade = Mathf.Lerp(0.86f, 1.06f, n);
                    pixels[y * size + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 220f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 246f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 196f), 0, 255),
                        255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Texture2D CreateCliffTexture()
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
            {
                name = "MainMenuCliffTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var v = y / (float)size;
                var strata = 0.85f + 0.15f * Mathf.Sin(v * Mathf.PI * 12f);
                for (var x = 0; x < size; x++)
                {
                    var u = x / (float)size;
                    var grain = Mathf.Lerp(0.88f, 1.08f, TileableNoise(u, v, 8, 71));
                    var shade = strata * grain;
                    pixels[y * size + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 204f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 196f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 184f), 0, 255),
                        255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static float TileableNoise(float u, float v, int period, int seed)
        {
            var gx = u * period;
            var gy = v * period;
            var x0 = Mathf.FloorToInt(gx) % period;
            var y0 = Mathf.FloorToInt(gy) % period;
            var x1 = (x0 + 1) % period;
            var y1 = (y0 + 1) % period;
            var fx = gx - Mathf.Floor(gx);
            var fy = gy - Mathf.Floor(gy);
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);

            var a = Hash01(x0, y0, seed);
            var b = Hash01(x1, y0, seed);
            var c = Hash01(x0, y1, seed);
            var d = Hash01(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                var h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFu) / 65535f;
            }
        }

        private void OnDestroy()
        {
            if (modifiedSceneCamera != null)
            {
                modifiedSceneCamera.clearFlags = prevClearFlags;
                modifiedSceneCamera.orthographic = prevOrthographic;
                modifiedSceneCamera.fieldOfView = prevFov;
                modifiedSceneCamera.cullingMask = prevCullingMask;
                modifiedSceneCamera.transform.position = prevCamPos;
                modifiedSceneCamera.transform.rotation = prevCamRot;
                modifiedSceneCamera = null;
            }

            if (SharedAtmosphere != null)
            {
                Destroy(SharedAtmosphere.gameObject);
                SharedAtmosphere = null;
            }

            if (hasSavedSun)
            {
                if (RenderSettings.sun == createdKeyLight && SceneManager.GetActiveScene() == gameObject.scene)
                    RenderSettings.sun = prevSun;
                createdKeyLight = null;
                prevSun = null;
                hasSavedSun = false;
            }

            for (var i = 0; i < ownedMeshes.Count; i++)
                if (ownedMeshes[i] != null) Destroy(ownedMeshes[i]);
            ownedMeshes.Clear();

            for (var i = 0; i < ownedMaterials.Count; i++)
                if (ownedMaterials[i] != null) Destroy(ownedMaterials[i]);
            ownedMaterials.Clear();

            for (var i = 0; i < ownedTextures.Count; i++)
                if (ownedTextures[i] != null) Destroy(ownedTextures[i]);
            ownedTextures.Clear();

            idleActors.Clear();
            StageCamera = null;
        }
#else
        public static bool ShouldCreateForCurrentRuntime() => false;
        public static MainMenuBackgroundStage TryCreateForScene(Scene scene, bool hasGraphicsDevice) => null;
        public void SetStageActive(bool active) { }
#endif
    }
}
