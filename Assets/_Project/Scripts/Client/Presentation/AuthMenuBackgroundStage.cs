using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.Presentation
{
    /// <summary>Visual-only real-time 3D AuthMenu backdrop reusing authentic Bean models, Small Arena 5-island terrain, and ENV-02 global atmosphere.</summary>
    [DisallowMultipleComponent]
    public sealed class AuthMenuBackgroundStage : MonoBehaviour
    {
        public const string RootObjectName = "AuthMenuBackgroundStage";

        private readonly List<Mesh> ownedMeshes = new List<Mesh>(2);
        private readonly List<Material> ownedMaterials = new List<Material>(8);
        private readonly List<Texture> ownedTextures = new List<Texture>(2);

        public IReadOnlyList<Mesh> OwnedMeshes => ownedMeshes;
        public IReadOnlyList<Material> OwnedMaterials => ownedMaterials;
        public IReadOnlyList<Texture> OwnedTextures => ownedTextures;
        public ArenaWorldEnvironment SharedAtmosphere { get; private set; }
        public Camera StageCamera { get; private set; }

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

        public static AuthMenuBackgroundStage TryCreateForScene(Scene scene, bool hasGraphicsDevice)
        {
            if (!hasGraphicsDevice || !scene.IsValid() || !scene.isLoaded) return null;

            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                var existing = roots[i].GetComponent<AuthMenuBackgroundStage>();
                if (existing != null) return existing;
            }

            var root = new GameObject(RootObjectName) { layer = 0 };
            if (root.scene != scene) SceneManager.MoveGameObjectToScene(root, scene);
            var stage = root.AddComponent<AuthMenuBackgroundStage>();
            stage.Build(scene);
            return stage;
        }

        private void Build(Scene scene)
        {
            if (built) return;
            built = true;

            var assets = AuthMenuStageAssets.LoadOrNull();
            BuildKeyLight();
            SharedAtmosphere = ArenaWorldEnvironment.TryCreateForScene(scene, hasGraphicsDevice: true);
            BuildIslandTerrain(assets);
            BuildBeanShowcase(assets);
            ConfigureCinematicCamera(scene);
        }

        private void BuildKeyLight()
        {
            var lightGo = new GameObject("AuthKeyLight", typeof(Light)) { layer = 0 };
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
            var mesh = ArenaTerrainSurface.BuildMesh();
            ownedMeshes.Add(mesh);

            var grassTex = CreateGrassTexture();
            var cliffTex = CreateCliffTexture();
            ownedTextures.Add(grassTex);
            ownedTextures.Add(cliffTex);

            var template = assets != null ? assets.FloorTemplate : null;
            var themes = new[]
            {
                ("AuthIsland1_Meadow", new Color(0.40f, 0.68f, 0.30f, 1f), 0.08f),
                ("AuthIsland2_Sandstone", new Color(0.76f, 0.64f, 0.40f, 1f), 0.06f),
                ("AuthIsland3_AutumnGrove", new Color(0.52f, 0.58f, 0.24f, 1f), 0.08f),
                ("AuthIsland4_VolcanicSlate", new Color(0.42f, 0.46f, 0.52f, 1f), 0.12f),
                ("AuthIsland5_GoldenHighland", new Color(0.68f, 0.56f, 0.28f, 1f), 0.09f)
            };

            var mats = new Material[themes.Length + 1];
            for (var i = 0; i < themes.Length; i++)
            {
                mats[i] = CreateLitMaterial(template, themes[i].Item1, themes[i].Item2, themes[i].Item3, grassTex);
                ownedMaterials.Add(mats[i]);
            }
            mats[themes.Length] = CreateLitMaterial(template, "AuthCliffSurface", new Color(0.47f, 0.45f, 0.41f, 1f), 0.06f, cliffTex);
            ownedMaterials.Add(mats[themes.Length]);

            // Visual-only terrain: MeshFilter + MeshRenderer, zero MeshCollider.
            var terrainGo = new GameObject("AuthIslandTerrain", typeof(MeshFilter), typeof(MeshRenderer)) { layer = 0 };
            terrainGo.transform.SetParent(transform, false);
            terrainGo.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = terrainGo.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = mats;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        private void BuildBeanShowcase(AuthMenuStageAssets assets)
        {
            var prefab = assets != null ? assets.BeanPrefab : null;
            if (prefab == null) return;

            var slots = assets.BeanSlotMaterials;
            // Place two authentic Beans on the right half of Đảo 1 (UndulatingMeadow) so they frame cleanly opposite the left Auth card.
            SpawnVisualBean(prefab, slots, slotIndex: 0, name: "AuthHeroBean",
                x: 2.35f, z: 0.65f, yawDeg: 196f, scale: 1.32f, phase: 0.0f, swayDeg: 2.2f, bobAmp: 0.03f);
            SpawnVisualBean(prefab, slots, slotIndex: 1, name: "AuthCompanionBean",
                x: 4.55f, z: 2.55f, yawDeg: 214f, scale: 1.08f, phase: 1.7f, swayDeg: 2.6f, bobAmp: 0.025f);
        }

        private void SpawnVisualBean(GameObject prefab, Material[] slots, int slotIndex, string name,
            float x, float z, float yawDeg, float scale, float phase, float swayDeg, float bobAmp)
        {
            // Instantiate under an inactive holder so prefab MonoBehaviours never execute Awake/OnEnable before stripping.
            var holder = new GameObject("BeanStripHolder");
            holder.SetActive(false);
            var bean = Instantiate(prefab, holder.transform);
            bean.name = name;

            // Apply original slot skin material before stripping runtime behaviours.
            if (slots != null && slotIndex < slots.Length && slots[slotIndex] != null)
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

            // Visual-only stage: strip all gameplay/networking/physics components while inactive.
            foreach (var mb in bean.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
            foreach (var col in bean.GetComponentsInChildren<Collider>(true)) DestroyImmediate(col);
            foreach (var rb in bean.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);
            foreach (var t in bean.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;

            // Hide held weapon stick so Beans pose in a friendly, welcoming idle stance.
            var stick = bean.transform.Find("WeaponSocket");
            if (stick != null) stick.gameObject.SetActive(false);

            bean.transform.SetParent(transform, false);
            DestroyImmediate(holder);

            var groundY = (float)ArenaTerrain.Height(x, z);
            // BeanVisual root origin sits near capsule center; offset by ~0.95 * scale so feet rest naturally on meadow grass.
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
                cam = roots[i].GetComponentInChildren<Camera>(true);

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
                var camGo = new GameObject("AuthStageCamera", typeof(Camera)) { layer = 0 };
                camGo.transform.SetParent(transform, false);
                cam = camGo.GetComponent<Camera>();
            }

            StageCamera = cam;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.orthographic = false;
            cam.fieldOfView = 42f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 1000f;
            cam.cullingMask = 1 << 0; // Layer 0 only

            // Cinematic framing: center slightly left of the Bean pair so Beans occupy the right 55% of viewport
            // and the left 45% opens cleanly to sky/floating-island horizon behind the warm cream AuthCard.
            cam.transform.position = new Vector3(0.4f, 3.4f, -6.8f);
            cam.transform.LookAt(new Vector3(0.6f, 1.45f, 3.2f), Vector3.up);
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
                name = "AuthGrassTex",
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
                name = "AuthCliffTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                var strata = Mathf.Sin(y * Mathf.PI * 6f / size) * 0.10f;
                for (var x = 0; x < size; x++)
                {
                    var grain = (((x * 83492791) ^ (y * 297121507)) & 31) / 31f - 0.5f;
                    var shade = Mathf.Clamp01(0.82f + strata + grain * 0.16f);
                    pixels[y * size + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 238f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 230f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 218f), 0, 255),
                        255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static float TileableNoise(float u, float v, int period, int seed)
        {
            var fx = u * period; var fy = v * period;
            var x0 = Mathf.FloorToInt(fx) % period; if (x0 < 0) x0 += period;
            var y0 = Mathf.FloorToInt(fy) % period; if (y0 < 0) y0 += period;
            var x1 = (x0 + 1) % period; var y1 = (y0 + 1) % period;
            var tx = fx - Mathf.Floor(fx); tx = tx * tx * (3f - 2f * tx);
            var ty = fy - Mathf.Floor(fy); ty = ty * ty * (3f - 2f * ty);
            float Hash(int hx, int hy)
            {
                var h = (hx * 374761393) ^ (hy * 668265263) ^ (seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0x7fffffff) / (float)0x7fffffff;
            }
            return Mathf.Lerp(Mathf.Lerp(Hash(x0, y0), Hash(x1, y0), tx), Mathf.Lerp(Hash(x0, y1), Hash(x1, y1), tx), ty);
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
        public static AuthMenuBackgroundStage TryCreateForScene(Scene scene, bool hasGraphicsDevice) => null;
#endif
    }
}
