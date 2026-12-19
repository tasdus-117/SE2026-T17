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
        private Material foliageLightMaterial;
        private Mesh meadowVegetationMesh, meadowPetalMesh;

        private Mesh trunkMesh;
        private Mesh boulderMesh;
        private Mesh cliffRockMesh;
        private static Mesh cachedSphereMesh;
#endif
        [SerializeField] private GameObject[] reservedSpawns = new GameObject[0];
        private readonly SyncList<ArenaObstacle> networkLayout = new SyncList<ArenaObstacle>();
        [SyncVar] private int obstacleSeed;
        [SyncVar] private bool hasObstacleSeed;
        public int ObstacleSeed => obstacleSeed;
        public bool HasObstacleSeed => hasObstacleSeed;
        private List<ArenaObstacle> offlineLayout = new List<ArenaObstacle>();
        private readonly List<Collider> generatedColliders = new List<Collider>();

        public bool BlocksSpawnClearance(Bounds clearance)
        {
            // Reserve the whole spawn volume, including capsule AABB corners that exact physics queries miss.
            foreach (var collider in generatedColliders)
                if (collider != null && collider.enabled && collider.gameObject.activeInHierarchy
                    && clearance.Intersects(collider.bounds)) return true;
            return false;
        }
        public IReadOnlyList<ArenaObstacle> Layout => NetworkServer.active || NetworkClient.active ? networkLayout : offlineLayout;
        public IReadOnlyList<Bounds> ReservedBounds { get; private set; } = Array.Empty<Bounds>();
        public Collider FloorCollider => floor;

        private void Awake()
        {
            // Some authored spawn anchors are actor roots. Offline initialization moves those roots after Awake.
            ReservedBounds = GetReservations().AsReadOnly();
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
            var generated = CreateLayout(obstacleSeed, ColliderBounds(floor, floor.transform.position), ReservedBounds);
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
            var centerCount = random.Next(4, 8);
            var shapes = new[] { PrimitiveType.Cube, PrimitiveType.Sphere, PrimitiveType.Capsule };
            var firstShape = random.Next(3);
            var result = new List<ArenaObstacle>();
            var centerIsland = SmallArena.Domain.ArenaTerrain.BaselineMeadow;
            for (var index = 0; index < centerCount; index++)
            {
                var shape = shapes[index == 0 ? firstShape : index == 1 ? (firstShape + random.Next(1, 3)) % 3 : random.Next(3)];
                PlaceOnIsland(centerIsland, shape, random, reservations, result);
            }
            for (var islandIndex = 1; islandIndex < SmallArena.Domain.ArenaTerrain.Islands.Count; islandIndex++)
            {
                var island = SmallArena.Domain.ArenaTerrain.Islands[islandIndex];
                // Islands 2 (index 1, Đảo Dép) and 4 (index 3, Đảo Súng) feature dense rock cover (Cube/Sphere only).
                if (islandIndex == 1 || islandIndex == 3)
                {
                    for (var n = 0; n < 7; n++)
                    {
                        var rockShape = n == 0 ? PrimitiveType.Cube : n == 1 ? PrimitiveType.Sphere
                            : random.Next(2) == 0 ? PrimitiveType.Cube : PrimitiveType.Sphere;
                        PlaceOnIsland(island, rockShape, random, reservations, result);
                    }
                    continue;
                }
                var count = islandIndex == 2 ? 3 : 4;
                for (var n = 0; n < count; n++)
                {
                    var shape = islandIndex == 2 && n < 2 ? PrimitiveType.Capsule : shapes[random.Next(3)];
                    PlaceOnIsland(island, shape, random, reservations, result);
                }
            }
            // Preserve the baseline random stream and satellite layout for every seed.
            result.RemoveRange(0, centerCount);
            var meadow = SmallArena.Domain.ArenaTerrain.Islands[0];
            var meadowCount = 0;
            for (int i = 0; i < 4; i++)
            {
                var angle = (i + .5f) * Mathf.PI * .5f;
                var radial = (float)meadow.RadiusAt(angle) - 1.35f;
                var size = i % 2 == 0 ? new Vector3(.7f, 1.85f, .7f) :
                    i == 1 ? new Vector3(.76f, .52f, .72f) : Vector3.one * .95f;
                var x = radial * Mathf.Cos(angle);
                var z = radial * Mathf.Sin(angle);
                var y = (float)SmallArena.Domain.ArenaTerrain.MinHeight(x-size.x*.5f, z-size.z*.5f, x+size.x*.5f, z+size.z*.5f);
                var obstacle = new ArenaObstacle { Shape = i % 2 == 0 ? PrimitiveType.Capsule : i == 1 ? PrimitiveType.Cube : PrimitiveType.Sphere,
                    Position = new Vector3(x, y + size.y*.5f, z), Size = size };
                var clearance = obstacle.Bounds;
                clearance.Expand(Clearance * 2f);
                var blocked = false;
                foreach (var spawn in reservations)
                    if (OverlapsHorizontal(clearance, spawn)) { blocked = true; break; }
                if (!blocked) result.Insert(meadowCount++, obstacle);
            }
            return result;
        }

        private static void PlaceOnIsland(SmallArena.Domain.ArenaTerrain.IslandShape island, PrimitiveType shape,
            System.Random random, IReadOnlyList<Bounds> reservations, List<ArenaObstacle> result)
        {
            var diameter = shape == PrimitiveType.Capsule
                ? 0.55f + (float)random.NextDouble() * 0.35f
                : 0.9f + (float)random.NextDouble() * 1.1f;
            var height = shape == PrimitiveType.Sphere ? diameter : shape == PrimitiveType.Capsule
                ? 1.8f + (float)random.NextDouble() * 1.2f : 1f + (float)random.NextDouble() * 1.8f;
            var size = new Vector3(diameter, height, shape == PrimitiveType.Cube ? 0.9f + (float)random.NextDouble() * 1.1f : diameter);
            var halfX = size.x * 0.5f;
            var halfZ = size.z * 0.5f;
            var availableX = (float)island.SizeX - size.x - 2 * Clearance;
            var availableZ = (float)island.SizeZ - size.z - 2 * Clearance;
            for (var attempt = 0; attempt < 4096; attempt++)
            {
                if (availableX <= 0 || availableZ <= 0) break;
                var x = (float)island.MinX + halfX + Clearance + (float)random.NextDouble() * availableX;
                var z = (float)island.MinZ + halfZ + Clearance + (float)random.NextDouble() * availableZ;
                if (!island.ContainsFootprint(x - halfX, z - halfZ, x + halfX, z + halfZ, Clearance)) continue;
                var baseY = (float)SmallArena.Domain.ArenaTerrain.MinHeight(
                    x - halfX, z - halfZ, x + halfX, z + halfZ);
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
            generatedColliders.Clear();
            foreach (Transform child in transform)
            { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            foreach (var obstacle in Layout)
            {
#if UNITY_SERVER
                var root = CreateColliderRoot(obstacle.Shape);
#else
                var root = MeadowVisualAssets.ShouldPresent
                    ? GameObject.CreatePrimitive(obstacle.Shape) : CreateColliderRoot(obstacle.Shape);
#endif
                generatedColliders.Add(root.GetComponent<Collider>());
                root.name = "Obstacle_" + obstacle.Shape;
                root.layer = LayerMask.NameToLayer("Environment");
                root.transform.SetParent(transform, false);
                root.transform.position = obstacle.Position;
                root.transform.localScale = obstacle.Shape == PrimitiveType.Capsule
                    ? new Vector3(obstacle.Size.x, obstacle.Size.y / 2, obstacle.Size.z) : obstacle.Size;
#if !UNITY_SERVER
                if (MeadowVisualAssets.ShouldPresent) ApplyObstacleVisual(root, obstacle);
#endif
            }
#if !UNITY_SERVER
            if (MeadowVisualAssets.ShouldPresent) AddMeadowVegetation();
#endif
            Physics.SyncTransforms();
        }

        // Match Unity primitive collider defaults without creating renderers on dedicated servers.
        private static GameObject CreateColliderRoot(PrimitiveType shape)
        {
            var root = new GameObject();
            switch (shape)
            {
                case PrimitiveType.Cube: root.AddComponent<BoxCollider>(); break;
                case PrimitiveType.Sphere: root.AddComponent<SphereCollider>(); break;
                case PrimitiveType.Capsule: root.AddComponent<CapsuleCollider>(); break;
                default: throw new InvalidOperationException("Unsupported arena obstacle shape: " + shape);
            }
            return root;
        }

#if !UNITY_SERVER
        private void AddMeadowVegetation()
        {
            if (meadowVegetationMesh != null) Destroy(meadowVegetationMesh);
            if (meadowPetalMesh != null) Destroy(meadowPetalMesh);
            var island = SmallArena.Domain.ArenaTerrain.Islands[0];
            var decor = new GameObject("MeadowVegetation");
            decor.transform.SetParent(transform, false);
            var grass = MeadowVisualAssets.Mesh("Meadow_Grass");
            var bush = MeadowVisualAssets.Mesh("Meadow_FlowerBush");
            var petals = MeadowVisualAssets.Mesh("Meadow_FlowerPetals");
            var leaves = new List<CombineInstance>();
            var flowers = new List<CombineInstance>();
            var random = new System.Random(15021);
            for (int i = 0; i < 64; i++)
            {
                double angle = i * System.Math.PI * 2 / 64 + random.NextDouble() * .045;
                double radius = island.RadiusAt(angle) * (.79 + random.NextDouble() * .08);
                float x = (float)(System.Math.Cos(angle) * radius), z = (float)(System.Math.Sin(angle) * radius);
                if (!island.Contains(x, z, .8) || x*x + z*z < 72) continue;
                var point = new Vector3(x, (float)island.HeightAt(x, z), z);
                var clearance = new Bounds(point + Vector3.up * .25f, new Vector3(.8f, .5f, .8f));
                bool blocked = false;
                foreach (var reserved in ReservedBounds)
                    if (OverlapsHorizontal(clearance, reserved)) { blocked = true; break; }
                foreach (var obstacle in Layout)
                    if (OverlapsHorizontal(clearance, obstacle.Bounds)) { blocked = true; break; }
                if (blocked) continue;
                var matrix = Matrix4x4.TRS(point, Quaternion.Euler(0, (float)angle * Mathf.Rad2Deg, 0), Vector3.one);
                leaves.Add(new CombineInstance { mesh = i % 5 == 0 ? bush : grass, transform = matrix });
                if (i % 5 == 0) flowers.Add(new CombineInstance { mesh = petals, transform = matrix });
            }
            meadowVegetationMesh = Combine("MeadowLeaves", leaves, "Grass");
            meadowPetalMesh = Combine("MeadowFlowers", flowers, "Flower");
            var vegetationLod = decor.AddComponent<LODGroup>();
            vegetationLod.SetLODs(new[] { new LOD(.40f, decor.GetComponentsInChildren<Renderer>()) });
            vegetationLod.RecalculateBounds();

            Mesh Combine(string name, List<CombineInstance> parts, string materialName)
            {
                if (parts.Count == 0) return null;
                var mesh = new Mesh { name = name };
                mesh.CombineMeshes(parts.ToArray());
                var part = AddVisualPart(decor.transform, name, mesh, MeadowVisualAssets.Material(materialName),
                    Vector3.zero, Vector3.one);
                part.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return mesh;
            }
        }

        private void EnsureObstacleMaterials()
        {
            if (rockMaterial != null) return;
            rockMaterial = MakeObstacleMaterial("ObstacleRock", new Color(0.50f, 0.49f, 0.45f, 1f), 0.08f);
            rockAccentMaterial = MakeObstacleMaterial("ObstacleRockAccent", new Color(0.38f, 0.39f, 0.36f, 1f), 0.06f);
            barkMaterial = MakeObstacleMaterial("ObstacleTreeBark", new Color(0.42f, 0.27f, 0.15f, 1f), 0.06f);
            foliageMaterial = MakeObstacleMaterial("ObstacleTreeFoliage", new Color(0.18f, 0.50f, 0.20f, 1f), 0.12f);
            foliageLightMaterial = MakeObstacleMaterial("ObstacleTreeFoliageLight", new Color(0.28f, 0.62f, 0.25f, 1f), 0.14f);
            trunkMesh = BuildTrunkMesh();
            boulderMesh = BuildFacetedRockMesh(isPillar: false);
            cliffRockMesh = BuildFacetedRockMesh(isPillar: true);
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

        public static Mesh BuildTrunkMesh()
        {
            const int sides = 10;
            // Local capsule space spans y in [-1, 1]; taper from flared roots to slender upper trunk.
            var rings = new[]
            {
                (-1.00f, 0.46f),
                (-0.72f, 0.43f),
                ( 0.15f, 0.40f),
                ( 0.92f, 0.34f)
            };
            var verts = new List<Vector3>(rings.Length * (sides + 1) + sides + 2);
            var tris = new List<int>((rings.Length - 1) * sides * 6 + sides * 3);
            for (var r = 0; r < rings.Length; r++)
            {
                var (y, radius) = rings[r];
                for (var s = 0; s <= sides; s++)
                {
                    var a = s * Mathf.PI * 2f / sides;
                    var flare = r == 0 ? 1f + 0.08f * Mathf.Cos(a * 5f) : 1f;
                    verts.Add(new Vector3(Mathf.Cos(a) * radius * flare, y, Mathf.Sin(a) * radius * flare));
                }
            }
            var stride = sides + 1;
            for (var r = 0; r < rings.Length - 1; r++)
            {
                for (var s = 0; s < sides; s++)
                {
                    var v00 = r * stride + s;
                    var v10 = v00 + 1;
                    var v01 = v00 + stride;
                    var v11 = v01 + 1;
                    // Outward winding around +Y cylinder axis.
                    tris.Add(v00); tris.Add(v01); tris.Add(v10);
                    tris.Add(v10); tris.Add(v01); tris.Add(v11);
                }
            }
            var topCenter = verts.Count;
            var topY = rings[rings.Length - 1].Item1;
            var topR = rings[rings.Length - 1].Item2;
            verts.Add(new Vector3(0f, topY, 0f));
            var ringStart = verts.Count;
            for (var s = 0; s <= sides; s++)
            {
                var a = s * Mathf.PI * 2f / sides;
                verts.Add(new Vector3(Mathf.Cos(a) * topR, topY, Mathf.Sin(a) * topR));
            }
            for (var s = 0; s < sides; s++)
            {
                tris.Add(topCenter); tris.Add(ringStart + s + 1); tris.Add(ringStart + s);
            }
            var mesh = new Mesh { name = "ObstacleTrunkMesh" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh BuildFacetedRockMesh(bool isPillar)
        {
            const int slices = 8;
            var rings = isPillar
                ? new[] { (-0.50f, 0.50f), (-0.15f, 0.48f), (0.30f, 0.43f), (0.50f, 0.30f) }
                : new[] { (-0.48f, 0.24f), (-0.20f, 0.48f), (0.18f, 0.46f), (0.48f, 0.22f) };
            var grid = new Vector3[rings.Length, slices];
            for (var r = 0; r < rings.Length; r++)
            {
                var (y, radius) = rings[r];
                for (var s = 0; s < slices; s++)
                {
                    var a = (s + (r % 2) * 0.35f) * Mathf.PI * 2f / slices;
                    var jitter = 0.88f + 0.20f * Mathf.Abs(Mathf.Sin(a * 3f + r * 1.7f));
                    var rad = radius * jitter;
                    grid[r, s] = new Vector3(Mathf.Cos(a) * rad, y, Mathf.Sin(a) * rad);
                }
            }
            // Flat-shaded triangles (unshared vertices) give crisp stylized rock facets.
            var verts = new List<Vector3>(300);
            var tris = new List<int>(300);
            void AddTri(Vector3 p0, Vector3 p1, Vector3 p2)
            {
                var i = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2);
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            }
            for (var r = 0; r < rings.Length - 1; r++)
            {
                for (var s = 0; s < slices; s++)
                {
                    var next = (s + 1) % slices;
                    var a = grid[r, s];
                    var b = grid[r, next];
                    var c = grid[r + 1, s];
                    var d = grid[r + 1, next];
                    AddTri(a, c, b);
                    AddTri(b, c, d);
                }
            }
            var topPole = new Vector3(0f, 0.50f, 0f);
            var botPole = new Vector3(0f, -0.50f, 0f);
            for (var s = 0; s < slices; s++)
            {
                var next = (s + 1) % slices;
                AddTri(topPole, grid[rings.Length - 1, next], grid[rings.Length - 1, s]);
                AddTri(botPole, grid[0, s], grid[0, next]);
            }
            var mesh = new Mesh { name = isPillar ? "ObstacleCliffMesh" : "ObstacleBoulderMesh" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void ApplyMeadowVisual(GameObject root, ArenaObstacle obstacle)
        {
            bool tree = obstacle.Shape == PrimitiveType.Capsule;
            int variant = (tree ? 0 : 2) + (obstacle.Position.x < 0 ? 1 : 0);
            var visual = new GameObject("MeadowPropAI", typeof(LODGroup));
            visual.transform.SetParent(root.transform, false);
            var scale = root.transform.localScale;
            visual.transform.localScale = new Vector3(1f/scale.x, 1f/scale.y, 1f/scale.z);
            visual.transform.localPosition = Vector3.down * (obstacle.Size.y * .5f / scale.y);
            root.GetComponent<MeshFilter>().sharedMesh = null;
            root.GetComponent<MeshRenderer>().enabled = false;

            var lods = new LOD[3];
            for (int lod = 0; lod < lods.Length; lod++)
            {
                string model = new[] { "TreeA", "TreeB", "RockA", "RockB" }[variant] + "_LOD" + lod;
                var mesh = MeadowVisualAssets.Mesh(model);
                var part = AddVisualPart(visual.transform, mesh.name, mesh,
                    MeadowVisualAssets.Material(tree ? "Tree" : "Rock"), Vector3.zero, Vector3.one);
                var renderer = part.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode = lod == 0 ? UnityEngine.Rendering.ShadowCastingMode.On :
                    UnityEngine.Rendering.ShadowCastingMode.Off;
                lods[lod] = new LOD(lod == 0 ? .25f : lod == 1 ? .10f : 0f, new Renderer[] { renderer });
            }
            var group = visual.GetComponent<LODGroup>();
            group.SetLODs(lods);
            group.RecalculateBounds();
        }

        private void ApplyObstacleVisual(GameObject root, ArenaObstacle obstacle)
        {
            EnsureObstacleMaterials();
            var filter = root.GetComponent<MeshFilter>();
            var renderer = root.GetComponent<MeshRenderer>();
            bool meadow = SmallArena.Domain.ArenaTerrain.Islands[0].Contains(obstacle.Position.x, obstacle.Position.z);
            if (meadow)
            {
                ApplyMeadowVisual(root, obstacle);
                return;
            }
            var s = root.transform.localScale;
            var invScale = new Vector3(1f / Mathf.Max(0.01f, s.x), 1f / Mathf.Max(0.01f, s.y), 1f / Mathf.Max(0.01f, s.z));

            if (obstacle.Shape == PrimitiveType.Capsule)
            {
                filter.sharedMesh = trunkMesh;
                renderer.sharedMaterial = barkMaterial;
                // Decorative tree canopy: compensated to world meters so foliage puffs stay round and proportional.
                var canopy = new GameObject("TreeCanopy");
                canopy.layer = 0;
                canopy.transform.SetParent(root.transform, false);
                canopy.transform.localScale = invScale;
                var sphereMesh = SharedPrimitiveMesh(PrimitiveType.Sphere, ref cachedSphereMesh);
                var crownY = obstacle.Size.y * 0.44f;
                var r = Mathf.Clamp(obstacle.Size.x * 0.72f, 0.85f, 1.35f);
                AddVisualPart(canopy.transform, "CrownMain", sphereMesh, foliageMaterial,
                    new Vector3(0f, crownY + r * 0.28f, 0f), new Vector3(r * 1.25f, r * 1.05f, r * 1.25f));
                for (var b = 0; b < 3; b++)
                {
                    var ang = b * Mathf.PI * 2f / 3f + 0.4f;
                    AddVisualPart(canopy.transform, "CrownSide" + b, sphereMesh, foliageMaterial,
                        new Vector3(Mathf.Cos(ang) * r * 0.46f, crownY + r * 0.14f, Mathf.Sin(ang) * r * 0.46f),
                        new Vector3(r * 0.90f, r * 0.78f, r * 0.90f));
                }
                AddVisualPart(canopy.transform, "CrownTop", sphereMesh, foliageLightMaterial,
                    new Vector3(r * 0.06f, crownY + r * 0.62f, -r * 0.05f), new Vector3(r * 0.86f, r * 0.76f, r * 0.86f));
                return;
            }

            filter.sharedMesh = obstacle.Shape == PrimitiveType.Sphere ? boulderMesh : cliffRockMesh;
            renderer.sharedMaterial = rockMaterial;
            var detail = new GameObject("RockDetail");
            detail.layer = 0;
            detail.transform.SetParent(root.transform, false);
            detail.transform.localScale = invScale;
            var baseY = -obstacle.Size.y * 0.5f;
            var sideScale = Mathf.Min(obstacle.Size.x, obstacle.Size.z) * 0.55f;
            AddVisualPart(detail.transform, "RockButtress", boulderMesh, rockAccentMaterial,
                new Vector3(obstacle.Size.x * 0.30f, baseY + sideScale * 0.42f, -obstacle.Size.z * 0.22f),
                new Vector3(sideScale, sideScale * 0.85f, sideScale * 0.9f));
        }

        private static GameObject AddVisualPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale)
        {
            var part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            part.layer = 0;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            part.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return part;
        }

        private void OnDestroy()
        {
            if (meadowVegetationMesh != null) Destroy(meadowVegetationMesh);
            if (meadowPetalMesh != null) Destroy(meadowPetalMesh);
            if (rockMaterial != null) { Destroy(rockMaterial); rockMaterial = null; }
            if (rockAccentMaterial != null) { Destroy(rockAccentMaterial); rockAccentMaterial = null; }
            if (barkMaterial != null) { Destroy(barkMaterial); barkMaterial = null; }
            if (foliageMaterial != null) { Destroy(foliageMaterial); foliageMaterial = null; }
            if (foliageLightMaterial != null) { Destroy(foliageLightMaterial); foliageLightMaterial = null; }
            if (trunkMesh != null) { Destroy(trunkMesh); trunkMesh = null; }
            if (boulderMesh != null) { Destroy(boulderMesh); boulderMesh = null; }
            if (cliffRockMesh != null) { Destroy(cliffRockMesh); cliffRockMesh = null; }
        }
#endif
    }
}
