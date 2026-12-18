// Saved-file assertions only; no Unity runtime or asset-import success is implied.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;
using SmallArena.Domain;

internal static class ArenaLayoutVerifier
{
    private sealed class Record
    {
        public long Id;
        public string Type;
        public bool Stripped;
        public YamlMappingNode Data;
    }

    private sealed class Asset
    {
        public string Path;
        public Dictionary<long, Record> Records;
        public IEnumerable<Record> OfType(string type) => Records.Values.Where(item => item.Type == type);
        public Record Only(string type) => OfType(type).Single();
        public Record RootTransform => OfType("Transform").Single(item => !item.Stripped && Id(Field(item.Data, "m_Father")) == 0);
        public Record Named(string name) => OfType("GameObject").Where(item => !item.Stripped).Single(item => Text(item.Data, "m_Name") == name);
        public Record Component(Record owner, string type) => Sequence(Field(owner.Data, "m_Component"))
            .Select(node => Records[Id(Field(Map(node), "component"))]).Single(item => item.Type == type);
    }

    private readonly struct Box
    {
        public Box(Vector3 center, Vector3 size) { Min = center - size / 2; Max = center + size / 2; }
        public Vector3 Min { get; }
        public Vector3 Max { get; }
        public Vector3 Size => Max - Min;
        public bool Overlaps(Box other) => Min.X < other.Max.X && Max.X > other.Min.X
            && Min.Y < other.Max.Y && Max.Y > other.Min.Y && Min.Z < other.Max.Z && Max.Z > other.Min.Z;
    }

    private static int assertions;
    private static readonly Dictionary<string, Asset> parsed = new Dictionary<string, Asset>(StringComparer.OrdinalIgnoreCase);

    public static int Main(string[] args)
    {
        try { Verify(System.IO.Path.GetFullPath(args[0]), System.IO.Path.GetFullPath(args[1]), args[2]); return 0; }
        catch (Exception error) { Console.Error.WriteLine("FAIL: " + error.Message); return 1; }
    }

    private static void Verify(string root, string editor, string resultPath)
    {
        var prefix = System.IO.Path.Combine(root, "Assets/_Project");
        var scenePath = System.IO.Path.GetFullPath(System.IO.Path.Combine(prefix, "Scenes/Arena_MVP.unity"));
        var assetsByGuid = Directory.GetFiles(System.IO.Path.Combine(root, "Assets"), "*.meta", SearchOption.AllDirectories)
            .ToDictionary(ReadGuid, path => path.Substring(0, path.Length - 5));
        var scene = Read(scenePath);
        var mainMenuPath = System.IO.Path.Combine(prefix, "Scenes/MainMenu.unity");
        var mainMenu = Read(mainMenuPath);
        var auth = Read(System.IO.Path.Combine(prefix, "Scenes/AuthMenu.unity"));
        var authControllerGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/UI/AuthMenuController.cs.meta"));
        Check(auth.OfType("MonoBehaviour").Count() == 1 && auth.OfType("MonoBehaviour").Any(item => Text(Map(Field(item.Data, "m_Script")), "guid") == authControllerGuid), "AuthMenu must contain only its account controller, without network/gameplay singletons.");
        Check(auth.OfType("Camera").Count() == 1 && auth.Named("AuthMenu") != null, "AuthMenu must have a UI camera and form host.");
        var inGameMenu = Read(System.IO.Path.Combine(prefix, "Prefabs/UI/InGameMenu.prefab"));
        var networkHud = Read(System.IO.Path.Combine(prefix, "Prefabs/UI/NetworkHUD.prefab"));
        var overhead = Read(System.IO.Path.Combine(prefix, "Prefabs/UI/OpponentHealthBar.prefab"));
        Read(System.IO.Path.Combine(prefix, "Prefabs/Network/NetworkLootItem.prefab"));
        Read(System.IO.Path.Combine(prefix, "Prefabs/Network/ArenaNetworkRoot.prefab"));
        var names = new[] { "Player", "Bot", "WeaponPickup" };
        var prefabs = names.ToDictionary(name => name, name => Read(System.IO.Path.Combine(prefix,
            "Prefabs/" + (name == "WeaponPickup" ? "Combat/" : "Characters/") + name + ".prefab")));
        var materialNames = new[] { "PlayerBlue", "BotRed", "PickupGold", "FloorSlate", "WallGray" };
        foreach (var name in materialNames) Read(System.IO.Path.Combine(prefix, "Art/Materials/" + name + ".mat"));

        var packageRoot = System.IO.Path.Combine(editor, "Data/Resources/PackageManager/BuiltInPackages");
        var packageReferences = new[]
        {
            "com.unity.render-pipelines.universal/Shaders/Lit.shader.meta",
            "com.unity.render-pipelines.universal/Runtime/UniversalAdditionalCameraData.cs.meta",
            "com.unity.render-pipelines.universal/Runtime/UniversalAdditionalLightData.cs.meta",
            "com.unity.render-pipelines.universal/Editor/AssetVersion.cs.meta",
            "com.unity.ugui/Runtime/TMP/TextMeshProUGUI.cs.meta",
            "com.unity.ugui/Runtime/TMP/TMP_InputField.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/RectMask2D.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Layout/CanvasScaler.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Layout/AspectRatioFitter.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Layout/VerticalLayoutGroup.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Layout/LayoutElement.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/ScrollRect.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Scrollbar.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Layout/ContentSizeFitter.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Image.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/VertexModifiers/Outline.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/VertexModifiers/Shadow.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/RawImage.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Button.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/Slider.cs.meta",
            "com.unity.ugui/Runtime/UGUI/UI/Core/GraphicRaycaster.cs.meta",
            "com.unity.ugui/Runtime/UGUI/EventSystem/EventSystem.cs.meta",
            "com.unity.render-pipelines.core/Runtime/Volume/Volume.cs.meta"
        }.Select(path => ReadGuid(System.IO.Path.Combine(packageRoot, path))).ToHashSet();
        var packageCache = System.IO.Path.Combine(root, "Library/PackageCache");
        var inputModuleGuid = ReadGuid(Directory.GetFiles(packageCache, "InputSystemUIInputModule.cs.meta", SearchOption.AllDirectories).Single());
        var uiActionsGuid = ReadGuid(Directory.GetFiles(packageCache, "DefaultInputActions.inputactions.meta", SearchOption.AllDirectories).Single());
        packageReferences.Add(inputModuleGuid);
        packageReferences.Add(uiActionsGuid);
        var litGuid = ReadGuid(System.IO.Path.Combine(packageRoot, "com.unity.render-pipelines.universal/Shaders/Lit.shader.meta"));
        foreach (var asset in parsed.Values.ToArray()) ValidateReferences(asset, assetsByGuid, packageReferences);

        var tagManager = Read(System.IO.Path.Combine(root, "ProjectSettings/TagManager.asset")).Only("TagManager");
        var layers = Sequence(Field(tagManager.Data, "layers")).Select(Scalar).ToArray();
        var expectedLayers = new Dictionary<string, int> { { "Environment", 6 }, { "Player", 7 }, { "Bot", 8 }, { "Pickup", 9 } };
        foreach (var pair in expectedLayers) Check(layers[pair.Value] == pair.Key, "Named layer slot mismatch: " + pair.Key);
        var physics = Read(System.IO.Path.Combine(root, "ProjectSettings/DynamicsManager.asset")).Only("PhysicsManager");
        var layerBytes = Convert.FromHexString(Text(Map(Field(physics.Data, "m_LayerCollisionMatrix")), "_data"));
        Check((BitConverter.ToUInt32(layerBytes, 7 * 4) & (1u << 7)) != 0, "Player must collide with Player.");

        var allowedTypes = new HashSet<string> { "GameObject", "Transform", "MeshFilter", "MeshRenderer", "CharacterController", "CapsuleCollider", "BoxCollider", "Rigidbody", "MonoBehaviour", "PrefabInstance" };
        foreach (var visualName in new[] { "Bean", "GoofyStick", "FishWaterToy" })
        {
            var decoration = Read(System.IO.Path.Combine(prefix, "Prefabs/Visuals/" + visualName + ".prefab"));
            Check(decoration.Records.Values.All(item => new[] { "GameObject", "Transform", "MeshFilter", "MeshRenderer", "SkinnedMeshRenderer", "MonoBehaviour", "PrefabInstance" }.Contains(item.Type)),
                "Visual prefab must have no collider, body, camera or other gameplay component.");
            var scripts = decoration.OfType("MonoBehaviour").ToArray();
            Check(scripts.Length == (visualName == "Bean" ? 1 : 0), "Unexpected visual script.");
            foreach (var script in scripts)
                Check(Text(Map(Field(script.Data, "m_Script")), "guid") == ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Presentation/BeanVisual.cs.meta")), "Only BeanVisual may animate character decoration.");
            ValidateReferences(decoration, assetsByGuid, packageReferences);
        }
        foreach (var name in names)
        {
            var prefab = prefabs[name];
            var objectCount = name == "Player" ? 2 : 1;
            Check(prefab.OfType("GameObject").Count() == objectCount && prefab.OfType("Transform").Count(item => !item.Stripped) == objectCount,
                "Gameplay objects must stay the root and the Player's explicit muzzle anchor.");
            Check(prefab.Records.Values.All(item => allowedTypes.Contains(item.Type)), "Non-structural component in " + name);
            var expectedTypes = new HashSet<string> { "GameObject", "Transform", "MeshFilter", "MeshRenderer" };
            expectedTypes.Add(name == "Player" || name == "Bot" ? "CharacterController" : "BoxCollider");
            if (name == "WeaponPickup") expectedTypes.Add("Rigidbody");
            expectedTypes.Add("MonoBehaviour");
            var expectedCount = expectedTypes.Count + (name == "Player" ? 19 : name == "Bot" ? 3 : 2) + 2;
            expectedTypes.Add("PrefabInstance");
            Check(prefab.Records.Count == expectedCount && expectedTypes.SetEquals(prefab.Records.Values.Select(item => item.Type)), "Unexpected/duplicate prefab component.");
            var owner = prefab.Named(name);
            var layerName = name == "WeaponPickup" ? "Pickup" : name;
            Check(Number(owner.Data, "m_Layer") == expectedLayers[layerName], "Wrong entity layer: " + name);
            Check(Number(owner.Data, "m_IsActive") == 1, "Inactive prefab: " + name);
            var transform = prefab.Component(owner, "Transform");
            var visualInstance = prefab.OfType("PrefabInstance").Single();
            Check(Id(Field(Map(Field(visualInstance.Data, "m_Modification")), "m_TransformParent")) == transform.Id, "VisualRoot must be attached to gameplay root.");
            Check(Text(Map(Field(visualInstance.Data, "m_SourcePrefab")), "guid") == ReadGuid(System.IO.Path.Combine(prefix,
                "Prefabs/Visuals/" + (name == "WeaponPickup" ? "GoofyStick" : "Bean") + ".prefab.meta")), "Unexpected decorative prefab.");
            var muzzle = name == "Player" ? prefab.Named("ShotMuzzle") : null;
            var muzzleTransform = muzzle != null ? prefab.Component(muzzle, "Transform") : null;
            if (muzzle != null)
            {
                Check(Id(Field(muzzleTransform.Data, "m_Father")) == transform.Id && Number(muzzle.Data, "m_Layer") == 0,
                    "Shot muzzle must be attached to the official player transform.");
                Check(Sequence(Field(muzzle.Data, "m_Component")).Count() == 1 && !Sequence(Field(muzzleTransform.Data, "m_Children")).Any(),
                    "Muzzle must be a transform-only anchor.");
                var position = Map(Field(muzzleTransform.Data, "m_LocalPosition"));
                Near(Number(position, "x"), 0); Near(Number(position, "y"), .25); Near(Number(position, "z"), 0);
            }
            foreach (var component in prefab.Records.Values.Where(item => item.Type != "GameObject" && item.Type != "PrefabInstance" && !item.Stripped))
                Check(Id(Field(component.Data, "m_GameObject")) == (component == muzzleTransform ? muzzle.Id : owner.Id), "Component ownership mismatch.");
            Check(Id(Field(transform.Data, "m_Father")) == 0, "Prefab root must have no parent.");
            IdentityRotation(transform);
            Check(Vector(transform.Data, "m_LocalPosition") == Vector3.Zero, "Prefab must store origin-relative pose.");
            var mesh = prefab.Component(owner, "MeshFilter");
            Check(Id(Field(mesh.Data, "m_Mesh")) == (name == "WeaponPickup" ? 10202 : 10208), "Incorrect built-in mesh: " + name);
            var renderer = prefab.Component(owner, "MeshRenderer");
            var materialRef = Sequence(Field(renderer.Data, "m_Materials")).Single();
            var material = Read(assetsByGuid[Text(Map(materialRef), "guid")]).Only("Material");
            Check(Text(Map(Field(material.Data, "m_Shader")), "guid") == litGuid, "Placeholder material must use URP Lit.");
            Check(Text(material.Data, "m_Name") == (name == "Player" ? "PlayerBlue" : name == "Bot" ? "BotRed" : "PickupGold"), "Entity material identity mismatch.");
            Check(prefab.OfType("MeshRenderer").Count() == 1 && prefab.OfType("MeshFilter").Count() == 1, "Primitive render components missing.");
        }
        var player = prefabs["Player"];
        var identityGuid = ReadGuid(System.IO.Path.Combine(root, "Assets/Mirror/Core/NetworkIdentity.cs.meta"));
        var networkPlayerGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Networking/NetworkPlayer.cs.meta"));
        var networkIdentity = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == identityGuid);
        Check(Number(networkIdentity.Data, "sceneId") == 0 && Number(networkIdentity.Data, "_assetId") != 0, "Network player prefab must have an asset ID and no scene ID.");
        Check(player.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == networkPlayerGuid) == 1, "NetworkPlayer bridge missing.");
        foreach (var script in new[] { "Networking/NetworkHealth", "Networking/NetworkCombat", "Client/Input/NetworkCombatInput", "Client/Presentation/OpponentHealthPresenter" })
            Check(player.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == ReadGuid(System.IO.Path.Combine(prefix, "Scripts/" + script + ".cs.meta"))) == 1, "Network combat component missing: " + script);
        Check(Number(overhead.Only("Canvas").Data, "m_RenderMode") == 2, "Opponent health must use a world-space canvas.");
        Check(Number(networkHud.Only("Canvas").Data, "m_SortingOrder") == 20, "Network HUD must remain below the pause menu.");
        var networkMovementGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Networking/NetworkMovement.cs.meta"));
        var simulationGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Simulation/ServerPlayerMovement.cs.meta"));
        var transformGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Networking/ArenaNetworkTransform.cs.meta"));
        Check(player.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == networkMovementGuid) == 1, "Network movement command bridge missing.");
        Check(player.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == simulationGuid) == 1, "Server movement simulation missing.");
        var replication = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == transformGuid);
        Check(Number(replication.Data, "syncDirection") == 0 && Number(replication.Data, "syncMode") == 0, "Transform must synchronize ServerToClient to all observers, including owner.");
        Check(Id(Field(replication.Data, "target")) == player.RootTransform.Id && Number(replication.Data, "coordinateSpace") == 1, "Replication must target the official world transform.");
        Check(Number(replication.Data, "syncPosition") == 1 && Number(replication.Data, "syncRotation") == 1 && Number(replication.Data, "syncScale") == 0, "Replication position/rotation configuration mismatch.");
        Check(Number(replication.Data, "interpolatePosition") == 1 && Number(replication.Data, "interpolateRotation") == 1, "Client transform interpolation must remain enabled.");
        var controller = player.Only("CharacterController");
        var inputGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Input/PlayerInputHandler.cs.meta"));
        var movementGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Presentation/PlayerController.cs.meta"));
        var inputAdapter = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == inputGuid);
        var movement = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == movementGuid);
        Check(Number(inputAdapter.Data, "m_Enabled") == 1 && Number(movement.Data, "m_Enabled") == 1, "Player adapters must be enabled.");
        Check(Id(Field(movement.Data, "characterController")) == controller.Id && Id(Field(movement.Data, "inputHandler")) == inputAdapter.Id, "Player locomotion references are not wired.");
        var shotGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Networking/NetworkShotIntentAdapter.cs.meta"));
        var presentationGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Networking/NetworkPlayerPresentationAdapter.cs.meta"));
        var heldGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Input/HeldFireInput.cs.meta"));
        var shot = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == shotGuid);
        var presentation = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == presentationGuid);
        var held = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == heldGuid);
        Check(Number(shot.Data, "m_Enabled") == 1 && Number(presentation.Data, "m_Enabled") == 1 && Number(held.Data, "m_Enabled") == 1,
            "Production shot/presentation adapters must be enabled.");
        Check(Id(Field(held.Data, "input")) == inputAdapter.Id && Id(Field(held.Data, "sinkProvider")) == shot.Id
            && Id(Field(held.Data, "muzzle")) == player.Component(player.Named("ShotMuzzle"), "Transform").Id, "Held-fire production references mismatch.");
        Check(Text(Map(Field(inputAdapter.Data, "inputActions")), "guid") == ReadGuid(System.IO.Path.Combine(prefix, "Input/SmallArena.inputactions.meta")), "Input action asset is not wired.");
        Near(Number(movement.Data, "moveSpeed"), 5); Near(Number(movement.Data, "jumpHeight"), 1.2);
        Near(Number(movement.Data, "gravity"), -20); Near(Number(movement.Data, "groundedGravity"), -2);
        Check(!player.OfType("Rigidbody").Any() && !player.OfType("CapsuleCollider").Any(), "Player must have no Rigidbody or duplicate collider.");
        Near(Number(controller.Data, "m_Height"), 2); Near(Number(controller.Data, "m_Radius"), 0.5);
        Near(Number(controller.Data, "m_SlopeLimit"), 45); Near(Number(controller.Data, "m_StepOffset"), 0.3);
        Near(Number(controller.Data, "m_SkinWidth"), 0.08); Near(Number(controller.Data, "m_MinMoveDistance"), 0.001);
        var triggerEnabled = controller.Data.Children.TryGetValue(new YamlScalarNode("m_IsTrigger"), out var triggerValue) && Scalar(triggerValue) != "0";
        Check(!triggerEnabled && Number(controller.Data, "m_Enabled") == 1, "Player collision must be solid and enabled.");
        var bot = prefabs["Bot"];
        var healthGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Combat/Health.cs.meta"));
        var fallGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Simulation/FallDamage.cs.meta"));
        foreach (var actor in new[] { player, bot })
            Check(actor.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == fallGuid) == 1, "Actor requires fall death handling.");
        Check(player.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == healthGuid) == 1, "Offline player requires Health.");
        var combatGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Combat/CombatController.cs.meta"));
        var health = bot.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == healthGuid);
        var combat = player.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == combatGuid);
        Check(Number(health.Data, "m_Enabled") == 1 && Number(combat.Data, "m_Enabled") == 1, "Combat and Health must be enabled.");
        Near(Number(health.Data, "maxHealth"), 10); Near(Number(health.Data, "currentHealth"), 10);
        Check(Id(Field(combat.Data, "inputHandler")) == inputAdapter.Id, "Combat input reference is not wired.");
        Check(Number(Map(Field(combat.Data, "targetLayerMask")), "m_Bits") == (1 << expectedLayers["Bot"]), "Punches must target only the Bot layer.");
        var weaponRules = File.ReadAllText(System.IO.Path.Combine(prefix, "Scripts/Shared/Domain/CombatBallistics.cs"));
        Check(Regex.IsMatch(weaponRules, @"Melee\s*=\s*new WeaponProfile\(WeaponMode.Melee,\s*1,\s*1,\s*1\.8,\s*0\)"), "Shared melee damage/cooldown/range must preserve M3 tuning.");
        Check(Regex.IsMatch(weaponRules, @"ClubDurability\s*=\s*12") && Regex.IsMatch(weaponRules, @"DamageBonus\s*=>\s*Durability\s*>\s*0\s*\?\s*1\s*:\s*0"), "Only a finite equipped club may add one damage.");
        Near(Number(combat.Data, "hitSphereRadius"), 1.2);
        Check(Vector(combat.Data, "hitSphereOffset") == new Vector3(0, 0.25f, 0.5f), "Unexpected punch sphere offset.");
        Check(!bot.OfType("Rigidbody").Any() && !bot.OfType("CapsuleCollider").Any(), "Bot must have no Rigidbody or duplicate capsule.");
        var botCollider = bot.Only("CharacterController");
        var botMotorGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Combat/OfflineHitMovement.cs.meta"));
        Check(bot.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == botMotorGuid) == 1, "Bot impulse motor missing.");
        Check(Number(botCollider.Data, "m_Enabled") == 1, "Bot movement capsule must be enabled and solid.");
        Near(Number(botCollider.Data, "m_Height"), 2); Near(Number(botCollider.Data, "m_Radius"), 0.5);
        var pickup = prefabs["WeaponPickup"];
        var pickupGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Combat/WeaponPickup.cs.meta"));
        var pickupComponent = pickup.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == pickupGuid);
        Check(Number(pickupComponent.Data, "m_Enabled") == 1, "WeaponPickup must be enabled.");
        Near(Number(pickupComponent.Data, "interactionRadius"), 1.5);
        Check(Number(pickupComponent.Data, "kind") == 0, "Initial offline pickup must be a new club.");
        var lootPresentationGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Presentation/NetworkLootPresentation.cs.meta"));
        Check(pickup.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == lootPresentationGuid) == 1, "Offline loot must use the shared combat model presenter.");
        Check(Id(Field(pickupComponent.Data, "pickupCollider")) == pickup.Only("BoxCollider").Id, "Pickup collider reference is not wired.");
        Check(Id(Field(pickupComponent.Data, "pickupRenderer")) == pickup.Only("MeshRenderer").Id, "Pickup renderer reference is not wired.");
        Check(Number(pickup.Only("BoxCollider").Data, "m_IsTrigger") == 1, "Pickup collider must be a trigger.");
        Check(Number(pickup.Only("BoxCollider").Data, "m_Enabled") == 1, "Pickup trigger must be enabled.");
        Check(Number(pickup.Only("Rigidbody").Data, "m_IsKinematic") == 1, "Pickup body must be kinematic.");
        Check(Number(pickup.Only("Rigidbody").Data, "m_UseGravity") == 0, "Pickup gravity must be disabled.");

        var geometry = scene.Named("ArenaGeometry");
        var parent = scene.Component(geometry, "Transform");
        IdentityRotation(parent);
        Check(Vector(parent.Data, "m_LocalPosition") == Vector3.Zero && Vector(parent.Data, "m_LocalScale") == Vector3.One, "Geometry parent must be identity.");
        var floorOwner = scene.Named("Floor");
        var floorTransform = scene.Component(floorOwner, "Transform");
        var floorCollider = scene.Component(floorOwner, "MeshCollider");
        var terrainGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Networking/ArenaTerrainSurface.cs.meta"));
        var terrainBehaviour = scene.OfType("MonoBehaviour").Single(item => !item.Stripped && Text(Map(Field(item.Data, "m_Script")), "guid") == terrainGuid);
        Check(Id(Field(terrainBehaviour.Data, "m_GameObject")) == floorOwner.Id && Number(terrainBehaviour.Data, "m_Enabled") == 1,
            "Floor must attach an enabled ArenaTerrainSurface.");
        Check(scene.OfType("MeshCollider").Count() == 1 && !scene.OfType("BoxCollider").Any() && !scene.OfType("Rigidbody").Any(),
            "Expected only the floor MeshCollider as saved geometry.");
        Check(Number(floorOwner.Data, "m_Layer") == expectedLayers["Environment"], "Floor must be on Environment.");
        Check(Id(Field(floorTransform.Data, "m_Father")) == parent.Id, "Floor parent mismatch.");
        IdentityRotation(floorTransform);
        Check(Vector(floorTransform.Data, "m_LocalPosition") == Vector3.Zero && Vector(floorTransform.Data, "m_LocalScale") == Vector3.One,
            "Terrain floor transform must be identity.");
        Check(Sequence(Field(parent.Data, "m_Children")).Select(Id).SequenceEqual(new[] { floorTransform.Id }),
            "The open arena should have no saved outer walls or obstacles.");
        Check(Number(floorCollider.Data, "m_IsTrigger") == 0 && Number(floorCollider.Data, "m_Enabled") == 1 && Number(floorCollider.Data, "m_Convex") == 0,
            "Floor MeshCollider must be solid, enabled and concave.");
        Check(ArenaTerrain.Islands.Count == 5 && ArenaTerrain.Islands.Select(island => island.Relief).Distinct().Count() == 5,
            "Arena terrain must define five playable islands with distinct relief.");
        Check(ArenaTerrain.JumpGap == 10.0, "Arena terrain must preserve the baseline 10.0m satellite placement reference.");
        foreach (var island in ArenaTerrain.Islands)
        {
            Check(island.RadialRings > 0 && island.AngularSegments >= 3 && island.SizeX > 0 && island.SizeZ > 0
                && island.Contains(island.CenterX, island.CenterZ) && double.IsFinite(island.HeightAt(island.CenterX, island.CenterZ)),
                "Each playable island must have a valid walkable surface.");
            for (int i = 0; i < island.AngularSegments; i++)
                Check(island.RadiusAt(i * Math.PI * 2 / island.AngularSegments) > 0, "Walkable contour must have a positive radius.");
        }
        var body = player.Only("CharacterController").Data;
        var edgeReach = 2 * (Number(body, "m_Radius") + Number(body, "m_SkinWidth"));
        var takeoffSpeed = 5 * SprintRules.SpeedMultiplier;
        var takeoffVelocity = Math.Sqrt(2 * 20 * 1.2 * SprintRules.JumpHeightMultiplier);
        for (int a = 0; a < ArenaTerrain.Islands.Count; a++)
        for (int b = a + 1; b < ArenaTerrain.Islands.Count; b++)
        {
            var gap = ArenaTerrain.MinimumMeshBoundaryDistance(ArenaTerrain.Islands[a], ArenaTerrain.Islands[b]);
            var drop = Math.Max(ArenaTerrain.Islands[a].MaxHeight - ArenaTerrain.Islands[b].MinHeight,
                ArenaTerrain.Islands[b].MaxHeight - ArenaTerrain.Islands[a].MinHeight);
            var maxJump = takeoffSpeed * (takeoffVelocity + Math.Sqrt(takeoffVelocity * takeoffVelocity + 40 * drop)) / 20 + edgeReach;
            Check(gap > maxJump, $"Island {a + 1}/{b + 1} mesh gap {gap:F3}m must exceed sprint-jump reach {maxJump:F3}m.");
        }
        var centerSpawnZone = new Box(Vector3.Zero, new Vector3(16, 0, 16));

        var instances = scene.OfType("PrefabInstance").ToArray();
        Check(instances.Length == 5, "Expected three gameplay prefabs, in-game menu and network HUD.");
        var inGameMenuGuid = ReadGuid(inGameMenu.Path + ".meta");
        var menuInstance = instances.Single(item => Text(Map(Field(item.Data, "m_SourcePrefab")), "guid") == inGameMenuGuid);
        Check(Id(Field(Map(Field(menuInstance.Data, "m_Modification")), "m_TransformParent")) == 0, "Menu must be independent of the offline match scope.");
        var menuViewGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/UI/InGameMenuView.cs.meta"));
        var menuView = inGameMenu.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == menuViewGuid);
        foreach (var field in new[] { "pausePanel", "resultPanel" })
            Check(Number(inGameMenu.Records[Id(Field(menuView.Data, field))].Data, "m_IsActive") == 0, "Menu panels must start inactive.");
        foreach (var field in new[] { "resumeButton", "leaveButton", "resultReturnButton", "resultHeader" })
            Check(inGameMenu.Records.ContainsKey(Id(Field(menuView.Data, field))), "Unwired in-game menu reference: " + field);
        Check(Number(inGameMenu.Only("Canvas").Data, "m_SortingOrder") > 10, "Menu must draw above the offline HUD.");
        Check(!scene.OfType("GameObject").Where(item => !item.Stripped).Any(item => names.Contains(Text(item.Data, "m_Name"))), "Entities must be linked prefab instances, not loose duplicates.");
        Check(!scene.OfType("GameObject").Where(item => !item.Stripped).Any(item => new[] { expectedLayers["Player"], expectedLayers["Bot"], expectedLayers["Pickup"] }.Contains((int)Number(item.Data, "m_Layer"))), "Loose duplicate on an entity layer.");
        var spawns = new Dictionary<string, Vector3> { { "Player", new Vector3(0, 1, -4) }, { "Bot", new Vector3(0, 1, 4) }, { "WeaponPickup", new Vector3(-3, 0.3f, 0) } };
        var entityBoxes = new Dictionary<string, Box>();
        var entityObjects = new Dictionary<string, long>();
        var roots = Sequence(Field(scene.Only("SceneRoots").Data, "m_Roots")).Select(Id)
            .Select(id => scene.Records[id].Stripped ? Id(Field(scene.Records[id].Data, "m_PrefabInstance")) : id).ToHashSet();
        var expectedRoots = scene.OfType("Transform").Concat(scene.OfType("RectTransform"))
            .Where(item => !item.Stripped && Id(Field(item.Data, "m_Father")) == 0).Select(item => item.Id)
            .Concat(instances.Select(item => item.Id));
        Check(roots.SetEquals(expectedRoots), "SceneRoots must include every root transform or prefab instance exactly once.");
        foreach (var name in names)
        {
            var prefab = prefabs[name];
            var guid = ReadGuid(prefab.Path + ".meta");
            var instance = instances.Single(item => Text(Map(Field(item.Data, "m_SourcePrefab")), "guid") == guid);
            Check(Id(Field(instance.Data, "m_SourcePrefab")) == 100100000, "Invalid source prefab asset reference.");
            var modification = Map(Field(instance.Data, "m_Modification"));
            Check(Id(Field(modification, "m_TransformParent")) == 0, "Entity must be a scene root.");
            var removed = Sequence(Field(modification, "m_RemovedComponents")).ToArray();
            if (name == "Player")
                Check(removed.Select(Id).OrderBy(id => id).SequenceEqual(new long[] { 1009, 1010, 1011, 1012, 1013, 1014, 1015, 1016, 1017, 1018, 1021, 1022, 1023 }), "Offline player must remove all network simulation, health, combat, separation and presentation components.");
            else Check(removed.Length == 0, "Unexpected removed prefab component.");
            foreach (var key in new[] { "m_RemovedGameObjects", "m_AddedGameObjects" })
                Check(!Sequence(Field(modification, key)).Any(), "Unexpected structural prefab override.");
            var additions = Sequence(Field(modification, "m_AddedComponents")).Select(Map).ToArray();
            if (name == "Player")
            {
                Check(additions.Length == 2, "Offline player requires exactly fire and replenishment adapters.");
                var expectedScripts = new HashSet<string> { ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Input/HeldFireInput.cs.meta")),
                    ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Combat/OfflineLootRespawnController.cs.meta")) };
                var addedScripts = new HashSet<string>();
                foreach (var addition in additions)
                {
                    Check(Id(Field(addition, "targetCorrespondingSourceObject")) == prefab.Named(name).Id, "Offline adapter must belong to the player root.");
                    var record = scene.Records[Id(Field(addition, "addedObject"))];
                    Check(record.Type == "MonoBehaviour" && Number(record.Data, "m_Enabled") == 1, "Offline adapter must be an enabled behaviour.");
                    addedScripts.Add(Text(Map(Field(record.Data, "m_Script")), "guid"));
                }
                Check(expectedScripts.SetEquals(addedScripts), "Only offline fire and loot adapters are permitted.");
            }
            else Check(additions.Length == 0, "Unexpected structural prefab component.");
            var changes = Sequence(Field(modification, "m_Modifications")).Select(Map).ToArray();
            Check(changes.Length == 3, "Only XYZ spawn overrides are allowed.");
            var transform = prefab.RootTransform;
            foreach (var change in changes) Check(Id(Field(change, "target")) == transform.Id && Text(Map(Field(change, "target")), "guid") == guid, "Invalid prefab override target.");
            float Coordinate(string axis) => (float)Number(changes.Single(item => Text(item, "propertyPath") == "m_LocalPosition." + axis), "value");
            var position = new Vector3(Coordinate("x"), Coordinate("y"), Coordinate("z"));
            Check(Vector3.Distance(position, spawns[name]) < 0.00001, "Unexpected spawn: " + name);
            Check(roots.Contains(instance.Id), "Prefab instance is missing from SceneRoots.");
            foreach (var strippedTransform in scene.OfType("Transform").Where(item => item.Stripped && Id(Field(item.Data, "m_PrefabInstance")) == instance.Id))
                Check(Id(Field(strippedTransform.Data, "m_CorrespondingSourceObject")) == transform.Id
                    || name == "Player" && Id(Field(strippedTransform.Data, "m_CorrespondingSourceObject")) == prefab.Component(prefab.Named("ShotMuzzle"), "Transform").Id,
                    "Stripped transform must be the actor root or explicit shot muzzle.");
            var strippedObject = scene.OfType("GameObject").Single(item => item.Stripped && Id(Field(item.Data, "m_PrefabInstance")) == instance.Id);
            Check(Id(Field(strippedObject.Data, "m_CorrespondingSourceObject")) == prefab.Named(name).Id,
                "Stripped GameObject source mismatch.");
            Check(Text(Map(Field(strippedObject.Data, "m_CorrespondingSourceObject")), "guid") == guid,
                "Stripped GameObject prefab GUID mismatch.");
            entityObjects[name] = strippedObject.Id;
            var collider = prefab.Records.Values.Single(item => item.Type == "CharacterController" || item.Type == "CapsuleCollider" || item.Type == "BoxCollider");
            var box = Bounds(transform, collider, position);
            entityBoxes[name] = box;
            Check(box.Min.X > centerSpawnZone.Min.X && box.Max.X < centerSpawnZone.Max.X && box.Min.Z > centerSpawnZone.Min.Z && box.Max.Z < centerSpawnZone.Max.Z, "Spawn outside playable area: " + name);
            Near(box.Min.Y, centerSpawnZone.Max.Y);
        }
        var offlineLoot = scene.OfType("MonoBehaviour").Single(item => !item.Stripped && Text(Map(Field(item.Data, "m_Script")), "guid")
            == ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Combat/OfflineLootRespawnController.cs.meta")));
        Check(Id(Field(offlineLoot.Data, "m_GameObject")) == entityObjects["Player"] && Id(Field(offlineLoot.Data, "arenaFloor")) == floorCollider.Id,
            "Offline replenishment must bind the player and official floor.");
        var initialLoot = scene.Records[Id(Field(offlineLoot.Data, "initialPickup"))];
        Check(initialLoot.Stripped && Id(Field(initialLoot.Data, "m_GameObject")) == entityObjects["WeaponPickup"], "Offline replenishment must reuse the initial pickup template.");
        var offlineFire = scene.OfType("MonoBehaviour").Single(item => !item.Stripped && Text(Map(Field(item.Data, "m_Script")), "guid")
            == ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Input/HeldFireInput.cs.meta")));
        Check(Id(Field(offlineFire.Data, "m_GameObject")) == entityObjects["Player"], "Offline fire must belong to the offline player.");
        var offlineSink = scene.Records[Id(Field(offlineFire.Data, "sinkProvider"))];
        Check(offlineSink.Stripped && Id(Field(offlineSink.Data, "m_GameObject")) == entityObjects["Player"]
            && Text(Map(Field(offlineSink.Data, "m_Script")), "guid") == combatGuid, "Offline fire must bind only the offline combat adapter.");
        var offlineInput = scene.Records[Id(Field(offlineFire.Data, "input"))];
        Check(offlineInput.Stripped && Id(Field(offlineInput.Data, "m_GameObject")) == entityObjects["Player"]
            && Text(Map(Field(offlineInput.Data, "m_Script")), "guid") == inputGuid, "Offline fire must bind local input.");
        var offlineMuzzle = scene.Records[Id(Field(offlineFire.Data, "muzzle"))];
        Check(offlineMuzzle.Stripped && Id(Field(offlineMuzzle.Data, "m_CorrespondingSourceObject")) == player.Component(player.Named("ShotMuzzle"), "Transform").Id,
            "Offline fire must bind the same muzzle anchor as multiplayer.");
        for (var first = 0; first < names.Length; first++)
            for (var second = first + 1; second < names.Length; second++)
                Check(!entityBoxes[names[first]].Overlaps(entityBoxes[names[second]]), "Entity spawns overlap.");
        Check(scene.OfType("Camera").Count() == 1 && scene.OfType("Light").Count(item => Number(item.Data, "m_Type") == 1) == 1, "Missing follow camera/directional light.");
        var followGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Presentation/ThirdPersonCameraController.cs.meta"));
        var sceneBehaviours = scene.OfType("MonoBehaviour").Where(item => !item.Stripped).ToArray();
        var occlusionGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/Presentation/CameraOcclusionController.cs.meta"));
        var follow = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == followGuid);
        var occlusion = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == occlusionGuid);
        var mainCameraObject = scene.Named("Main Camera");
        Check(Id(Field(follow.Data, "m_GameObject")) == mainCameraObject.Id && Id(Field(occlusion.Data, "m_GameObject")) == mainCameraObject.Id, "Follow components must belong to Main Camera.");
        Check(Number(follow.Data, "m_Enabled") == 1 && Number(occlusion.Data, "m_Enabled") == 1, "Follow components must be enabled.");
        var target = scene.Records[Id(Field(follow.Data, "target"))];
        Check(target.Type == "Transform" && target.Stripped && Text(Map(Field(target.Data, "m_CorrespondingSourceObject")), "guid") == ReadGuid(prefabs["Player"].Path + ".meta"), "Follow target must be the Player instance transform.");
        Check(Vector(follow.Data, "followOffset") == new Vector3(0, 4.5f, -6), "Unexpected follow offset.");
        Near(Number(follow.Data, "smoothTime"), 0.15); Near(Number(follow.Data, "pitchAngle"), 30);
        Check(Number(Map(Field(occlusion.Data, "occlusionLayers")), "m_Bits") == (1 << expectedLayers["Environment"]), "Occlusion must affect only the Environment layer.");
        var cameraTransform = scene.Component(mainCameraObject, "Transform");
        Check(Vector(cameraTransform.Data, "m_LocalPosition") == spawns["Player"] + Vector(follow.Data, "followOffset"), "Camera must start at the Player follow offset.");
        var cameraRotation = Map(Field(cameraTransform.Data, "m_LocalRotation"));
        Near(Number(cameraRotation, "x"), Math.Sin(Math.PI / 12)); Near(Number(cameraRotation, "w"), Math.Cos(Math.PI / 12));
        Near(Number(cameraRotation, "y"), 0); Near(Number(cameraRotation, "z"), 0);
        var managerGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Simulation/GameManager.cs.meta"));
        var managerObject = scene.Named("_GameManager");
        var manager = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == managerGuid);
        Check(Text(Map(Field(manager.Data, "m_Script")), "guid") == managerGuid, "Coordinator script GUID mismatch.");
        Check(Id(Field(manager.Data, "m_GameObject")) == managerObject.Id && Number(manager.Data, "m_Enabled") == 1,
            "Coordinator ownership/enabled state mismatch.");
        Check(sceneBehaviours.Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == managerGuid) == 1,
            "Expected exactly one GameManager component.");
        Check(Id(Field(manager.Data, "playerInstance")) == entityObjects["Player"], "GameManager Player binding mismatch.");
        Check(Id(Field(manager.Data, "botInstance")) == entityObjects["Bot"], "GameManager Bot binding mismatch.");
        Check(Id(Field(manager.Data, "pickupInstance")) == entityObjects["WeaponPickup"], "GameManager Pickup binding mismatch.");
        Check(Id(Field(manager.Data, "sceneCamera")) == scene.Only("Camera").Id, "GameManager Camera binding mismatch.");
        var readinessGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Simulation/OfflineMatchReadinessProbe.cs.meta"));
        var uiGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/UI/MatchUI.cs.meta"));
        var readiness = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == readinessGuid);
        var ui = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == uiGuid);
        Check(Number(manager.Data, "autoStart") == 1 && Id(Field(manager.Data, "readinessProvider")) == readiness.Id,
            "Offline arena must auto-start through the real readiness provider.");
        Check(Id(Field(ui.Data, "gameManager")) == manager.Id && Id(Field(readiness.Data, "gameManager")) == manager.Id,
            "HUD and readiness manager references must match.");
        Check(Id(Field(readiness.Data, "matchUI")) == ui.Id, "Readiness HUD reference is not wired.");
        foreach (var property in new[] { "botHealth", "playerCombat" })
        {
            var source = scene.Records[Id(Field(ui.Data, property))];
            Check(source.Stripped && source.Type == "MonoBehaviour", "HUD source must reference an inherited prefab component.");
            var reference = Map(Field(source.Data, "m_CorrespondingSourceObject"));
            var expectedPrefab = property == "botHealth" ? bot : player;
            Check(Text(reference, "guid") == ReadGuid(expectedPrefab.Path + ".meta"), "HUD source prefab mismatch.");
            Check(Id(reference) == (property == "botHealth" ? health.Id : combat.Id), "HUD source component mismatch.");
            Check(Id(Field(readiness.Data, property)) == source.Id, "Readiness source binding differs from HUD.");
        }
        var canvasObject = scene.Named("MatchCanvas");
        var canvas = scene.Component(canvasObject, "Canvas");
        Check(Number(canvas.Data, "m_RenderMode") == 0 && Number(canvas.Data, "m_Enabled") == 1, "HUD Canvas must use Screen Space Overlay.");
        Check(Id(Field(ui.Data, "m_GameObject")) == canvasObject.Id, "MatchUI must belong to the Canvas.");
        var scalerGuid = ReadGuid(System.IO.Path.Combine(packageRoot, "com.unity.ugui/Runtime/UGUI/UI/Core/Layout/CanvasScaler.cs.meta"));
        var scaler = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == scalerGuid);
        var resolution = Map(Field(scaler.Data, "m_ReferenceResolution"));
        Near(Number(scaler.Data, "m_UiScaleMode"), 1); Near(Number(resolution, "x"), 1920); Near(Number(resolution, "y"), 1080);
        var hpLabel = scene.Records[Id(Field(ui.Data, "botHpText"))];
        var damageLabel = scene.Records[Id(Field(ui.Data, "damageText"))];
        var victoryLabel = scene.Records[Id(Field(ui.Data, "victoryText"))];
        Check(Text(hpLabel.Data, "m_text") == "Bot HP: 10 / 10", "Initial HP label is incorrect.");
        Check(Text(damageLabel.Data, "m_text") == "Damage: 1 HP", "Initial damage label is incorrect.");
        Check(Text(victoryLabel.Data, "m_text") == "VICTORY!", "Victory label is incorrect.");
        Check(Id(Field(ui.Data, "victoryBanner")) == scene.Named("VictoryBanner").Id && Number(scene.Named("VictoryBanner").Data, "m_IsActive") == 0,
            "Victory banner must start hidden.");
        var buttonGuid = ReadGuid(System.IO.Path.Combine(packageRoot, "com.unity.ugui/Runtime/UGUI/UI/Core/Button.cs.meta"));
        foreach (var binding in new[] { "playAgainButton", "exitToMenuButton" })
        {
            var button = scene.Records[Id(Field(ui.Data, binding))];
            Check(Text(Map(Field(button.Data, "m_Script")), "guid") == buttonGuid && Number(button.Data, "m_Interactable") == 1,
                "Victory navigation button is not wired or interactable.");
            var persistent = Map(Field(Map(Field(button.Data, "m_OnClick")), "m_PersistentCalls"));
            Check(!Sequence(Field(persistent, "m_Calls")).Any(), "Victory buttons must use only MatchUI lifecycle-managed listeners.");
        }
        Check(sceneBehaviours.Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == inputModuleGuid) == 1,
            "Arena needs one Input System UI module for after-match mouse input.");
        var startGuid = ReadGuid(System.IO.Path.Combine(root, "Assets/Mirror/Core/NetworkStartPosition.cs.meta"));
        var scopeGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Server/Simulation/OfflineMatchScope.cs.meta"));
        var markers = sceneBehaviours.Where(item => Text(Map(Field(item.Data, "m_Script")), "guid") == startGuid).ToArray();
        Check(markers.Length == 4, "Expected four network spawn markers.");
        var markerPositions = markers.Select(item => Vector(scene.Component(scene.Records[Id(Field(item.Data, "m_GameObject"))], "Transform").Data, "m_LocalPosition")).ToArray();
        Check(markerPositions.Distinct().Count() == 4 && markerPositions.All(position => Math.Abs(position.X) == 6 && position.Y == 1 && Math.Abs(position.Z) == 6), "Network spawns must be distinct, supported and inside the arena.");
        var obstaclesGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Networking/ArenaObstacles.cs.meta"));
        var obstacleOwner = scene.Named("ArenaObstacles");
        var obstacles = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == obstaclesGuid);
        var layoutIdentity = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == identityGuid);
        Check(Id(Field(obstacles.Data, "m_GameObject")) == obstacleOwner.Id
            && Id(Field(layoutIdentity.Data, "m_GameObject")) == obstacleOwner.Id
            && Text(layoutIdentity.Data, "sceneId") != "0", "Layout requires a scene NetworkIdentity.");
        Check(Id(Field(obstacles.Data, "floor")) == floorCollider.Id, "Layout floor reference mismatch.");
        var reservedSpawns = Sequence(Field(obstacles.Data, "reservedSpawns")).Select(Id).ToArray();
        var expectedSpawns = entityObjects.Values.Concat(markers.Select(item => Id(Field(item.Data, "m_GameObject"))));
        Check(reservedSpawns.Length == 7 && reservedSpawns.ToHashSet().SetEquals(expectedSpawns),
            "The obstacle generator must reserve every offline and multiplayer spawn.");
        var scope = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == scopeGuid);
        Check(Sequence(Field(scope.Data, "offlineRoots")).Select(Id).ToHashSet().SetEquals(new[] { entityObjects["Player"], entityObjects["Bot"], entityObjects["WeaponPickup"], managerObject.Id, Id(Field(ui.Data, "m_GameObject")) }), "Offline scope must disable only offline actors, coordinator and HUD.");
        var offlineFeedback = sceneBehaviours.Single(item => Text(Map(Field(item.Data, "m_Script")), "guid")
            == ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/UI/CombatFeedbackPresenter.cs.meta")));
        Check(Id(Field(offlineFeedback.Data, "offlineCombat")) == offlineSink.Id, "Offline HUD must bind the same combat source as fire.");
        var feedbackOwner = scene.Records[Id(Field(offlineFeedback.Data, "m_GameObject"))];
        Check(feedbackOwner.Stripped && Text(Map(Field(feedbackOwner.Data, "m_CorrespondingSourceObject")), "guid") == ReadGuid(networkHud.Path + ".meta"),
            "Shared combat feedback must belong to the saved HUD instance.");
        var hudInstance = instances.Single(item => Text(Map(Field(item.Data, "m_SourcePrefab")), "guid") == ReadGuid(networkHud.Path + ".meta"));
        var hpBinding = Sequence(Field(Map(Field(hudInstance.Data, "m_Modification")), "m_Modifications")).Select(Map)
            .Single(item => Text(item, "propertyPath") == "offlineSource");
        var hpPresenter = networkHud.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid")
            == ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/UI/NetworkHealthHUD.cs.meta")));
        Check(Id(Field(hpBinding, "target")) == hpPresenter.Id && Id(Field(hpBinding, "objectReference")) == offlineSink.Id,
            "Offline HP and damage HUD must bind the same local actor as its fire and feedback.");
        var modalFocusGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/UI/ModalFocus.cs.meta"));
        var sceneModals = sceneBehaviours.Where(item => Text(Map(Field(item.Data, "m_Script")), "guid") == modalFocusGuid).ToArray();
        Check(sceneModals.Length == 1 && Id(Field(sceneModals[0].Data, "m_GameObject")) == Id(Field(ui.Data, "victoryBanner")),
            "The offline result modal must bind only the authored victory banner.");
        Check(sceneBehaviours.All(item => packageReferences.Contains(Text(Map(Field(item.Data, "m_Script")), "guid"))
            || Text(Map(Field(item.Data, "m_Script")), "guid") == startGuid || item.Id == scope.Id || item.Id == obstacles.Id || item.Id == layoutIdentity.Id || item.Id == terrainBehaviour.Id
            || item.Id == manager.Id || item.Id == follow.Id || item.Id == occlusion.Id || item.Id == readiness.Id || item.Id == ui.Id
            || item.Id == offlineLoot.Id || item.Id == offlineFire.Id || item.Id == offlineFeedback.Id || item.Id == sceneModals[0].Id), "Unexpected scene gameplay script.");
        var build = Read(System.IO.Path.Combine(root, "ProjectSettings/EditorBuildSettings.asset")).Only("EditorBuildSettings");
        var buildScenes = Sequence(Field(build.Data, "m_Scenes")).Select(Map).ToArray();
        Check(buildScenes.Length == 4 && Text(buildScenes[0], "path") == "Assets/_Project/Scenes/Bootstrap.unity" && Number(buildScenes[0], "enabled") == 1, "Bootstrap must be enabled at index 0.");
        Check(Text(buildScenes[1], "path") == "Assets/_Project/Scenes/AuthMenu.unity" && Number(buildScenes[1], "enabled") == 1, "AuthMenu must be enabled at index 1.");
        Check(Text(buildScenes[2], "path") == "Assets/_Project/Scenes/MainMenu.unity" && Number(buildScenes[2], "enabled") == 1, "MainMenu must be enabled at index 2.");
        Check(Text(buildScenes[3], "path") == "Assets/_Project/Scenes/Arena_MVP.unity" && Number(buildScenes[3], "enabled") == 1, "Arena_MVP must be enabled at index 3.");
        Check(Text(buildScenes[3], "guid") == ReadGuid(scenePath + ".meta") && Text(buildScenes[2], "guid") == ReadGuid(mainMenuPath + ".meta"), "Build scene GUID mismatch.");
        Check(Text(buildScenes[1], "guid") == ReadGuid(System.IO.Path.Combine(prefix, "Scenes/AuthMenu.unity.meta")), "AuthMenu build GUID mismatch.");
        Record UiScript(Record owner, string path)
        {
            var guid = ReadGuid(System.IO.Path.Combine(packageRoot, "com.unity.ugui/Runtime/UGUI/UI/Core/" + path + ".cs.meta"));
            return mainMenu.OfType("MonoBehaviour").Single(item => Id(Field(item.Data, "m_GameObject")) == owner.Id && Text(Map(Field(item.Data, "m_Script")), "guid") == guid);
        }
        var roomList = mainMenu.Named("RoomList");
        var roomContent = mainMenu.Component(roomList, "RectTransform");
        var roomScrollOwner = mainMenu.Named("RoomListViewport");
        var roomScroll = UiScript(roomScrollOwner, "ScrollRect");
        Check(Number(UiScript(roomScrollOwner, "Image").Data, "m_RaycastTarget") == 1, "Room list background must receive wheel/drag input.");
        var roomViewport = mainMenu.Records[Id(Field(roomScroll.Data, "m_Viewport"))];
        var viewportOwner = mainMenu.Records[Id(Field(roomViewport.Data, "m_GameObject"))];
        Check(Id(Field(roomScroll.Data, "m_Content")) == roomContent.Id && Id(Field(roomContent.Data, "m_Father")) == roomViewport.Id, "Room content must be inside the ScrollRect viewport.");
        Check(Id(Field(roomViewport.Data, "m_Father")) == mainMenu.Component(roomScrollOwner, "RectTransform").Id, "Room viewport must be a child of the scroll container.");
        Check(Number(UiScript(viewportOwner, "RectMask2D").Data, "m_Enabled") == 1, "Room viewport must clip overflowing rows.");
        var roomLayout = UiScript(roomList, "Layout/VerticalLayoutGroup");
        Check(Number(roomLayout.Data, "m_ChildControlHeight") == 1 && Number(roomLayout.Data, "m_ChildControlWidth") == 1 && Number(roomLayout.Data, "m_ChildForceExpandHeight") == 0, "Room rows must have controlled, non-expanding heights.");
        Check(Number(UiScript(roomList, "Layout/ContentSizeFitter").Data, "m_VerticalFit") == 2, "Room content must fit its preferred height.");
        var roomBar = mainMenu.Records[Id(Field(roomScroll.Data, "m_VerticalScrollbar"))];
        Check(Text(Map(Field(roomBar.Data, "m_Script")), "guid") == ReadGuid(System.IO.Path.Combine(packageRoot, "com.unity.ugui/Runtime/UGUI/UI/Core/Scrollbar.cs.meta")), "Room ScrollRect must reference a Scrollbar.");
        Check(Number(roomBar.Data, "m_Direction") == 2 && Number(roomBar.Data, "m_Interactable") == 1 && Id(Field(roomBar.Data, "m_HandleRect")) != 0, "Room scrollbar requires an interactive BottomToTop handle.");
        Check(Number(roomScroll.Data, "m_Horizontal") == 0 && Number(roomScroll.Data, "m_Vertical") == 1 && Number(roomScroll.Data, "m_ScrollSensitivity") >= 20, "Room scrolling must be vertical with usable wheel sensitivity.");
        Check(Number(UiScript(mainMenu.Named("RoomRowTemplate"), "Layout/LayoutElement").Data, "m_MinHeight") >= 90, "Room rows must not collapse to fit the viewport.");
        var menuControllerGuid = ReadGuid(System.IO.Path.Combine(prefix, "Scripts/Client/UI/MainMenuController.cs.meta"));
        var menuController = mainMenu.OfType("MonoBehaviour").Single(item => Text(Map(Field(item.Data, "m_Script")), "guid") == menuControllerGuid);
        var menuCanvasObject = mainMenu.Named("MainMenuCanvas");
        Check(Id(Field(menuController.Data, "m_GameObject")) == menuCanvasObject.Id && Number(mainMenu.Component(menuCanvasObject, "Canvas").Data, "m_RenderMode") == 0,
            "Main menu controller and overlay Canvas must be wired.");
        var menuCallbacks = new Dictionary<string, string>
        {
            ["SinglePlayerButton"] = "OnSinglePlayerClicked",
            ["MultiplayerButton"] = "OnMultiplayerClicked",
            ["TutorialButton"] = "OnTutorialClicked",
            ["SettingsButton"] = "OnSettingsClicked",
            ["LogoutButton"] = "OnLogoutClicked"
        };
        foreach (var callback in menuCallbacks)
        {
            var owner = mainMenu.Named(callback.Key);
            var button = mainMenu.OfType("MonoBehaviour").Single(item => Id(Field(item.Data, "m_GameObject")) == owner.Id && Text(Map(Field(item.Data, "m_Script")), "guid") == buttonGuid);
            Check(Number(button.Data, "m_Interactable") == 1, "Menu option interactability mismatch.");
            var calls = Sequence(Field(Map(Field(Map(Field(button.Data, "m_OnClick")), "m_PersistentCalls")), "m_Calls")).Select(Map).ToArray();
            Check(calls.Length == 1 && Id(Field(calls[0], "m_Target")) == menuController.Id, "Menu button callback target is incorrect.");
            Check(Text(calls[0], "m_MethodName") == callback.Value, "Menu button callback method is incorrect.");
        }
        Check(mainMenu.OfType("MonoBehaviour").Count(item => Text(Map(Field(item.Data, "m_Script")), "guid") == inputModuleGuid) == 1,
            "Main menu needs one Input System UI module.");
        File.WriteAllText(resultPath, JsonSerializer.Serialize(new
        {
            AssertionsPassed = assertions, UnityYamlFilesParsed = parsed.Count,
            Scene = "Assets/_Project/Scenes/Arena_MVP.unity", LinkedEntityInstances = instances.Length,
            FloorMetres = "16 x 16", OpenEdges = true,
            GameManagerWiredToPrefabRootsAndCamera = true, OfflineAutoStart = true, FullReadinessProviderAssigned = true, HudWired = true,
            Spawns = spawns.ToDictionary(pair => pair.Key, pair => new[] { pair.Value.X, pair.Value.Y, pair.Value.Z }),
            VerificationMode = "Saved-file references and geometry only; Unity import and native physics require licensed PlayMode execution."
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"PASS: {assertions} saved-layout assertions; {parsed.Count} Unity YAML files; 3 linked gameplay prefabs plus in-game menu; 16x16 open floor; networked obstacle generator; supported, separate spawns.");
    }

    private static Box Bounds(Record transform, Record collider, Vector3 positionOverride)
    {
        IdentityRotation(transform);
        var scale = Vector(transform.Data, "m_LocalScale");
        Check(scale.X > 0 && scale.Y > 0 && scale.Z > 0, "Scale must be positive.");
        var position = positionOverride + Vector(transform.Data, "m_LocalPosition");
        var size = collider.Type == "BoxCollider" ? Vector(collider.Data, "m_Size")
            : new Vector3((float)Number(collider.Data, "m_Radius") * 2, (float)Number(collider.Data, "m_Height"), (float)Number(collider.Data, "m_Radius") * 2);
        return new Box(position + Vector(collider.Data, "m_Center") * scale, size * scale);
    }

    private static void ValidateReferences(Asset asset, Dictionary<string, string> project, HashSet<string> package)
    {
        void Visit(YamlNode node)
        {
            if (node is YamlSequenceNode sequence) { foreach (var child in sequence.Children) Visit(child); }
            if (!(node is YamlMappingNode mapping)) return;
            if (mapping.Children.TryGetValue(new YamlScalarNode("fileID"), out var reference) && long.Parse(Scalar(reference), CultureInfo.InvariantCulture) != 0)
            {
                if (mapping.Children.TryGetValue(new YamlScalarNode("guid"), out var guidNode))
                {
                    var guid = Scalar(guidNode);
                    Check(project.ContainsKey(guid) || package.Contains(guid) || Regex.IsMatch(guid, "^0000000000000000[ef]000000000000000$"), "Unresolved asset GUID in " + asset.Path + ": " + guid);
                    if (project.ContainsKey(guid)) Check(File.Exists(project[guid]), "Missing referenced asset.");
                }
                else Check(asset.Records.ContainsKey(long.Parse(Scalar(reference), CultureInfo.InvariantCulture)), "Unresolved local fileID in " + asset.Path);
            }
            foreach (var child in mapping.Children.Values) Visit(child);
        }
        foreach (var record in asset.Records.Values) Visit(record.Data);
    }

    private static Asset Read(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        if (parsed.TryGetValue(path, out var existing)) return existing;
        var text = File.ReadAllText(path);
        Check(text.StartsWith("%YAML 1.1"), "Missing Unity YAML header: " + path);
        var headers = Regex.Matches(text, @"(?m)^--- !u!(\d+) &(-?\d+)( stripped)?\r?$");
        text = Regex.Replace(text, @"(?m)^--- !u!(\d+) &(-?\d+)( stripped)?\r?$", "--- !<tag:unity3d.com,2011:$1> &$2");
        var stream = new YamlStream(); using (var reader = new StringReader(text)) stream.Load(reader);
        Check(stream.Documents.Count == headers.Count, "YAML document/header mismatch: " + path);
        var result = new Asset { Path = path, Records = new Dictionary<long, Record>() };
        for (var index = 0; index < headers.Count; index++)
        {
            var mapping = Map(stream.Documents[index].RootNode);
            Check(mapping.Children.Count == 1, "Invalid Unity object document.");
            var id = long.Parse(headers[index].Groups[2].Value, CultureInfo.InvariantCulture);
            var pair = mapping.Children.Single();
            result.Records.Add(id, new Record { Id = id, Type = Scalar(pair.Key), Data = Map(pair.Value), Stripped = headers[index].Groups[3].Success });
        }
        parsed.Add(path, result); return result;
    }
    private static void IdentityRotation(Record transform)
    {
        var rotation = Map(Field(transform.Data, "m_LocalRotation"));
        Near(Number(rotation, "x"), 0); Near(Number(rotation, "y"), 0); Near(Number(rotation, "z"), 0); Near(Number(rotation, "w"), 1);
    }
    private static YamlMappingNode Map(YamlNode node) => node as YamlMappingNode ?? throw new InvalidDataException("Expected YAML mapping.");
    private static IEnumerable<YamlNode> Sequence(YamlNode node) => (node as YamlSequenceNode ?? throw new InvalidDataException("Expected YAML sequence.")).Children;
    private static YamlNode Field(YamlMappingNode node, string name) => node.Children[new YamlScalarNode(name)];
    private static string Scalar(YamlNode node) => (node as YamlScalarNode ?? throw new InvalidDataException("Expected YAML scalar.")).Value ?? string.Empty;
    private static string Text(YamlMappingNode node, string name) => Scalar(Field(node, name));
    private static double Number(YamlMappingNode node, string name) => double.Parse(Text(node, name), CultureInfo.InvariantCulture);
    private static long Id(YamlNode node) => long.Parse(Text(Map(node), "fileID"), CultureInfo.InvariantCulture);
    private static Vector3 Vector(YamlMappingNode node, string name)
    {
        var value = Map(Field(node, name)); return new Vector3((float)Number(value, "x"), (float)Number(value, "y"), (float)Number(value, "z"));
    }
    private static string ReadGuid(string path)
    {
        var match = Regex.Match(File.ReadAllText(path), @"(?mi)^guid: ([0-9a-f]{32})\s*$");
        Check(match.Success, "Invalid GUID metadata: " + path); return match.Groups[1].Value;
    }
    private static void Near(double actual, double expected) => Check(Math.Abs(actual - expected) < 0.00001, $"Expected {expected}, found {actual}.");
    private static void Check(bool condition, string diagnostic) { if (!condition) throw new InvalidDataException(diagnostic); assertions++; }
}
