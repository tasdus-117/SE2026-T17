using System;
using System.Collections.Generic;
using Mirror;
using UnityEngine;

namespace SmallArena.Networking
{
    [Serializable]
    public struct ArenaObstacle
    {
        public PrimitiveType Shape;
        public Vector3 Position;
        public Vector3 Size;
        public Bounds Bounds => new Bounds(Position, Size);
    }

    /// <summary>The server sends complete collider descriptions, including to late joiners.</summary>
    [DefaultExecutionOrder(-100)]
    [RequireComponent(typeof(NetworkIdentity))]
    public sealed class ArenaObstacles : NetworkBehaviour
    {
        public const float FallHeight = -5f;
        public const float Clearance = 0.35f;
        [SerializeField] private Collider floor = null;
#if !UNITY_SERVER
        [SerializeField] private Material material = null;
        private Material rockMaterial;
        private Material rockAccentMaterial;
        private Material barkMaterial;
        private Material foliageMaterial;
        private static Mesh cachedSphereMesh;
        private static Mesh cachedCubeMesh;
#endif
        [SerializeField] private GameObject[] reservedSpawns = new GameObject[0];
        private readonly SyncList<ArenaObstacle> networkLayout = new SyncList<ArenaObstacle>();
        [SyncVar] private int obstacleSeed;
        [SyncVar] private bool hasObstacleSeed;
        public int ObstacleSeed => obstacleSeed;
        public bool HasObstacleSeed => hasObstacleSeed;
        private List<ArenaObstacle> offlineLayout = new List<ArenaObstacle>();
        public IReadOnlyList<ArenaObstacle> Layout => NetworkServer.active || NetworkClient.active ? networkLayout : offlineLayout;
        public IReadOnlyList<Bounds> ReservedBounds => GetReservations();
        public Collider FloorCollider => floor;

        private void Awake()
        {
            if (!NetworkServer.active && !NetworkClient.active) Generate(false);
        }

        public override void OnStartServer()
        {
            // Awake may have previewed offline geometry when hosting directly in this scene.
            if (networkLayout.Count == 0) Generate(true);
        }

        public override void OnStartClient() => RenderLayout();

        private void Generate(bool networked)
        {
            if (floor != null && floor.TryGetComponent<ArenaTerrainSurface>(out var terrain)) terrain.EnsureBuilt();
            obstacleSeed = Guid.NewGuid().GetHashCode(); hasObstacleSeed = true;
            var generated = CreateLayout(obstacleSeed, ColliderBounds(floor, floor.transform.position), GetReservations());
            if (networked) foreach (var obstacle in generated) networkLayout.Add(obstacle);
            else offlineLayout = generated;
            RenderLayout();
        }

        private List<Bounds> GetReservations()
        {
            var result = new List<Bounds>();
            foreach (var spawn in reservedSpawns)
            {
                if (spawn == null) continue;
                var collider = spawn.GetComponent<Collider>();
                // Disabled offline roots still reserve their authored collider dimensions.
                if (collider != null) result.Add(ColliderBounds(collider, spawn.transform.position));
                else
                {
                    var prefab = NetworkManager.singleton != null ? NetworkManager.singleton.playerPrefab : null;
                    var playerCollider = prefab != null ? prefab.GetComponent<Collider>() : reservedSpawns[0].GetComponent<Collider>();
                    result.Add(ColliderBounds(playerCollider, spawn.transform.position));
                }
            }
            return result;
        }

        public static Bounds ColliderBounds(Collider collider, Vector3 position)
        {
            Vector3 center, size;
            if (collider is CharacterController character)
            { center = character.center; size = new Vector3(character.radius * 2, character.height, character.radius * 2); }
            else if (collider is BoxCollider box) { center = box.center; size = box.size; }
            else if (collider is CapsuleCollider capsule)
            { center = capsule.center; size = Vector3.one * capsule.radius * 2; size[capsule.direction] = Mathf.Max(capsule.height, capsule.radius * 2); }
            else if (collider is MeshCollider meshCollider && meshCollider.sharedMesh != null)
            { var meshBounds = meshCollider.sharedMesh.bounds; center = meshBounds.center; size = meshBounds.size; }
            else throw new InvalidOperationException("Unsupported spawn collider: " + collider);
            var scale = collider.transform.lossyScale;
            size = Vector3.Scale(size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            var rotation = collider.transform.rotation;
            var x = rotation * new Vector3(size.x, 0, 0);
            var y = rotation * new Vector3(0, size.y, 0);
            var z = rotation * new Vector3(0, 0, size.z);
            size = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(position + rotation * Vector3.Scale(center, scale), size);
        }

        public static List<ArenaObstacle> CreateLayout(int seed, Bounds surface, IReadOnlyList<Bounds> reservations)
        {
            var random = new System.Random(seed);
            var centerCount = random.Next(3, 7);
            var shapes = new[] { PrimitiveType.Cube, PrimitiveType.Sphere, PrimitiveType.Capsule };
            var firstShape = random.Next(3);
            var result = new List<ArenaObstacle>();
            var centerIsland = SmallArena.Domain.ArenaTerrain.Islands[0];
            for (var index = 0; index < centerCount; index++)
            {
                var shape = shapes[index == 0 ? firstShape : index == 1 ? (firstShape + random.Next(1, 3)) % 3 : random.Next(3)];
                PlaceOnIsland(centerIsland, shape, random, reservations, result);
            }
            for (var islandIndex = 1; islandIndex < SmallArena.Domain.ArenaTerrain.Islands.Count; islandIndex++)
            {
                var shape = shapes[random.Next(3)];
                PlaceOnIsland(SmallArena.Domain.ArenaTerrain.Islands[islandIndex], shape, random, reservations, result);
            }
            return result;
        }

        private static void PlaceOnIsland(SmallArena.Domain.ArenaTerrain.IslandRect island, PrimitiveType shape,
            System.Random random, IReadOnlyList<Bounds> reservations, List<ArenaObstacle> result)
        {
            var diameter = 0.9f + (float)random.NextDouble() * 1.1f;
            var height = shape == PrimitiveType.Sphere ? diameter : shape == PrimitiveType.Capsule
                ? diameter * (1.2f + (float)random.NextDouble()) : 1f + (float)random.NextDouble() * 1.8f;
            var size = new Vector3(diameter, height, shape == PrimitiveType.Cube ? 0.9f + (float)random.NextDouble() * 1.1f : diameter);
            var availableX = (float)island.SizeX - size.x - 2 * Clearance;
            var availableZ = (float)island.SizeZ - size.z - 2 * Clearance;
            for (var attempt = 0; attempt < 4096; attempt++)
            {
                if (availableX <= 0 || availableZ <= 0) break;
                var x = (float)island.CenterX + ((float)random.NextDouble() - 0.5f) * availableX;
                var z = (float)island.CenterZ + ((float)random.NextDouble() - 0.5f) * availableZ;
                var baseY = (float)SmallArena.Domain.ArenaTerrain.MinHeight(
                    x - size.x * 0.5f, z - size.z * 0.5f, x + size.x * 0.5f, z + size.z * 0.5f);
                var candidate = new ArenaObstacle { Shape = shape, Position = new Vector3(x, baseY + height * 0.5f, z), Size = size };
                var padded = candidate.Bounds;
                padded.Expand(Clearance * 2);
                var blocked = false;
                foreach (var reserved in reservations)
                    if (OverlapsHorizontal(padded, reserved)) { blocked = true; break; }
                foreach (var previous in result)
                    if (OverlapsHorizontal(padded, previous.Bounds)) { blocked = true; break; }
                if (blocked) continue;
                result.Add(candidate);
                return;
            }
            throw new InvalidOperationException("Arena cannot fit the requested obstacles with spawn clearance.");
        }

        private static bool OverlapsHorizontal(Bounds a, Bounds b) =>
            a.min.x <= b.max.x && a.max.x >= b.min.x && a.min.z <= b.max.z && a.max.z >= b.min.z;

        private void RenderLayout()
        {
            foreach (Transform child in transform)
            { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            foreach (var obstacle in Layout)
            {
#if UNITY_SERVER
                // Match Unity primitive collider defaults without constructing meshes or renderers.
                var root = new GameObject();
                switch (obstacle.Shape)
                {
                    case PrimitiveType.Cube: root.AddComponent<BoxCollider>(); break;
                    case PrimitiveType.Sphere: root.AddComponent<SphereCollider>(); break;
                    case PrimitiveType.Capsule: root.AddComponent<CapsuleCollider>(); break;
                    default: throw new InvalidOperationException("Unsupported arena obstacle shape: " + obstacle.Shape);
                }
#else
                var root = GameObject.CreatePrimitive(obstacle.Shape);
#endif
                root.name = "Obstacle_" + obstacle.Shape;
                root.layer = LayerMask.NameToLayer("Environment");
                root.transform.SetParent(transform, false);
                root.transform.position = obstacle.Position;
                root.transform.localScale = obstacle.Shape == PrimitiveType.Capsule
                    ? new Vector3(obstacle.Size.x, obstacle.Size.y / 2, obstacle.Size.z) : obstacle.Size;
#if !UNITY_SERVER
                ApplyObstacleVisual(root, obstacle);
#endif
            }
            Physics.SyncTransforms();
        }

#if !UNITY_SERVER
        private void EnsureObstacleMaterials()
        {
            if (rockMaterial != null) return;
            rockMaterial = MakeObstacleMaterial("ObstacleRock", new Color(0.47f, 0.46f, 0.43f, 1f), 0.10f);
            rockAccentMaterial = MakeObstacleMaterial("ObstacleRockAccent", new Color(0.36f, 0.37f, 0.35f, 1f), 0.08f);
            barkMaterial = MakeObstacleMaterial("ObstacleTreeBark", new Color(0.42f, 0.28f, 0.16f, 1f), 0.08f);
            foliageMaterial = MakeObstacleMaterial("ObstacleTreeFoliage", new Color(0.20f, 0.52f, 0.21f, 1f), 0.15f);
        }

        private Material MakeObstacleMaterial(string matName, Color color, float smoothness)
        {
            var mat = material != null
                ? new Material(material)
                : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.name = matName;
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            mat.SetFloat("_Smoothness", smoothness);
            return mat;
        }

        private static Mesh SharedPrimitiveMesh(PrimitiveType primitive, ref Mesh cache)
        {
            if (cache != null) return cache;
            var temp = GameObject.CreatePrimitive(primitive);
            cache = temp.GetComponent<MeshFilter>().sharedMesh;
            DestroyImmediate(temp);
            return cache;
        }

        private void ApplyObstacleVisual(GameObject root, ArenaObstacle obstacle)
        {
            EnsureObstacleMaterials();
            var renderer = root.GetComponent<MeshRenderer>();
            if (obstacle.Shape == PrimitiveType.Capsule)
            {
                renderer.sharedMaterial = barkMaterial;
                // Decorative tree canopy: visual-only child meshes with zero colliders.
                var canopy = new GameObject("TreeCanopy");
                canopy.layer = 0;
                canopy.transform.SetParent(root.transform, false);
                var sphereMesh = SharedPrimitiveMesh(PrimitiveType.Sphere, ref cachedSphereMesh);
                AddVisualPart(canopy.transform, "CrownMain", sphereMesh, foliageMaterial,
                    new Vector3(0f, 0.85f, 0f), new Vector3(1.55f, 0.95f, 1.55f));
                AddVisualPart(canopy.transform, "CrownTop", sphereMesh, foliageMaterial,
                    new Vector3(0.15f, 1.25f, -0.1f), new Vector3(1.1f, 0.72f, 1.1f));
                return;
            }

            renderer.sharedMaterial = rockMaterial;
            var cap = new GameObject("RockDetail");
            cap.layer = 0;
            cap.transform.SetParent(root.transform, false);
            var detailMesh = obstacle.Shape == PrimitiveType.Sphere
                ? SharedPrimitiveMesh(PrimitiveType.Sphere, ref cachedSphereMesh)
                : SharedPrimitiveMesh(PrimitiveType.Cube, ref cachedCubeMesh);
            AddVisualPart(cap.transform, "RockCrest", detailMesh, rockAccentMaterial,
                new Vector3(0.06f, 0.34f, -0.05f), new Vector3(0.72f, 0.36f, 0.72f));
        }

        private static void AddVisualPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.layer = 0;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private void OnDestroy()
        {
            if (rockMaterial != null) { Destroy(rockMaterial); rockMaterial = null; }
            if (rockAccentMaterial != null) { Destroy(rockAccentMaterial); rockAccentMaterial = null; }
            if (barkMaterial != null) { Destroy(barkMaterial); barkMaterial = null; }
            if (foliageMaterial != null) { Destroy(foliageMaterial); foliageMaterial = null; }
        }
#endif
    }
}
