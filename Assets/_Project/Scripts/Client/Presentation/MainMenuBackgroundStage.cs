using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SmallArena.Client.Presentation
{
    /// <summary>Visual-only real-time 3D MainMenu backdrop.</summary>
    [DisallowMultipleComponent]
    public sealed class MainMenuBackgroundStage : MonoBehaviour
    {
        public const string RootObjectName = "MainMenuBackgroundStage";

        public static readonly Vector3 DefaultCameraPosition = new Vector3(0f, 2.1f, -7.5f);
        public static readonly Vector3 DefaultCameraLookTarget = new Vector3(0f, 1.55f, -0.5f);
        public const float DefaultCameraFov = 48f;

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
            public Quaternion BaseRotation;
            public Vector3[] PoseVertices;
            public Vector3[] SoleVertices;
            public float Height;
            public float GroundY, LeftGroundY, RightGroundY;
            public bool Placed;
            public float Phase;
            public float SwayDegrees;
            public float ViewportX;
            public float ProjectedHeight;
        }

        private readonly List<IdleActor> idleActors = new List<IdleActor>(4);
        private float lastAspect;
        private Vector3[] terrainVertices;
        private int[] terrainTriangles;
        private bool built;
        private Camera modifiedSceneCamera;
        private Light createdKeyLight;
        private Light prevSun;
        private bool hasSavedSun;
        private CameraClearFlags prevClearFlags;
        private bool prevOrthographic;
        private float prevFov;
        private float prevNear, prevFar;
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
            ConfigureCinematicCamera(scene);
            BuildBeanShowcase(assets);
            LayoutActors();
        }

        private void BuildKeyLight()
        {
            var lightGo = new GameObject("MainMenuKeyLight", typeof(Light)) { layer = 0 };
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 18f, 0f);
            lightGo.transform.localRotation = Quaternion.Euler(50f, -30f, 0f);

            var light = lightGo.GetComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.useColorTemperature = true;
            light.colorTemperature = 5000f;
            light.intensity = 2f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 1f;
            light.shadowBias = 0.05f;
            light.shadowNormalBias = 0.4f;

            prevSun = RenderSettings.sun;
            hasSavedSun = true;
            createdKeyLight = light;
            RenderSettings.sun = light;
        }

        private void BuildIslandTerrain(AuthMenuStageAssets assets)
        {
            var mesh = ArenaTerrainSurface.BuildSingleIslandMesh(1);
            ownedMeshes.Add(mesh);
            var mats = ArenaTerrainSurface.CreateIslandPresentationMaterials(1, assets != null ? assets.FloorTemplate : null, ownedTextures);
            ownedMaterials.AddRange(mats);

            var terrainGo = new GameObject("MainMenuIslandTerrain", typeof(MeshFilter), typeof(MeshRenderer)) { layer = 0 };
            terrainGo.transform.SetParent(transform, false);
            var island = ArenaTerrain.Islands[1];
            terrainGo.transform.localPosition = new Vector3(-(float)island.CenterX, 0f, -(float)island.CenterZ);
            terrainGo.GetComponent<MeshFilter>().sharedMesh = mesh;
            terrainVertices = mesh.vertices;
            for (var i = 0; i < terrainVertices.Length; i++)
                terrainVertices[i] = terrainGo.transform.TransformPoint(terrainVertices[i]);
            terrainTriangles = mesh.GetTriangles(0);
            var renderer = terrainGo.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = mats;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        private void BuildBeanShowcase(AuthMenuStageAssets assets)
        {
            var prefab = assets != null ? assets.BeanPrefab : null;
            if (prefab == null) return;
            SpawnActor(prefab, 0, "MainMenuHeroBean", 0.60f, 0.42f);
            SpawnActor(prefab, 1, "MainMenuCompanionBean", 0.49f, 0.35f);
            SpawnActor(prefab, 2, "MainMenuDinoBean", 0.71f, 0.35f);
            SpawnActor(prefab, 3, "MainMenuOtterBean", 0.84f, 0.42f);
        }

        private static GameObject SpawnVisualBeanClone(GameObject prefab, Transform parent, int slotIndex, string name)
        {
            // Instantiate under an inactive holder so prefab MonoBehaviours never execute Awake/OnEnable before stripping.
            var holder = new GameObject("BeanStripHolder");
            holder.SetActive(false);
            var bean = Instantiate(prefab, holder.transform);
            bean.name = name;

            if (bean.TryGetComponent<BeanVisual>(out var visual))
                visual.ApplyStaticMenuPose(slotIndex);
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

        private void SpawnActor(GameObject prefab, int slotIndex, string name, float viewportX, float projectedHeight)
        {
            var bean = SpawnVisualBeanClone(prefab, transform, slotIndex, name);
            bean.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            bean.transform.localScale = Vector3.one;
            var body = bean.GetComponentInChildren<SkinnedMeshRenderer>();
            if (body == null) { Destroy(bean); return; }
            var baked = new Mesh();
            body.BakeMesh(baked, false);
            var vertices = baked.vertices;
            Destroy(baked);
            var lowest = float.PositiveInfinity;
            var highest = float.NegativeInfinity;
            // BakeMesh(false) on the imported rig returns posed distances in metres; applying lossyScale again would scale them by ~200.
            for (var i = 0; i < vertices.Length; i++)
            {
                vertices[i] = bean.transform.InverseTransformPoint(body.transform.position + body.transform.rotation * vertices[i]);
                lowest = Mathf.Min(lowest, vertices[i].y);
                highest = Mathf.Max(highest, vertices[i].y);
            }
            var soles = new List<Vector3>();
            foreach (var vertex in vertices)
                if (vertex.y <= lowest + 0.10f) soles.Add(vertex);
            idleActors.Add(new IdleActor
            {
                Target = bean.transform,
                BaseRotation = bean.transform.rotation,
                PoseVertices = vertices,
                SoleVertices = soles.ToArray(),
                Height = highest - lowest,
                ViewportX = viewportX,
                ProjectedHeight = projectedHeight,
                Phase = slotIndex * 1.7f,
                SwayDegrees = 2.2f
            });
        }

        private bool SampleSurface(Vector3 point, out float height, out Vector3 normal)
        {
            for (var i = 0; i < terrainTriangles.Length; i += 3)
            {
                var a = terrainVertices[terrainTriangles[i]];
                var b = terrainVertices[terrainTriangles[i + 1]];
                var c = terrainVertices[terrainTriangles[i + 2]];
                var ab = b - a;
                var ac = c - a;
                var ap = point - a;
                var determinant = ab.x * ac.z - ab.z * ac.x;
                if (Mathf.Abs(determinant) < 0.000001f) continue;
                var u = (ap.x * ac.z - ap.z * ac.x) / determinant;
                var v = (ab.x * ap.z - ab.z * ap.x) / determinant;
                if (u < -0.00001f || v < -0.00001f || u + v > 1.00001f) continue;
                height = a.y + u * ab.y + v * ac.y;
                normal = Vector3.Cross(ab, ac).normalized;
                if (normal.y < 0f) normal = -normal;
                return true;
            }
            height = 0f;
            normal = Vector3.up;
            return false;
        }

        private float SupportHeight(IdleActor actor, Vector3 point, Quaternion rotation)
        {
            var height = float.NegativeInfinity;
            foreach (var sole in actor.SoleVertices)
            {
                var offset = rotation * sole;
                if (!SampleSurface(point + offset, out var ground, out _)) return float.NaN;
                height = Mathf.Max(height, ground - offset.y);
            }
            return height;
        }

        private bool PlaceActor(ref IdleActor actor, Vector3 point)
        {
            if (StageCamera == null || actor.Target == null || terrainTriangles == null || terrainTriangles.Length < 3)
                return false;
            // Only supported viewport ratios place actors on the island. Move inward if an extreme aspect reaches its edge.
            for (var attempt = 0; attempt < 9; attempt++)
            {
                if (attempt == 8) point = transform.position;
                if (SampleSurface(point, out _, out var normal))
                {
                    var facing = StageCamera.transform.position - point;
                    facing.y = 0f;
                    var lookDir = facing.sqrMagnitude > 0.0001f ? facing : Vector3.back;
                    var candidateRot = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.LookRotation(lookDir);
                    var height = SupportHeight(actor, point, candidateRot);
                    var left = SupportHeight(actor, point, candidateRot * Quaternion.Euler(0f, -actor.SwayDegrees, 0f));
                    var right = SupportHeight(actor, point, candidateRot * Quaternion.Euler(0f, actor.SwayDegrees, 0f));
                    if (!float.IsNaN(height) && !float.IsInfinity(height)
                        && !float.IsNaN(left) && !float.IsInfinity(left)
                        && !float.IsNaN(right) && !float.IsInfinity(right))
                    {
                        actor.BaseRotation = candidateRot;
                        actor.GroundY = height;
                        actor.LeftGroundY = left;
                        actor.RightGroundY = right;
                        actor.Placed = true;
                        point.y = height;
                        actor.Target.SetPositionAndRotation(point, candidateRot);
                        return true;
                    }
                }
                point = Vector3.Lerp(point, transform.position, 0.2f);
            }
            return false;
        }

        private void RestoreOrFallback(ref IdleActor actor, IdleActor previous, Vector3 prevPos, Quaternion prevRot)
        {
            if (previous.Placed && actor.Target != null)
            {
                actor = previous;
                actor.Target.SetPositionAndRotation(prevPos, prevRot);
                return;
            }
            actor.Placed = false;
            actor.BaseRotation = Quaternion.Euler(0f, 180f, 0f);
            actor.GroundY = actor.LeftGroundY = actor.RightGroundY = transform.position.y;
            if (actor.Target != null) actor.Target.SetPositionAndRotation(transform.position, actor.BaseRotation);
        }

        private void LayoutActors()
        {
            if (StageCamera == null) return;
            lastAspect = StageCamera.aspect;
            var aspectFactor = Mathf.Max(1f, Mathf.Sqrt((16f / 9f) / lastAspect));
            var verticalSpan = 2f * Mathf.Tan(StageCamera.fieldOfView * Mathf.Deg2Rad * 0.5f);
            for (var i = 0; i < idleActors.Count; i++)
            {
                var actor = idleActors[i];
                var previous = actor;
                var prevPos = actor.Target != null ? actor.Target.position : transform.position;
                var prevRot = actor.Target != null ? actor.Target.rotation : Quaternion.Euler(0f, 180f, 0f);
                var targetHeight = actor.ProjectedHeight / aspectFactor;
                var distance = actor.Height / (verticalSpan * targetHeight);
                for (var pass = 0; pass < 4; pass++)
                {
                    var point = new Vector3(0f, 0f, StageCamera.transform.position.z + distance);
                    point.x = StageCamera.transform.position.x + (actor.ViewportX - 0.5f) * verticalSpan * distance * lastAspect;
                    if (!PlaceActor(ref actor, point) || !TryProjectedBounds(actor, out var screen) || screen.height <= 0.0001f)
                    {
                        RestoreOrFallback(ref actor, previous, prevPos, prevRot);
                        break;
                    }
                    if (pass < 3) distance *= screen.height / targetHeight;
                    else
                    {
                        var shift = Mathf.Max(0f, 0.40f - screen.xMin) - Mathf.Max(0f, screen.xMax - 0.97f);
                        if (!Mathf.Approximately(shift, 0f))
                        {
                            var validBeforeShift = actor;
                            var posBeforeShift = actor.Target.position;
                            var rotBeforeShift = actor.Target.rotation;
                            point = posBeforeShift;
                            point.x += shift * verticalSpan * distance * lastAspect;
                            if (!PlaceActor(ref actor, point))
                                RestoreOrFallback(ref actor, validBeforeShift, posBeforeShift, rotBeforeShift);
                        }
                    }
                }
                idleActors[i] = actor;
            }
        }

        private bool TryProjectedBounds(IdleActor actor, out Rect bounds)
        {
            bounds = default;
            if (StageCamera == null || actor.Target == null || !actor.Placed
                || actor.PoseVertices == null || actor.PoseVertices.Length == 0)
                return false;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            var matrix = StageCamera.projectionMatrix * StageCamera.worldToCameraMatrix * actor.Target.localToWorldMatrix;
            var validCount = 0;
            foreach (var vertex in actor.PoseVertices)
            {
                var clip = matrix * new Vector4(vertex.x, vertex.y, vertex.z, 1f);
                if (clip.w <= 0.0001f) continue;
                var vx = 0.5f + 0.5f * clip.x / clip.w;
                var vy = 0.5f + 0.5f * clip.y / clip.w;
                if (float.IsNaN(vx) || float.IsInfinity(vx) || float.IsNaN(vy) || float.IsInfinity(vy)) continue;
                var point = new Vector2(vx, vy);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
                validCount++;
            }
            if (validCount == 0) return false;
            var width = max.x - min.x;
            var height = max.y - min.y;
            if (width <= 0f || height <= 0f || float.IsNaN(width) || float.IsInfinity(width) || float.IsNaN(height) || float.IsInfinity(height))
                return false;
            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;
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
                prevNear = cam.nearClipPlane;
                prevFar = cam.farClipPlane;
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
            if (StageCamera != null && !Mathf.Approximately(lastAspect, StageCamera.aspect)) LayoutActors();
            var t = Time.unscaledTime;
            for (var i = 0; i < idleActors.Count; i++)
            {
                var a = idleActors[i];
                if (a.Target == null || !a.Placed) continue;
                var wave = Mathf.Sin(t * 2.1f + a.Phase);
                var point = a.Target.position;
                // Interpolate cached sole contact heights; idle never queries or bakes a mesh.
                point.y = Mathf.Lerp(a.GroundY, wave < 0f ? a.LeftGroundY : a.RightGroundY, Mathf.Abs(wave));
                a.Target.SetPositionAndRotation(point, a.BaseRotation * Quaternion.Euler(0f, wave * a.SwayDegrees, 0f));
            }
        }

        private void OnDestroy()
        {
            if (modifiedSceneCamera != null)
            {
                modifiedSceneCamera.clearFlags = prevClearFlags;
                modifiedSceneCamera.orthographic = prevOrthographic;
                modifiedSceneCamera.fieldOfView = prevFov;
                modifiedSceneCamera.nearClipPlane = prevNear;
                modifiedSceneCamera.farClipPlane = prevFar;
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
