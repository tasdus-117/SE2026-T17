using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client.Presentation
{
    /// <summary>Small Bean props, shared by the hand and world pickups. No gameplay colliders.</summary>
    public static class CombatModels
    {
        public static Material Material() => new Material(Shader.Find("Universal Render Pipeline/Lit"));
        public static GameObject Build(Transform parent, Material material, CombatPickupKind kind, bool bullet = false)
        {
            var root = new GameObject(bullet ? "Projectile" : kind == CombatPickupKind.RangedWeapon ? "Bean gun" : kind == CombatPickupKind.Ammo ? "Ammo pack" : "Buff club");
            root.transform.SetParent(parent, false);
            if (bullet) Part(root.transform, material, new Color(1, .8f, .1f), Vector3.zero, new Vector3(.08f, .08f, .25f), PrimitiveType.Sphere);
            else if (kind == CombatPickupKind.RangedWeapon)
            {
                Part(root.transform, material, new Color(.12f, .18f, .26f), new Vector3(0, .04f, .15f), new Vector3(.20f, .20f, .48f));
                Part(root.transform, material, Color.cyan, new Vector3(0, .06f, .43f), new Vector3(.13f, .13f, .24f));
                Part(root.transform, material, new Color(.18f, .25f, .32f), new Vector3(0, -.13f, .03f), new Vector3(.13f, .25f, .16f));
                Part(root.transform, material, Color.yellow, new Vector3(0, .17f, .20f), new Vector3(.06f, .05f, .10f));
            }
            else if (kind == CombatPickupKind.Ammo)
            {
                Part(root.transform, material, new Color(.12f, .45f, .22f), new Vector3(0, -.12f, 0), new Vector3(.48f, .18f, .24f));
                for (var i = 0; i < 3; i++) Part(root.transform, material, new Color(1, .75f, .12f), new Vector3((i - 1) * .14f, .06f, 0), new Vector3(.11f, .30f, .11f), PrimitiveType.Capsule);
            }
            else
            {
                Part(root.transform, material, new Color(.45f, .23f, .1f), new Vector3(0, 0, .15f), new Vector3(.10f, .10f, .48f));
                Part(root.transform, material, new Color(1, .7f, .10f), new Vector3(0, 0, .48f), new Vector3(.26f, .26f, .40f), PrimitiveType.Capsule);
            }
            return root;
        }
        public static GameObject Part(Transform parent, Material material, Color color, Vector3 position, Vector3 scale, PrimitiveType shape = PrimitiveType.Cube)
        {
            var part = GameObject.CreatePrimitive(shape); part.layer = 2; part.transform.SetParent(parent, false);
            part.transform.localPosition = position; part.transform.localScale = scale;
            var collider = part.GetComponent<Collider>(); collider.enabled = false; Object.Destroy(collider);
            part.GetComponent<Renderer>().sharedMaterial = material;
            var properties = new MaterialPropertyBlock(); properties.SetColor("_BaseColor", color); properties.SetColor("_Color", color);
            part.GetComponent<Renderer>().SetPropertyBlock(properties); return part;
        }
    }
}
