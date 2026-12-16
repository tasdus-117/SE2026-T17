using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    /// <summary>Small Bean props, shared by the hand and world pickups. No gameplay colliders.</summary>
    public static class CombatModels
    {
        public static Material Material()
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.36f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.02f);
            return mat;
        }
        public static GameObject Build(Transform parent, Material material, CombatPickupKind kind, bool bullet = false)
        {
            var root = new GameObject(bullet ? "Projectile" : kind == CombatPickupKind.RangedWeapon ? "Bean gun" : kind == CombatPickupKind.Ammo ? "Ammo pack" : kind == CombatPickupKind.Broom ? "Broom" : "Slipper");
            root.transform.SetParent(parent, false);
            if (bullet) Part(root.transform, material, new Color(1, .8f, .1f), Vector3.zero, new Vector3(.08f, .08f, .25f), PrimitiveType.Sphere);
            else if (kind == CombatPickupKind.RangedWeapon)
            {
                Named(root.transform, material, "FishBody", new Color(1, .59f, .16f), new Vector3(0, 0, .24f), new Vector3(.38f, .43f, .74f), PrimitiveType.Sphere);
                Named(root.transform, material, "Grip", new Color(.12f, .62f, .63f), new Vector3(0, -.23f, .10f), new Vector3(.14f, .29f, .17f), PrimitiveType.Capsule);
                Named(root.transform, material, "Tail", new Color(.09f, .75f, .73f), new Vector3(0, 0, -.25f), new Vector3(.52f, .34f, .12f), PrimitiveType.Sphere);
                Named(root.transform, material, "DorsalFin", new Color(.09f, .75f, .73f), new Vector3(0, .24f, .13f), new Vector3(.07f, .20f, .38f), PrimitiveType.Sphere);
                for (var sign = -1; sign <= 1; sign += 2)
                {
                    Named(root.transform, material, "Eye" + sign, Color.white, new Vector3(sign * .17f, .12f, .41f), new Vector3(.14f, .21f, .20f), PrimitiveType.Sphere);
                    Named(root.transform, material, "Pupil" + sign, new Color(.12f,.12f,.20f), new Vector3(sign * .23f, .13f, .45f), Vector3.one * .07f, PrimitiveType.Sphere);
                    Named(root.transform, material, "Fin" + sign, new Color(.09f, .75f, .73f), new Vector3(sign * .19f, -.04f, .10f), new Vector3(.13f, .26f, .22f), PrimitiveType.Sphere);
                }
                var mouth = new GameObject("Mouth"); mouth.transform.SetParent(root.transform, false); mouth.transform.localPosition = Vector3.forward * .65f;
                for (var i = 0; i < 16; i++)
                {
                    var a = i * Mathf.PI * 2 / 16;
                    Part(mouth.transform, material, new Color(1,.76f,.31f), new Vector3(Mathf.Cos(a)*.14f, Mathf.Sin(a)*.14f, 0), Vector3.one * .075f, PrimitiveType.Sphere);
                }
                Named(mouth.transform, material, "Opening", new Color(.18f,.12f,.23f), Vector3.back * .025f, new Vector3(.23f,.23f,.025f), PrimitiveType.Sphere);
            }
            else if (kind == CombatPickupKind.Ammo)
            {
                Part(root.transform, material, new Color(.12f, .45f, .22f), new Vector3(0, -.12f, 0), new Vector3(.48f, .18f, .24f));
                for (var i = 0; i < 3; i++) Part(root.transform, material, new Color(1, .75f, .12f), new Vector3((i - 1) * .14f, .06f, 0), new Vector3(.11f, .30f, .11f), PrimitiveType.Capsule);
            }
            else if (kind == CombatPickupKind.Broom)
            {
                Named(root.transform, material, "Handle", new Color(.57f,.31f,.17f), new Vector3(0,0,.44f), new Vector3(.085f,.085f,1.15f), PrimitiveType.Cube);
                var bristles = new GameObject("Bristles"); bristles.transform.SetParent(root.transform,false); bristles.transform.localPosition=Vector3.forward * .98f;
                Named(bristles.transform,material,"Binding",new Color(.94f,.30f,.36f),Vector3.zero,new Vector3(.34f,.14f,.14f));
                for(var i=0;i<9;i++)
                    Named(bristles.transform,material,"Straw"+i,new Color(1,.72f+i%2*.10f,.27f),new Vector3((i-4)*.065f,0,.18f),new Vector3(.058f,.11f,.42f),PrimitiveType.Capsule).transform.localRotation=Quaternion.Euler(90,(i-4)*-4,0);
            }
            else
            {
                Named(root.transform,material,"Sole",new Color(.08f,.68f,.72f),new Vector3(0,0,.30f),new Vector3(.34f,.11f,.70f),PrimitiveType.Sphere);
                Named(root.transform,material,"Footbed",new Color(1,.72f,.32f),new Vector3(0,.045f,.30f),new Vector3(.30f,.065f,.64f),PrimitiveType.Sphere);
                Named(root.transform,material,"StrapLeft",new Color(.96f,.26f,.33f),new Vector3(-.075f,.11f,.39f),new Vector3(.06f,.10f,.28f)).transform.localRotation=Quaternion.Euler(-15,-35,0);
                Named(root.transform,material,"StrapRight",new Color(.96f,.26f,.33f),new Vector3(.075f,.11f,.39f),new Vector3(.06f,.10f,.28f)).transform.localRotation=Quaternion.Euler(-15,35,0);
                Named(root.transform,material,"ToePost",new Color(.96f,.26f,.33f),new Vector3(0,.10f,.50f),new Vector3(.06f,.14f,.06f),PrimitiveType.Sphere);
            }
            return root;
        }
        public static GameObject Named(Transform parent, Material material, string name, Color color, Vector3 position, Vector3 scale, PrimitiveType shape = PrimitiveType.Cube)
        { var part = Part(parent, material, color, position, scale, shape); part.name = name; return part; }
#if !UNITY_SERVER
        public static GameObject BuildSlapHand(Transform parent, Material material, bool isLeft, Color baseColor)
        {
            var side = isLeft ? -1f : 1f;
            var root = new GameObject(isLeft ? "LeftSlapHand" : "RightSlapHand");
            root.layer = 0;
            root.transform.SetParent(parent, false);
            var palmColor = Color.Lerp(baseColor, Color.white, 0.18f);
            var padColor = Color.Lerp(baseColor, new Color(1f, 0.88f, 0.82f), 0.52f);
            var cuffColor = Color.Lerp(baseColor, new Color(0.18f, 0.20f, 0.30f), 0.42f);
            var trimColor = new Color(0.98f, 0.95f, 0.86f);

            var cuff = Named(root.transform, material, "WristCuff", cuffColor, new Vector3(0f, 0.02f, -0.02f), new Vector3(0.26f, 0.12f, 0.22f), PrimitiveType.Sphere);
            var cuffTrim = Named(root.transform, material, "WristTrim", trimColor, new Vector3(0f, -0.025f, 0f), new Vector3(0.28f, 0.055f, 0.23f), PrimitiveType.Sphere);
            var palm = Named(root.transform, material, "Palm", palmColor, new Vector3(0f, -0.16f, 0.06f), new Vector3(0.44f, 0.37f, 0.155f), PrimitiveType.Sphere);
            var pad = Named(root.transform, material, "PalmPad", padColor, new Vector3(0f, -0.17f, 0.115f), new Vector3(0.33f, 0.27f, 0.075f), PrimitiveType.Sphere);
            var thumb = Named(root.transform, material, "Thumb", palmColor, new Vector3(-side * 0.245f, -0.115f, 0.08f), new Vector3(0.115f, 0.225f, 0.105f), PrimitiveType.Capsule);
            thumb.transform.localRotation = Quaternion.Euler(10f, 0f, -side * 42f);

            // 4 chunky splayed cartoon glove fingers for clear comedic slap silhouette.
            var fingerOffsets = new[] { -0.155f, -0.052f, 0.052f, 0.155f };
            var fingerLengths = new[] { 0.225f, 0.265f, 0.255f, 0.205f };
            for (var i = 0; i < 4; i++)
            {
                var x = fingerOffsets[i] * side;
                var finger = Named(root.transform, material, "Finger" + i, palmColor,
                    new Vector3(x, -0.37f - (fingerLengths[i] - 0.20f) * 0.35f, 0.08f),
                    new Vector3(0.10f, fingerLengths[i], 0.10f), PrimitiveType.Capsule);
                finger.transform.localRotation = Quaternion.Euler(-12f, 0f, x * -65f);
            }

            cuff.layer = cuffTrim.layer = palm.layer = pad.layer = thumb.layer = 0;
            for (var i = 0; i < root.transform.childCount; i++) root.transform.GetChild(i).gameObject.layer = 0;
            return root;
        }
        public static void TintSlapHand(GameObject hand, Color baseColor, MaterialPropertyBlock block)
        {
            if (hand == null || block == null) return;
            var palmColor = Color.Lerp(baseColor, Color.white, 0.18f);
            var padColor = Color.Lerp(baseColor, new Color(1f, 0.88f, 0.82f), 0.52f);
            var cuffColor = Color.Lerp(baseColor, new Color(0.18f, 0.20f, 0.30f), 0.42f);
            var trimColor = new Color(0.98f, 0.95f, 0.86f);
            for (var i = 0; i < hand.transform.childCount; i++)
            {
                var child = hand.transform.GetChild(i);
                if (!child.TryGetComponent<Renderer>(out var r)) continue;
                var c = child.name == "PalmPad" ? padColor
                    : child.name == "WristCuff" ? cuffColor
                    : child.name == "WristTrim" ? trimColor
                    : palmColor;
                block.SetColor("_BaseColor", c); block.SetColor("_Color", c);
                r.SetPropertyBlock(block);
            }
        }
#endif
        public static GameObject Part(Transform parent, Material material, Color color, Vector3 position, Vector3 scale, PrimitiveType shape = PrimitiveType.Cube)
        {
            var part = GameObject.CreatePrimitive(shape); part.layer = 2; part.transform.SetParent(parent, false);
            part.transform.localPosition = position; part.transform.localScale = scale;
            var collider = part.GetComponent<Collider>(); collider.enabled = false;
            if (Application.isPlaying) Object.Destroy(collider); else Object.DestroyImmediate(collider);
            part.GetComponent<Renderer>().sharedMaterial = material;
            var properties = new MaterialPropertyBlock(); properties.SetColor("_BaseColor", color); properties.SetColor("_Color", color);
            part.GetComponent<Renderer>().SetPropertyBlock(properties); return part;
        }
    }
}
