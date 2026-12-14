using UnityEngine;

namespace SmallArena.Client.Presentation
{
    /// <summary>Explicitly serialized authentic Small Arena character and terrain assets for the AuthMenu 3D stage.</summary>
    public sealed class AuthMenuStageAssets : ScriptableObject
    {
        public const string ResourcePath = "UI/AuthMenuStageAssets";

        [SerializeField] private GameObject beanPrefab = null;
        [SerializeField] private Material floorTemplate = null;
        [SerializeField] private Material[] beanSlotMaterials = new Material[0];

        public GameObject BeanPrefab => beanPrefab;
        public Material FloorTemplate => floorTemplate;
        public Material[] BeanSlotMaterials => beanSlotMaterials;

        public static AuthMenuStageAssets LoadOrNull() => Resources.Load<AuthMenuStageAssets>(ResourcePath);
    }
}
